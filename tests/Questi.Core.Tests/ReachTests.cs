using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class ReachTests
{
    private const float Close = 0.01f;

    private static readonly KeyPose[] Leaning =
    [
        new(0, Parts: Arms(new PartPose(), new PartPose(50, 10), new PartPose(60))),
        new(0.5, Parts: Arms(new PartPose(10, 5, 20, [0.1, -0.2, 0.1]), new PartPose(30, 20), new PartPose(80))),
        new(1, Parts: Arms(new PartPose(3, 0, -10, [-0.1, 0, 0.1]), new PartPose(70, 0), new PartPose(20))),
    ];

    private static readonly Reach[] InFront = [new("RightHand", 0, 0.5, [0.1, 0.6, 1.3]), new("RightHand", 0.5, 1, [-0.1, 0.3, 1.2])];

    [PersonFact]
    public void APointStaysWhereItIsWhileTheBodyMoves()
    {
        var take = Play(Data.R15, Leaning, new Reach("RightHand", 0, 1));
        var free = Play(Data.R15, Leaning);
        var start = Where(free, "RightHand", 0);
        Assert.True(Vector3.Distance(Where(free, "RightHand", 0.5), start) > 0.3f);
        foreach (var time in take.Times(240)) AssertNear(start, Where(take, "RightHand", time), time);
        Assert.Equal(free.Place(0.5)["LeftHand"].Position, take.Place(0.5)["LeftHand"].Position);
        Assert.True(free.Pose(0.5)["RightHand"].DegreesTo(take.Pose(0.5)["RightHand"]) < 0.1);
    }

    [PersonFact]
    public void APointReachesAPlaceOnBodiesOfAnyShape()
    {
        foreach (var (body, point, place) in new (Rig, string, double[])[]
        {
            (Data.R15, "LeftHand", [-0.6, 0.9, 1.3]),
            (Invented.Spider(), "f3", [-1.6, -0.6, 0.6]),
            (Invented.Animal(), "a4", [0.5, -1.9, 1.6]),
            (Invented.RobotArm(), "link3", [1.2, 1.6, -0.9]),
        })
        {
            var take = Play(body, Still(body), new Reach(point, 0.3, 0.7, place));
            var goal = new Vector3((float)place[0], (float)place[1], (float)-place[2]);
            foreach (var time in take.Times(120).Where(t => t is >= 0.3 and <= 0.7)) AssertNear(goal, Where(take, point, time), time);
            AssertSmooth(take, 20);
            Assert.DoesNotContain(new MotionCheck(take, JointLimits.None).Run(), f => f.Kind is "reach" or "snap");
        }
    }

    [PersonFact]
    public void AStraightLimbBendsTheWayItsLimitsAllow()
    {
        var body = Library.Load().BodyCalled("R15 blocks");
        double Bend(string end, string middle, double[] place)
        {
            var take = Play(body, Still(body), new Reach(end, 0, 1, place));
            return new BodyAngles(body).Read(middle, take.Pose(0.5)[middle].Rotation).Bend;
        }

        Assert.True(Bend("RightHand", "RightLowerArm", [1.5, 0.2, 0.3]) > 20);
        Assert.True(Bend("RightFoot", "RightLowerLeg", [0.5, -2.2, 0.3]) < -20);
    }

    [PersonFact]
    public void APointFollowsAnotherPointThatIsMovedToo()
    {
        var take = Play(Data.R15, Leaning, new Reach("LeftHand", 0, 1, On: "RightHand"), InFront[0], InFront[1]);
        AssertNear(new Vector3(0.1f, 0.6f, -1.3f), Where(take, "RightHand", 0.4), 0.4);
        foreach (var time in take.Times(120)) AssertNear(Where(take, "RightHand", time), Where(take, "LeftHand", time), time);
        AssertSmooth(take, 12);
        var beside = Play(Data.R15, Leaning, new Reach("LeftHand", 0, 1, [-0.5, 0, 0], "RightHand"), InFront[0], InFront[1]);
        Assert.Equal(0.5, Vector3.Distance(Where(beside, "RightHand", 0.4), Where(beside, "LeftHand", 0.4)), 2);
    }

    [PersonFact]
    public void NamedPointsOfBodyAndObjectsCanBeUsed()
    {
        var setup = Setup.None with { Points = [NamedPoint.New("palm", "RightHand", new Xf(new Vector3(-0.2f, 0, 0), Quaternion.Identity), true)] };
        var bar = new HeldObject("Bar", []) { Setup = Setup.None with { Points = [NamedPoint.New("end", "", new Xf(new Vector3(-0.6f, 0, 0), Quaternion.Identity), false)] } };
        var placed = PlacedObjects.None.Add("Bar", "RightHand", Xf.Identity, 0.5);
        var body = Data.R15 with { Setup = setup };
        body = body with { ObjectPoints = placed.PointsOn(body, _ => bar) };
        var take = Play(body, Leaning, new Reach("Left Palm", 0, 1, On: "end"), InFront[0], InFront[1]);
        foreach (var time in take.Times(60)) AssertNear(take.Place(time)["RightHand"].Apply(new Vector3(-0.3f, 0, 0)), Where(take, "left palm", time), time);
        Assert.Equal(["end on RightHand", "end on LeftHand"], placed.Add("Bar", "LeftHand", Xf.Identity).PointsOn(body, _ => bar).Select(p => p.Name));
    }

    [PersonFact]
    public void TargetsFollowEachOtherWithoutAJump()
    {
        foreach (var reaches in new Reach[][]
        {
            [new("RightHand", 0.2, 0.5, [0.9, 0.8, 1.5]), new("RightHand", 0.5, 0.9, [1.2, 0.3, 1.4])],
            [new("RightHand", 0.2, 0.5, [0.9, 0.8, 1.5]), new("RightHand", 0.5, 0.9)],
            [new("RightHand", 0.1, 0.4, [0.9, 0.8, 1.5]), new("RightLowerArm", 0.6, 0.9, [1.4, 0.3, 1.0])],
            [new("RightHand", 0.4, 0.6, [0.9, 0.8, 1.5], Blend: 0.4)],
        }) AssertSmooth(Play(Data.R15, Leaning, reaches), 12);
        var stays = Play(Data.R15, Leaning, new Reach("RightHand", 0.2, 0.5, [0.9, 0.8, 1.5]), new Reach("RightHand", 0.5, 0.9));
        AssertNear(new Vector3(0.9f, 0.8f, -1.5f), Where(stays, "RightHand", 0.85), 0.85);
    }

    [PersonFact]
    public void TheNumberOfJointsCanBeChosen()
    {
        var free = Play(Data.R15, Leaning);
        var place = new[] { 1.0, 0.2, 1.0 };
        var less = Play(Data.R15, Leaning, new Reach("RightHand", 0, 1, place, Joints: 2));
        Assert.Equal(free.Pose(0.5)["RightUpperArm"], less.Pose(0.5)["RightUpperArm"]);
        Assert.NotEqual(free.Pose(0.5)["RightLowerArm"], less.Pose(0.5)["RightLowerArm"]);
        var more = Play(Data.R15, Leaning, new Reach("RightHand", 0, 1, [0.6, 1.0, 2.2], Joints: 4));
        AssertNear(new Vector3(0.6f, 1.0f, -2.2f), Where(more, "RightHand", 0.5), 0.5);
        Assert.True(more.Pose(0.5)["UpperTorso"].DegreesTo(Xf.Identity) > 3);
    }

    [PersonFact]
    public void ATargetTooFarAwayIsReportedAndTheLimbStretches()
    {
        var take = Play(Data.R15, Leaning, new Reach("RightHand", 0.3, 0.7, [1, 1, 6]));
        var finding = Assert.Single(new MotionCheck(take, JointLimits.None).Run(), f => f.Kind == "reach");
        Assert.Equal((Level.Problem, "RightHand"), (finding.Level, finding.Part));
        Assert.Contains("RightHand misses its target (at 1 1 6)", finding.Text);
        AssertSmooth(take, 25);
        var target = Assert.Single(take.Targets(0.5));
        Assert.True(target.Missing > 2 && Vector3.Distance(target.Place, new Vector3(1, 1, -6)) < Close);
        Assert.Empty(take.Targets(0.1));
    }

    [PersonFact]
    public void AnyEndCanBePlanted()
    {
        foreach (var (body, part, trunk) in new[] { (Invented.Spider(), "f2", "belly"), (Invented.Animal(), "c4", "barrel"), (Data.R15, "LeftHand", "LowerTorso") })
        {
            KeyPose[] sinking =
            [
                new(0, Parts: new Dictionary<string, PartPose> { [trunk] = new() }),
                new(1, Parts: new Dictionary<string, PartPose> { [trunk] = new(4, 3, 10, [0.15, 0.1, 0.1]) }),
            ];
            var floor = (double)Play(body, sinking).Place(0).Min(p => body.Parts.TryGetValue(p.Key, out var size) && p.Key == part ? p.Value.Apply(new Vector3(0, -size.Y / 2, 0)).Y : 99);
            var take = new Animation(1, sinking, floor, Planted: [new Planted(part, 0, 1)]).Play("T", body);
            Vector3 Bottom(double time) => take.Place(time)[part].Apply(new Vector3(0, -body.Parts[part].Y / 2, 0));
            foreach (var time in take.Times(60).Where(t => take.Missing(part, t) == 0)) Assert.True(Vector3.Distance(Bottom(time), Bottom(0)) < 0.04f, $"{part} {time}: {Bottom(time) - Bottom(0)}");
            Assert.DoesNotContain(new MotionCheck(take, JointLimits.None).Run(), f => f.Part == part && f.Kind is "slide" or "reach");
        }
    }

    [PersonFact]
    public void ReachesSurviveTheFileAnotherLengthAndASlowerStretch()
    {
        var animation = new Animation(1, Leaning, Reach: [new("RightHand", 0, 0.5, [0.5, -0.25, 1]), new("LeftHand", 0.2, 1, On: "RightHand", Joints: 2, Blend: 0.3)]);
        var read = Animation.Parse(animation.Write(), "test");
        Assert.Equal(animation.Write(), read.Write());
        Assert.Equal(("RightHand", 2, 0.3), (read.Reach![1].On, read.Reach[1].Joints, read.Reach[1].Blend));
        Assert.Equal((0.4, 2), (animation.WithLength(2).Reach![1].From, animation.WithLength(2).Reach![1].To));
        Assert.Equal(1, animation.Tune(new Tuning(0, 0.5, Speed: 0.5), Data.R15).Reach![0].To, 3);
    }

    [PersonFact]
    public void MistakesAreExplained()
    {
        string Mistake(params Reach[] reaches) => Assert.Throws<ProjectProblem>(() => Play(Data.R15, Leaning, reaches)).Message;
        Assert.Contains("names \"Paw\". There is: LowerTorso", Mistake(new Reach("Paw", 0, 1)));
        Assert.Contains("names \"cup\"", Mistake(new Reach("LeftHand", 0, 1, On: "cup")));
        Assert.Contains("three numbers", Mistake(new Reach("LeftHand", 0, 1, [1, 2])));
        Assert.Contains("inside the length", Mistake(new Reach("LeftHand", 0, 3)));
        Assert.Contains("from 1 to 5", Mistake(new Reach("LeftHand", 0, 1, Joints: 9)));
        Assert.Contains("moves together with it", Mistake(new Reach("LeftHand", 0, 1, On: "LeftLowerArm")));
        Assert.Contains("both move LeftUpperArm at 0.4", Mistake(new Reach("LeftHand", 0, 0.5), new Reach("LeftLowerArm", 0.4, 1)));
        Assert.Contains("Leave 0.1 s", Mistake(new Reach("LeftHand", 0, 0.5), new Reach("LeftLowerArm", 0.5, 1)));
        Assert.Contains("wait for each other", Mistake(new Reach("LeftHand", 0, 1, On: "RightHand"), new Reach("RightHand", 0, 1, On: "LeftHand")));
        Assert.Contains("no joint moves", Mistake(new Reach("HumanoidRootPart", 0, 1)));
    }

    private static Take Play(Rig body, KeyPose[] poses, params Reach[] reaches) => new Animation(1, poses, Reach: reaches).Play("Test", body);

    private static KeyPose[] Still(Rig body) => [new(0, Parts: body.Joints.ToDictionary(j => j.Part, _ => new PartPose()))];

    private static Vector3 Where(Take take, string point, double time)
    {
        var found = new Anatomy(take.Body).Find(point)!;
        return take.Place(time)[found.Part].Apply(found.Offset.Position);
    }

    private static void AssertNear(Vector3 wanted, Vector3 found, double time) =>
        Assert.True(Vector3.Distance(wanted, found) < Close, $"{time:0.000}: {found} instead of {wanted}, {Vector3.Distance(wanted, found):0.000} away");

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

    private static Dictionary<string, PartPose> Arms(PartPose hips, PartPose upper, PartPose lower) => new()
    {
        ["LowerTorso"] = hips,
        ["LeftUpperArm"] = upper, ["LeftLowerArm"] = lower, ["LeftHand"] = new(5),
        ["RightUpperArm"] = upper, ["RightLowerArm"] = lower, ["RightHand"] = new(5),
    };
}
