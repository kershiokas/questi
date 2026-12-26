using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class UnevenMotionTests
{
    [Fact]
    public void AStopThatNobodyWroteIsAJerk()
    {
        var limits = new JointLimits(new Dictionary<string, JointLimit> { ["link1"] = new(new(-60, 60), new(-60, 60), new(-60, 60)) });
        var finding = Assert.Single(Find(Stopping([0, 1]), limits), f => f.Kind == "jerk");
        Assert.Equal((Level.Look, "link1"), (finding.Level, finding.Part));
        Assert.InRange(finding.WorstAt, 0.18, 0.22);
        Assert.Contains("end of its normal range", finding.Text);
        Assert.DoesNotContain("range", Assert.Single(Find(Stopping([0, 1]), JointLimits.None), f => f.Kind == "jerk").Text);
        Assert.DoesNotContain(Find(Stopping([0, 0.2, 1]), limits), f => f.Kind == "jerk");
        Assert.DoesNotContain(Find(Stopping(null), limits), f => f.Kind == "jerk");
    }

    [PersonFact]
    public void AWrittenHitIsNoJerk()
    {
        var hit = new Animation(1, [Arm(0, 0), Arm(0.4, 100) with { Ease = Ease.Accelerate }, Arm(1, 0)], Delays: new Dictionary<string, double> { ["RightUpperArm"] = 0.03 });
        Assert.DoesNotContain(Find(hit.Play("T", Data.R15)), f => f.Kind == "jerk");
    }

    [Fact]
    public void ATargetTakesOverWithoutAJerk()
    {
        var body = Invented.RobotArm();
        var poses = new[] { new KeyPose(0, Parts: Parts(("link0", new(10)), ("link1", new(20)), ("link2", new(20)))) };
        foreach (var from in new[] { 0.5, 0.7 })
        {
            var take = new Animation(1.5, poses, Reach: [new Reach("link3", from, 1, [1.2, 2.2, 1], Blend: 0.4)]).Play("T", body);
            Assert.InRange(take.Missing("link3", 0.8), 0, 0.05);
            Assert.DoesNotContain(Find(take), f => f.Kind == "jerk");
        }
    }

    [PersonFact]
    public void ALimbThatNeverMovesIsNamed()
    {
        var finding = Assert.Single(Find(Play(Body(0, 0, 0), Body(0.5, 60, 0), Body(1, 0, 0))), f => f.Kind == "still");
        Assert.Contains("Never moves", finding.Text);
        Assert.Contains("LeftUpperArm to LeftHand", finding.Text);
        Assert.DoesNotContain("RightUpperArm", finding.Text);
        Assert.DoesNotContain(Find(Play(Body(0, 0, 0), Body(1, 4, 0))), f => f.Kind == "still");
    }

    [PersonFact]
    public void ALimbThatStopsWhileTheRestMovesIsFound()
    {
        var frozen = Play(Body(0, 0, 0), Body(0.2, 40, 30), Body(0.5, 90, 30), Body(0.8, 0, 30), Body(1, 40, 0));
        var finding = Assert.Single(Find(frozen), f => f.Kind == "still" && f.Part == "LeftUpperArm");
        Assert.InRange(finding.Amount, 0.5, 0.7);
        var alive = Play(Body(0, 0, 0), Body(0.2, 40, 30), Body(0.5, 90, 40), Body(0.8, 0, 28), Body(1, 40, 0));
        Assert.DoesNotContain(Find(alive), f => f.Kind == "still" && f.Part == "LeftUpperArm");
    }

    [PersonFact]
    public void APlantedLegMayStandStill()
    {
        var take = new Animation(1, [Body(0, 0, 0), Body(0.5, 60, 30), Body(1, 0, 0)], -3, Planted: [new Planted("LeftFoot", 0, 1), new Planted("RightFoot", 0, 1)]).Play("T", Data.R15);
        Assert.DoesNotContain(Find(take), f => f.Kind == "still" && f.Text.Contains("Leg"));
    }

    private static Take Stopping(double[]? written)
    {
        var take = Take.Empty("T", Invented.RobotArm(), 1);
        return take with
        {
            Pose = time => new Dictionary<string, Xf> { ["link1"] = Xf.FromRotationVector(new Vector3((float)Math.Min(60, time * 300), 0, 0)) },
            WrittenMoments = written is null ? null : new Dictionary<string, IReadOnlyList<double>> { ["link1"] = written },
        };
    }

    private static IReadOnlyList<Finding> Find(Take take, JointLimits? limits = null) => new MotionCheck(take with { Body = take.Body with { Limits = limits ?? JointLimits.None } }).Run();

    private static Take Play(params KeyPose[] poses) => new Animation(1, poses).Play("T", Data.R15);

    private static KeyPose Arm(double at, double bend) => new(at, Parts: Parts(("RightUpperArm", new(bend))));

    private static KeyPose Body(double at, double right, double left) =>
        new(at, Parts: Parts(("RightUpperArm", new(right)), ("LeftUpperArm", new(left))));

    private static Dictionary<string, PartPose> Parts(params (string Part, PartPose Pose)[] parts) => parts.ToDictionary(p => p.Part, p => p.Pose);
}
