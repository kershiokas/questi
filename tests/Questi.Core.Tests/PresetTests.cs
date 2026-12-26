using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class PresetTests : IDisposable
{
    private static readonly Library Real = Library.Load();
    private static readonly Rig Person = Real.BodyCalled("R15 blocks");
    private static readonly Rig Other = Real.BodyCalled("R6 blocks");
    private static readonly Xf Place = new(new Vector3(0.2f, -0.5f, 0.1f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1));

    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;
    private readonly Library _library;

    public PresetTests() => _library = Real with { Folder = _folder };

    public void Dispose() => Directory.Delete(_folder, true);

    private static PlacedObjects Pair => PlacedObjects.None.Add("Sword", "RightHand", Place, 0.8).Add("Sword", "LeftFoot", Xf.Identity);

    [PersonFact]
    public void APresetMadeInOneProjectWorksInAnother()
    {
        var made = Add(MakeProject("a"), "First").ChangeObjects(_library, _ => Pair);
        _library.Presets.Save("Two swords", Person, made);
        var fit = _library.Presets.Find("two SWORDS")!.FitFor(Person)!;
        var used = Add(MakeProject("b"), "Second").ChangeObjects(_library, o => o.With(fit.Objects));
        Assert.Equal(made.Objects.Select(o => (o.Object, o.Limb, o.Offset, o.Size)), used.Objects.Select(o => (o.Object, o.Limb, o.Offset, o.Size)));
        Assert.All(fit.Objects, o => Assert.Null(o.Called));
    }

    [PersonFact]
    public void UsingAPresetKeepsWhatIsThereAndSkipsTheSameObjectOnTheSameLimb()
    {
        var there = PlacedObjects.None.Add("Sword", "RightHand", Xf.Identity).Add("Sword", "Head", Xf.Identity);
        var both = there.With(Pair.Objects);
        Assert.Equal("Sword on RightHand, Sword on Head, Sword on LeftFoot", both.InWords);
        Assert.Equal(Xf.Identity, both.Objects[0].Offset);
        Assert.Equal(3, both.Objects.Select(o => o.Id).Distinct().Count());
        Assert.Equal(2, PlacedObjects.None.With(PlacedObjects.None.Add("Sword", "Head", Place).Add("Sword", "Head", Xf.Identity).Objects).Objects.Count);
    }

    [PersonFact]
    public void OnePresetHoldsAVersionForEachBody()
    {
        _library.Presets.Save("Set", Person, Pair);
        Assert.Null(_library.Presets.Find("Set")!.FitFor(Other));
        var arm = new Anatomy(Other).Ends[0];
        _library.Presets.Save("set", Other, PlacedObjects.None.Add("Sword", arm, Place));
        var preset = Assert.Single(_library.Presets.Read());
        Assert.Equal("Set", preset.Name);
        Assert.Equal(arm, Assert.Single(preset.FitFor(Other)!.Objects).Limb);
        Assert.Equal(2, preset.FitFor(Person)!.Objects.Count);
        _library.Presets.Save("Set", Person, PlacedObjects.None.Add("Sword", "Head", Place));
        Assert.Equal("Head", Assert.Single(_library.Presets.Find("Set")!.FitFor(Person)!.Objects).Limb);
        Assert.NotNull(_library.Presets.Find("Set")!.FitFor(Other));
    }

    [PersonFact]
    public void ChangingOrDeletingAPresetLeavesMovesAlone()
    {
        _library.Presets.Save("Set", Person, Pair);
        var move = Add(MakeProject("a"), "M");
        move.ChangeObjects(_library, o => o.With(_library.Presets.Find("Set")!.FitFor(Person)!.Objects));
        _library.Presets.Save("Set", Person, PlacedObjects.None.Add("Sword", "Head", Place));
        _library.Presets.Delete("Set");
        _library.Presets.Delete("Set");
        Assert.Null(_library.Presets.Find("Set"));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_folder, "presets")));
        Assert.Equal("Sword on RightHand, Sword on LeftFoot", move.ReadObjects().InWords);
    }

    [PersonFact]
    public void NewMovesStartWithThePresetOfTheProject()
    {
        _library.Presets.Save("Set", Person, Pair);
        var project = MakeProject("a").WithPreset("Set").WithUnits(new Units(null, 1, 40));
        Assert.Equal("Set", Project.Open(project.Folder).Description.Preset);
        Assert.Equal(2, project.AddMove(_library, About("Fits", Person)).ReadObjects().Objects.Count);
        Assert.Empty(project.AddMove(_library, About("Other body", Other)).ReadObjects().Objects);
        Assert.Empty(project.AddMove(_library with { Objects = [] }, About("Object gone", Person)).ReadObjects().Objects);
        _library.Presets.Delete("Set");
        Assert.Empty(project.AddMove(_library, About("Preset gone", Person)).ReadObjects().Objects);
        Assert.Empty(project.WithPreset(null).AddMove(_library, About("None", Person)).ReadObjects().Objects);
        Assert.Equal(40, Project.Open(project.Folder).Gravity);
    }

    [PersonFact]
    public void DamagedPresetsAreReportedAndNotOverwritten()
    {
        _library.Presets.Save("Good", Person, Pair);
        var bad = Path.Combine(_folder, "presets", "bad.json");
        File.WriteAllText(bad, "{ \"name\": \"Bad\"");
        var problems = new List<string>();
        Assert.Equal("Good", Assert.Single(_library.Presets.Read(problems)).Name);
        Assert.Contains("bad.json", Assert.Single(problems));
        Assert.Throws<ProjectProblem>(() => _library.Presets.Save("Bad", Person, Pair));
        Assert.Equal("{ \"name\": \"Bad\"", File.ReadAllText(bad));
    }

    [PersonFact]
    public void EmptyNamesAndEmptySetsAreRefused()
    {
        Assert.Throws<ProjectProblem>(() => _library.Presets.Save(" . ", Person, Pair));
        Assert.Throws<ProjectProblem>(() => _library.Presets.Save("Set", Person, PlacedObjects.None));
        Assert.Null(_library.Presets.Find(" . "));
        Assert.Empty(_library.Presets.Read());
    }

    [PersonFact]
    public void AnObjectStartsWhereThePartCanHoldItWithoutKnowingItsName()
    {
        var sword = Real.Objects.Single(o => o.Name == "Sword");
        Assert.Equal(Vector3.Zero, sword.StartOn(Person, "RightHand").Position);
        Assert.Equal(Vector3.Zero, sword.StartOn(Person, "UpperTorso").Position);
        foreach (var body in new[] { Other, Invented.Spider() })
        {
            var anatomy = new Anatomy(body);
            var longEnd = anatomy.Ends.First(p => sword.StartOn(body, p).Position != Vector3.Zero);
            var spot = sword.StartOn(body, longEnd).Position;
            Assert.True(spot.Length() < anatomy.Find(longEnd)!.Offset.Position.Length());
            Assert.True(spot.Length() > anatomy.Find(longEnd)!.Offset.Position.Length() / 2);
        }
    }

    [PersonFact]
    public void MarkedGripsMeetWhenAnObjectIsPaired()
    {
        var mark = NamedPoint.New("Handle", "", new Xf(new Vector3(0.1f, 0.4f, 0), Quaternion.Identity), false) with { Grip = true };
        var palm = NamedPoint.New("Palm", "RightHand", new Xf(new Vector3(0, -0.1f, 0.2f), Quaternion.Identity), false) with { Grip = true };
        var cup = Real.Objects.Single(o => o.Name == "Sword") with { Setup = new Setup(Setup.None.Limbs, [mark]) };
        var body = Person with { Setup = new Setup(Setup.None.Limbs, [palm]) };
        var start = cup.StartOn(body, "RightHand");
        Assert.True((start.Apply(mark.Offset.Position) - palm.Offset.Position).Length() < 1e-5f);
    }

    [PersonFact]
    public void ADraftIsOnlySavedWhenAskedAndGrowsByBody()
    {
        var draft = PresetDraft.New(Person);
        draft.ChangeObjects(_library, _ => Pair);
        Assert.True(draft.Changed);
        Assert.Empty(_library.Presets.Read());
        draft.Save(_library, "Set");
        Assert.False(draft.Changed);
        var other = PresetDraft.Open(_library, _library.Presets.Find("Set")!, Other);
        Assert.Empty(other.ReadObjects().Objects);
        other.ChangeObjects(_library, o => o.Add("Sword", new Anatomy(Other).Ends[0], Place));
        other.Save(_library, "Set");
        Assert.Equal(2, _library.Presets.Find("Set")!.Fits.Count);
        other.ChangeObjects(_library, _ => PlacedObjects.None);
        other.Save(_library, "Set");
        Assert.Equal(Person.Name, Assert.Single(_library.Presets.Find("Set")!.Fits).Body);
        draft.ChangeObjects(_library, _ => PlacedObjects.None);
        Assert.Throws<ProjectProblem>(() => draft.Save(_library, "Set"));
        Assert.Equal(2, _library.Presets.Find("Set")!.FitFor(Person)!.Objects.Count);
        Assert.Throws<ProjectProblem>(() => draft.ChangeObjects(_library, o => o.Add("Sword", "Tail", Place)));
    }

    [PersonFact]
    public void RenamingKeepsProjectsThatUseThePreset()
    {
        _library.Presets.Save("Set", Person, Pair);
        _library.Presets.Save("Taken", Person, Pair);
        var project = Project.Create(Path.Combine(_library.ProjectsFolder, "a"), new ProjectDescription("a", "")).WithPreset("Set");
        var draft = PresetDraft.Open(_library, _library.Presets.Find("Set")!);
        Assert.Contains("already", Assert.Throws<ProjectProblem>(() => draft.Save(_library, "taken")).Message);
        draft.Save(_library, " Two swords ");
        Assert.Equal(["Taken", "Two swords"], _library.Presets.Read().Select(p => p.Name));
        Assert.Equal("Two swords", Project.Open(project.Folder).Description.Preset);
        draft.Save(_library, "TWO SWORDS");
        Assert.Equal(["Taken", "TWO SWORDS"], _library.Presets.Read().Select(p => p.Name));
        Assert.Throws<ProjectProblem>(() => PresetDraft.New(Person).Save(_library, "Taken"));
    }

    [PersonFact]
    public void ADraftOpensWithoutObjectsThatAreGone()
    {
        _library.Presets.Save("Set", Person, Pair);
        var draft = PresetDraft.Open(_library with { Objects = [] }, _library.Presets.Find("Set")!);
        Assert.Empty(draft.ReadObjects().Objects);
        Assert.Equal(["Sword"], draft.Missing);
    }

    private Project MakeProject(string name) => Project.Create(Path.Combine(_folder, name), new ProjectDescription(name, ""));

    private static Move Add(Project project, string name) => project.AddMove(About(name, Person));

    private static MoveDescription About(string name, Rig body) => new(name, "", null, body.Name);
}
