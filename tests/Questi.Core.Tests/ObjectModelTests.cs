using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class ObjectModelTests : IDisposable
{
    private static readonly Vector3 HandleSize = new(0.2f, 1, 0.2f);
    private static readonly Vector3 BladeSize = new(0.1f, 2, 0.4f);

    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void ASwordGetsItsGripTipAndASlimBlade()
    {
        var sword = ObjectModel.Build("Sword", Sword(), TipEnd.Auto);
        Assert.Equal(TipEnd.Far, sword.Tip);
        var (whole, blade) = (sword.Props[0], sword.Props[1]);
        Near(new Vector3(1.2f, 3, 0.4f), whole.Size);
        Near(new Vector3(0, 2.5f, 0), Tip(blade));
        Near(new Vector3(0.1f, blade.Size.Y, 0.4f), blade.Size);
        Assert.Empty(blade.Meshes!);
        Near(-Vector3.UnitZ, Vector3.Normalize(sword.InHand.Turn(Tip(blade))));
    }

    [Fact]
    public void TheOtherEndOrNoTipCanBeChosen()
    {
        Near(new Vector3(0, -0.5f, 0), Tip(ObjectModel.Build("S", Sword(), TipEnd.Near).Props[1]));
        Assert.Single(ObjectModel.Build("S", Sword(), TipEnd.None).Props);
        Assert.Equal(TipEnd.None, ObjectModel.Build("Shield", [Box(Vector3.Zero, new Vector3(2, 2, 0.2f))], TipEnd.Auto).Tip);
    }

    [Fact]
    public void WrongSizesAndPlacesAreCorrected()
    {
        var huge = ObjectModel.Build("H", [Box(new Vector3(5000, 0, 0), new Vector3(100, 80, 10))], TipEnd.Auto).Props[0];
        Assert.Equal(3, huge.Size.X, 3);
        Near(Vector3.Zero, huge.Offset.Position);
        Assert.Equal(3, ObjectModel.Build("T", [Box(Vector3.Zero, new Vector3(0.01f, 0.01f, 0.012f))], TipEnd.Auto).Props[0].Size.Z, 3);
    }

    [PersonFact]
    public void SizeChangesShapeTipAndPicture()
    {
        var sword = ObjectModel.Build("Sword", Sword(), TipEnd.Auto);
        var pieces = PlacedObject.At(1, "Sword", "RightHand", Xf.Identity, 0.5).Pieces(sword).ToList();
        Near(new Vector3(0, 1.25f, 0), Tip(pieces[1]));
        int Seen(double size)
        {
            var body = Data.R15 with { Props = PlacedObject.At(1, "Sword", "RightHand", new Xf(new Vector3(1.5f, 0, 0), Quaternion.Identity), size).Pieces(sword).ToList() };
            var renderer = new Renderer();
            renderer.Draw(new Picture(400, 400), new Camera(180, 0, 16, Vector3.Zero), body, body.Solve(new Dictionary<string, Xf>()), null);
            return Enumerable.Range(0, 400 * 400).Count(i => renderer.PartAt(i % 400, i / 400) == "object on RightHand");
        }

        Assert.True(Seen(1) > 100, Seen(1).ToString());
        Assert.InRange(Seen(1) / (double)Seen(0.5), 3.5, 4.5);
    }

    [PersonFact]
    public void TheBladeIsCheckedAgainstTheBody()
    {
        var sword = ObjectModel.Build("Sword", Sword(), TipEnd.Auto);
        var through = new Xf(Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2));
        var body = Data.R15 with { Props = PlacedObject.At(1, "Sword", "RightHand", through).Pieces(sword).ToList() };
        var take = new Take("T", body, 0.1, null, [], _ => new Dictionary<string, Xf>());
        Assert.Contains(new MotionCheck(take, JointLimits.None).Run(), f => f is { Kind: "through", Level: Level.Problem });
    }

    [Fact]
    public void FilesAreCopiedUnderAFreeNameAndSettingsAreKept()
    {
        var library = Library.Load() with { Folder = _folder };
        var file = WriteGlb("my_axe.glb");
        Assert.Equal("My axe", library.ImportObject(file));
        library = library.WithFreshObjects();
        Assert.Equal("My axe 2", library.ImportObject(file));
        var first = library.WithFreshObjects().Objects.Single(o => o.Name == "My axe");
        ObjectModel.WriteSettings(first.File!, new ObjectSettings(TipEnd.Far));
        Assert.Equal(TipEnd.Far, library.WithFreshObjects().Objects.Single(o => o.Name == "My axe").Tip);
        Assert.Equal(TipEnd.None, library.WithFreshObjects().Objects.Single(o => o.Name == "My axe 2").Tip);
    }

    [Fact]
    public void BrokenFilesAreExplainedAndNotCopied()
    {
        var library = Library.Load() with { Folder = _folder };
        var text = Path.Combine(_folder, "note.txt");
        File.WriteAllText(text, "hello");
        Assert.Contains(".glb", Assert.Throws<ProjectProblem>(() => library.ImportObject(text)).Message);
        var fake = Path.Combine(_folder, "fake.glb");
        File.WriteAllText(fake, "this is certainly not a model");
        Assert.Contains("not a .glb", Assert.Throws<ProjectProblem>(() => library.ImportObject(fake)).Message);
        var cut = Path.Combine(_folder, "cut.glb");
        File.WriteAllBytes(cut, File.ReadAllBytes(WriteGlb("whole.glb"))[..^20]);
        Assert.Throws<ProjectProblem>(() => library.ImportObject(cut));
        Assert.Contains("triangles", Assert.Throws<InvalidDataException>(() => ObjectModel.Build("X", Enumerable.Repeat(Box(Vector3.Zero, Vector3.One), 9000).ToList(), TipEnd.Auto)).Message);
        Assert.False(Directory.Exists(Path.Combine(_folder, "objects")));
    }

    private string WriteGlb(string name)
    {
        var json = Encoding.UTF8.GetBytes("""{"nodes":[{"mesh":0}],"meshes":[{"primitives":[{"attributes":{"POSITION":0}}]}],"accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3"}],"bufferViews":[{"buffer":0,"byteLength":36}],"buffers":[{"byteLength":36}]}""");
        json = [.. json, .. Enumerable.Repeat((byte)' ', (4 - json.Length % 4) % 4)];
        float[] triangle = [0, 0, 0, 1, 0, 0, 0, 1, 0];
        var binary = MemoryMarshal.AsBytes(triangle.AsSpan()).ToArray();
        var path = Path.Combine(_folder, name);
        using var writer = new BinaryWriter(File.Create(path));
        foreach (var number in new[] { 0x46546C67, 2, 28 + json.Length + binary.Length, json.Length, 0x4E4F534A }) writer.Write(number);
        writer.Write(json);
        writer.Write(binary.Length);
        writer.Write(0x004E4942);
        writer.Write(binary);
        return path;
    }

    private static List<Mesh> Sword() =>
    [
        Box(Vector3.Zero, HandleSize), Box(new Vector3(0, 0.45f, 0), new Vector3(1.2f, 0.1f, 0.2f)), Box(new Vector3(0, 1.5f, 0), BladeSize),
    ];

    private static Mesh Box(Vector3 center, Vector3 size)
    {
        var points = Enumerable.Range(0, 8).Select(i => center + Core.Box.Corner(size, i)).ToArray();
        int[] corners = [0, 2, 6, 0, 6, 4, 1, 3, 7, 1, 7, 5, 0, 1, 5, 0, 5, 4, 2, 3, 7, 2, 7, 6, 0, 1, 3, 0, 3, 2, 4, 5, 7, 4, 7, 6];
        return new Mesh(points, points.Select(_ => Vector3.UnitY).ToArray(), new Vector2[8], corners, new Vector3(200), null, true);
    }

    private static Vector3 Tip(Prop blade) => blade.Offset.Apply(blade.Tip!.Value);

    private static void Near(Vector3 expected, Vector3 actual) => Assert.True((expected - actual).Length() < 1e-3, $"Expected {expected}, got {actual}");
}
