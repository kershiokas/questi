using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class RepeatTests
{
    private static readonly KeyPose[] Step =
    [
        new(0, Parts: Parts(("RightUpperLeg", new(30, 4, 5)), ("RightLowerLeg", new(-10)))),
        new(0.3, Parts: Parts(("RightUpperLeg", new(-20, 2)), ("RightLowerLeg", new(-50)))),
        new(0.7, Parts: Parts(("RightUpperLeg", new(5, 8)), ("RightLowerLeg", new(-30)))),
    ];

    [PersonFact]
    public void TheOtherSideDoesTheSameMirroredAndLater()
    {
        var take = Walk().Play("T", Data.R15);
        for (var time = 0.0; time < 1; time += 0.05) AssertMirrored(take, "RightFoot", time, "LeftFoot", (time + 0.4) % 1);
        Assert.DoesNotContain(new MotionCheck(take, JointLimits.None).Run(), f => f.Kind is "loop" or "snap");
    }

    [PersonFact]
    public void AFootPathIsRepeatedToo()
    {
        double[][] path = [[0.5, -2.9, 0], [0.5, -2.9, -0.8], [0.5, -2.3, 0], [0.5, -2.9, 0.8], [0.5, -2.9, 0]];
        foreach (var (from, to) in new[] { (0, 1), (0.1, 0.5), (0.7, 1.2) })
        {
            var take = (Walk() with { Reach = [new Reach("RightFoot", from, to, Path: path)], Turn = [new Turn("RightFoot", from, to, Way: [0.2, 0, 1])] }).Play("T", Data.R15);
            for (var time = 0.0; time < 1; time += 0.05) AssertMirrored(take, "RightFoot", time, "LeftFoot", (time + 0.4) % 1);
            Assert.DoesNotContain(new MotionCheck(take, JointLimits.None).Run(), f => f.Kind is "loop" or "snap");
        }
    }

    [Fact]
    public void EightLegsWalkFromOneWrittenLeg()
    {
        var spider = Invented.Spider();
        var floor = spider.LowestPoint(spider.Solve(new Dictionary<string, Xf>()));
        const double stride = 0.6;
        var walk = new Animation(1,
            [
                new KeyPose(0, Parts: Parts(("belly", new()), ("k0", new(Twist: 0)))),
                new KeyPose(0.8, Parts: Parts(("k0", new(Side: 25)))),
                new KeyPose(1, Parts: Parts(("belly", new(Move: [0, 0, stride])))),
            ],
            floor, Planted: [new Planted("f0", 0.05, 0.6)], Loop: true,
            Repeat: Enumerable.Range(1, 7).Select(i => new Repeat("k0", $"k{i}", i % 4 is 0 or 3 ? 0 : 0.5)).ToList());
        var take = walk.Play("T", spider);
        Assert.DoesNotContain(new MotionCheck(take, JointLimits.None).Run(), f => f.Kind is "slide" or "snap" || f.Kind == "loop" && !f.Text.Contains("in place"));
        for (var leg = 0; leg < 8; leg++)
        {
            var later = leg % 4 is 0 or 3 ? 0 : 0.5;
            var standing = take.Times(60).Where(t => (t - later + 1) % 1 is > 0.06 and < 0.59).ToList();
            foreach (var part in standing.GroupBy(t => t >= later))
            {
                var places = part.Select(t => Tip(take, $"f{leg}", t)).ToList();
                Assert.All(places, p => Assert.InRange(Vector3.Distance(p, places[0]), 0, 0.03));
            }
        }

        static Vector3 Tip(Take take, string part, double time) => take.Place(time)[part].Apply(new Vector3(0, -0.5f, 0));
    }

    [Fact]
    public void WithoutALoopTheLimbWaitsInTheFirstPose()
    {
        var hand = Invented.Build([("palm", "root", new(0, 0, 0), new(0, 0.5f, 0), new(2, 1, 0.3f)),
            .. Enumerable.Range(0, 3).Select(i => ($"finger{i}", "palm", new Vector3(i * 0.6f - 0.7f, 1, 0), new Vector3(i * 0.6f - 0.7f, 1.4f, 0), new Vector3(0.3f, 0.8f, 0.3f)))]);
        var take = new Animation(1, [new KeyPose(0.1, Parts: Parts(("finger0", new(0)))), new KeyPose(0.4, Parts: Parts(("finger0", new(80))))],
            Repeat: [new Repeat("finger0", "finger1", 0.2), new Repeat("finger0", "finger2", 0.4)]).Play("T", hand);
        double Closed(int finger, double time) => take.Pose(time)[$"finger{finger}"].DegreesTo(Xf.Identity);
        Assert.Equal((0, 0), (Math.Round(Closed(1, 0.29), 3), Math.Round(Closed(2, 0.49), 3)));
        Assert.Equal(Closed(0, 0.25), Closed(1, 0.45), 2);
        Assert.Equal(Closed(0, 0.25), Closed(2, 0.65), 2);
        Assert.Equal(80, Closed(2, 1), 1);
    }

    [PersonFact]
    public void WhatCannotWorkIsRefused()
    {
        Refused("different", new Repeat("RightUpperLeg", "Head"), "same joints");
        Refused("inside", new Repeat("RightUpperLeg", "RightLowerLeg"), "same joints");
        Refused("unknown", new Repeat("RightUpperLeg", "Tail"), "names \"Tail\"");
        Refused("late", new Repeat("RightUpperLeg", "LeftUpperLeg", 1), "\"later\"");
        var chain = Walk() with { Repeat = [new Repeat("RightUpperLeg", "LeftUpperLeg"), new Repeat("LeftUpperLeg", "RightUpperLeg")] };
        Assert.Contains("repeats another limb", Problem(chain));
        Assert.Contains("cannot move LeftLowerLeg", Problem(Walk() with { Poses = [.. Step, new KeyPose(0.9, Parts: Parts(("LeftLowerLeg", new(5))))] }));
        Assert.Contains("\"mirror\"", Problem(Walk() with { Poses = [Step[0] with { Name = "a" }, new KeyPose(0.5, Like: "a", Mirror: true)] }));

        void Refused(string why, Repeat repeat, string message) => Assert.True(Problem(Walk() with { Repeat = [repeat] }).Contains(message), why);
        static string Problem(Animation animation) => Assert.Throws<ProjectProblem>(() => animation.Play("T", Data.R15)).Message;
    }

    [PersonFact]
    public void AHoldOnAnotherPartIsNotRepeated()
    {
        var take = (Walk() with { Repeat = [new Repeat("RightUpperArm", "LeftUpperArm")], Reach = [new Reach("RightHand", 0.2, 0.6, On: "Head")] }).Play("T", Data.R15);
        Assert.Equal("RightHand", Assert.Single(take.Reaches).Point);
    }

    [PersonFact]
    public void NamedPointsAreRepeatedOnTheOtherSide()
    {
        var body = Data.R15 with { Setup = new Setup(new Dictionary<string, string> { ["RightUpperArm"] = "arm", ["LeftUpperArm"] = "arm" }, [NamedPoint.New("palm", "RightHand", new Xf(new(0, -0.2f, -0.3f), Quaternion.Identity), true)]) };
        var animation = new Animation(1, [new KeyPose(0, Parts: Parts(("RightUpperArm", new(40, 10)), ("RightLowerArm", new(40))))], Loop: true,
            Reach: [new Reach("right palm", 0.1, 0.5, [0.9, 0.6, 1.3])], Repeat: [new Repeat("right arm", "left arm", 0.5)]);
        var take = animation.Play("T", body);
        Assert.Equal(["right palm", "left palm"], take.Reaches.Select(r => r.Point));
        AssertMirrored(take, "RightHand", 0.3, "LeftHand", 0.8);
    }

    [Fact]
    public void TheFileAndAnotherLengthKeepTheRepeat()
    {
        var read = Animation.Parse(Walk().Write(), "T");
        Assert.Equal(new Repeat("RightUpperLeg", "LeftUpperLeg", 0.4), Assert.Single(read.Repeat!));
        Assert.Equal(0.8, Assert.Single(read.WithLength(2).Repeat!).Later, 6);
        Assert.Equal(2.6, (read with { Planted = [new Planted("RightFoot", 0.7, 1.3)], Floor = -3 }).WithLength(2).Planted![0].To, 6);
    }

    [PersonFact]
    public void SlidersKeepTheRepeatOrTheMotion()
    {
        var walk = Walk() with { Floor = -3, Planted = [new Planted("RightFoot", 0.7, 1.1)] };
        Assert.Equal(0.2, Assert.Single(walk.Tune(new Tuning(0, 1, Speed: 2), Data.R15).Repeat!).Later, 6);
        Assert.NotNull(walk.Tune(new Tuning(0.2, 0.4, Strength: 1.4, Parts: ["Head"]), Data.R15).Repeat);
        var before = walk.Play("T", Data.R15);
        foreach (var animation in new[] { walk, walk with { Loop = false, Planted = null } })
        {
            var was = animation.Play("T", Data.R15);
            var tuned = animation.Tune(new Tuning(0.45, 0.5, Strength: 1.01, Parts: ["LeftLowerLeg"]), Data.R15);
            Assert.True(tuned.Repeat is null or { Count: 0 });
            var now = tuned.Play("T", Data.R15);
            foreach (var time in was.Times(60))
                foreach (var part in new[] { "LeftUpperLeg", "LeftLowerLeg", "RightUpperLeg" }) Assert.InRange(was.Pose(time)[part].DegreesTo(now.Pose(time)[part]), 0, 3);
        }
        Assert.Equal(before.Length, walk.Length);
    }

    private static Animation Walk() => new(1, Step, Loop: true, Delays: new Dictionary<string, double> { ["RightLowerLeg"] = 0.02 }, Repeat: [new Repeat("RightUpperLeg", "LeftUpperLeg", 0.4)]);

    private static void AssertMirrored(Take take, string part, double time, string other, double otherTime)
    {
        var (a, b) = (take.Place(time)[part], take.Place(otherTime)[other]);
        Assert.True(Vector3.Distance(a.Position with { X = -a.Position.X }, b.Position) < 0.02, $"{part} at {time:0.00}: {a.Position}, {other}: {b.Position}");
        var (forward, back) = (a.Turn(-Vector3.UnitZ), b.Turn(-Vector3.UnitZ));
        Assert.True(Vector3.Distance(forward with { X = -forward.X }, back) < 0.03, $"{part} at {time:0.00} faces {forward}, {other} {back}");
    }

    private static Dictionary<string, PartPose> Parts(params (string Part, PartPose Pose)[] parts) => parts.ToDictionary(p => p.Part, p => p.Pose);
}
