using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class TurnTests
{
    private static readonly KeyPose[] Swaying =
    [
        new(0, Parts: Body(new PartPose(), new PartPose(50, 10), new PartPose(60))),
        new(0.5, Parts: Body(new PartPose(10, 5, 20, [0.1, -0.2, 0.1]), new PartPose(30, 20), new PartPose(80))),
        new(1, Parts: Body(new PartPose(3, 0, -10, [-0.1, 0, 0.1]), new PartPose(70, 0), new PartPose(20))),
    ];

    private static readonly Reach[] InFront = [new("RightHand", 0, 0.5, [0.3, 1, 1.4]), new("RightHand", 0.5, 1, [0.6, 0.3, 1.3])];

    [PersonFact]
    public void APartLooksAtAPointThatMoves()
    {
        var take = Play(R15(), Swaying, InFront, new Turn("Head", 0, 1, On: "RightHand"));
        foreach (var time in take.Times(60)) AssertLooks(take, "Head", Where(take, "RightHand", time).Position, time);
        AssertSmooth(take, 12);
        Assert.DoesNotContain(new MotionCheck(take, take.Body.Limits).Run(), f => f.Kind == "turn");
        var target = Assert.Single(take.TurnTargets(0.4));
        Assert.True(target.Missing < 0.5 && Vector3.Distance(target.To, Where(take, "RightHand", 0.4).Position) < 0.01f);
    }

    [PersonFact]
    public void AJointStopsAtItsLimitAndTheRestIsReported()
    {
        var take = Play(R15(), Still(R15()), [], new Turn("Head", 0.2, 0.8, Place: [-5, 1.5, -2]));
        var twist = new BodyAngles(take.Body).Read("Head", take.Pose(0.5)["Head"].Rotation).Twist;
        Assert.Equal(80, twist, 0);
        var finding = Assert.Single(new MotionCheck(take, take.Body.Limits).Run(), f => f.Kind == "turn");
        Assert.Equal((Level.Problem, "Head"), (finding.Level, finding.Part));
        Assert.DoesNotContain(new MotionCheck(take, take.Body.Limits).Run(), f => f.Kind == "bend");
        var shared = Play(R15(), Still(R15()), [], new Turn("Head", 0.2, 0.8, Place: [-5, 1.5, -2], Joints: 2));
        AssertLooks(shared, "Head", new Vector3(-5, 1.5f, 2), 0.5);
        Assert.True(shared.Pose(0.5)["UpperTorso"].DegreesTo(Xf.Identity) > 20);
    }

    [PersonFact]
    public void AnImpossibleDirectionDoesNotFlip()
    {
        foreach (var way in new double[][] { [0, 0, -1], [0, -1, -0.5], [1, 0, -1], [-1, 0.2, 0] })
        {
            var take = Play(R15(), Swaying, [new("LeftHand", 0, 1, [-1.4, 0.3, 1.4])], new Turn("LeftHand", 0, 1, Way: way));
            AssertSmooth(take, 16);
            Assert.DoesNotContain(new MotionCheck(take, take.Body.Limits).Run(), f => f.Kind == "snap");
        }
    }

    [PersonFact]
    public void ATargetThatPassesBehindDoesNotMakeTheHeadJump()
    {
        var body = R15();
        body = body with { ObjectPoints = [new BodyPoint("ball", "LowerTorso", new Xf(new Vector3(0, 2.3f, 5), Quaternion.Identity))] };
        KeyPose[] turning = [new(0, Parts: Body(new PartPose(Twist: -50), new PartPose(), new PartPose())), new(1, Parts: Body(new PartPose(Twist: 50), new PartPose(), new PartPose()))];
        turning = turning.Select(p => p with { Parts = p.Parts!.Append(new("UpperTorso", new PartPose(Twist: p.At == 0 ? 100 : -100))).ToDictionary() }).ToArray();
        AssertSmooth(Play(body, turning, [], new Turn("Head", 0, 1, On: "ball")), 12);
    }

    [PersonFact]
    public void AHandHoldsItsSpotAndItsDirection()
    {
        var take = Play(R15(), Swaying, [new("RightHand", 0, 1, [0.9, 0.8, 1.6])], new Turn("RightHand", 0, 1));
        var start = Where(take, "RightHand", 0);
        foreach (var time in take.Times(60))
        {
            var now = Where(take, "RightHand", time);
            Assert.True(Vector3.Distance(now.Position, new Vector3(0.9f, 0.8f, -1.6f)) < 0.01f, $"{time}: {now.Position}");
            Assert.True(now.DegreesTo(start) < 1 || take.MissingTurn("RightHand", time) > 1, $"{time}: {now.DegreesTo(start)} degrees");
        }
        AssertSmooth(take, 12);
        var free = Play(R15(), Swaying, [new("RightHand", 0, 1, [0.9, 0.8, 1.4])]);
        Assert.True(Where(free, "RightHand", 0.9).DegreesTo(Where(free, "RightHand", 0)) > 10);
    }

    [PersonFact]
    public void APointTurnsWithAnotherOneLikeAHandOnAHandle()
    {
        var body = Data.R15;
        body = body with
        {
            Setup = Setup.None with { Points = [NamedPoint.New("palm", "RightHand", new Xf(new Vector3(-0.3f, 0, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2)), true)] },
            ObjectPoints = [new BodyPoint("handle", "RightHand", new Xf(new Vector3(-0.8f, 0, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2)))],
        };
        var take = Play(body, Swaying, [.. InFront, new("left palm", 0, 1, On: "handle")], new Turn("left palm", 0, 1, Against: "handle"));
        var first = Where(take, "handle", 0).Inverse() * Where(take, "left palm", 0);
        foreach (var time in take.Times(60))
        {
            var (palm, handle) = (Where(take, "left palm", time), Where(take, "handle", time));
            Assert.True(Vector3.Distance(palm.Position, handle.Position) < 0.01f, $"{time}: {Vector3.Distance(palm.Position, handle.Position)}");
            Assert.True(Vector3.Dot(palm.Turn(Vector3.UnitZ), handle.Turn(Vector3.UnitZ)) < -0.999f, $"{time}: not against each other");
            Assert.True((handle.Inverse() * palm).DegreesTo(first) < 1, $"{time}: turns on the handle");
        }
        var like = Play(body, Swaying, [], new Turn("left palm", 0.2, 0.8, Like: "handle"));
        Assert.True(Vector3.Dot(Where(like, "left palm", 0.5).Turn(Vector3.UnitZ), Where(like, "handle", 0.5).Turn(Vector3.UnitZ)) > 0.999f);
        AssertSmooth(like, 20);
    }

    [PersonFact]
    public void AnObjectInAHandCanAim()
    {
        var body = R15() with { ObjectPoints = [new BodyPoint("muzzle", "RightHand", new Xf(new Vector3(0, -0.4f, -1.2f), Quaternion.Identity))] };
        KeyPose[] raised = [new(0, Parts: Body(new PartPose(), new PartPose(20, 5), new PartPose(70)))];
        var take = Play(body, raised, [], new Turn("muzzle", 0.3, 0.7, Place: [1, 2, 8], Joints: 3));
        AssertLooks(take, "muzzle", new Vector3(1, 2, -8), 0.5);
        AssertSmooth(take, 20);
        var held = Play(body, raised, [new("RightHand", 0, 1, [1.2, 0.4, 1.3])], new Turn("muzzle", 0, 1, Way: [0, 0, 1]));
        Assert.True(Where(held, "muzzle", 0.5).Turn(-Vector3.UnitZ).Z < -0.999f || held.MissingTurn("muzzle", 0.5) > 1);
        Assert.True(Vector3.Distance(Where(held, "RightHand", 0.5).Position, new Vector3(1.2f, 0.4f, -1.3f)) < 0.01f);
    }

    [Fact]
    public void ATurretWithHingesAimsWithBothOfThem()
    {
        var limits = new JointLimits(new Dictionary<string, JointLimit>
        {
            ["base"] = new(new(0, 0), new(0, 0), new(-180, 180)), ["barrel"] = new(new(-80, 80), new(0, 0), new(0, 0)),
        });
        var turret = Invented.Build([("base", "root", new(0, 0, 0), new(0, 0.5f, 0), new(1, 1, 1)), ("barrel", "base", new(0, 1, 0), new(0, 1, -1), new(0.3f, 0.3f, 2))]) with { Limits = limits };
        foreach (var place in new double[][] { [3, 3, 3], [-4, 0.5, 1], [2, 4, -2] })
        {
            var take = Play(turret, Still(turret), [], new Turn("barrel", 0.3, 0.7, Place: place, Joints: 2));
            AssertLooks(take, "barrel", new Vector3((float)place[0], (float)place[1], (float)-place[2]), 0.5, 2);
        }
    }

    [PersonFact]
    public void TurnsFollowEachOtherWithoutAJump()
    {
        foreach (var turns in new Turn[][]
        {
            [new("Head", 0, 0.5, On: "RightHand"), new("Head", 0.5, 1, Way: [0.5, -0.3, 1])],
            [new("Head", 0.2, 0.5, On: "LeftHand"), new("Head", 0.5, 0.8)],
            [new("RightHand", 0.2, 0.5, Way: [0, 0.4, 1]), new("RightHand", 0.6, 0.9, Like: "LeftHand", Blend: 0.3)],
        }) AssertSmooth(Play(R15(), Swaying, InFront, turns), 16);
    }

    [PersonFact]
    public void TurnsSurviveTheFileAnotherLengthAndASlowerStretch()
    {
        var animation = new Animation(1, Swaying, Turn: [new("Head", 0, 0.5, "RightHand", [0.5, 0, 1], Joints: 2, Blend: 0.3), new("LeftHand", 0.2, 1, Against: "Head"), new("RightHand", 0, 1, Way: [0, 1, 0])]);
        var read = Animation.Parse(animation.Write(), "test");
        Assert.Equal(animation.Write(), read.Write());
        Assert.Equal(("RightHand", 2, 0.3, "Head"), (read.Turn![0].On, read.Turn[0].Joints, read.Turn[0].Blend, read.Turn[1].Against));
        Assert.Equal((0.4, 2), (animation.WithLength(2).Turn![1].From, animation.WithLength(2).Turn![1].To));
        Assert.Equal(1, animation.Tune(new Tuning(0, 0.5, Speed: 0.5), Data.R15).Turn![0].To, 3);
    }

    [PersonFact]
    public void MistakesAreExplained()
    {
        string Mistake(Reach[] reaches, params Turn[] turns) => Assert.Throws<ProjectProblem>(() => Play(Data.R15, Swaying, reaches, turns)).Message;
        Assert.Contains("The turn of Head from 0 to 1 names \"cup\"", Mistake([], new Turn("Head", 0, 1, On: "cup")));
        Assert.Contains("only one of", Mistake([], new Turn("Head", 0, 1, On: "LeftHand", Like: "RightHand")));
        Assert.Contains("not all 0", Mistake([], new Turn("Head", 0, 1, Way: [0, 0, 0])));
        Assert.Contains("moves together with it", Mistake([], new Turn("LeftLowerArm", 0, 1, On: "LeftHand")));
        Assert.Contains("both move LeftLowerArm", Mistake([new("LeftHand", 0, 1)], new Turn("LeftHand", 0, 1, Joints: 2)));
        Assert.Contains("wait for each other", Mistake([], new Turn("LeftHand", 0, 1, On: "RightHand"), new Turn("RightHand", 0, 1, On: "LeftHand")));
    }

    private static Rig R15() => Library.Load().BodyCalled("R15 blocks");

    private static Take Play(Rig body, KeyPose[] poses, Reach[] reaches, params Turn[] turns) => new Animation(1, poses, Reach: reaches, Turn: turns).Play("Test", body);

    private static KeyPose[] Still(Rig body) => [new(0, Parts: body.Joints.ToDictionary(j => j.Part, _ => new PartPose()))];

    private static Xf Where(Take take, string point, double time)
    {
        var found = new Anatomy(take.Body).Find(point, point is "Head" or "barrel")!;
        return take.Place(time)[found.Part] * found.Offset;
    }

    private static void AssertLooks(Take take, string point, Vector3 target, double time, double most = 0.5)
    {
        var now = Where(take, point, time);
        var off = Math.Acos(Math.Clamp(Vector3.Dot(now.Turn(-Vector3.UnitZ), Vector3.Normalize(target - now.Position)), -1, 1)) * 180 / Math.PI;
        Assert.True(off < most, $"{point} at {time:0.000} is {off:0.0} degrees off");
    }

    private static void AssertSmooth(Take take, double most)
    {
        var times = take.Times(240);
        for (var i = 1; i < times.Count; i++)
        {
            var (before, now) = (take.Pose(times[i - 1]), take.Pose(times[i]));
            foreach (var (part, place) in now)
                Assert.True(place.DegreesTo(before[part]) < most, $"{part} jumps {place.DegreesTo(before[part]):0.0} at {times[i]:0.000}");
        }
    }

    private static Dictionary<string, PartPose> Body(PartPose hips, PartPose upper, PartPose lower) => new()
    {
        ["LowerTorso"] = hips, ["Head"] = new(),
        ["LeftUpperArm"] = upper, ["LeftLowerArm"] = lower, ["LeftHand"] = new(5),
        ["RightUpperArm"] = upper, ["RightLowerArm"] = lower, ["RightHand"] = new(5),
    };
}
