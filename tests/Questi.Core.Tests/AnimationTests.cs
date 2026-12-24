using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class AnimationTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [PersonFact]
    public void BendGoesForwardAndSideGoesOutwardForEveryPart()
    {
        var body = Data.R15;
        var rest = body.Solve(new Dictionary<string, Xf>());
        foreach (var part in body.Joints.Select(j => j.Part))
        {
            var forward = Place(part, new PartPose(Bend: 30)) - rest[part].Position;
            Assert.True(forward.Z < 0, $"{part} bends {forward}");
            var side = Place(part, new PartPose(Side: 30)) - rest[part].Position;
            Assert.True(part.StartsWith("Right") ? side.X > 0 : side.X < 0, $"{part} goes {side}");
        }

        Vector3 Place(string part, PartPose turn) => body.Solve(Play(new KeyPose(0, Parts: Only(part, turn))).Pose(0))[part].Position;
    }

    [PersonFact]
    public void AnglesSurviveBothWays()
    {
        var angles = new BodyAngles(Data.R15);
        foreach (var part in new[] { "RightUpperArm", "LeftUpperArm", "UpperTorso", "LeftLowerLeg" })
        {
            var read = angles.Read(part, angles.Turn(part, new PartAngles(70, -20, 35)));
            Assert.Equal((70, -20, 35), (Math.Round(read.Bend, 2), Math.Round(read.Side, 2), Math.Round(read.Twist, 2)));
        }
    }

    [PersonFact]
    public void PartsMoveThroughTheirPosesWithoutStoppingOrOvershooting()
    {
        var take = Play(Arm(0, 0), Arm(0.4, 40), Arm(0.7, 100), Arm(1, 100));
        Assert.Equal(40, Bend(take, 0.4), 2);
        Assert.True(Bend(take, 0.41) - Bend(take, 0.39) > 2);
        for (var t = 0.0; t <= 1; t += 0.01) Assert.InRange(Bend(take, t), -0.01, 100.01);
    }

    [PersonFact]
    public void EaseChangesTheWayIntoAPose()
    {
        double Halfway(Ease ease) => Bend(Play(Arm(0, 0), Arm(1, 100) with { Ease = ease }), 0.5);
        Assert.Equal(50, Halfway(Ease.Smooth), 1);
        Assert.Equal(50, Halfway(Ease.Linear), 1);
        Assert.Equal(25, Halfway(Ease.Accelerate), 1);
        Assert.Equal(75, Halfway(Ease.Decelerate), 1);
    }

    [PersonFact]
    public void APartKeepsMovingThroughPosesThatDoNotNameIt()
    {
        var take = Play(Arm(0, 0), new KeyPose(0.5, Parts: Only("Head", new PartPose(10))), Arm(1, 100));
        Assert.Equal(50, Bend(take, 0.5), 1);
    }

    [PersonFact]
    public void LikeAndMirrorReuseAPose()
    {
        var ready = new KeyPose(0, "ready", Parts: new Dictionary<string, PartPose> { ["RightUpperArm"] = new(60, 20, 5), ["UpperTorso"] = new(5, 0, 15) });
        var take = Play(ready, new KeyPose(0.5, Like: "ready", Mirror: true), new KeyPose(1, Like: "ready", Parts: Only("Head", new PartPose(10))));
        var (start, middle) = (take.Place(0), take.Place(0.5));
        Assert.Equal(-start["UpperTorso"].Turn(-Vector3.UnitZ).X, middle["UpperTorso"].Turn(-Vector3.UnitZ).X, 3);
        var angles = new BodyAngles(Data.R15);
        Assert.Equal(60, angles.Read("LeftUpperArm", take.Pose(0.5)["LeftUpperArm"].Rotation).Bend, 1);
        Assert.Equal(60, Bend(take, 1), 1);
    }

    [PersonFact]
    public void DelaysLetAPartFollowAndStillArrive()
    {
        var late = new Animation(1, [Arm(0, 0), Arm(1, 100)], Delays: new Dictionary<string, double> { ["RightUpperArm"] = 0.1 }).Play("T", Data.R15);
        Assert.Equal(Bend(Play(Arm(0, 0), Arm(1, 100)), 0.4), Bend(late, 0.5), 2);
        Assert.Equal(100, Bend(late, 1), 2);
    }

    [PersonFact]
    public void AnotherLengthMovesEveryTime()
    {
        var slow = new Animation(1, [Arm(0, 0), Arm(0.3, 60), Arm(1, 100)], Stretches: [new Stretch("hit", 0.2, 0.4)]).WithLength(1.5);
        Assert.Equal([0, 0.45, 1.5], slow.Poses.Select(p => p.At));
        Assert.Equal((0.3, 0.6), (slow.Stretches![0].From, slow.Stretches[0].To));
        Assert.Equal(60, Bend(slow.Play("T", Data.R15), 0.45), 1);
    }

    [PersonFact]
    public void MistakesAreAllExplained()
    {
        var bad = new Animation(1,
        [
            new KeyPose(0.5, "a", Parts: Only("RightArm", new PartPose(1))),
            new KeyPose(0.2, "a", "nothing"),
            new KeyPose(2, Parts: Only("Head", new PartPose(Move: [1, 2]))),
        ]);
        var text = Assert.Throws<ProjectProblem>(() => bad.Play("T", Data.R15)).Message;
        foreach (var part in new[] { "\"RightArm\"", "RightUpperArm", "come after", "\"nothing\"", "outside the length", "three numbers", "Two poses" }) Assert.Contains(part, text);
        var path = Path.Combine(_folder, "typo.json");
        File.WriteAllText(path, """{ "length": 1, "poses": [ { "at": 0, "parts": { "Head": { "bnd": 5 } } } ] }""");
        Assert.Contains("bnd", Assert.Throws<ProjectProblem>(() => Animation.Read(path)).Message);
    }

    [PersonFact]
    public void WrittenFilesReadBackTheSame()
    {
        var animation = new Animation(0.7, [Arm(0, 12.5) with { Name = "ready" }, new KeyPose(0.7, Like: "ready", Mirror: true, Ease: Ease.Accelerate, Parts: Only("LowerTorso", new PartPose(Move: [0, -0.2, 0.5])))],
            -3, [new Stretch("hit", 0.2, 0.4)], new Dictionary<string, double> { ["RightHand"] = 0.02 }, "Claude", "Ąžuolas \"x\"", new DateTime(2026, 12, 23, 1, 2, 3, DateTimeKind.Utc));
        var path = Path.Combine(_folder, "a.json");
        File.WriteAllText(path, animation.Write());
        var read = Animation.Read(path);
        Assert.Equal(animation.Write(), read.Write());
        Assert.Equal((animation.Changes, animation.Saved, animation.Floor), (read.Changes, read.Saved, read.Floor));
        Assert.Equal(-0.5f, read.Play("T", Data.R15).Pose(0.7)["LowerTorso"].Position.Z, 3);
    }

    [PersonFact]
    public void AnyMotionBecomesKeyPosesThatLookTheSame()
    {
        var swing = new Animation(0.6,
        [
            Arm(0, -40), new KeyPose(0.2, Parts: new Dictionary<string, PartPose> { ["RightUpperArm"] = new(130, 40, 20), ["UpperTorso"] = new(-15, 0, 35), ["LowerTorso"] = new(5, 0, 20, [0.1, -0.2, 0.3]) }),
            new KeyPose(0.32, Ease: Ease.Accelerate, Parts: new Dictionary<string, PartPose> { ["RightUpperArm"] = new(20, -30, -40), ["UpperTorso"] = new(25, 5, -40) }), Arm(0.6, -40),
        ]).Play("Swing", Data.R15);
        var original = swing with { Pose = time => swing.Pose(time * time / 0.6) };
        var animation = Animation.From(original);
        Assert.InRange(animation.Poses.Count, 5, 40);
        var copy = animation.Play("copy", Data.R15);
        foreach (var time in original.Times(120))
            foreach (var (part, was) in original.Pose(time))
                Assert.True(copy.Pose(time).GetValueOrDefault(part, Xf.Identity).DegreesTo(was) < 3, $"{part} at {time:0.000}");
    }

    [PersonFact]
    public void VersionsCountUpAndOldOnesStay()
    {
        var library = Library.Load();
        var move = MakeMove();
        Assert.Equal([1], move.FindVersions());
        var draft = move.StartDraft(library);
        Assert.Equal(15, draft.Poses[0].Parts!.Count);
        Assert.Equal(2, move.SaveVersion(library, draft with { Poses = [Arm(0, 90)] }, "Claude", "Raised the arm"));
        Assert.Equal(3, move.SaveVersion(library, draft with { Poses = [Arm(0, 20)] }, "Claude", "Lowered it"));
        Assert.Equal(90, Bend(move.Play(library, 2), 0), 1);
        Assert.Equal(20, Bend(move.Play(library), 0), 1);
        Assert.Equal(4, move.GoBackTo(library, 2));
        Assert.Equal(90, Bend(move.Play(library), 0), 1);
        Assert.Equal(("User", "Back to version 2"), (move.ReadVersion(4)!.By, move.ReadVersion(4)!.Changes));
        Assert.Throws<ProjectProblem>(() => move.Play(library, 9));
        Assert.Throws<ProjectProblem>(() => move.SaveVersion(library, draft with { Length = 0 }, "Claude", "Broken"));
        Assert.Equal([1, 2, 3, 4], move.FindVersions());
    }

    [PersonFact]
    public void ChangingAGoodPartIsAProblem()
    {
        var library = Library.Load();
        var move = MakeMove();
        move.SaveVersion(library, new Animation(1, [Arm(0, 0), Arm(1, 80)]), "Claude", "First");
        move.ChangeNotes(n => n.MarkGood(new Target("RightUpperArm", 0, 0.4), "", 2));
        IReadOnlyList<Finding> Check() => new MotionCheck(move.Play(library), library.Limits, move.GoodParts(library)).Run().Where(f => f.Kind == "good").ToList();
        Assert.Empty(Check());
        var head = new Dictionary<string, PartPose> { ["RightUpperArm"] = new(80), ["Head"] = new(30) };
        move.SaveVersion(library, new Animation(1, [Arm(0, 0), new KeyPose(1, Parts: head)]), "Claude", "Only the head");
        Assert.Empty(Check());
        move.SaveVersion(library, new Animation(1, [Arm(0, 40), Arm(1, 80)]), "Claude", "Moved the arm");
        var finding = Assert.Single(Check());
        Assert.Equal((Level.Problem, "RightUpperArm"), (finding.Level, finding.Part));
    }

    private Move MakeMove() => Project.Create(Path.Combine(_folder, "p"), new ProjectDescription("P", ""))
        .AddMove(new MoveDescription("M", "", null, "R15 blocks"));

    private static Take Play(params KeyPose[] poses) => new Animation(1, poses).Play("Test", Data.R15);

    private static KeyPose Arm(double at, double bend) => new(at, Parts: Only("RightUpperArm", new PartPose(bend)));

    private static Dictionary<string, PartPose> Only(string part, PartPose turn) => new() { [part] = turn };

    private static double Bend(Take take, double time) => new BodyAngles(Data.R15).Read("RightUpperArm", take.Pose(time)["RightUpperArm"].Rotation).Bend;
}
