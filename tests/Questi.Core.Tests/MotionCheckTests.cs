using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public class MotionCheckTests
{
    private static JointLimits Limits => ReadyLimits.For(Data.R15, [ReadyLimits.Load(Path.Combine(Data.Folder, "limits", "r15.json"))]);
    private static readonly HeldObject Sword = HeldObject.Load(Path.Combine(Data.Folder, "objects", "sword.json"));

    [PersonFact]
    public void ACalmArmOnlyBringsUpTheStillRest() =>
        Assert.Equal("still", Assert.Single(Check(t => Pose(("RightUpperArm", 60 * t, 0, 0), ("RightLowerArm", 40 * t, 0, 0)))).Kind);

    [PersonFact]
    public void FindsASnapAndItsTime()
    {
        var finding = Assert.Single(Check(t => Pose(("RightUpperArm", 0, 0, t < 0.5 ? 20 : 120))), f => f.Kind == "snap");
        Assert.Equal(Level.Problem, finding.Level);
        Assert.Equal("RightUpperArm", finding.Part);
        Assert.Equal(0.5, finding.WorstAt, 2);
        Assert.Equal(100, finding.Amount, 0);
    }

    [PersonFact]
    public void FindsAnElbowBentBackwards()
    {
        var finding = Assert.Single(Check(_ => Pose(("LeftLowerArm", -50, 0, 0))));
        Assert.Equal(("bend", "LeftLowerArm", Level.Problem), (finding.Kind, finding.Part, finding.Level));
    }

    [PersonFact]
    public void FindsATwistedArmThatLooksStraight() =>
        Assert.Contains(Check(_ => Pose(("RightUpperArm", 0, 170, 0))), f => f.Kind == "bend" && f.Text.Contains("twist"));

    [PersonFact]
    public void LimitsAreMirroredForTheLeftSide()
    {
        Assert.Empty(Check(_ => Pose(("RightUpperArm", 0, 0, 90), ("LeftUpperArm", 0, 0, -90))));
        Assert.Contains(Check(_ => Pose(("LeftUpperArm", 0, 0, 100))), f => f.Kind == "bend");
    }

    [PersonFact]
    public void FindsSlidingFeetOnlyOnAFloor()
    {
        IReadOnlyDictionary<string, Xf> Slide(double t) =>
            new Dictionary<string, Xf> { ["LowerTorso"] = new(new Vector3((float)t, 0, 0), Quaternion.Identity) };
        var slides = Check(Slide, true).Where(f => f.Kind == "slide").ToList();
        Assert.Equal(["LeftFoot", "RightFoot"], slides.Select(f => f.Part).Order());
        Assert.Equal(1, slides[0].Amount, 1);
        Assert.Empty(Check(Slide));
    }

    [PersonFact]
    public void FindsAFootInTheFloor() =>
        Assert.Contains(Check(_ => new Dictionary<string, Xf> { ["LowerTorso"] = new(new Vector3(0, -0.4f, 0), Quaternion.Identity) }, true),
            f => f.Kind == "floor" && f.Part == "LeftFoot");

    [PersonFact]
    public void FindsAnArmThroughTheChest() =>
        Assert.Contains(Check(_ => Pose(("RightUpperArm", 0, 0, -45), ("RightLowerArm", 0, 0, 0))),
            f => f.Kind == "through" && f.Text.Contains("UpperTorso"));

    [PersonFact]
    public void FindsABladeThroughTheBody()
    {
        var rodThroughTheHips = new Prop("Rod", "RightHand", new Vector3(4, 0.1f, 0.1f),
            new Xf(new Vector3(-2, 0, 0), Quaternion.Identity), new Vector3(2, 0, 0), new Vector3(-2, 0, 0));
        var findings = Check(_ => Pose(), body: Data.R15 with { Props = [rodThroughTheHips] });
        Assert.Contains(findings, f => f.Level == Level.Problem && f.Text.StartsWith("The blade in RightHand"));
    }

    [PersonFact]
    public void ASwordHeldAtRestTouchesNothing() =>
        Assert.Empty(Check(_ => Pose(), body: Data.R15 with { Props = Sword.Props }));

    [PersonFact]
    public void MomentsKeepBothEndsAndFavourTheBusyPart()
    {
        var take = MakeTake(t => Pose(("RightUpperArm", 100 * Math.Clamp((t - 0.7) / 0.2, 0, 1), 0, 0)), false, Data.R15);
        var times = Moments.WhereItMoves(take, 0, 1, 6);
        Assert.Equal((0, 1), (times[0], times[^1]));
        Assert.True(times.Count(t => t is >= 0.7 and <= 0.9) >= 3, string.Join(" ", times));
    }

    private static IReadOnlyList<Finding> Check(Func<double, IReadOnlyDictionary<string, Xf>> pose, bool onFloor = false, Rig? body = null) =>
        new MotionCheck(MakeTake(pose, onFloor, (body ?? Data.R15) with { Limits = Limits })).Run();

    private static Take MakeTake(Func<double, IReadOnlyDictionary<string, Xf>> pose, bool onFloor, Rig body) =>
        new("Test", body, 1, onFloor ? body.LowestPoint(body.Solve(new Dictionary<string, Xf>())) : null, [], pose);

    private static IReadOnlyDictionary<string, Xf> Pose(params (string Part, double X, double Y, double Z)[] turns) =>
        turns.ToDictionary(t => t.Part, t => Xf.FromRotationVector(new Vector3((float)t.X, (float)t.Y, (float)t.Z)));
}
