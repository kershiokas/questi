using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Questi.Core.Tests;

public sealed class SkinTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void ReadsBonesAndLeavesOutThoseThatMoveNothing()
    {
        var rig = Rig.Load(Tentacle());
        Assert.Equal("Root", rig.Root);
        Assert.Equal(["base", "middle", "end"], rig.Joints.Select(j => j.Part));
        Assert.Equal(["base", "end", "middle"], rig.Parts.Keys.Order());
        Assert.All(rig.Meshes.Values, Assert.Empty);
        Near(new Vector3(0.2f, 1.4f, 0.2f), rig.Parts["middle"]);
        Assert.Equal(4, BodyFit.HeightOf(rig), 3);
    }

    [Fact]
    public void AtRestTheSkinIsWhereTheFileHasIt()
    {
        var rig = Rig.Load(Tentacle());
        var points = Bent(rig, []);
        Near(new Vector3(0.1f, 0, 0.1f), points[0]);
        Assert.Equal(4, points.Max(p => p.Y), 3);
    }

    [Fact]
    public void TheSkinFollowsItsBonesAndBlendsBetweenThem()
    {
        var rig = Rig.Load(Tentacle());
        var pose = new Dictionary<string, Xf> { ["end"] = Xf.FromRotationVector(new Vector3(0, 0, 90)) };
        var (before, after) = (Bent(rig, []), Bent(rig, pose));
        var pivot = new Vector3(0, 3, 0);
        for (var i = 0; i < before.Length; i++)
        {
            var turned = pivot + Vector3.Transform(before[i] - pivot, pose["end"].Rotation);
            Near(before[i].Y > 3.5f ? turned : before[i].Y > 2.5f ? (before[i] + turned) / 2 : before[i], after[i]);
        }
    }

    [Fact]
    public void PackedWeightsAndMovedBonesGiveTheSameBody()
    {
        var (plain, packed) = (Rig.Load(Tentacle()), Rig.Load(Tentacle(packed: true)));
        var pose = new Dictionary<string, Xf> { ["middle"] = Xf.FromRotationVector(new Vector3(40, 10, 5)) };
        foreach (var (a, b) in Bent(plain, pose).Zip(Bent(packed, pose))) Assert.True(Vector3.Distance(a, b) < 0.02f);
    }

    [Fact]
    public void AClickOnTheSkinFindsTheBoneAndTheBoxesAreNotDrawn()
    {
        var rig = Rig.Load(Tentacle());
        var world = rig.Solve(new Dictionary<string, Xf>());
        var (renderer, picture) = (new Renderer(), new Picture(200, 200));
        var points = rig.Outline(world, false).ToList();
        renderer.Draw(picture, Camera.Fit(points, 180, 0), rig, world, null);
        var seen = Enumerable.Range(0, 200).Select(y => renderer.PartAt(100, y)).Where(p => p is not null).Distinct().ToList();
        Assert.Equal(["end", "middle", "base"], seen);
    }

    [PersonFact]
    public void SizeAndFrontChangeEverythingTogether()
    {
        var rig = Rig.Load(Tentacle());
        var fitted = BodyFit.Fitted(rig, 90, 2.5);
        Assert.Equal(10, BodyFit.HeightOf(fitted), 3);
        var turn = BodyFit.TurnOf(90);
        var pose = new Dictionary<string, Xf> { ["middle"] = Xf.FromRotationVector(new Vector3(30, 0, 0)) };
        var same = pose.ToDictionary(p => p.Key, p => BodyFit.Fit(p.Value, turn, 2.5f));
        foreach (var (a, b) in Bent(rig, pose).Zip(Bent(fitted, same))) Near(Vector3.Transform(a, turn) * 2.5f, b);

        var blocks = Data.R15;
        var (here, there) = (blocks.Outline(blocks.RestOnItsOwn(), false), BodyFit.Fitted(blocks, 270, 0.5));
        var wanted = here.Select(p => Vector3.Transform(p, BodyFit.TurnOf(270)) * 0.5f).ToList();
        Assert.All(there.Outline(there.RestOnItsOwn(), false), p => Assert.Contains(wanted, w => Vector3.Distance(w, p) < 1e-3f));
    }

    [Fact]
    public void TwoBendingCharactersStandInOneMove()
    {
        var rig = Rig.Load(Tentacle());
        var both = Rig.Together(rig, [new Member("Friend", rig, new Xf(new Vector3(3, 0, 0), Quaternion.Identity))]);
        var world = both.Solve(new Dictionary<string, Xf>());
        Assert.Equal(2, both.Skins.Count);
        var (points, normals) = (new Vector3[both.Skins[1].Shape.Points.Length], new Vector3[both.Skins[1].Shape.Points.Length]);
        Assert.True(both.Skins[1].Bend(world, points, normals));
        Assert.All(points, p => Assert.InRange(p.X, 2.8f, 3.2f));
    }

    [Fact]
    public void ABodyIsImportedWithItsSizeAndFront()
    {
        var library = Empty();
        var (after, body) = library.ImportBody(Tentacle(), height: 8, turn: 90);
        Assert.Equal("Tentacle", body.Name);
        Assert.Equal(8, BodyFit.HeightOf(body), 3);
        Assert.Equal(["Tentacle.glb", "Tentacle.setup"], Directory.GetFiles(Path.Combine(_folder, "rigs")).Select(Path.GetFileName).Order());
        Assert.Equal("Tentacle 2", after.ImportBody(Tentacle()).Body.Name);
        Assert.Contains("already", Assert.Throws<ProjectProblem>(() => after.ImportBody(Tentacle(), "tentacle")).Message);
        Assert.Contains("height", Assert.Throws<ProjectProblem>(() => after.ImportBody(Tentacle(), "x", 0)).Message);
        Assert.Contains("90", Assert.Throws<ProjectProblem>(() => after.ImportBody(Tentacle(), "x", null, 45)).Message);
        Assert.Contains("cannot be a name", Assert.Throws<ProjectProblem>(() => after.ImportBody(Tentacle(), "a/b")).Message);
        File.WriteAllText(Path.Combine(_folder, "broken.glb"), "nothing");
        Assert.Contains("cannot be used", Assert.Throws<ProjectProblem>(() => after.ImportBody(Path.Combine(_folder, "broken.glb"))).Message);
        Assert.Contains("no file", Assert.Throws<ProjectProblem>(() => after.ImportBody(Path.Combine(_folder, "missing.glb"))).Message);
    }

    [Fact]
    public void SizeChangesPointsTooButNotUnderAnAnimation()
    {
        var (library, body) = Empty().ImportBody(Tentacle());
        library = library.SaveSetup(body, body.Setup with { Points = [NamedPoint.New("tip", "end", new Xf(new Vector3(0, 0.5f, 0.1f), Quaternion.Identity), false)] });
        (library, body) = library.FitBody(library.BodyCalled("Tentacle"), 8, 180);
        Assert.Equal((180, 8f), (body.Setup.Turn, MathF.Round(BodyFit.HeightOf(body), 3)));
        Near(new Vector3(0, 1, -0.2f), body.Setup.Points[0].Offset.Position);
        (library, body) = library.FitBody(body, 4, 0);
        Near(new Vector3(0, 0.5f, 0.1f), body.Setup.Points[0].Offset.Position);

        var project = Project.Create(Path.Combine(_folder, "projects", "sea"), new ProjectDescription("Sea", ""));
        var move = project.AddMove(library, new MoveDescription("Wave", "", null, "Tentacle"));
        (library, body) = library.FitBody(body, 5, null);
        File.WriteAllText(move.DraftPath, "{}");
        Assert.Contains("Wave in Sea", Assert.Throws<ProjectProblem>(() => library.FitBody(body, 6, null)).Message);
    }

    [PersonFact]
    public void TheWindowStartsAsUsualForAPersonAndFitsOtherSizes()
    {
        var none = new Dictionary<string, Xf>();
        foreach (var file in Directory.GetFiles(Path.Combine(Data.Folder, "skeletons"), "*.json").Concat((File.Exists(Data.BlenderBody) ? [Data.BlenderBody] : Array.Empty<string>())))
            Assert.Equal(Camera.Default, Camera.StartFor(Rig.Load(file), none));
        var small = Camera.StartFor(BodyFit.Fitted(Data.R15, 0, 0.4), none);
        Assert.InRange(small.Distance, 4, 8);
        Assert.True(Camera.StartFor(BodyFit.Fitted(Data.R15, 0, 2), none).Distance > 18);
    }

    private Library Empty()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "rigs"));
        return new Library(_folder, [], [], [], JointLimits.None, []);
    }

    private static Vector3[] Bent(Rig rig, Dictionary<string, Xf> pose)
    {
        var skin = Assert.Single(rig.Skins);
        var (points, normals) = (new Vector3[skin.Shape.Points.Length], new Vector3[skin.Shape.Points.Length]);
        Assert.True(skin.Bend(rig.Solve(pose), points, normals));
        return points.Select(p => p - new Vector3(0, points.Length > 0 ? rig.LowestPoint(rig.RestOnItsOwn()) : 0, 0)).ToArray();
    }

    private string Tentacle(bool packed = false)
    {
        var (points, corners, names, shares) = (new List<float>(), new List<ushort>(), new List<byte>(), new List<float>());
        foreach (var height in new[] { 0f, 1.4f, 1.6f, 2.4f, 2.6f, 3f, 3.6f, 4f })
            foreach (var (x, z) in new[] { (-0.1f, -0.1f), (0.1f, -0.1f), (0.1f, 0.1f), (-0.1f, 0.1f) })
            {
                points.AddRange([x, height, z]);
                var (bone, other, share) = height < 1.5f ? (1, 0, 1f) : height < 2.5f ? (2, 0, 1f) : height < 3.5f ? (3, 2, 0.5f) : (3, 4, 1f);
                names.AddRange([(byte)bone, (byte)other, 0, 0]);
                shares.AddRange([share, 1 - share, 0, 0]);
            }
        for (var ring = 0; ring < 7; ring++)
            for (var side = 0; side < 4; side++)
            {
                var (a, b) = (ring * 4 + side, ring * 4 + (side + 1) % 4);
                corners.AddRange([(ushort)a, (ushort)b, (ushort)(b + 4), (ushort)a, (ushort)(b + 4), (ushort)(a + 4)]);
            }
        var toBones = new[] { 0f, 0, 2, 3, 0 }.SelectMany(h => new[] { 1f, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, -h, 0, 1 }).ToArray();
        var weights = packed ? shares.SelectMany(s => BitConverter.GetBytes((ushort)MathF.Round(s * 65535))).ToArray() : Bytes(shares.ToArray());
        byte[][] blocks = [Bytes(points.ToArray()), Bytes(corners.ToArray()), names.ToArray(), weights, Bytes(toBones)];
        var starts = blocks.Select((_, i) => blocks.Take(i).Sum(b => b.Length)).ToArray();
        var count = points.Count / 3;
        var json = JsonSerializer.Serialize(new
        {
            nodes = new object[]
            {
                new { name = "Armature", children = new[] { 1, 6 } },
                new { name = "nothing", children = new[] { 2 } },
                new { name = "base", children = new[] { 3 } },
                new { name = "middle", children = new[] { 4 }, translation = new[] { 0, 2, 0 } },
                new { name = "end", children = new[] { 5 }, translation = new[] { 0, 1, 0 } },
                new { name = "marker", translation = new[] { 0, -3, 0 } },
                new { name = "surface", mesh = 0, skin = 0, translation = new[] { 50, 0, 0 } },
            },
            skins = new[] { new { joints = new[] { 1, 2, 3, 4, 5 }, inverseBindMatrices = 4 } },
            meshes = new[] { new { primitives = new[] { new { attributes = new { POSITION = 0, JOINTS_0 = 2, WEIGHTS_0 = 3 }, indices = 1 } } } },
            accessors = new object[]
            {
                new { bufferView = 0, componentType = 5126, count, type = "VEC3" },
                new { bufferView = 1, componentType = 5123, count = corners.Count, type = "SCALAR" },
                new { bufferView = 2, componentType = 5121, count, type = "VEC4" },
                new { bufferView = 3, componentType = packed ? 5123 : 5126, count, type = "VEC4", normalized = packed },
                new { bufferView = 4, componentType = 5126, count = 5, type = "MAT4" },
            },
            bufferViews = blocks.Select((b, i) => new { buffer = 0, byteOffset = starts[i], byteLength = b.Length }),
            buffers = new[] { new { byteLength = blocks.Sum(b => b.Length) } },
        });
        var text = Encoding.UTF8.GetBytes(json.PadRight(json.Length + (4 - json.Length % 4) % 4));
        var binary = blocks.SelectMany(b => b).ToArray();
        var path = Path.Combine(_folder, packed ? "packed.glb" : "tentacle.glb");
        using var writer = new BinaryWriter(File.Create(path));
        foreach (var number in new[] { 0x46546C67, 2, 28 + text.Length + binary.Length, text.Length, 0x4E4F534A }) writer.Write(number);
        writer.Write(text);
        writer.Write(binary.Length);
        writer.Write(0x004E4942);
        writer.Write(binary);
        return path;
    }

    private static byte[] Bytes<T>(T[] numbers) where T : unmanaged => MemoryMarshal.AsBytes(numbers.AsSpan()).ToArray();

    private static void Near(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < 2e-3f, $"Expected {expected}, got {actual}");
}
