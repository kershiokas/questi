using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;

namespace Questi.Core;

public sealed partial class GlbFile
{
    private const int MostTriangles = 100_000;
    private const float ThinnestShare = 0.01f;
    private const int FrontOfTheFormat = 180;
    private const float WeakShare = 0.04f;

    private sealed record Loose(Mesh Mesh, Pull4[] Pulls);

    private Rig ToSkinnedRig(string name, List<Node> meshNodes)
    {
        if (meshNodes.Any(n => !n.Skinned && n.Parent < 0)) throw new NotSupportedException("Every mesh must bend with bones or be parented to one.");
        var loose = WithoutWeakEnds(meshNodes.Where(n => n.Skinned).SelectMany(ReadSkinned).ToList());
        var solid = meshNodes.Where(n => !n.Skinned).GroupBy(n => n.Parent).ToDictionary(g => g.Key, g => g.SelectMany(ReadMesh).ToList());
        var triangles = loose.Sum(l => l.Mesh.Corners.Length / 3) + solid.Values.SelectMany(m => m).Sum(m => m.Corners.Length / 3);
        if (triangles == 0) throw new InvalidDataException("The file has nothing to show in it.");
        if (triangles > MostTriangles)
            throw new InvalidDataException(FormattableString.Invariant($"The body has {triangles:N0} triangles, {MostTriangles:N0} is the most. In Blender, the Decimate modifier makes it simpler."));

        var moving = new HashSet<int>(solid.Keys);
        var owned = solid.ToDictionary(s => s.Key, s => s.Value.SelectMany(m => m.Points).ToList());
        foreach (var (mesh, pulls) in loose)
            foreach (var corner in mesh.Corners.Distinct())
            {
                var pull = pulls[corner];
                for (var k = 0; k < 4 && pull.Weights[k] > 0; k++) moving.Add(pull[k]);
                if (!owned.TryGetValue(pull.A, out var points)) owned[pull.A] = points = [];
                points.Add(mesh.Points[corner]);
            }

        var bones = new HashSet<int>();
        foreach (var start in moving)
            for (var bone = start; bone >= 0; bone = _nodes[bone].Parent) bones.Add(bone);
        var tops = bones.Where(b => _nodes[b].Parent < 0).ToList();
        if (tops.Count != 1) throw new NotSupportedException($"The file holds {tops.Count} separate skeletons. One is needed.");
        var first = tops[0];
        while (!moving.Contains(first) && bones.Where(b => _nodes[b].Parent == first).ToList() is [var only]) first = only;
        for (var above = _nodes[first].Parent; above >= 0; above = _nodes[above].Parent) bones.Remove(above);
        if (bones.GroupBy(b => _nodes[b].Name).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new InvalidDataException($"Two bones have the same name: {twice.Key}.");

        var known = bones.Select(b => _nodes[b].Name).ToHashSet();
        var root = Enumerable.Range(1, bones.Count + 1).Select(n => n == 1 ? "Root" : $"Root {n}").First(n => !known.Contains(n));
        var origin = _nodes[first].World.Translation;
        var everything = owned.Values.SelectMany(p => p).ToList();
        var thinnest = new Vector3((everything.Aggregate(Vector3.Max) - everything.Aggregate(Vector3.Min)).Length() * ThinnestShare);
        var middles = bones.ToDictionary(b => b, b => _nodes[b].World.Translation);
        var parts = new Dictionary<string, Vector3>();
        var meshes = new Dictionary<string, IReadOnlyList<Mesh>>();
        foreach (var bone in bones.Where(owned.ContainsKey).Order())
        {
            var (low, high) = (owned[bone].Aggregate(Vector3.Min), owned[bone].Aggregate(Vector3.Max));
            var middle = middles[bone] = (low + high) / 2;
            parts[_nodes[bone].Name] = Vector3.Max(high - low, thinnest);
            meshes[_nodes[bone].Name] = solid.TryGetValue(bone, out var own) ? own.Select(m => m with { Points = m.Points.Select(p => p - middle).ToArray() }).ToList() : [];
        }

        var joints = bones.Select(bone =>
        {
            var pivot = _nodes[bone].World.Translation;
            return new Joint(_nodes[bone].Name, bone == first ? root : _nodes[_nodes[bone].Parent].Name, _nodes[bone].Name,
                new Xf(pivot - (bone == first ? origin : middles[_nodes[bone].Parent]), Quaternion.Identity),
                new Xf(middles[bone] - pivot, Quaternion.Identity));
        }).ToList();
        var rig = new Rig
        {
            Name = name,
            Root = root,
            Joints = Rig.ParentsFirst(joints, root),
            Parts = parts,
            Meshes = meshes,
            Skins = loose.Where(l => l.Mesh.Corners.Length > 0).Select(l => ToSkin(l, middles)).ToList(),
        };
        return BodyFit.Fitted(rig, FrontOfTheFormat, 1);
    }

    private List<Loose> WithoutWeakEnds(List<Loose> loose)
    {
        while (true)
        {
            var strength = new Dictionary<int, float>();
            var strongest = new HashSet<int>();
            foreach (var pull in loose.SelectMany(l => l.Mesh.Corners.Distinct().Select(c => l.Pulls[c])))
            {
                strongest.Add(pull.A);
                for (var k = 0; k < 4 && pull.Weights[k] > 0; k++) strength[pull[k]] = strength.GetValueOrDefault(pull[k]) + pull.Weights[k];
            }
            var above = strength.Keys.SelectMany(Above).ToHashSet();
            var weak = strength.Keys.Where(b => !strongest.Contains(b) && !above.Contains(b)
                && strength.TryGetValue(_nodes[b].Parent, out var parent) && strength[b] < parent * WeakShare).ToHashSet();
            if (weak.Count == 0) return loose;
            int Kept(int bone) => weak.Contains(bone) ? _nodes[bone].Parent : bone;
            loose = loose.Select(l => l with
            {
                Pulls = l.Pulls.Select(p => Pull4.Strongest(Enumerable.Range(0, 4).Select(k => (Kept(p[k]), p.Weights[k])), Kept(p.A))).ToArray(),
            }).ToList();
        }
    }

    private IEnumerable<int> Above(int bone)
    {
        for (var above = _nodes[bone].Parent; above >= 0; above = _nodes[above].Parent) yield return above;
    }

    private Skin ToSkin(Loose loose, Dictionary<int, Vector3> middles)
    {
        var used = loose.Pulls.SelectMany(p => Enumerable.Range(0, 4).Where(k => p.Weights[k] > 0).Select(k => p[k])).Where(middles.ContainsKey).Distinct().Order().ToList();
        var places = used.Select((bone, index) => (bone, index)).ToDictionary(b => b.bone, b => b.index);
        int Place(int bone) => places.GetValueOrDefault(bone);
        var pulls = loose.Pulls.Select(p => new Pull4(Place(p.A), Place(p.B), Place(p.C), Place(p.D), p.Weights)).ToArray();
        return Skin.Of(loose.Mesh, used.Select(b => _nodes[b].Name).ToList(), used.Select(b => middles[b]).ToArray(), pulls);
    }

    private IEnumerable<Loose> ReadSkinned(Node node)
    {
        var skin = _json.GetProperty("skins")[node.Skin];
        var bones = skin.GetProperty("joints").EnumerateArray().Select(j => j.GetInt32()).ToArray();
        var toBones = skin.TryGetProperty("inverseBindMatrices", out var stored)
            ? ReadFloats(stored.GetInt32(), 16).Select(ToMatrix).ToArray()
            : Enumerable.Repeat(Matrix4x4.Identity, bones.Length).ToArray();
        var places = bones.Select((bone, i) => toBones[i] * _nodes[bone].World).ToArray();
        foreach (var (attributes, mesh) in ReadPieces(node with { World = Matrix4x4.Identity }))
        {
            var pulls = Enumerable.Range(0, mesh.Points.Length).Select(_ => new List<(int Bone, float Weight)>()).ToArray();
            for (var set = 0; attributes.TryGetProperty($"JOINTS_{set}", out var which) && attributes.TryGetProperty($"WEIGHTS_{set}", out var weights); set++)
            {
                var (names, shares) = (ReadGroups(which.GetInt32(), false), ReadGroups(weights.GetInt32(), true));
                for (var i = 0; i < pulls.Length; i++)
                    for (var k = 0; k < 4; k++)
                        if (shares[i][k] > 0) pulls[i].Add(((int)names[i][k], shares[i][k]));
            }
            var strongest = pulls.Select(p => Pull4.Strongest(p, 0)).ToArray();
            if (strongest.Any(p => Enumerable.Range(0, 4).Any(k => p[k] >= bones.Length))) throw new InvalidDataException("The mesh names a bone that the file does not have.");
            var (points, normals) = (new Vector3[mesh.Points.Length], new Vector3[mesh.Points.Length]);
            for (var i = 0; i < points.Length; i++)
            {
                var place = new Matrix4x4();
                for (var k = 0; k < 4; k++) place += places[strongest[i][k]] * strongest[i].Weights[k];
                points[i] = Vector3.Transform(mesh.Points[i], place);
                normals[i] = Matrix4x4.Invert(place, out var back) ? Vector3.TransformNormal(mesh.Normals[i], Matrix4x4.Transpose(back)) : mesh.Normals[i];
                normals[i] = normals[i].LengthSquared() > 0 ? Vector3.Normalize(normals[i]) : Vector3.UnitY;
            }
            yield return new Loose(mesh with { Points = points, Normals = normals },
                strongest.Select(p => new Pull4(bones[p.A], bones[p.B], bones[p.C], bones[p.D], p.Weights)).ToArray());
        }
    }

    private static Matrix4x4 ToMatrix(float[] n) => new(n[0], n[1], n[2], n[3], n[4], n[5], n[6], n[7], n[8], n[9], n[10], n[11], n[12], n[13], n[14], n[15]);

    private float[][] ReadGroups(int accessor, bool areShares)
    {
        var (start, stride, count, kind) = ReadLayout(accessor, 4);
        return Enumerable.Range(0, count).Select(i => Enumerable.Range(0, 4).Select(k =>
        {
            var at = start + i * stride;
            return kind switch
            {
                5121 => _binary[at + k] / (areShares ? 255f : 1),
                5123 => BinaryPrimitives.ReadUInt16LittleEndian(_binary.AsSpan(at + k * 2)) / (areShares ? 65535f : 1),
                5126 => BinaryPrimitives.ReadSingleLittleEndian(_binary.AsSpan(at + k * 4)),
                _ => throw new NotSupportedException("The bone weights use a number type that cannot be read."),
            };
        }).ToArray()).ToArray();
    }
}
