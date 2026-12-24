using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class SetupTests : IDisposable
{
    private static readonly Library Everything = Library.Load();

    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [PersonFact]
    public void LimbsAndPointsAreNamedOnBothSidesAndSurviveSaving()
    {
        var library = With(Data.R15);
        var palm = NamedPoint.New("palm ", "RightHand", new Xf(new Vector3(-0.2f, -0.1f, 0), Quaternion.Identity), true);
        var setup = Setup.None.Named(["LeftUpperArm", "RightUpperArm"], "arm") with { Points = [palm, NamedPoint.New("mouth", "Head", Xf.Identity, false)] };
        var saved = library.SaveSetup(library.Bodies[0], setup).Bodies[0];
        Assert.Equal(["body.setup"], Directory.GetFiles(_folder).Select(f => Path.GetFileName(f)));
        var shape = new Anatomy(saved with { Setup = Setup.Read(saved.Source!) });
        Assert.Equal(("left arm", "right arm", null), (shape.NameOf("LeftHand"), shape.NameOf("RightLowerArm"), shape.NameOf("Head")));
        Assert.Equal(["right palm on RightHand", "left palm on LeftHand", "mouth on Head"], shape.Points.Select(p => $"{p.Name} on {p.Part}"));
        Assert.Contains("Pair, left arm and right arm, on UpperTorso, reach 1.9: LeftUpperArm > LeftLowerArm > LeftHand and RightUpperArm > RightLowerArm > RightHand", shape.InWords());
        library.SaveSetup(saved, Setup.None);
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [PersonFact]
    public void TheOtherSideIsAMirrorImageAlsoOnASpider()
    {
        foreach (var (body, part) in new[] { (Data.R15, "RightHand"), (Invented.Spider(), "f2") })
        {
            var shape = new Anatomy(body);
            var rest = body.Solve(new Dictionary<string, Xf>());
            var offset = new Xf(new Vector3(0.1f, 0.2f, -0.3f), Quaternion.CreateFromYawPitchRoll(0.7f, 0.4f, 0.2f));
            var (here, there) = (rest[part] * offset, rest[shape.TwinOf(part)!] * shape.Mirrored(part, offset));
            Assert.True(Vector3.Distance(here.Position with { X = -here.Position.X }, there.Position) < 1e-3f);
            var (toward, back) = (here.Turn(-Vector3.UnitZ), there.Turn(-Vector3.UnitZ));
            Assert.True(Vector3.Distance(toward with { X = -toward.X }, back) < 1e-3f);
            Assert.True(shape.Mirrored(shape.TwinOf(part)!, shape.Mirrored(part, offset)).DegreesTo(offset) < 0.1);
        }
    }

    [Fact]
    public void ASpiderCanBeNamedToo()
    {
        var spider = Invented.Spider();
        var shape = new Anatomy(spider with { Setup = Setup.None.Named(["k0", "k1"], "front leg").Named(["belly"], "body") });
        Assert.Equal(("right front leg", "left front leg", null), (shape.NameOf("f0"), shape.NameOf("m1"), shape.NameOf("f2")));
        Assert.StartsWith("Trunk, body: belly", shape.InWords()[0]);
    }

    [Fact]
    public void PointsOfAnObjectFollowItsPlaceAndSize()
    {
        var placed = PlacedObject.At(1, "Sword", "RightHand", new Xf(new Vector3(1, 2, 3), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1)), 0.5);
        var point = new Xf(new Vector3(0, 0, -2), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f));
        var onLimb = placed.PlaceOf(point);
        Assert.Equal(1, Vector3.Distance(onLimb.Position, placed.Offset.Position), 3);
        var back = placed.OnObject(onLimb);
        Assert.True(Vector3.Distance(back.Position, point.Position) < 1e-4f && back.DegreesTo(point) < 0.1);

        Directory.CreateDirectory(Path.Combine(_folder, "objects"));
        File.Copy(Path.Combine(Data.Folder, "objects", "sword.json"), Path.Combine(_folder, "objects", "sword.json"));
        var library = (Everything with { Folder = _folder }).WithFreshObjects();
        library = library.SaveSetup(library.Objects[0], new Setup(new Dictionary<string, string>(), [NamedPoint.New("grip", "", point, false)]));
        Assert.Equal("grip", Assert.Single(library.Objects[0].Setup.Points).Name);
    }

    [PersonFact]
    public void WrongNamesAreRefusedAndADamagedFileIsNotOverwritten()
    {
        var library = With(Data.R15);
        var point = NamedPoint.New("a", "Head", Xf.Identity, false);
        Assert.Contains("needs a name", Assert.Throws<ProjectProblem>(() => library.SaveSetup(library.Bodies[0], Setup.None with { Points = [point with { Name = " " }] })).Message);
        Assert.Contains("Two points", Assert.Throws<ProjectProblem>(() => library.SaveSetup(library.Bodies[0], Setup.None with { Points = [point, point with { Name = "A" }] })).Message);
        var file = Path.Combine(_folder, "body.setup");
        File.WriteAllText(file, "{ broken");
        Assert.Contains("damaged", Assert.Throws<ProjectProblem>(() => library.SaveSetup(library.Bodies[0], Setup.None with { Points = [point] })).Message);
        Assert.Equal("{ broken", File.ReadAllText(file));
    }

    [Fact]
    public void ANamedLimbKeepsItsNameInACommentAndAChange()
    {
        var target = new Target("RightHand", 0, 0.5) { Parts = ["RightUpperArm", "RightLowerArm", "RightHand"], Limb = "right arm" };
        Assert.Equal("right arm, 0.000 to 0.500 s", target.InWords);
        Assert.Equal("strength 150% of right arm", new Tuning(0, 1, Strength: 1.5, Parts: target.Parts, Limb: "right arm").InWords(1));
    }

    [PersonFact]
    public void TheSurfaceTellsWhichWayIsOut()
    {
        var renderer = new Renderer();
        renderer.Draw(new Picture(400, 400), new Camera(180, 0, 13, Vector3.Zero), Data.R15, Data.R15.Solve(new Dictionary<string, Xf>()), null);
        Assert.True(Vector3.Distance(renderer.OutwardAt(200, 200)!.Value, -Vector3.UnitZ) < 0.05f);
        Assert.Null(renderer.OutwardAt(2, 2));
    }

    private Library With(Rig body) => Everything with { Bodies = [body with { Source = Path.Combine(_folder, "body.json") }], Skeletons = [] };
}
