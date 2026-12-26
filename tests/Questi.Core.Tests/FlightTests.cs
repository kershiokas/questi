using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class FlightTests
{
    [PersonFact]
    public void TheMiddleOfWeightFollowsGravityWhateverTheLimbsDo()
    {
        foreach (var (body, carrier, limb) in new[] { (Data.R15, "LowerTorso", "LeftUpperLeg"), (Invented.Spider(), "belly", "k0"), (Ball(), "ball", "ball") })
        {
            var take = Jump(body, carrier, limb, [2, 1, 3]).Play("T", body with { Gravity = 80 });
            var (start, end) = (Middle(take, 0.3), Middle(take, 0.8));
            foreach (var time in Enumerable.Range(0, 21).Select(i => 0.3 + i * 0.025))
            {
                var passed = time - 0.3;
                var wanted = Vector3.Lerp(start, end, (float)(passed / 0.5)) + Vector3.UnitY * (float)(40 * passed * (0.5 - passed));
                Assert.True(Vector3.Distance(wanted, Middle(take, time)) < 0.002f, $"{body.Name} at {time}: {Middle(take, time)} instead of {wanted}");
            }
            Assert.Equal(2.5, Assert.Single(take.Flights).Height, 6);
            foreach (var edge in new[] { 0.3, 0.8 }) Assert.True(Vector3.Distance(Middle(take, edge - 1e-5), Middle(take, edge + 1e-5)) < 0.01f);
        }
    }

    [Fact]
    public void ACarrierThatIsTurnedInItselfRisesStraightUp()
    {
        var ball = Ball();
        var turned = ball with { Joints = [ball.Joints[0] with { C0 = new Xf(Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitX, 1.2f)) }] };
        var take = new Animation(1, [Still("ball")], Flight: [new Flight(0, 1)]).Play("T", turned with { Gravity = 8 });
        Assert.True(Vector3.Distance(new Vector3(0, 1, 0), Middle(take, 0.5)) < 0.001f);
    }

    [PersonFact]
    public void AnotherLengthKeepsTheHeight()
    {
        var animation = Jump(Data.R15, "LowerTorso", "LeftUpperLeg", [0, 0, 0]);
        var body = Data.R15 with { Gravity = 80 };
        var longer = animation.WithLength(2.4, 80);
        Assert.Equal((0.6, 1.6, 2.5), (longer.Flight![0].From, longer.Flight[0].To, longer.Flight[0].Height));
        Assert.Equal(2.5, longer.Play("T", body).Flights[0].Height, 3);
        Assert.Equal(2.5, animation.Tune(new Tuning(0, 1.2, Speed: 0.5), body).Play("T", body).Flights[0].Height, 3);
        Assert.Null(animation.Tune(new Tuning(0.9, 1.2, Speed: 0.5), body).Flight![0].Height);
        Assert.Equal(longer.Write(), Animation.Parse(longer.Write(), "test").Write());
    }

    [PersonFact]
    public void MistakesAreExplained()
    {
        string Mistake(Flight[] flights, params Planted[] planted) => Assert.Throws<ProjectProblem>(() =>
            new Animation(1, [Still("LowerTorso")], -3, Planted: planted, Flight: flights).Play("T", Data.R15)).Message;
        Assert.Contains("inside the length", Mistake([new Flight(0.5, 1.5)]));
        Assert.Contains("at least 0.05 s", Mistake([new Flight(0.5, 0.51)]));
        Assert.Contains("before the one before it has landed", Mistake([new Flight(0, 0.5), new Flight(0.4, 0.8)]));
        Assert.Contains("\"height\" must be above 0", Mistake([new Flight(0, 0.5, 0)]));
        Assert.Contains("LeftFoot is planted from 0 to 0.5, but the body is in the air from 0.4 to 0.8", Mistake([new Flight(0.4, 0.8)], new Planted("LeftFoot", 0, 0.5)));
        new Animation(1, [Still("LowerTorso")], -3, Planted: [new("LeftFoot", 0, 0.4), new("LeftFoot", 0.8, 1)], Flight: [new Flight(0.4, 0.8)]).Play("T", Data.R15);
    }

    [PersonFact]
    public void AJumpWithoutAPushOrASoftLandingIsReported()
    {
        IReadOnlyList<Finding> Check(params KeyPose[] poses) =>
            new MotionCheck(new Animation(1, poses, -3, Flight: [new Flight(0.3, 0.6)]).Play("T", Data.R15 with { Gravity = 80 })).Run().Where(f => f.Kind == "flight").ToList();
        Assert.Equal(2, Check(Still("LowerTorso")).Count);
        Assert.Empty(Check(Low(0, 0), Low(0.15, -0.6), Low(0.3, 0, Ease.Accelerate), Low(0.6, 0), Low(0.75, -0.6, Ease.Decelerate), Low(1, 0)));
    }

    [PersonFact]
    public void ABodyThatWouldTipOverIsReported()
    {
        IReadOnlyList<Finding> Check(Rig body, string part, double bend, double forward = 0, params string[] feet) => new MotionCheck(
            new Animation(1, [new KeyPose(0, Parts: new Dictionary<string, PartPose> { [part] = new(bend, Move: [0, -0.3 * forward, forward]) })], body.LowestPoint(body.Solve(new Dictionary<string, Xf>())),
                Planted: feet.Select(f => new Planted(f, 0, 1, Place: Under(body, f))).ToList()).Play("T", body)).Run().Where(f => f.Kind == "balance").ToList();
        double[] Under(Rig body, string foot) => body.Solve(new Dictionary<string, Xf>())[foot].Position is var at ? [at.X, -at.Z] : [];
        Assert.Empty(Check(Data.R15, "UpperTorso", 40));
        Assert.Empty(Check(Data.R15, "LowerTorso", 0, 0.3, "LeftFoot", "RightFoot"));
        Assert.InRange(Assert.Single(Check(Data.R15, "LowerTorso", 0, 1, "LeftFoot", "RightFoot")).Amount, 0.3, 0.6);
        Assert.Empty(Check(Invented.Spider(), "k0", 10));
        Assert.Empty(Check(Invented.RobotArm(), "link0", 40));
        Assert.Empty(Check(Ball(), "ball", 30));
    }

    [PersonFact]
    public void GravityBelongsToTheProject()
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var project = Project.Create(folder, new ProjectDescription("P", ""));
            Assert.DoesNotContain("ravity", File.ReadAllText(Path.Combine(folder, "project.json")));
            Assert.Equal(196.2, project.Gravity);
            var changed = project.WithUnits(new Units(null, 1, 40));
            Assert.Equal((40, 40), (changed.Gravity, Project.Open(folder).Gravity));
            Assert.Throws<ProjectProblem>(() => Units.Custom(1, -3));
            Assert.Null(project.Units);
            var library = Library.Load();
            var move = changed.AddMove(new MoveDescription("Hop", "", null, "R15 blocks"));
            Assert.Equal(40, move.Play(library).Body.Gravity);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static Animation Jump(Rig body, string carrier, string limb, double[] landing) => new(1.2,
    [
        new(0, Parts: new Dictionary<string, PartPose> { [carrier] = new() }),
        new(0.3, Parts: new Dictionary<string, PartPose> { [carrier] = new(10), [limb] = carrier == limb ? new(10) : new() }),
        new(0.55, Parts: new Dictionary<string, PartPose> { [carrier] = new(200), [limb] = carrier == limb ? new(200) : new(90) }),
        new(0.8, Parts: carrier == limb ? new Dictionary<string, PartPose> { [carrier] = new(360, Move: landing) }
            : new Dictionary<string, PartPose> { [carrier] = new(360, Move: landing), [limb] = new() }),
    ], Flight: [new Flight(0.3, 0.8)]);

    private static KeyPose Still(string part) => new(0, Parts: new Dictionary<string, PartPose> { [part] = new() });

    private static KeyPose Low(double at, double height, Ease ease = Ease.Smooth) =>
        new(at, Ease: ease, Parts: new Dictionary<string, PartPose> { ["LowerTorso"] = new(Move: [0, height, 0]) });

    private static Rig Ball() => Invented.Build([("ball", "root", Vector3.Zero, Vector3.Zero, Vector3.One)]);

    private static Vector3 Middle(Take take, double time) => take.Body.MiddleOfWeight(take.Place(time));
}
