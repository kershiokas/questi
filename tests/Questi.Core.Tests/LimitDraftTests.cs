using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public class LimitDraftTests
{
    [Fact]
    public void BothSidesChangeTogetherAndOnlyChangesAreKept()
    {
        var draft = new LimitDraft(Invented.Animal());
        Assert.Equal(LimitDraft.Free, draft.Of("a2"));
        draft.Change("a2", LimitedAngle.Bend, new Core.Range(-10.4, 200));
        Assert.Equal(new Core.Range(-10, 180), draft.Of("b2").Bend);
        draft.Change("b2", LimitedAngle.Side, new Core.Range(-5, 5));
        var (part, limit) = Assert.Single(draft.Changes);
        Assert.Contains(part, new[] { "a2", "b2" });
        Assert.Equal(new[] { -5.0, 5 }, limit!.Side);
        Assert.Null(limit.Twist);
        draft.Change("a2", LimitedAngle.Bend, Core.Range.Free);
        draft.Change("a2", LimitedAngle.Side, Core.Range.Free);
        Assert.False(draft.IsChanged);
    }

    [Fact]
    public void FreeingALimitedJointRemovesItsLimit()
    {
        var body = Invented.RobotArm() with { Limits = new JointLimits(new() { ["link1"] = new(new(-20, 30), Core.Range.Free, Core.Range.Free) }) };
        var draft = new LimitDraft(body);
        draft.Change("link1", LimitedAngle.Bend, Core.Range.Free);
        Assert.Null(Assert.Single(draft.Changes).Value);
        draft.Change("link1", LimitedAngle.Bend, new Core.Range(-20, 30));
        Assert.False(draft.IsChanged);
    }

    [Fact]
    public void ThePreviewBendsBothSidesByTheSameAngle()
    {
        var body = Invented.Animal();
        var pose = new LimitDraft(body).PoseAt("a1", LimitedAngle.Side, 30);
        Assert.Equal(["a1", "b1"], pose.Keys.Order());
        var read = new BodyAngles(body);
        Assert.All(pose, p => Assert.Equal(30, read.Read(p.Key, p.Value.Rotation).Side, 1));
        var world = body.Solve(pose);
        Assert.Equal(-world["a4"].Position.X, world["b4"].Position.X, 3);
    }

    [Fact]
    public void ALegThatNeverComesDownIsNamedInsteadOfABodyThatTips()
    {
        var body = Invented.Animal();
        List<Finding> Lifted(double by) => new MotionCheck(Take.Empty("T", body, 1) with
        {
            Pose = _ => new Dictionary<string, Xf> { ["c4"] = new(new Vector3(0, (float)by, 0), Quaternion.Identity), ["d4"] = new(new Vector3(0, (float)by, 0), Quaternion.Identity) },
        }).Run().Where(f => f.Kind is "floor" or "balance").ToList();
        var found = Assert.Single(Lifted(0.2));
        Assert.Contains("c4, d4 never get down to the floor", found.Text);
        Assert.Empty(Lifted(0));
        Assert.DoesNotContain(Lifted(1), f => f.Text.Contains("never get"));
    }
}
