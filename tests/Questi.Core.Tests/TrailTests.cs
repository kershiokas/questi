using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class TrailTests
{
    [PersonFact]
    public void TheTwoEndsThatTravelFurthestAreFollowed()
    {
        var take = Swing(Data.R15);
        var trails = Trail.OfFurthest(take, 0, 1);
        Assert.Equal(["RightHand", "LeftFoot"], trails.Select(t => t.Name));
        Assert.Equal(61, trails[0].Dots.Count);
        Assert.Equal(1, trails[0].FramesPerDot);
        Assert.NotEqual(trails[0].Color, trails[1].Color);
        Assert.Empty(Trail.OfFurthest(Take.Empty("T", Data.R15, 1), 0, 1));
    }

    [PersonFact]
    public void WideGapsAreFast()
    {
        var take = new Animation(1, [Pose(0, 0), Pose(0.8, 20), Pose(1, 110)]).Play("T", Data.R15);
        var dots = Trail.Of(take, 0, 1, ["RightHand"])[0];
        double Gap(int i) => Vector3.Distance(dots.Dots[i].Place, dots.Dots[i + 1].Place);
        Assert.True(Gap(53) > 5 * Gap(20));
        Assert.InRange(dots.Fastest.At, 0.8, 1);

        static KeyPose Pose(double at, double bend) => new(at, Parts: new Dictionary<string, PartPose> { ["RightUpperArm"] = new(bend) });
    }

    [PersonFact]
    public void AnObjectIsFollowedInsteadOfTheLimbThatHoldsIt()
    {
        var ball = new Prop("ball", "RightHand", Vector3.One, new Xf(new Vector3(0, -3, 0), Quaternion.Identity), null, null);
        var body = Data.R15 with { Props = [ball] };
        Assert.Equal(["object on RightHand", "LeftFoot"], Trail.OfFurthest(Swing(body), 0, 1).Select(t => t.Name));
        var place = Swing(body).Place(0.5)["RightHand"].Apply(new Vector3(0, -3, 0));
        Assert.InRange(Vector3.Distance(place, Trail.Of(Swing(body), 0, 1, ["object on righthand"])[0].Dots[30].Place), 0, 0.001);
    }

    [Fact]
    public void AnyBodyAndLongMovesWork()
    {
        var take = new Animation(20, [new KeyPose(0, Parts: Leg(0)), new KeyPose(20, Parts: Leg(30))]).Play("T", Invented.Spider());
        var trail = Assert.Single(Trail.OfFurthest(take, 0, 20));
        Assert.Equal("f3", trail.Name);
        Assert.InRange(trail.Dots.Count, 100, 200);
        Assert.Equal(20, trail.Dots[^1].Time);
        Assert.Contains("There is: ", Assert.Throws<ProjectProblem>(() => Trail.Of(take, 0, 20, ["hand"])).Message);

        static Dictionary<string, PartPose> Leg(double side) => new() { ["k3"] = new(Side: side) };
    }

    [PersonFact]
    public void DotsAreDrawnOnTopOfTheBody()
    {
        var take = Swing(Data.R15);
        var trails = Trail.Of(take, 0, 1, ["RightHand"]);
        int Yellow(IReadOnlyList<Trail>? shown) => Sheet.Draw(take, [0, 1], [View.All.First(v => v.Name == "left")], 200, trails: shown).Pixels.Count(p => (p >> 16 & 255) > 200 && (p >> 8 & 255) is > 160 and < 230 && (p & 255) < 110);
        Assert.Equal(0, Yellow(null));
        Assert.True(Yellow(trails) > 60);
    }

    private static Take Swing(Rig body) => new Animation(1,
    [
        new KeyPose(0, Parts: new Dictionary<string, PartPose> { ["RightUpperArm"] = new(0), ["LeftUpperLeg"] = new(0) }),
        new KeyPose(1, Parts: new Dictionary<string, PartPose> { ["RightUpperArm"] = new(120), ["LeftUpperLeg"] = new(40) }),
    ]).Play("T", body);
}
