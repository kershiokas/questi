using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class AdditiveTests : IDisposable
{
    private static readonly string[] Arms = ["LeftUpperArm", "LeftLowerArm", "LeftHand", "RightUpperArm", "RightLowerArm", "RightHand"];
    private static readonly double[] Moments = [0, 0.13, 0.4, 0.77, 1];

    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;
    private readonly Library _library = Library.Load() is var all ? all with { Bodies = all.Skeletons } : null!;

    public void Dispose() => Directory.Delete(_folder, true);

    private static KeyPose Pose(double at, params (string Part, PartPose Turn)[] parts) => new(at, Parts: parts.ToDictionary(p => p.Part, p => p.Turn));

    private static Take Play(Animation animation, Rig? body = null) => animation.MarkedAlongTheLimb().Play("T", body ?? Data.R15);

    private static LayerMix Mix(params (Take Take, Layering Layering)[] stack) => new(stack.Select((s, i) => new StackedMove($"Move {i}", s.Take, s.Layering)).ToList());

    private static Layering Added(params string[] parts) => new(parts.Length == 0 ? null : parts, Over: "x", Additive: true);

    private static Animation Steps(double length = 1, double[]? travel = null) => new(length,
        [Pose(0, ("LowerTorso", new(0, 0, 0, [0, -0.3, 0])), ("RightUpperArm", new(25))), Pose(length / 2, ("LowerTorso", new(0, 0, 6, [0, -0.4, 0])), ("RightUpperArm", new(-25)))], -3,
        Reach: [new Reach("RightFoot", 0, length, Path: [[0.5, -2.9, 0.8], [0.5, -2.9, -0.8], [0.5, -2.4, 0], [0.5, -2.9, 0.8]])],
        Turn: [new Turn("RightFoot", 0, length, Way: [0, 0, 1])], Loop: true) { Travels = travel };

    private static Animation Same(double length, params (string Part, PartPose Turn)[] parts) => new(length, [Pose(0, parts)], Loop: true);

    [PersonFact]
    public void AnglesAndPlacesAreAdded()
    {
        var under = Play(new Animation(1, [Pose(0, ("Head", new(10, 0, 20)), ("LowerTorso", new(0, 0, 0, [0, 1, 0]))), Pose(1, ("Head", new(40, 0, 20)))]));
        var both = Mix((under, Layering.None), (Play(new Animation(1, [Pose(0, ("Head", new(-5, 0, 7)), ("LowerTorso", new(0, 0, 0, [0.5, -0.25, 2])))])), Added())).Mixed();
        var read = new BodyAngles(Data.R15);
        var head = read.Read("Head", both.Pose(1)["Head"].Rotation);
        Assert.Equal((35, 0, 27), (Math.Round(head.Bend, 2), Math.Round(head.Side, 2) + 0.0, Math.Round(head.Twist, 2)));
        Assert.True(Vector3.Distance(new Vector3(0.5f, 0.75f, -2), both.Pose(0.5)["LowerTorso"].Position) < 1e-4f);
    }

    [PersonFact]
    public void NothingWrittenChangesNothing()
    {
        foreach (var travel in new double[]?[] { null, [0, 2] })
        {
            var walk = Play(Steps(travel: travel));
            var both = Mix((walk, Layering.None), (Play(Same(1, ("Head", new()))), Added())).Mixed();
            foreach (var time in Moments)
                foreach (var part in Data.R15.Parts.Keys) Assert.True(Vector3.Distance(walk.Place(time)[part].Position, both.Place(time)[part].Position) < 1e-3f, $"{part} at {time}");
        }
    }

    [PersonFact]
    public void HoldsAreSolvedForTheWholeBody()
    {
        foreach (var travel in new double[]?[] { null, [0, 2] })
        {
            var walk = Steps(travel: travel);
            var both = Mix((Play(walk), Layering.None), (Play(Same(1, ("LowerTorso", new(-8, 0, 0, [0, -0.15, 0])))), Added())).Mixed();
            var written = Play(walk with { Poses = walk.Poses.Select(p => p with { Parts = p.Parts!.ToDictionary(t => t.Key, t => t.Key == "LowerTorso" ? t.Value with { Bend = -8, Move = [0, t.Value.Move![1] - 0.15, 0] } : t.Value) }).ToList() });
            foreach (var time in Moments)
                foreach (var part in Data.R15.Parts.Keys) Assert.True(Vector3.Distance(written.Place(time)[part].Position, both.Place(time)[part].Position) < 2e-3f, $"{part} at {time}");
        }
    }

    [PersonFact]
    public void APlaceIsADifferenceToo()
    {
        var walk = Play(Steps());
        var limp = Play(new Animation(1, [Pose(0, ("Head", new()))], Reach: [new Reach("RightFoot", 0.2, 0.6, [0, 0.3, 0.1])], Loop: true));
        var both = Mix((walk, Layering.None), (limp, Added())).Mixed();
        foreach (var time in new[] { 0.2, 0.4, 0.6 })
        {
            var moved = both.Place(time)["RightFoot"].Position - walk.Place(time)["RightFoot"].Position;
            Assert.True(Vector3.Distance(new Vector3(0, 0.3f, -0.1f), moved) < 0.03f, $"{moved} at {time}");
            Assert.InRange(both.Place(time)["RightFoot"].DegreesTo(walk.Place(time)["RightFoot"]), 0, 2);
        }
        Assert.InRange(Vector3.Distance(both.Place(0.9)["RightFoot"].Position, walk.Place(0.9)["RightFoot"].Position), 0, 0.01);
    }

    [PersonFact]
    public void AHandStaysAtItsPlaceOverAMovingBody()
    {
        var hold = Play(new Animation(1, [Pose(0, ("RightUpperArm", new(40)), ("RightLowerArm", new(50)))], -3, Reach: [new Reach("RightHand", 0, 1, [0.5, 0, 1.2])], Loop: true));
        var there = hold.Place(0)["RightHand"].Position;
        foreach (var travel in new double[]?[] { null, [0, 2] })
        {
            var both = Mix((Play(Steps(travel: travel)), Layering.None), (hold, new Layering(Arms, Over: "x"))).InPlace();
            foreach (var time in Moments) Assert.InRange(Vector3.Distance(there, both.Place(time)["RightHand"].Position), 0, 0.12);
        }
    }

    [PersonFact]
    public void ALongerMoveGoesOverSeveralRounds()
    {
        var walk = Play(Steps());
        var slow = Mix((walk, Layering.None), (Play(Same(3, ("LowerTorso", new(-8)))), Added()));
        Assert.True(slow.Fits);
        Assert.Empty(slow.FindProblems());
        foreach (var time in new[] { 0.1, 1.4, 2.6, 3 }) Assert.InRange(Vector3.Distance(walk.Place(time % 1)["RightFoot"].Position, slow.Mixed().Place(time)["RightFoot"].Position), 0, 0.05);
        Assert.Contains("Use 1 or 2 s", Assert.Single(Mix((walk, Layering.None), (Play(Same(1.2, ("Head", new(5)))), Added())).FindProblems()));
    }

    [PersonFact]
    public void AShortMoveOverARoundGoesOnWhereTheOneBelowIs()
    {
        var walk = Play(Steps());
        var passed = 0.0;
        var nod = Mix((walk, Layering.None), (Play(new Animation(0.6, [Pose(0, ("Head", new())), Pose(0.3, ("Head", new(20))), Pose(0.6, ("Head", new()))])), Added())).InPlace(() => passed);
        foreach (var round in new[] { 0, 1, 2, 7 })
        {
            passed = round * 0.6;
            foreach (var time in new[] { 0, 0.25, 0.59 }) Assert.InRange(Vector3.Distance(walk.Place((passed + time) % 1)["RightFoot"].Position, nod.Place(time)["RightFoot"].Position), 0, 0.02);
        }
    }

    [PersonFact]
    public void SeveralLevelsAddUp()
    {
        var under = Play(Same(1, ("Head", new(10)), ("RightUpperArm", new(5))));
        var both = Mix((under, Layering.None), (Play(Same(1, ("RightUpperArm", new(60)), ("Head", new(90)))), new Layering(Arms, Over: "x")), (Play(Same(1, ("RightUpperArm", new(-15)), ("Head", new(3)))), Added())).Mixed();
        var read = new BodyAngles(Data.R15);
        Assert.Equal((13, 45), (Math.Round(read.Read("Head", both.Pose(0.3)["Head"].Rotation).Bend), Math.Round(read.Read("RightUpperArm", both.Pose(0.3)["RightUpperArm"].Rotation).Bend)));
    }

    [PersonFact]
    public void OnlyTheChosenPartsAreAdded()
    {
        var both = Mix((Play(Same(1, ("Head", new(10)))), Layering.None), (Play(Same(1, ("Head", new(5)), ("RightHand", new(30)))), Added("RightHand"))).Mixed();
        var read = new BodyAngles(Data.R15);
        Assert.Equal((10, 30), (Math.Round(read.Read("Head", both.Pose(0)["Head"].Rotation).Bend), Math.Round(read.Read("RightHand", both.Pose(0)["RightHand"].Rotation).Bend)));
    }

    [Fact]
    public void ItWorksForABodyThatIsNoPerson()
    {
        var spider = Invented.Spider();
        var part = spider.Joints[0].Part;
        var under = Play(Same(1, (part, new(0, 0, 0, [0, 0.5, 0]))), spider);
        var both = Mix((under, Layering.None), (Play(Same(1, (part, new(0, 0, 0, [0, 0.25, 1]))), spider), Added())).Mixed();
        Assert.True(Vector3.Distance(under.Place(0)[part].Position + new Vector3(0, 0.25f, -1), both.Place(0)[part].Position) < 1e-3f);
    }

    [PersonFact]
    public void ABetterBaseMakesTheMoveBetter()
    {
        var project = Project.Create(Path.Combine(_folder, "p"), new ProjectDescription("P", ""));
        Move Add(string name) => project.AddMove(new MoveDescription(name, "", null, _library.BodyCalled("R15 blocks").Name));
        var (walk, heavy, tired) = (Add("Walk"), Add("Heavy"), Add("Tired"));
        walk.SaveVersion(_library, Same(1, ("Head", new(10))), "AI", "x");
        Assert.Contains("needs another move", Assert.Throws<ProjectProblem>(() => heavy.ChangeLayering(_library, _ => new Layering(Additive: true), true)).Message);
        heavy.ChangeLayering(_library, _ => new Layering(Over: "walk", Additive: true), false);
        tired.ChangeLayering(_library, _ => new Layering(Over: "heavy", Additive: true), false);
        heavy.SaveVersion(_library, Same(1, ("Head", new(5))), "AI", "x");
        tired.SaveVersion(_library, Same(1, ("Head", new(2))), "AI", "x");
        Assert.Equal(["Heavy"], heavy.MovesBelow(_library).Select(m => m.Description.Name).Append("Heavy").Except(["Walk"]));
        Assert.DoesNotContain(walk.MovesBelow(_library), m => m.Description.Name is "Heavy" or "Tired");
        double Head() => Math.Round(new BodyAngles(_library.BodyCalled("R15 blocks")).Read("Head", tired.PlayShown(_library).Pose(0)["Head"].Rotation).Bend);
        Assert.Equal(17, Head());
        walk.SaveVersion(_library, Same(1, ("Head", new(20))), "AI", "x");
        Assert.Equal(27, Head());
        var clip = Assert.Single(RobloxClip.Read(tired.ExportToRoblox(_library)));
        Assert.InRange(clip.Play("T", RobloxFrames.On(_library.BodyCalled("R15 blocks"))).Pose(0)["Head"].DegreesTo(tired.PlayShown(_library).Pose(0)["Head"]), 0, 1);
    }

    [PersonFact]
    public void AnObjectHeldByTwoHandsGoesThroughAllLevels()
    {
        var project = Project.Create(Path.Combine(_folder, "o"), new ProjectDescription("O", ""));
        Move Add(string name) => project.AddMove(new MoveDescription(name, "", null, _library.BodyCalled("R15 blocks").Name));
        var (walk, hold, tired) = (Add("Walk"), Add("Hold"), Add("Tired"));
        walk.SaveVersion(_library, Steps().MarkedAlongTheLimb(), "AI", "x");
        hold.ChangeObjects(_library, o => o.Add("Sword", "RightHand", Xf.Identity));
        hold.SaveVersion(_library, new Animation(1, [Pose(0, ("RightUpperArm", new(45)), ("RightLowerArm", new(60)), ("LeftUpperArm", new(45)), ("LeftLowerArm", new(60)))], Loop: true,
            Objects: [new ObjectHold("Sword", 0, new Limbs("RightHand", ["LeftHand"]))]).MarkedAlongTheLimb(), "AI", "x");
        hold.ChangeLayering(_library, _ => new Layering(Arms, 4, "walk"), true);
        tired.ChangeLayering(_library, _ => new Layering(Over: "hold", Additive: true), false);
        tired.SaveVersion(_library, Same(1, ("UpperTorso", new(15)), ("LeftUpperArm", new(-8))).MarkedAlongTheLimb(), "AI", "x");
        var (alone, over, both) = (hold.Play(_library), hold.Layered(_library, hold.Play(_library)), tired.PlayShown(_library));
        Assert.Equal("Sword", Assert.Single(both.Body.Objects).Name);
        Vector3 Between(Take take, double time, string hand) => (take.Place(time)[take.Body.Objects[0].Key].Inverse() * take.Place(time)[hand]).Position;
        foreach (var time in Moments)
            foreach (var hand in new[] { "RightHand", "LeftHand" })
                foreach (var take in new[] { over, both }) Assert.InRange(Vector3.Distance(Between(alone, 0, hand), Between(take, time, hand)), 0, 0.12);
        Assert.InRange(Vector3.Distance(walk.Play(_library).Place(0.4)["RightFoot"].Position, both.Place(0.4)["RightFoot"].Position), 0, 0.02);
        Assert.Contains("Sword", File.ReadAllText(tired.ExportToRoblox(_library)));
    }
}
