using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public class PostureCheckTests
{
    [Fact]
    public void JointsThatTwistTheSameWayNearTheirEndsAreReported()
    {
        Assert.Contains("link1", Assert.Single(Arm(38, 38), f => f.Kind == "twist").Text);
        Assert.DoesNotContain(Arm(38, 10), f => f.Kind == "twist");
        Assert.DoesNotContain(Arm(38, -38), f => f.Kind == "twist");
        Assert.DoesNotContain(Arm(38, 38, limited: false), f => f.Kind == "twist");
    }

    [Fact]
    public void AFootThatIsLowTooEarlySkimsAndAStandingOneSlides()
    {
        var landing = Spider(t => new Vector3(0, (float)Math.Max(0, 0.6 - t * 2), (float)Math.Min(4, t * 8)));
        Assert.Contains(landing, f => f.Kind == "skim" && f.Text.Contains("before it lands"));
        Assert.DoesNotContain(landing, f => f.Kind == "slide");

        var leaving = Spider(t => new Vector3(0, (float)Math.Max(0, t * 2 - 1.4), (float)Math.Max(0, t * 8 - 4)));
        Assert.Contains(leaving, f => f.Kind == "skim" && f.Text.Contains("lifts off"));

        var drifting = Spider(t => new Vector3(0, 0, (float)t));
        Assert.Contains(drifting, f => f.Kind == "slide");
        Assert.DoesNotContain(drifting, f => f.Kind == "skim");
    }

    [PersonFact]
    public void ArmsThatOnlyFollowALeaningBodyAreReported()
    {
        Assert.Contains("RightUpperArm", Assert.Single(Leaning(30, 0)).Text);
        Assert.Empty(Leaning(30, 30));
        Assert.Empty(Leaning(5, 0));
        Assert.Empty(Leaning(30, 120));
    }

    private static List<Finding> Leaning(double lean, double arms)
    {
        var parts = new Dictionary<string, PartPose> { ["UpperTorso"] = new(lean), ["LeftUpperArm"] = new(arms), ["RightUpperArm"] = new(arms) };
        return new MotionCheck(new Animation(1, [new KeyPose(0, Parts: parts)], -3).Play("T", Data.R15)).Run().Where(f => f.Kind == "posture").ToList();
    }

    private static IReadOnlyList<Finding> Arm(float first, float second, bool limited = true)
    {
        var free = new JointLimit(Range.Free, Range.Free, new Range(-40, 40));
        var body = Invented.RobotArm() with { Limits = limited ? new JointLimits(new() { ["link1"] = free, ["link2"] = free }) : JointLimits.None };
        return new MotionCheck(Take.Empty("T", body, 1) with
        {
            Pose = _ => new Dictionary<string, Xf> { ["link1"] = Xf.FromRotationVector(new Vector3(0, first, 0)), ["link2"] = Xf.FromRotationVector(new Vector3(0, second, 0)) },
        }).Run();
    }

    private static IReadOnlyList<Finding> Spider(Func<double, Vector3> place) =>
        new MotionCheck(Take.Empty("T", Invented.Spider(), 1) with { Pose = t => new Dictionary<string, Xf> { ["belly"] = new(place(t), Quaternion.Identity) } }).Run();
}
