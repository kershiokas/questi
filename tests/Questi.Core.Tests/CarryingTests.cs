using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class CarryingTests
{
    [PersonFact]
    public void TheBodyMovesAroundThePointThatHoldsIt()
    {
        foreach (var (body, carrier, point) in Bodies())
        {
            var take = new Animation(1, Turning(carrier, 0, 170), Reach: [new Reach(point, 0, 1, Carries: true)]).Play("T", body);
            var free = new Animation(1, Turning(carrier, 0, 170)).Play("T", body);
            var start = Where(free, point, 0);
            foreach (var time in take.Times(120))
            {
                AssertNear(start, Where(take, point, time), 0.005f, time);
                foreach (var joint in body.Joints)
                    Assert.True(free.Pose(time).GetValueOrDefault(joint.Part, Xf.Identity).DegreesTo(take.Pose(time).GetValueOrDefault(joint.Part, Xf.Identity)) < 0.5, $"{body.Name}, {joint.Part} at {time}");
            }
            Assert.True(Vector3.Distance(Where(free, point, 1), start) > 0.5f);
            Assert.DoesNotContain(new MotionCheck(take, JointLimits.None).Run(), f => f.Kind is "carry" or "reach");
        }
    }

    [PersonFact]
    public void WithoutCarriesNothingMovesTheBody()
    {
        var take = new Animation(1, Turning("LowerTorso", 0, 40), Reach: [new Reach("RightHand", 0, 1)]).Play("T", Data.R15);
        Assert.Equal(new Animation(1, Turning("LowerTorso", 0, 40)).Play("T", Data.R15).Pose(0.5)["LowerTorso"], take.Pose(0.5)["LowerTorso"]);
    }

    [Fact]
    public void HoldsFollowEachOtherWithoutAJump()
    {
        foreach (var gap in new[] { -0.15, -0.05, 0, 0.05, 0.2, 0.4 })
        {
            var take = new Animation(1.4, Turning("belly", 0, 90, 1.4), Reach: [new Reach("f0", 0, 0.6, Carries: true), new Reach("f1", 0.6 + gap, 1.4, Carries: true)]).Play("T", Invented.Spider());
            AssertFlows(take, 0.35f, $"gap {gap}");
            var there = Where(take, "f1", 0.6 + gap);
            foreach (var time in take.Times(120).Where(t => t >= 0.6 + gap)) AssertNear(there, Where(take, "f1", time), 0.01f, time);
            Assert.All(take.CarryStarts, s => Assert.True(s.Distance < 0.001));
        }
    }

    [Fact]
    public void AfterTheLastHoldTheBodyGoesOnFromThere()
    {
        var take = new Animation(1.5, [Pose(0, 0), Pose(0.6, 80), Pose(1.5, 80)], Reach: [new Reach("f0", 0, 0.6, Carries: true)]).Play("T", Invented.Spider());
        AssertFlows(take, 0.35f, "let go");
        var end = take.Place(1.5)["belly"].Position;
        Assert.True(end.Length() > 0.5f);
        AssertNear(end, take.Place(0.9)["belly"].Position, 0.001f, 0.9);
    }

    [PersonFact]
    public void TwoHoldsShareTheBody()
    {
        var take = new Animation(1, [Still("LowerTorso")], Reach: [new Reach("LeftHand", 0, 1, [-1.2, 3, 0], Carries: true), new Reach("RightHand", 0, 1, [1.8, 3, 0], Carries: true)]).Play("T", Data.R15);
        var free = new Animation(1, [Still("LowerTorso")]).Play("T", Data.R15);
        var middle = (Where(free, "LeftHand", 0) + Where(free, "RightHand", 0)) / 2;
        AssertNear(new Vector3(0.3f, 3, 0) - middle, take.Place(0.5)["LowerTorso"].Position - free.Place(0.5)["LowerTorso"].Position, 0.001f, 0.5);
        AssertNear(new Vector3(-1.2f, 3, 0), Where(take, "LeftHand", 0.5), 0.06f, 0.5);
        AssertNear(new Vector3(1.8f, 3, 0), Where(take, "RightHand", 0.5), 0.06f, 0.5);
    }

    [PersonFact]
    public void APlantedEndCarriesTheBodyAndKeepsTheLimbAsWritten()
    {
        var floor = Data.R15.LowestPoint(Data.R15.Solve(new Dictionary<string, Xf>()));
        KeyPose[] poses = [Leg(0, 0, 0), Leg(0.5, 60, -90), Leg(1, 20, -10)];
        var take = new Animation(1, poses, floor, Planted: [new Planted("LeftFoot", 0, 1, Carries: true)]).Play("T", Data.R15);
        foreach (var time in take.Times(60)) Assert.InRange(Lowest(take, "LeftFoot", time) - floor, -0.01, 0.01);
        Assert.True(take.Place(0.5)["LowerTorso"].Position.Y < take.Place(0)["LowerTorso"].Position.Y - 0.4f);
        Assert.Equal(-90, new BodyAngles(Data.R15).Read("LeftLowerLeg", take.Pose(0.5)["LeftLowerLeg"].Rotation).Bend, 0);
    }

    [PersonFact]
    public void AHoldThatStoodBeforeKeepsItsPlace()
    {
        var floor = Data.R15.LowestPoint(Data.R15.Solve(new Dictionary<string, Xf>()));
        var take = new Animation(1, [Leg(0, 20, -40), Leg(1, 50, -60)], floor, Planted: [new Planted("LeftFoot", 0, 0.5), new Planted("LeftFoot", 0.5, 1, Carries: true)]).Play("T", Data.R15);
        var start = take.Place(0)["LeftFoot"].Position;
        foreach (var time in take.Times(60)) AssertNear(start, take.Place(time)["LeftFoot"].Position, 0.03f, time);
        AssertFlows(take, 0.3f, "takes over");
    }

    [PersonFact]
    public void ThePointCanTakeTheBodyAlongAPath()
    {
        var take = new Animation(1, [Still("LowerTorso")], Reach: [new Reach("RightHand", 0, 1, Path: [[0, 3, 0], [2, 4, 1], [4, 3, 0]], Carries: true)]).Play("T", Data.R15);
        AssertNear(new Vector3(0, 3, 0), Where(take, "RightHand", 0), 0.01f, 0);
        AssertNear(new Vector3(4, 3, 0), Where(take, "RightHand", 1), 0.01f, 1);
        AssertNear(new Vector3(4, 0, 0), take.Place(1)["LowerTorso"].Position - take.Place(0)["LowerTorso"].Position, 0.01f, 1);
    }

    [PersonFact]
    public void AFlightBeginsWhereTheHoldLetsGoAndLandsOnTheNextOne()
    {
        var floor = Data.R15.LowestPoint(Data.R15.Solve(new Dictionary<string, Xf>()));
        var take = new Animation(1.2, [Bend(0, 0), Bend(0.4, 50), Bend(0.8, 0), Bend(1.2, 0)], floor, Flight: [new Flight(0.4, 0.8)],
            Planted: [new Planted("LeftFoot", 0.8, 1.2, [0.5, 6], Carries: true)], Reach: [new Reach("RightHand", 0, 0.4, [0.5, 4, 0], Carries: true)]).Play("T", Data.R15 with { Gravity = 40 });
        foreach (var edge in new[] { 0.4, 0.8 })
            Assert.True(Vector3.Distance(take.Place(edge - 1e-4)["LowerTorso"].Position, take.Place(edge + 1e-4)["LowerTorso"].Position) < 0.02f);
        Assert.InRange(Lowest(take, "LeftFoot", 1) - floor, -0.01, 0.01);
        Assert.InRange(take.Place(1)["LeftFoot"].Position.Z, -6.3f, -5.7f);
        Assert.DoesNotContain(new MotionCheck(take, JointLimits.None).Run(), f => f.Kind == "carry");
    }

    [Fact]
    public void ALoopRunsThroughItsSeam()
    {
        var spider = Invented.Spider();
        var stays = new Animation(1, [Pose(0, 0), Pose(0.5, 50)], Reach: [new Reach("f0", 0.2, 0.8, [2, -1.5, 0.6], Carries: true), new Reach("f1", 0.8, 1.2, [-2, -1.5, 0.6], Carries: true)], Loop: true).Play("T", spider);
        foreach (var joint in spider.Joints)
        {
            var (first, last) = (stays.Place(0)[joint.Part], stays.Place(1)[joint.Part]);
            Assert.True(Vector3.Distance(first.Position, last.Position) < 0.001f, joint.Part);
        }
        AssertFlows(stays, 0.25f + EasedPeak(stays), "stays");

        var walks = new Animation(1, [Pose(0, 25), Pose(0.5, -25)], Reach: [new Reach("f0", 0, 0.5, Carries: true), new Reach("f1", 0.5, 1, Carries: true)], Loop: true).Play("T", spider);
        Assert.True((walks.Place(1)["belly"].Position - walks.Place(0)["belly"].Position).Length() > 0.3f);
        AssertFlows(walks, 0.35f, "walks");
        AssertNear(new Animation(1, [Pose(0, 25), Pose(0.5, -25)], Loop: true).Play("T", spider).Place(0)["belly"].Position, walks.Place(0)["belly"].Position, 0.01f, 0);
        foreach (var time in walks.Times(60).Where(t => t < 0.49)) AssertNear(Where(walks, "f0", 0), Where(walks, "f0", time), 0.03f, time);
    }

    [Fact]
    public void APointFarFromItsPlaceIsReported()
    {
        var take = new Animation(1, [Still("belly")], Reach: [new Reach("f0", 0.5, 1, [6, 3, 0], Carries: true)]).Play("T", Invented.Spider());
        Assert.Contains(new MotionCheck(take, JointLimits.None).Run(), f => f is { Kind: "carry", Level: Level.Problem, Part: "f0" });
        AssertFlows(take, EasedPeak(take), "far");
    }

    [PersonFact]
    public void AHangingBodyIsNotOutOfBalance()
    {
        var floor = Data.R15.LowestPoint(Data.R15.Solve(new Dictionary<string, Xf>()));
        IEnumerable<Finding> Run(bool carries) => new MotionCheck(new Animation(1, [new KeyPose(0, Parts: new Dictionary<string, PartPose> { ["LowerTorso"] = new(50, Move: [0, -0.6, 0]) })], floor,
            Reach: [new Reach("RightHand", 0, 1, Carries: carries)]).Play("T", Data.R15), JointLimits.None).Run();
        Assert.Contains(Run(false), f => f.Kind == "balance");
        Assert.DoesNotContain(Run(true), f => f.Kind == "balance");
    }

    [PersonFact]
    public void AHeldPointThatTurnsDoesNotSlide()
    {
        var floor = Data.R15.LowestPoint(Data.R15.Solve(new Dictionary<string, Xf>()));
        IEnumerable<Finding> Run(bool carries) => new MotionCheck(new Animation(1, [new KeyPose(0, Parts: One("LowerTorso", new PartPose())), new KeyPose(1, Parts: One("LowerTorso", new PartPose(0, 0, 180)))], floor,
            Reach: [new Reach("LeftFoot", 0, 1, Carries: carries)]).Play("T", Data.R15), JointLimits.None).Run();
        Assert.DoesNotContain(Run(true), f => f is { Kind: "slide", Part: "LeftFoot" });
        Assert.Contains(Run(true), f => f is { Kind: "slide", Part: "RightFoot" });
    }

    [PersonFact]
    public void LettingGoWithoutRisingIsExplained()
    {
        var take = new Animation(1, [Bend(0, 0), Bend(1, 0)], -3, Flight: [new Flight(0.4, 0.8)], Reach: [new Reach("RightHand", 0, 0.4, [0, 4, 0], Carries: true)]).Play("T", Data.R15);
        Assert.Contains(new MotionCheck(take, JointLimits.None).Run(), f => f.Kind == "flight" && f.Text.Contains("lets go"));
    }

    [Fact]
    public void AnotherSpeedKeepsTheHolds()
    {
        var spider = Invented.Spider();
        var animation = new Animation(1.4, Turning("belly", 0, 90, 1.4), Reach: [new Reach("f0", 0, 0.7, Carries: true), new Reach("f1", 0.7, 1.4, Carries: true)]);
        var slower = animation.Tune(new Tuning(0, 1.4) { Speed = 0.5 }, spider);
        var (before, after) = (animation.Play("T", spider), slower.Play("T", spider));
        Assert.Equal(2.8, slower.Length, 3);
        foreach (var time in new[] { 0.2, 0.5, 1, 1.4 }) AssertNear(before.Place(time)["belly"].Position, after.Place(time * 2)["belly"].Position, 0.03f, time);
    }

    [PersonFact]
    public void MistakesAreExplained()
    {
        string Problem(Rig body, params Reach[] reaches) => Assert.Throws<ProjectProblem>(() =>
            new Animation(1, [Still(body.Joints[0].Part)], Reach: reaches, Flight: [new Flight(0.5, 0.9)]).Play("T", body)).Message;
        Assert.Contains("not \"on\"", Problem(Data.R15, new Reach("RightHand", 0, 0.4, On: "LeftHand", Carries: true)));
        Assert.Contains("in the air", Problem(Data.R15, new Reach("RightHand", 0, 0.7, Carries: true)));
        var solid = Invented.Spider() with { Parts = new Dictionary<string, Vector3>(Invented.Spider().Parts) { ["root"] = Vector3.One } };
        Assert.Contains("\"carries\" does not work", Problem(solid, new Reach("f0", 0, 0.4, Carries: true)));
    }

    [Fact]
    public void TheFileKeepsWhatCarries()
    {
        var animation = new Animation(1, [Still("LowerTorso")], -3, Planted: [new Planted("LeftFoot", 0, 0.5, Carries: true)], Reach: [new Reach("RightHand", 0.5, 1, Carries: true)]);
        var read = Animation.Parse(animation.Write(), "T");
        Assert.True(read.Planted![0].Carries && read.Reach![0].Carries);
        Assert.DoesNotContain("carries", new Animation(1, [Still("LowerTorso")], -3, Planted: [new Planted("LeftFoot", 0, 0.5)]).Write());
        Assert.True(animation.WithLength(2).Reach![0].Carries);
    }

    private static IEnumerable<(Rig, string, string)> Bodies()
    {
        yield return (Data.R15, "LowerTorso", "RightHand");
        yield return (Data.R15, "LowerTorso", "LeftFoot");
        yield return (Invented.Spider(), "belly", "f3");
        yield return (Invented.Animal(), "barrel", "a4");
        yield return (Invented.Build([("door", "root", Vector3.Zero, Vector3.Zero, new Vector3(3, 6, 0.3f))]) with
        {
            Setup = Setup.None with { Points = [NamedPoint.New("hinge", "door", new Xf(new Vector3(-1.5f, 0, 0), Quaternion.Identity), false)] },
        }, "door", "hinge");
    }

    private static KeyPose[] Turning(string carrier, double from, double to, double length = 1) =>
        [new(0, Parts: One(carrier, new PartPose(from, 0, from))), new(length, Parts: One(carrier, new PartPose(to * 0.4, 0, to)))];

    private static KeyPose Pose(double at, double turn) => new(at, Parts: One("belly", new PartPose(turn * 0.2, 0, turn)));

    private static KeyPose Bend(double at, double bend) => new(at, Parts: One("LowerTorso", new PartPose(bend)));

    private static KeyPose Leg(double at, double hip, double knee) => new(at, Parts: new Dictionary<string, PartPose> { ["LeftUpperLeg"] = new(hip), ["LeftLowerLeg"] = new(knee) });

    private static KeyPose Still(string part) => new(0, Parts: One(part, new PartPose()));

    private static Dictionary<string, PartPose> One(string part, PartPose pose) => new() { [part] = pose };

    private static Vector3 Where(Take take, string name, double time)
    {
        var point = new Anatomy(take.Body).Find(name)!;
        return take.Place(time)[point.Part].Apply(point.Offset.Position);
    }

    private static double Lowest(Take take, string part, double time) =>
        Enumerable.Range(0, 8).Min(i => take.Place(time)[part].Apply(Box.Corner(take.Body.Parts[part], i)).Y);

    private static float EasedPeak(Take take) => (float)take.CarryStarts.Max(s => 1.5 * s.Distance / (s.Seconds * 60)) * 1.02f;

    private static void AssertFlows(Take take, float most, string which)
    {
        var carrier = take.Body.Joints[0].Part;
        var places = take.Times(60).Select(t => take.Place(t)[carrier].Position).ToList();
        for (var i = 1; i < places.Count; i++) Assert.True(Vector3.Distance(places[i - 1], places[i]) < most, $"{which}: {Vector3.Distance(places[i - 1], places[i])} at frame {i}");
    }

    private static void AssertNear(Vector3 wanted, Vector3 found, float close, double time) =>
        Assert.True(Vector3.Distance(wanted, found) < close, $"{found} instead of {wanted} at {time}");
}
