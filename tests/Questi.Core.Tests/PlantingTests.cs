using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class PlantingTests
{
    private static readonly Rig Body = Data.R15;
    private const double Floor = -2.9;

    private static readonly KeyPose[] Swaying =
    [
        new(0, Parts: Legs(20, -35, 15, new PartPose(Move: [0, -0.15, 0]))),
        new(0.5, Parts: Legs(35, -20, 0, new PartPose(10, 5, 35, [0.3, -0.4, 0.3]))),
        new(1, Parts: Legs(0, -50, 25, new PartPose(-5, 0, -30, [-0.2, -0.25, -0.2]))),
    ];

    [PersonFact]
    public void ALegComesDownBentBeforeItIsPlanted()
    {
        KeyPose Pose(double at, double up, double knee) => new(at, Parts: new Dictionary<string, PartPose>
        {
            ["LowerTorso"] = new(Move: [0, up, 0]), ["LeftUpperLeg"] = new(knee / 2), ["LeftLowerLeg"] = new(-knee),
        });
        var floor = Data.R15.LowestPoint(Data.R15.Solve(new Dictionary<string, Xf>()));
        var take = new Animation(1, [Pose(0, -0.15, 40), Pose(0.25, 0, 70), Pose(0.5, -0.15, 40), Pose(1, -0.5, 70)], floor, Planted: [new Planted("LeftFoot", 0.5, 1)],
            Flight: [new Flight(0.1, 0.5, 3)]).Play("T", Data.R15);
        var angles = new BodyAngles(Data.R15);
        double Knee(double time) => -angles.Read("LeftLowerLeg", take.Pose(time)["LeftLowerLeg"].Rotation).Bend;
        for (var time = 0.3; time < 0.6; time += 1 / 60.0)
        {
            Assert.InRange(Knee(time), 20, 80);
            Assert.InRange(Math.Abs(Knee(time + 1 / 60.0) - Knee(time)), 0, 12);
        }
        Assert.InRange(take.Missing("LeftFoot", 0.5), 0, 0.02);
    }

    [PersonFact]
    public void APlantedFootStaysFlatWhileTheHipsMove()
    {
        var take = Play([new Planted("LeftFoot", 0, 1)]);
        var first = take.Place(0)["LeftFoot"];
        Assert.Equal(Floor + 0.15, first.Position.Y, 2);
        foreach (var time in take.Times(240))
        {
            var foot = take.Place(time)["LeftFoot"];
            Assert.True((foot.Position - first.Position).Length() < 0.01f, $"{time}: {foot.Position}");
            Assert.True(foot.DegreesTo(first) < 0.5, $"{time}: {foot.DegreesTo(first)} degrees");
            Assert.Equal(1, foot.Turn(Vector3.UnitY).Y, 3);
        }
        var free = Play(null);
        Assert.True((free.Place(0.5)["LeftFoot"].Position - free.Place(0)["LeftFoot"].Position).Length() > 0.3f);
        Assert.Equal(free.Place(0.5)["RightFoot"].Position, take.Place(0.5)["RightFoot"].Position);
        Assert.DoesNotContain(new MotionCheck(take, Library.Load().Limits).Run(), f => f is { Part: "LeftFoot", Kind: "slide" or "reach" or "floor" });
    }

    [PersonFact]
    public void LegsStayConnected()
    {
        var take = Play([new Planted("LeftFoot", 0.2, 0.7)]);
        foreach (var time in take.Times(60))
            foreach (var part in new[] { "LeftUpperLeg", "LeftLowerLeg", "LeftFoot" })
                Assert.True(take.Pose(time)[part].Position.Length() < 1e-4f);
    }

    [PersonFact]
    public void LettingGoAndComingBackIsSmooth()
    {
        foreach (var planted in new Planted[][]
        {
            [new("LeftFoot", 0.3, 0.6)],
            [new("LeftFoot", 0, 0.3), new("LeftFoot", 0.6, 1, [-0.4, 0.5])],
            [new("LeftFoot", 0, 0.4), new("LeftFoot", 0.4, 1, Toes: true)],
            [new("LeftFoot", 0, 0.4), new("LeftFoot", 0.41, 1, Toes: true)],
        })
        {
            var take = Play(planted);
            var times = take.Times(240);
            for (var i = 1; i < times.Count; i++)
                foreach (var part in new[] { "LeftUpperLeg", "LeftLowerLeg", "LeftFoot" })
                {
                    var turned = take.Pose(times[i])[part].DegreesTo(take.Pose(times[i - 1])[part]);
                    Assert.True(turned < 8, $"{string.Join(", ", planted.Select(p => p.From))}: {part} jumps {turned:0.0} at {times[i]:0.000}");
                }
        }
    }

    [PersonFact]
    public void OnTheToesTheHeelLiftsAndTheToesStay()
    {
        KeyPose[] rising = [new(0, Parts: Legs(20, -40, 20, new PartPose())), new(1, Parts: Legs(-20, -20, -20, new PartPose(Move: [0, 0.1, 0.5])))];
        var take = new Animation(1, rising, Floor, Planted: [new Planted("LeftFoot", 0, 1, Toes: true)]).Play("T", Body);
        Vector3 Toes(double time) => take.Place(time)["LeftFoot"].Apply(new Vector3(0, -0.15f, -0.5f));
        foreach (var time in take.Times(60).Where(t => take.Missing("LeftFoot", t) == 0)) Assert.True((Toes(time) - Toes(0)).Length() < 0.05f, $"{time}: {Toes(time)}");
        Assert.True(take.Place(1)["LeftFoot"].Apply(new Vector3(0, -0.15f, 0.5f)).Y > Floor + 0.3);
        Assert.DoesNotContain(new MotionCheck(take, Library.Load().Limits).Run(), f => f is { Part: "LeftFoot", Kind: "slide" });
    }

    [PersonFact]
    public void AFootCanBePutSomewhere()
    {
        var foot = Play([new Planted("LeftFoot", 0.4, 1, [-0.6, 0.4])]).Place(0.8)["LeftFoot"].Position;
        Assert.Equal((-0.6, -0.4), (Math.Round(foot.X, 2), Math.Round(foot.Z, 2)));
    }

    [PersonFact]
    public void ALegThatIsTooShortIsReported()
    {
        KeyPose[] away = [new(0, Parts: Legs(10, -20, 10, new PartPose())), new(1, Parts: Legs(10, -20, 10, new PartPose(Move: [0, 0.3, 1.8])))];
        var take = new Animation(1, away, Floor, Planted: [new Planted("LeftFoot", 0, 1)]).Play("T", Body);
        var finding = Assert.Single(new MotionCheck(take, Library.Load().Limits).Run(), f => f.Kind == "reach");
        Assert.Equal((Level.Problem, "LeftFoot"), (finding.Level, finding.Part));
        Assert.True(take.Pose(1).Values.All(p => float.IsFinite(p.Rotation.W)));
    }

    [PersonFact]
    public void PlantedFeetSurviveTheFileAndAnotherLength()
    {
        var animation = new Animation(1, Swaying, Floor, Planted: [new("LeftFoot", 0, 0.5), new("RightFoot", 0.2, 1, [0.5, -0.25], true)]);
        var read = Animation.Parse(animation.Write(), "test");
        Assert.Equal(animation.Write(), read.Write());
        Assert.Equal([-0.25, true], new object[] { read.Planted![1].Place![1], read.Planted[1].Toes });
        Assert.Equal((0.4, 2), (animation.WithLength(2).Planted![1].From, animation.WithLength(2).Planted![1].To));
    }

    [PersonFact]
    public void MistakesAreExplained()
    {
        string Mistake(double? floor, params Planted[] planted) =>
            Assert.Throws<ProjectProblem>(() => new Animation(1, Swaying, floor, Planted: planted).Play("T", Body)).Message;
        Assert.Contains("needs \"floor\"", Mistake(null, new Planted("LeftFoot", 0, 1)));
        Assert.Contains("works for the ends of limbs: ", Mistake(Floor, new Planted("LeftLowerLeg", 0, 1)));
        Assert.Contains("inside the length", Mistake(Floor, new Planted("LeftFoot", 0.5, 2)));
        Assert.Contains("two numbers", Mistake(Floor, new Planted("LeftFoot", 0, 1, [1])));
        Assert.Contains("planted twice at 0.4", Mistake(Floor, new Planted("LeftFoot", 0, 0.5), new Planted("LeftFoot", 0.4, 1)));
    }

    [BlenderBodyFact]
    public void ItWorksOnTheBlenderBodyToo()
    {
        var take = new Animation(1, Swaying, Floor, Planted: [new Planted("RightFoot", 0, 1)]).Play("T", Rig.Load(Data.BlenderBody));
        foreach (var time in take.Times(60)) Assert.True((take.Place(time)["RightFoot"].Position - take.Place(0)["RightFoot"].Position).Length() < 0.02f);
    }

    private static Take Play(IReadOnlyList<Planted>? planted) => new Animation(1, Swaying, Floor, Planted: planted).Play("Test", Body);

    private static Dictionary<string, PartPose> Legs(double thigh, double knee, double foot, PartPose hips) => new()
    {
        ["LowerTorso"] = hips,
        ["LeftUpperLeg"] = new(thigh, 5), ["LeftLowerLeg"] = new(knee), ["LeftFoot"] = new(foot),
        ["RightUpperLeg"] = new(thigh, 5), ["RightLowerLeg"] = new(knee), ["RightFoot"] = new(foot),
    };
}
