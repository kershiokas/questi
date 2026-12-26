using Questi.Cli;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class EngineTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;

    public EngineTests() => File.Copy(Path.Combine(Data.Folder, "engines.json"), Path.Combine(_folder, "engines.json"));

    public void Dispose() => Directory.Delete(_folder, true);

    private Library Empty => new(_folder, [Invented.Animal() with { Name = "Beast" }], [], [], [], []);

    private static Arguments Given(string name, params (string Name, string Value)[] options) => new(options.ToDictionary(o => o.Name, o => o.Value), name);

    private Project Make(string name, params (string Name, string Value)[] options)
    {
        new Commands(Empty, new CommandSpeech()).AddProject(Given(name, options));
        return Project.Open(Path.Combine(_folder, "projects", Project.FolderNameFor(name)));
    }

    [Fact]
    public void EveryEngineStartsWithRealGravityInItsOwnUnit()
    {
        var engines = Empty.Engines;
        Assert.Equal(["Unity", "Blender", "Roblox", "Unreal", "Godot"], engines.Select(e => e.Name));
        Assert.All(engines, e => Assert.Equal(1, Units.Of(e).Times));
        Assert.Equal([1, 1, 5.6, 1, 1], engines.Select(e => e.OwnGravityInTimes));
        Assert.Equal(196.2, Units.Custom(0.28, 5.6).Gravity, 4);
    }

    [Fact]
    public void TheSameJumpTakesTheSameTimeInEveryEngine()
    {
        foreach (var engine in Empty.Engines) Assert.InRange(FlightArc.HeightOf(Units.Of(engine).Gravity, 0.6) * engine.Meters, 0.435, 0.445);
    }

    [Fact]
    public void ACustomUnitWorksOutRealGravityByItself()
    {
        Assert.Equal(19.62, Units.Custom(0.5).Gravity, 4);
        Assert.Equal(1, Units.Custom(0.5).Times);
        foreach (var times in new[] { 0.17, 0.5, 1.02, 2.5, 100 }) Assert.Equal(times, Units.Custom(0.28, times).Times);
        foreach (var wrong in new[] { 0, -1, double.NaN, double.PositiveInfinity, 1e9 }) Assert.Throws<ProjectProblem>(() => Units.Custom(wrong));
        Assert.Throws<ProjectProblem>(() => Units.Custom(1, double.NaN));
        Assert.Throws<ProjectProblem>(() => Units.Custom(1, 0));
    }

    [Fact]
    public void ANewProjectTakesTheEngineOfTheLastOne()
    {
        Assert.Contains("Roblox", Assert.Throws<Mistake>(() => Make("First")).Message);
        var first = Make("First", ("engine", "roblox"));
        Assert.Equal(new Units("Roblox", 0.28, 35), first.Units);
        Directory.SetCreationTimeUtc(first.Folder, DateTime.UtcNow.AddMinutes(-1));
        Assert.Equal(first.Units, Make("Second").Units);
        var changed = Make("Third", ("engine", "Roblox"), ("gravity", "5.6"));
        Assert.Equal((null, 0.28), (changed.Units!.Engine, changed.Units.Meters));
        Assert.Equal(196.2, changed.Gravity, 4);
        Assert.Equal("Unity", Make("Fourth", ("engine", "Unity"), ("gravity", "1")).Units!.Engine);
        Assert.Equal(new Units(null, 2, 4.905), Make("Fifth", ("engine", "custom"), ("meters", "2")).Units);
    }

    [Fact]
    public void TheSlidersReachEveryEngineAndRealGravityIsInTheMiddle()
    {
        foreach (var engine in Empty.Engines)
        {
            Assert.InRange(engine.Meters, Units.UsualMeters.Least, Units.UsualMeters.Most);
            Assert.Equal(engine.Meters, Units.UsualMeters.ValueAt(Units.UsualMeters.PlaceOf(engine.Meters)), 6);
        }
        Assert.Equal(1, Units.UsualTimes.ValueAt(0.5));
        Assert.Equal(5.6, Units.UsualTimes.ValueAt(Units.UsualTimes.PlaceOf(5.6)), 6);
    }

    [Fact]
    public void WrongUnitsAreRefusedBeforeAnythingIsMade()
    {
        Assert.Throws<Mistake>(() => Make("A", ("engine", "custom")));
        Assert.Throws<Mistake>(() => Make("A", ("engine", "Unity"), ("meters", "2")));
        Assert.Throws<Mistake>(() => Make("A", ("gravity", "9")));
        Assert.Throws<Mistake>(() => Make("A", ("engine", "Atari")));
        Assert.Throws<ProjectProblem>(() => Make("A", ("engine", "Unity"), ("gravity", "0")));
        Assert.False(Directory.Exists(Path.Combine(_folder, "projects", "a")));
    }

    [Fact]
    public void AProjectWithoutAnEngineKeepsItsGravityAndOtherSettingsStay()
    {
        var old = Project.Create(Path.Combine(_folder, "old"), new ProjectDescription("Old", "Goal", Body: "Beast"));
        Assert.Equal((196.2, null), (old.Gravity, old.Units));
        var changed = old.WithUnits(Units.Of(Empty.Engines[0]));
        Assert.Equal(("Old", "Goal", "Beast", 9.81), (changed.Description.Name, changed.Description.Goal, changed.Description.Body, Project.Open(old.Folder).Gravity));
    }

    [Fact]
    public void TheAiIsToldTheUnitAndTheHeight()
    {
        var project = Make("Farm", ("engine", "Roblox"), ("body", "Beast"));
        var library = Empty;
        project.AddMove(library, new MoveDescription("Hop", "", null, "Beast"));
        var said = new Commands(library, new CommandSpeech()).Info(new Arguments(new Dictionary<string, string> { ["project"] = project.Folder, ["move"] = "Hop" })).Text;
        Assert.Contains($"Beast is {project.Units!.HeightOf(library.Bodies[0])} high", said);
        Assert.Contains("1 stud is 0.28 m", said);
        Assert.Contains("Gravity: 35, as in reality", said);
    }

    [Fact]
    public void WithoutTheFileOnlyCustomIsLeft()
    {
        File.Delete(Path.Combine(_folder, "engines.json"));
        Assert.Empty(Empty.Engines);
        Assert.Equal(9.81, Make("Own", ("engine", "custom"), ("meters", "1")).Gravity);
    }
}
