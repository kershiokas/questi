using System.Numerics;

namespace Questi.Core.Tests;

public sealed class JointLimitTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("questi_limits").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private static readonly WrittenLimit Knee = new([-110, 3], [-5, 5]);

    private Library Farm() => new(_folder, [LimbAngleTests.Beast() with { Name = "Beast", Source = Path.Combine(_folder, "beast.glb") }], [], [], [], []);

    private static Dictionary<string, WrittenLimit?> Only(string part, WrittenLimit? limit) => new() { [part] = limit };

    [Fact]
    public void OneLimitCountsForBothSidesAndIsKeptInTheSetup()
    {
        var farm = Farm();
        var (library, beast) = farm.LimitJoints(farm.Bodies[0], Only("a2", Knee));
        Assert.Equal(new Range(-110, 3), beast.LimitOf("a2")!.Bend);
        Assert.Equal(beast.LimitOf("a2"), beast.LimitOf("b2"));
        Assert.True(beast.LimitOf("a2")!.Twist.IsFree);
        Assert.Null(beast.LimitOf("a1"));
        Assert.Equal(["a2"], beast.Limits.PerPair(beast).Select(l => l.Part));

        beast = library.LimitJoints(beast, Only("b2", new WrittenLimit([-90, 0]))).Body;
        Assert.Equal(new Range(-90, 0), beast.LimitOf("a2")!.Bend);
        Assert.Single(Setup.Read(beast.Source!).Limits!);

        Assert.True(library.LimitJoints(beast, Only("a2", null)).Body.Limits.IsEmpty);
    }

    [Fact]
    public void WrongLimitsAreExplainedAndNothingIsSaved()
    {
        var farm = Farm();
        string Problem(Dictionary<string, WrittenLimit?> limits) => Assert.Throws<ProjectProblem>(() => farm.LimitJoints(farm.Bodies[0], limits)).Message;
        Assert.Contains("no joint \"wing\"", Problem(Only("wing", Knee)));
        Assert.Contains("rest pose", Problem(Only("a2", new WrittenLimit([10, 60]))));
        Assert.Contains("rest pose", Problem(Only("a2", new WrittenLimit([-10]))));
        Assert.Contains("pair", Problem(new() { ["a2"] = Knee, ["b2"] = new WrittenLimit([-20, 20]) }));
        Assert.Throws<ProjectProblem>(() => JointLimits.Parse("""{ "a2": { "bent": [-5, 5] } }""", "The limits"));
        Assert.False(File.Exists(Setup.PathFor(farm.Bodies[0].Source!)));
    }

    [Fact]
    public void ReadyLimitsOnlyFitABodyWithAllTheirParts()
    {
        var beast = LimbAngleTests.Beast();
        ReadyLimits Ready(params string[] parts) => new("Test", parts.ToDictionary(p => p, _ => Knee));
        Assert.True(ReadyLimits.For(beast, [Ready("skull", "hand")]).IsEmpty);
        var fitting = ReadyLimits.For(beast, [Ready("skull"), Ready("a2", "a3")]);
        Assert.Null(fitting.For("skull"));
        Assert.NotNull(fitting.For("b3"));
    }

    [Fact]
    public void TheFilesInTheLimitsFolderCanBeRead()
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Data.Folder, "limits"), "*.json"))
            foreach (var (part, limit) in ReadyLimits.Load(file).Parts) limit.Read(part);
        foreach (var name in new[] { "Male", "Female" })
            Assert.NotNull(Library.Load().BodyCalled(name).LimitOf("calf_r"));
    }

    [Fact]
    public void SavedVersionsKeepTheLimitsTheyWereMadeWith()
    {
        var farm = Farm();
        var (library, beast) = farm.LimitJoints(farm.Bodies[0], Only("skull", new WrittenLimit([-20, 20], [-20, 20], [-20, 20])));
        var move = Project.Create(Path.Combine(_folder, "projects", "farm"), new ProjectDescription("Farm", "")).AddMove(library, new MoveDescription("Look", "", null, "Beast"));
        var looking = new Animation(1, [new KeyPose(0, Parts: new Dictionary<string, PartPose> { ["skull"] = new() })], Turn: [new Turn("skull", 0, 1, Place: [0, -8, 1.8])]).MarkedAlongTheLimb();
        move.SaveVersion(library, looking, "Test", "Looks down");
        move.SaveVersion(library, looking with { Turn = null }, "Test", "Looks ahead");
        Assert.NotNull(move.ReadVersion(2)!.Limits);
        Assert.Null(move.ReadVersion(3)!.Limits);

        Quaternion Skull(Library now, int version) => move.Play(now, version).Pose(0.5)["skull"].Rotation;
        var before = Skull(library, 2);
        var (wider, wide) = library.LimitJoints(beast, Only("skull", new WrittenLimit([-80, 80])));
        Assert.True(Same(before, Skull(wider, 2)) < 0.01);
        Assert.DoesNotContain(new MotionCheck(move.Play(wider, 2)).Run(), f => f.Kind == "bend");
        var narrow = wider.LimitJoints(wide, Only("skull", new WrittenLimit([-5, 5]))).Library;
        Assert.True(Same(before, Skull(narrow, 2)) < 0.01);
        Assert.Contains(new MotionCheck(move.Play(narrow, 2)).Run(), f => f is { Kind: "bend", Part: "skull" });

        move.GoBackTo(wider, 2);
        Assert.True(Same(before, Skull(wider, 4)) < 0.01);
        move.StartDraft(wider, 2);
        Assert.DoesNotContain("limits", File.ReadAllText(move.DraftPath));
        Assert.True(Same(before, move.PlayDraft(wider).Pose(0.5)["skull"].Rotation) > 5);

        static double Same(Quaternion a, Quaternion b) => new Xf(Vector3.Zero, a).DegreesTo(new Xf(Vector3.Zero, b));
    }

    [Fact]
    public void SavingPointsFromAnOlderViewKeepsLimitsAndTurningTheBodyDropsThem()
    {
        var farm = Farm();
        var old = farm.Bodies[0];
        farm.LimitJoints(old, Only("a2", Knee));
        var beast = farm.SaveSetup(old, old.Setup with { Points = [NamedPoint.New("hoof", "a3", Xf.Identity, true)] }).Bodies[0];
        Assert.NotNull(beast.LimitOf("b2"));
        Assert.Single(beast.Setup.Points);
        Assert.NotNull(beast.Setup.Fitted(0, 2).Limits);
        Assert.Null(beast.Setup.Fitted(180, 1).Limits);
    }

    [Fact]
    public void EveryCharacterHasItsOwnLimits()
    {
        var farm = Farm();
        var beast = farm.LimitJoints(farm.Bodies[0], Only("a2", Knee)).Body;
        var both = Rig.Together(Invented.Animal() with { Name = "Animal" }, [new Member("Guest", beast, Xf.Identity)]);
        var guest = both.Members[1].Prefix;
        Assert.NotNull(both.LimitOf(guest + "a2"));
        Assert.Null(both.LimitOf(guest + "a1"));
        Assert.All(both.Members[0].Body.Joints, j => Assert.Null(both.LimitOf(j.Part)));
    }

    [Fact]
    public void ThePictureShowsTheEndsOfTheAskedJointsOnly()
    {
        var farm = Farm();
        var beast = farm.LimitJoints(farm.Bodies[0], new Dictionary<string, WrittenLimit?> { ["a2"] = Knee, ["skull"] = new([-30, 30], [-30, 30]) }).Body with { Skins = [] };
        var (all, _) = BodyPicture.Ranges(beast, beast.Joints.Select(j => j.Part).ToList(), 64);
        var (one, _) = BodyPicture.Ranges(beast, ["b2"], 64);
        Assert.True(all!.Height > one!.Height);
        Assert.Null(BodyPicture.Ranges(beast, ["a1"], 64).Picture);
    }
}
