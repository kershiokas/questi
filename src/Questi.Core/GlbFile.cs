using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using SkiaSharp;

namespace Questi.Core;

public sealed partial class GlbFile
{
    private const uint Magic = 0x46546C67;
    private const uint JsonChunk = 0x4E4F534A;
    private const uint BinaryChunk = 0x004E4942;

    private static readonly SKColor BehindTransparent = new(190, 190, 192);

    private readonly record struct Node(string Name, int Parent, Matrix4x4 World, int Mesh, int Skin)
    {
        public bool Skinned => Skin >= 0;
    }

    private readonly JsonElement _json;
    private readonly byte[] _binary;
    private readonly Node[] _nodes;
    private readonly Dictionary<int, Picture> _pictures = [];

    private GlbFile(JsonElement json, byte[] binary)
    {
        _json = json;
        _binary = binary;
        _nodes = ReadNodes();
    }

    public static Rig LoadRig(string path) => Open(path).ToRig(Path.GetFileNameWithoutExtension(path));

    public static IReadOnlyList<Mesh> LoadMeshes(string path)
    {
        var file = Open(path);
        var nodes = file._nodes.Where(n => n.Mesh >= 0).ToList();
        if (nodes.Any(n => n.Skinned)) throw new NotSupportedException("The object bends with bones. Only objects without bones can be read so far.");
        return nodes.SelectMany(file.ReadMesh).ToList();
    }

    private static GlbFile Open(string path)
    {
        var file = File.ReadAllBytes(path);
        if (file.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(file) != Magic)
            throw new InvalidDataException("This is not a .glb file.");
        JsonElement? json = null;
        byte[] binary = [];
        for (var at = 12; at + 8 <= file.Length;)
        {
            var length = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at));
            var kind = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at + 4));
            var chunk = file.AsSpan(at + 8, length);
            if (kind == JsonChunk) json = JsonDocument.Parse(chunk.ToArray()).RootElement;
            if (kind == BinaryChunk) binary = chunk.ToArray();
            at += 8 + length;
        }
        if (json is null) throw new InvalidDataException("The .glb file has no description inside.");
        return new GlbFile(json.Value, binary);
    }

    private Rig ToRig(string name)
    {
        var meshNodes = _nodes.Where(n => n.Mesh >= 0).ToList();
        if (meshNodes.Count == 0) throw new InvalidDataException("The file has no meshes.");
        if (meshNodes.Any(n => n.Skinned)) return ToSkinnedRig(name, meshNodes);
        if (meshNodes.Any(n => n.Parent < 0 || _nodes[n.Parent].Mesh >= 0))
            throw new NotSupportedException("Every mesh must be parented to a bone.");

        var bones = new HashSet<int>();
        foreach (var node in meshNodes)
            for (var bone = node.Parent; bone >= 0; bone = _nodes[bone].Parent) bones.Add(bone);
        var withMesh = meshNodes.Select(n => n.Parent).ToHashSet();
        var root = FindRoot(bones, withMesh);
        for (var above = _nodes[root].Parent; above >= 0; above = _nodes[above].Parent) bones.Remove(above);
        if (bones.GroupBy(b => _nodes[b].Name).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new InvalidDataException($"Two bones have the same name: {twice.Key}.");

        var origin = _nodes[root].World.Translation;
        var centers = new Dictionary<int, Vector3> { [root] = origin };
        var parts = new Dictionary<string, Vector3>();
        var meshes = new Dictionary<string, IReadOnlyList<Mesh>>();
        foreach (var bone in bones)
        {
            if (!withMesh.Contains(bone))
            {
                centers[bone] = _nodes[bone].World.Translation;
                continue;
            }
            var read = meshNodes.Where(n => n.Parent == bone).SelectMany(ReadMesh).ToList();
            var low = read.SelectMany(m => m.Points).Aggregate(Vector3.Min);
            var high = read.SelectMany(m => m.Points).Aggregate(Vector3.Max);
            var center = bone == root ? origin : (low + high) / 2;
            centers[bone] = center;
            parts[_nodes[bone].Name] = high - low;
            meshes[_nodes[bone].Name] = read.Select(m => m with { Points = m.Points.Select(p => p - center).ToArray() }).ToList();
        }

        var joints = bones.Where(b => b != root).Select(bone =>
        {
            var node = _nodes[bone];
            var pivot = node.World.Translation;
            return new Joint(
                node.Name,
                _nodes[node.Parent].Name,
                node.Name,
                new Xf(pivot - centers[node.Parent], Quaternion.Identity),
                new Xf(centers[bone] - pivot, Quaternion.Identity));
        }).ToList();
        return new Rig
        {
            Name = name,
            Root = _nodes[root].Name,
            Joints = Rig.ParentsFirst(joints, _nodes[root].Name),
            Parts = parts,
            Meshes = meshes,
        };
    }

    private int FindRoot(HashSet<int> bones, HashSet<int> withMesh)
    {
        var tops = bones.Where(b => _nodes[b].Parent < 0).ToList();
        if (tops.Count != 1) throw new NotSupportedException($"The file holds {tops.Count} separate skeletons. One is needed.");
        var root = tops[0];
        while (!withMesh.Contains(root))
        {
            var children = bones.Where(b => _nodes[b].Parent == root).ToList();
            if (children.Count != 1 || withMesh.Contains(children[0])) break;
            root = children[0];
        }
        return root;
    }

    private Node[] ReadNodes()
    {
        if (!_json.TryGetProperty("nodes", out var nodes)) return [];
        var list = nodes.EnumerateArray().ToArray();
        var parents = Enumerable.Repeat(-1, list.Length).ToArray();
        for (var i = 0; i < list.Length; i++)
            if (list[i].TryGetProperty("children", out var children))
                foreach (var child in children.EnumerateArray()) parents[child.GetInt32()] = i;
        var local = list.Select(ReadPlace).ToArray();
        return list.Select((node, i) =>
        {
            var world = local[i];
            for (var above = parents[i]; above >= 0; above = parents[above]) world *= local[above];
            return new Node(
                node.TryGetProperty("name", out var name) ? name.GetString()! : $"Node {i}",
                parents[i],
                world,
                node.TryGetProperty("mesh", out var mesh) ? mesh.GetInt32() : -1,
                node.TryGetProperty("skin", out var skin) ? skin.GetInt32() : -1);
        }).ToArray();
    }

    private static Matrix4x4 ReadPlace(JsonElement node)
    {
        if (node.TryGetProperty("matrix", out var matrix))
            return MemoryMarshal.Read<Matrix4x4>(MemoryMarshal.AsBytes(matrix.Floats().AsSpan()));
        var move = node.TryGetProperty("translation", out var t) ? t.Vector() : Vector3.Zero;
        var scale = node.TryGetProperty("scale", out var s) ? s.Vector() : Vector3.One;
        var turn = Quaternion.Identity;
        if (node.TryGetProperty("rotation", out var r) && r.Floats() is [var x, var y, var z, var w]) turn = new Quaternion(x, y, z, w);
        return Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(move);
    }

    private IEnumerable<Mesh> ReadMesh(Node node) => ReadPieces(node).Select(p => p.Mesh);

    private IEnumerable<(JsonElement Attributes, Mesh Mesh)> ReadPieces(Node node)
    {
        Matrix4x4.Invert(node.World, out var inverse);
        var forNormals = Matrix4x4.Transpose(inverse);
        foreach (var piece in _json.GetProperty("meshes")[node.Mesh].GetProperty("primitives").EnumerateArray())
        {
            if (piece.TryGetProperty("mode", out var mode) && mode.GetInt32() != 4) continue;
            var attributes = piece.GetProperty("attributes");
            var points = ReadFloats(attributes.GetProperty("POSITION").GetInt32(), 3)
                .Select(p => Vector3.Transform(new Vector3(p[0], p[1], p[2]), node.World)).ToArray();
            var corners = piece.TryGetProperty("indices", out var indices)
                ? ReadWholeNumbers(indices.GetInt32())
                : Enumerable.Range(0, points.Length).ToArray();
            var normals = attributes.TryGetProperty("NORMAL", out var normal)
                ? ReadFloats(normal.GetInt32(), 3)
                    .Select(n => Vector3.Normalize(Vector3.TransformNormal(new Vector3(n[0], n[1], n[2]), forNormals))).ToArray()
                : FaceNormals(points, corners);
            var texturePoints = attributes.TryGetProperty("TEXCOORD_0", out var uv)
                ? ReadFloats(uv.GetInt32(), 2).Select(p => new Vector2(p[0], p[1])).ToArray()
                : new Vector2[points.Length];
            var (color, texture, twoSided) = ReadMaterial(piece);
            yield return (attributes, new Mesh(points, normals, texturePoints, corners, color, texture, twoSided));
        }
    }

    private (Vector3 Color, Picture? Texture, bool TwoSided) ReadMaterial(JsonElement piece)
    {
        var color = new Vector3(190);
        if (!piece.TryGetProperty("material", out var index)) return (color, null, true);
        var material = _json.GetProperty("materials")[index.GetInt32()];
        var twoSided = material.TryGetProperty("doubleSided", out var both) && both.GetBoolean();
        if (!material.TryGetProperty("pbrMetallicRoughness", out var surface)) return (color, null, twoSided);
        if (surface.TryGetProperty("baseColorFactor", out var factor))
        {
            var linear = factor.Vector();
            color = 255 * new Vector3(MathF.Pow(linear.X, 1 / 2.2f), MathF.Pow(linear.Y, 1 / 2.2f), MathF.Pow(linear.Z, 1 / 2.2f));
        }
        var texture = surface.TryGetProperty("baseColorTexture", out var link) ? ReadPicture(link.GetProperty("index").GetInt32()) : null;
        return (color, texture, twoSided);
    }

    private Picture? ReadPicture(int texture)
    {
        if (!_json.GetProperty("textures")[texture].TryGetProperty("source", out var source)) return null;
        var index = source.GetInt32();
        if (_pictures.TryGetValue(index, out var known)) return known;
        if (!_json.GetProperty("images")[index].TryGetProperty("bufferView", out var view)) return null;
        var (start, length, _) = ReadView(view.GetInt32());
        return _pictures[index] = Picture.Decode(_binary.AsSpan(start, length), BehindTransparent);
    }

    private (int Start, int Length, int Stride) ReadView(int index)
    {
        var view = _json.GetProperty("bufferViews")[index];
        return (Whole(view, "byteOffset"), view.GetProperty("byteLength").GetInt32(), Whole(view, "byteStride"));
    }

    private (int Start, int Stride, int Count, int Kind) ReadLayout(int accessor, int numbers)
    {
        var layout = _json.GetProperty("accessors")[accessor];
        if (layout.TryGetProperty("sparse", out _) || !layout.TryGetProperty("bufferView", out var view))
            throw new NotSupportedException("The meshes are stored in a compressed way that cannot be read yet.");
        var kind = layout.GetProperty("componentType").GetInt32();
        var size = kind switch { 5121 => 1, 5123 => 2, 5125 or 5126 => 4, _ => throw new NotSupportedException($"Number type {kind} cannot be read.") };
        var (start, _, stride) = ReadView(view.GetInt32());
        return (start + Whole(layout, "byteOffset"), stride > 0 ? stride : size * numbers, layout.GetProperty("count").GetInt32(), kind);
    }

    private float[][] ReadFloats(int accessor, int numbers)
    {
        var (start, stride, count, kind) = ReadLayout(accessor, numbers);
        if (kind != 5126) throw new NotSupportedException("The meshes use packed numbers that cannot be read yet.");
        return Enumerable.Range(0, count).Select(i => Enumerable.Range(0, numbers)
            .Select(n => BinaryPrimitives.ReadSingleLittleEndian(_binary.AsSpan(start + i * stride + n * 4))).ToArray()).ToArray();
    }

    private int[] ReadWholeNumbers(int accessor)
    {
        var (start, stride, count, kind) = ReadLayout(accessor, 1);
        var numbers = new int[count];
        for (var i = 0; i < count; i++)
        {
            var from = _binary.AsSpan(start + i * stride);
            numbers[i] = kind switch
            {
                5121 => from[0],
                5123 => BinaryPrimitives.ReadUInt16LittleEndian(from),
                5125 => (int)BinaryPrimitives.ReadUInt32LittleEndian(from),
                _ => throw new NotSupportedException("The mesh corners use a number type that cannot be read."),
            };
        }
        return numbers;
    }

    private static Vector3[] FaceNormals(Vector3[] points, int[] corners)
    {
        var normals = new Vector3[points.Length];
        for (var i = 0; i + 2 < corners.Length; i += 3)
        {
            var (a, b, c) = (corners[i], corners[i + 1], corners[i + 2]);
            var normal = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
            normals[a] += normal;
            normals[b] += normal;
            normals[c] += normal;
        }
        return normals.Select(n => n.LengthSquared() > 0 ? Vector3.Normalize(n) : Vector3.UnitY).ToArray();
    }

    private static int Whole(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.GetInt32() : 0;
}
