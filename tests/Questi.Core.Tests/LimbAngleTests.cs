using System.Numerics;

namespace Questi.Core.Tests;

public sealed class LimbAngleTests
{
    private static readonly PartAngles[] Mixed = [new(35, 0, 0), new(0, 40, 0), new(0, 0, 55), new(-70, 20, 15), new(100, -30, -80)];

    public static Rig Beast() => Bending(
    [
        ("hips", "root", new(0, 0, 1), new(0, 0, 0.6f), new(0.8f, 0.8f, 0.9f)),
        ("back", "hips", new(0, 0, 0.2f), new(0, 0, -0.4f), new(0.8f, 0.8f, 1.2f)),
        ("neck", "back", new(0, 0.2f, -1), new(0, 0.5f, -1.4f), new(0.3f, 0.8f, 0.9f)),
        ("skull", "neck", new(0, 0.8f, -1.8f), new(0, 0.7f, -2.2f), new(0.3f, 0.3f, 0.8f)),
        ("tail1", "hips", new(0, 0.1f, 1.1f), new(0, -0.1f, 1.35f), new(0.1f, 0.4f, 0.5f)),
        ("tail2", "tail1", new(0, -0.3f, 1.6f), new(0, -0.5f, 1.8f), new(0.1f, 0.4f, 0.4f)),
        ("a1", "back", new(0.2f, 0, -0.9f), new(0.4f, -0.3f, -0.9f), new(0.3f, 0.6f, 0.3f)),
        ("a2", "a1", new(0.5f, -0.6f, -0.9f), new(0.5f, -1.1f, -0.9f), new(0.2f, 1, 0.2f)),
        ("a3", "a2", new(0.5f, -1.6f, -0.9f), new(0.5f, -2.1f, -0.9f), new(0.2f, 1, 0.2f)),
        ("b1", "back", new(-0.2f, 0, -0.9f), new(-0.4f, -0.3f, -0.9f), new(0.3f, 0.6f, 0.3f)),
        ("b2", "b1", new(-0.5f, -0.6f, -0.9f), new(-0.5f, -1.1f, -0.9f), new(0.2f, 1, 0.2f)),
        ("b3", "b2", new(-0.5f, -1.6f, -0.9f), new(-0.5f, -2.1f, -0.9f), new(0.2f, 1, 0.2f)),
    ]);

    private static Rig WideArms() => Bending(
    [
        ("chest", "root", new(0, 0, 0), new(0, 0.5f, 0), new(1, 1, 0.5f)),
        ("face", "chest", new(0, 1, 0), new(0, 1.3f, 0), new(0.5f, 0.6f, 0.5f)),
        ("x1", "chest", new(0.5f, 0.9f, 0), new(1, 0.9f, 0), new(1, 0.2f, 0.2f)),
        ("x2", "x1", new(1.5f, 0.9f, 0), new(2, 0.9f, 0), new(1, 0.2f, 0.2f)),
        ("y1", "chest", new(-0.5f, 0.9f, 0), new(-1, 0.9f, 0), new(1, 0.2f, 0.2f)),
        ("y2", "y1", new(-1.5f, 0.9f, 0), new(-2, 0.9f, 0), new(1, 0.2f, 0.2f)),
    ]);

    private static Rig Bending(List<(string Name, string Parent, Vector3 Pivot, Vector3 Middle, Vector3 Size)> parts) =>
        Invented.Build(parts) with { Skins = [new Skin(new Mesh([], [], [], [], Vector3.One, null, false), parts.Select(p => p.Name).ToList(), [], [], [])] };

    [Fact]
    public void AnArmThatPointsSidewaysGoesForwardUpAndRolls()
    {
        var body = WideArms();
        foreach (var arm in new[] { "x1", "y1" })
        {
            Assert.True(Moved(body, arm, new(30, 0, 0)).Z < -0.4f);
            Assert.True(Moved(body, arm, new(0, 30, 0)).Y > 0.4f);
            Assert.True(Moved(body, arm, new(0, 0, 60)).Length() < 1e-3f);
        }
    }

    [Fact]
    public void BackNeckAndHeadBowTogetherAndTheTailSwingsUnderTheBody()
    {
        var body = Beast();
        foreach (var part in new[] { "hips", "back", "neck", "skull" })
        {
            Assert.True(Moved(body, part, new(30, 0, 0)).Y < -0.2f, part);
            Assert.True(Moved(body, part, new(0, 30, 0)).X < -0.3f, part);
        }
        foreach (var part in new[] { "tail1", "tail2" })
        {
            Assert.True(Moved(body, part, new(30, 0, 0)).Z < -0.2f, part);
            Assert.True(Moved(body, part, new(-30, 0, 0)).Y > 0.2f, part);
            Assert.True(Math.Abs(Moved(body, part, new(0, 30, 0)).X) > 0.4f, part);
        }
    }

    [Fact]
    public void TwistNeverSwingsAPart()
    {
        foreach (var body in new[] { Beast(), WideArms() })
            foreach (var joint in body.Joints) Assert.True(Moved(body, joint.Part, new(0, 0, 70)).Length() < 1e-3f, joint.Part);
    }

    [Fact]
    public void ReadingGivesBackWhatWasWritten()
    {
        foreach (var body in new[] { Beast(), WideArms(), Invented.Spider(), Invented.Animal(), Invented.RobotArm() })
        {
            var angles = new BodyAngles(body);
            foreach (var joint in body.Joints)
                foreach (var wanted in Mixed)
                {
                    var turn = angles.Turn(joint.Part, wanted);
                    Assert.True(new Xf(Vector3.Zero, turn).DegreesTo(new Xf(Vector3.Zero, angles.Turn(joint.Part, angles.Read(joint.Part, turn)))) < 0.1, joint.Part);
                }
        }
    }

    [Fact]
    public void BothSidesMoveAsMirrorImages()
    {
        foreach (var (body, left, right) in new[] { (WideArms(), "y1", "x1"), (Beast(), "b1", "a1"), (Beast(), "b3", "a3") })
            foreach (var wanted in Mixed)
            {
                var (one, other) = (Moved(body, left, wanted), Moved(body, right, wanted));
                Assert.True(Vector3.Distance(one with { X = -one.X }, other) < 1e-3f);
            }
    }

    [Fact]
    public void UprightBlocksKeepTheirAngles()
    {
        foreach (var body in new[] { Invented.Animal(), Invented.RobotArm() }) AssertSameAsBefore(body);
    }

    [PersonFact]
    public void ThePersonOfBlocksKeepsItsAngles()
    {
        foreach (var file in new[] { "r15.json", "r6.json" }) AssertSameAsBefore(Rig.Load(Path.Combine(Data.Folder, "skeletons", file)));
    }

    [Fact]
    public void TheLegOfASpiderLiftsWithSide()
    {
        var body = Invented.Spider();
        foreach (var leg in new[] { "k0", "k1" })
        {
            Assert.True(Moved(body, leg, new(0, 30, 0)).Y > 0.3f);
            Assert.True(Moved(body, leg, new(30, 0, 0)).Z < -0.3f);
        }
    }

    [Fact]
    public void AnOldFileMovesAsBeforeAndCanBeContinued()
    {
        var body = Beast();
        var old = Moving();
        var now = old.AlongLimbs(body);
        Assert.Null(old.Angles);
        Assert.Equal("limb", now.Angles);
        var (before, after) = (old.Play("old", body), now.Play("new", body));
        var plain = new BodyAngles(body with { HasUprightAngles = true });
        Assert.True(new Xf(Vector3.Zero, plain.Turn("skull", new PartAngles(20, 10, 0))).DegreesTo(before.Pose(0.5)["skull"] with { Position = Vector3.Zero }) < 0.1);
        foreach (var time in before.Times(60))
            foreach (var part in new[] { "neck", "skull", "tail1", "a1", "a3" })
                Assert.True(before.Pose(time)[part].DegreesTo(after.Pose(time)[part]) < 3, $"{part} at {time}");
        Assert.Same(now, now.AlongLimbs(body));
    }

    [Fact]
    public void FullTurnsAreKeptWhenAnOldFileIsContinued()
    {
        var old = new Animation(1, [new KeyPose(0, Parts: Of("skull", new PartPose())), new KeyPose(1, Parts: Of("skull", new PartPose(720)))]);
        Assert.Equal(720, Math.Abs(old.AlongLimbs(Beast()).Poses[1].Parts!["skull"].Bend));
    }

    [Fact]
    public void TheMarkIsWrittenReadAndChecked()
    {
        var body = Beast();
        var again = Animation.Parse(Moving().MarkedAlongTheLimb().Write(), "file");
        Assert.Equal("limb", again.Angles);
        Assert.Null(Animation.Parse(Moving().Write(), "file").Angles);
        Assert.Contains("angles", Assert.Throws<ProjectProblem>(() => (Moving() with { Angles = "bones" }).Play("x", body)).Message);
        Assert.Equal("limb", Animation.From(Moving().Play("x", body)).Angles);
    }

    [Fact]
    public void ALegBelowASlantedShoulderFoldsTheWayItIsWritten()
    {
        var body = Beast();
        var parts = new Dictionary<string, PartPose> { ["a2"] = new(8), ["a3"] = new(-12) };
        Animation Lifted(double height) => new(1, [new KeyPose(0, Parts: parts)], Reach: [new Reach("a3", 0, 1, [0.5, height, 0.9])]);
        double Outward(Animation animation)
        {
            var take = animation.Play("x", body);
            var pose = take.Pose(0.5);
            var world = body.Solve(pose);
            Vector3 Pivot(string part) => body.Joints.First(j => j.Part == part) is var joint ? (world[joint.Parent] * joint.C0 * pose.GetValueOrDefault(part, Xf.Identity)).Position : default;
            return Pivot("a3").X - 0.5;
        }

        Assert.True(Math.Abs(Outward(Lifted(-1.6))) > 0.15);
        foreach (var height in new[] { -2.4, -2, -1.6 }) Assert.InRange(Outward(Lifted(height).MarkedAlongTheLimb()), -0.05, 0.05);
    }

    [Fact]
    public void OnlyUnusualDirectionsAreTold()
    {
        Assert.Empty(new BodyAngles(Invented.RobotArm()).InWords());
        Assert.Contains(new BodyAngles(WideArms()).InWords(), l => l.Contains("x1") && l.Contains("bend plus goes forward, side plus up"));
        Assert.Contains(new BodyAngles(Beast()).InWords(), l => l.Contains("skull") && l.Contains("bend plus goes down, side plus left"));
    }

    [Theory]
    [InlineData(1.7, 5.0)]
    [InlineData(155, 5.0)]
    [InlineData(0.06, null)]
    [InlineData(499, null)]
    public void TheSizeSliderHoldsTheBodyAndTheOneBesideIt(double height, double? other)
    {
        var range = SliderRange.Around(height, other);
        foreach (var wanted in other is { } there ? new[] { height, there } : [height])
            Assert.InRange(range.ValueAt(range.PlaceOf(wanted)), wanted * 0.97, wanted * 1.03);
        var steps = Enumerable.Range(0, 101).Select(i => range.ValueAt(i / 100.0)).ToList();
        Assert.True(steps.Zip(steps.Skip(1)).All(s => s.Second >= s.First));
        Assert.All(steps, h => Assert.InRange(h, BodyFit.LeastHeight, BodyFit.MostHeight));
    }

    private static Animation Moving() => new(1,
    [
        new KeyPose(0, Parts: new Dictionary<string, PartPose> { ["neck"] = new(5), ["skull"] = new(), ["tail1"] = new(0, 10), ["a1"] = new(10), ["a3"] = new(-10) }),
        new KeyPose(0.5, Parts: new Dictionary<string, PartPose> { ["neck"] = new(-15), ["skull"] = new(20, 10), ["tail1"] = new(10, -10), ["a1"] = new(-20, 5), ["a3"] = new(-40) }),
        new KeyPose(1, Parts: new Dictionary<string, PartPose> { ["neck"] = new(5), ["skull"] = new(), ["tail1"] = new(0, 10), ["a1"] = new(10), ["a3"] = new(-10) }),
    ]);

    private static Dictionary<string, PartPose> Of(string part, PartPose pose) => new() { [part] = pose };

    private static Vector3 Moved(Rig body, string part, PartAngles angles)
    {
        var limb = new LimbDirections(body, new Anatomy(body)).DirectionOf(part)!.Value;
        return Vector3.Transform(limb, new BodyAngles(body).Turn(part, angles)) - limb;
    }

    private static void AssertSameAsBefore(Rig body)
    {
        var (now, before) = (new BodyAngles(body), new BodyAngles(body with { HasUprightAngles = true }));
        foreach (var joint in body.Joints)
            foreach (var wanted in Mixed) Assert.Equal(before.Turn(joint.Part, wanted), now.Turn(joint.Part, wanted));
    }
}
