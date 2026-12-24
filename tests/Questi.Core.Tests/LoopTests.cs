using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class LoopTests
{
    private const double Step = 0.001;

    [PersonFact]
    public void ALoopRunsThroughItsSeamAtFullSpeed()
    {
        KeyPose[] poses = [Arm(0, 0), Arm(0.25, 40), Arm(0.75, -40), Arm(1, 0)];
        Assert.InRange(Math.Abs(SpeedAt(Play(false, poses), 0)), 0, 5);
        var loop = Play(true, poses);
        Assert.True(SpeedAt(loop, 0) > 100);
        Assert.Equal(SpeedAt(loop, 1 - Step), SpeedAt(loop, 0), 0);
        Assert.Empty(Seam(loop));
    }

    [PersonFact]
    public void TheFirstPoseComesAgainByItself()
    {
        var short_ = Play(true, Arm(0, 0), Arm(0.25, 40), Arm(0.75, -40));
        var written = Play(true, Arm(0, 0), Arm(0.25, 40), Arm(0.75, -40), Arm(1, 0));
        foreach (var time in short_.Times(60)) Assert.Equal(Bend(written, time), Bend(short_, time), 3);
        var late = Play(true, Arm(0.2, 10), Arm(0.6, 50));
        Assert.Equal(Bend(late, 0), Bend(late, 1), 3);
        Assert.InRange(Bend(late, 0), 12, 48);
    }

    [Fact]
    public void AWheelKeepsTurningAtTheSameSpeed()
    {
        var wheel = Invented.Build([("wheel", "root", new(0, 0, 0), new(0, 0, 0), new(0.4f, 2, 2))]);
        var take = new Animation(1, [new KeyPose(0, Parts: Only("wheel", new PartPose())), new KeyPose(1, Parts: Only("wheel", new PartPose(360)))], Loop: true).Play("T", wheel);
        foreach (var time in new[] { 0, 0.3, 0.7, 1 - 0.01 }) Assert.Equal(3.6, take.Pose(time)["wheel"].DegreesTo(take.Pose(time + 0.01)["wheel"]), 2);
        Assert.Empty(Seam(take));
    }

    [PersonFact]
    public void DelaysGoAroundTheSeam()
    {
        KeyPose[] poses = [Arm(0, 0), Arm(0.25, 40), Arm(0.75, -40)];
        var late = new Animation(1, poses, Delays: new Dictionary<string, double> { ["RightUpperArm"] = 0.1 }, Loop: true).Play("T", Data.R15);
        Assert.Equal(Bend(Play(true, poses), 0.95), Bend(late, 0.05), 3);
        Assert.Empty(Seam(late));
    }

    [Fact]
    public void AClosedPathDoesNotStopAtTheSeam()
    {
        double[][] circle = [[1, 0, 1], [1.4, 0.4, 1], [1, 0.8, 1], [0.6, 0.4, 1], [1, 0, 1]];
        double Speed(PlacePath path, double time) => Vector3.Distance(path.At(time), path.At(time + Step)) / Step;
        Assert.True(Speed(new PlacePath(circle, 0, 1, Ease.Smooth), 0) < 0.1);
        var round = new PlacePath(circle, 0, 1, Ease.Smooth, 1);
        Assert.Equal(round.Length, Speed(round, 0), 0.1);
        Assert.Equal(round.Length, Speed(round, 1 - Step), 0.1);
    }

    [PersonFact]
    public void TheCheckFindsAJump()
    {
        var jump = Assert.Single(Seam(Play(true, Arm(0, 0), Arm(0.5, 40), Arm(1, 25))));
        Assert.Equal((Level.Problem, "RightUpperArm"), (jump.Level, jump.Part));
        Assert.Empty(Seam(Play(false, Arm(0, 0), Arm(0.5, 40), Arm(1, 25))));
    }

    [PersonFact]
    public void ALandingOnTheSeamIsNoMistake()
    {
        double Knee(double time) => time < 0.5 ? 300 * time * (1 - 2 * time) : 0;
        var take = Take.Empty("T", Data.R15, 1) with
        {
            Loops = true,
            Pose = time => new Dictionary<string, Xf> { ["RightLowerLeg"] = Xf.FromRotationVector(new Vector3((float)-Knee(time), 0, 0)) },
        };
        Assert.Contains("speed", Assert.Single(Seam(take)).Text);
        Assert.Empty(Seam(take with { Planted = [new Planted("RightFoot", 0, 0.5)] }));
        Assert.Single(Seam(take with { Planted = [new Planted("LeftFoot", 0, 0.5)] }));
        Assert.Single(Seam(take with { Planted = [new Planted("RightFoot", 0, 1)] }));
    }

    [PersonFact]
    public void HoldsGoOverTheSeam()
    {
        foreach (var (from, to) in new[] { (0, 0.5), (0, 1), (0.5, 1), (0.8, 1.3) })
        {
            var take = new Animation(1, [Arm(0, 20)], Reach: [new Reach("RightHand", from, to, [0.8, 0.8, 1.2])], Loop: true).Play("T", Data.R15);
            Assert.Empty(Seam(take));
            Assert.All(take.Times(60).Where(t => t >= from && t <= to || t <= to - 1), t => Assert.InRange(take.Missing("RightHand", t), 0, 0.05));
            Assert.All(take.Reaches, r => Assert.InRange(r.To, r.From, 1));
        }
        var twice = new Animation(1, [Arm(0, 20)], Reach: [new Reach("RightHand", 0.8, 1.3, [0.8, 0.8, 1.2]), new Reach("RightHand", 0.1, 0.5, [0.8, 0.8, 1.2])], Loop: true);
        Assert.Contains("both move", Assert.Throws<ProjectProblem>(() => twice.Play("T", Data.R15)).Message);
        Assert.Throws<ProjectProblem>(() => (twice with { Loop = false, Reach = [twice.Reach![0]] }).Play("T", Data.R15));
    }

    [PersonFact]
    public void TheCheckFindsAChangeOfSpeed()
    {
        var take = Play(true, Arm(0, 0), Arm(0.5, 60) with { Ease = Ease.Linear }, Arm(1, 0) with { Ease = Ease.Accelerate });
        var finding = Assert.Single(Seam(take));
        Assert.Equal(Level.Look, finding.Level);
        Assert.Contains("speed", finding.Text);
    }

    [PersonFact]
    public void ALoopThatTravelsKeepsItsSpeedAndIsReportedOnce()
    {
        var take = Play(true, Shift(0, 0), Shift(0.4, 1.8), Shift(1, 4));
        Assert.Contains("in place", Assert.Single(Seam(take)).Text);
        Assert.Empty(Seam(Travel.Of(take)!.Value.InPlace));

        static KeyPose Shift(double at, double forward) => new(at, Parts: Only("LowerTorso", new PartPose(Move: [0, 0, forward])));
    }

    [Fact]
    public void ManyLeggedBodiesLoopToo()
    {
        var spider = Invented.Spider();
        var legs = Enumerable.Range(0, 8).ToDictionary(i => $"k{i}", i => i);
        KeyPose At(double time, double sign) => new(time, Parts: legs.ToDictionary(l => l.Key, l => new PartPose(sign * (l.Value % 4 is 0 or 3 ? 15 : -15), 5)));
        var take = new Animation(0.8, [At(0.1, 1), At(0.5, -1)], Loop: true).Play("T", spider);
        Assert.Empty(Seam(take));
        Assert.True(take.Pose(0)["k0"].DegreesTo(take.Pose(0.4)["k0"]) > 5);
    }

    [PersonFact]
    public void TheMarkSurvivesWritingSlidersAndAnotherLength()
    {
        var loop = new Animation(1, [Arm(0, 0), Arm(0.25, 40), Arm(0.75, -40)], Loop: true);
        Assert.True(Animation.Parse(loop.Write(), "T").Loop);
        Assert.DoesNotContain("loop", (loop with { Loop = false }).Write());
        Assert.True(loop.WithLength(2).Loop);
        foreach (var tuning in new[] { new Tuning(0, 1, Strength: 1.5), new Tuning(0, 1, Speed: 0.5), new Tuning(0.3, 0.6, Speed: 0.5), new Tuning(0, 1, Hold: 0.3, HoldAt: 0.25) })
        {
            var tuned = loop.Tune(tuning, Data.R15);
            Assert.True(tuned.Loop);
            Assert.Empty(Seam(tuned.Play("T", Data.R15)));
        }
    }

    [PersonFact]
    public void AnExportedLoopHasTheSamePoseAtBothEnds()
    {
        var motion = Motion.Of(Play(true, Arm(0, 0), Arm(0.25, 40), Arm(0.75, -40)), "T");
        Assert.Equal((0, 1), (motion.Keys[0].Time, motion.Keys[^1].Time));
        Assert.InRange(motion.Keys[0].Parts["RightUpperArm"].DegreesTo(motion.Keys[^1].Parts["RightUpperArm"]), 0, 0.01);
    }

    private static List<Finding> Seam(Take take) => new MotionCheck(take, JointLimits.None).Run().Where(f => f.Kind == "loop").ToList();

    private static Take Play(bool loop, params KeyPose[] poses) => new Animation(1, poses, Loop: loop).Play("T", Data.R15);

    private static KeyPose Arm(double at, double bend) => new(at, Parts: Only("RightUpperArm", new PartPose(bend)));

    private static Dictionary<string, PartPose> Only(string part, PartPose turn) => new() { [part] = turn };

    private static double Bend(Take take, double time) => new BodyAngles(take.Body).Read("RightUpperArm", take.Pose(time)["RightUpperArm"].Rotation).Bend;

    private static double SpeedAt(Take take, double time) => (Bend(take, time + Step) - Bend(take, time)) / Step;
}
