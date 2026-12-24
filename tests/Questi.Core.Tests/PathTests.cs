using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class PathTests
{
    private static readonly double[][] Arc = [[0.6, 0.2, 1.3], [1.4, 1, 1], [0.8, 1.7, 0.9]];

    [PersonFact]
    public void APointPassesAllPlacesOfItsPath()
    {
        var take = Play(Data.R15, new Reach("RightHand", 0.2, 0.8, Path: Arc));
        AssertAt(take, "RightHand", 0.2, Arc[0]);
        AssertAt(take, "RightHand", 0.8, Arc[2]);
        var closest = Enumerable.Range(0, 601).Min(i => Vector3.Distance(Where(take, "RightHand", 0.2 + i * 0.001), Place(Arc[1])));
        Assert.True(closest < 0.02f, $"{closest} away");
        var target = Assert.Single(take.Targets(0.5));
        Assert.True(target.Missing < 0.01 && target.Path!.Count > 10);
        Assert.Null(Assert.Single(Play(Data.R15, new Reach("RightHand", 0, 1, [0.8, 1, 1])).Targets(0.5)).Path);
    }

    [Fact]
    public void TheSpeedAlongThePathIsEvenOrAsWanted()
    {
        double[][] line = [[0, 0, 0], [1, 0, 0], [4, 0, 0]];
        float At(Ease ease, double time, double[][]? path = null) => new PlacePath(path ?? line, 1, 2, ease).At(time).X;
        Assert.Equal([1f, 2f, 3f], new[] { 1.25, 1.5, 1.75 }.Select(t => MathF.Round(At(Ease.Linear, t), 3)));
        Assert.Equal(1, At(Ease.Accelerate, 1.5), 3);
        Assert.Equal(3, At(Ease.Decelerate, 1.5), 3);
        Assert.Equal(2, At(Ease.Smooth, 1.5), 3);
        Assert.Equal((0f, 4f), (At(Ease.Smooth, 0), At(Ease.Smooth, 9)));
        Assert.Equal(1, At(Ease.Smooth, 1.8, [[0, 0, 0], [1, 0, 0, 1.8], [4, 0, 0]]), 3);
    }

    [Fact]
    public void AClosedPathRunsThroughItsStartWithoutACorner()
    {
        double[][] loop = [[1, 0, 0], [0, 1, 0], [-1, 0, 0], [0, -1, 0], [1, 0, 0]];
        var path = new PlacePath(loop, 0, 1, Ease.Linear);
        var (away, back) = (Vector3.Normalize(path.At(0.002) - path.At(0)), Vector3.Normalize(path.At(1) - path.At(0.998)));
        Assert.True(Vector3.Dot(away, back) > 0.995f);
        Assert.All(Enumerable.Range(0, 100), i => Assert.InRange(path.At(i / 100.0).Length(), 0.88f, 1.01f));
        Assert.InRange(path.Length, 5.8, 6.3);
    }

    [PersonFact]
    public void APathCanMoveAlongWithAnotherPart()
    {
        var take = Play(Data.R15, new Reach("RightHand", 0, 1, Path: [[0.4, 0.4, 1.4], [0.2, 0.8, 1.4]]), new Reach("LeftHand", 0, 1, On: "RightHand", Path: [[-0.3, 0, 0], [-0.3, 0, 0.3]]));
        foreach (var (time, forward) in new[] { (0.0, 0f), (0.5, 0.15f), (1.0, 0.3f) })
        {
            var wanted = new Anatomy(take.Body).Find("RightHand")!.Offset.Position + new Vector3(-0.3f, 0, -forward);
            Assert.True(Vector3.Distance(take.Place(time)["RightHand"].Apply(wanted), Where(take, "LeftHand", time)) < 0.02f, $"{take.Missing("LeftHand", time)} away at {time}");
        }
    }

    [Fact]
    public void PathsWorkOnOtherBodiesAndFollowEachOther()
    {
        var spider = Play(Invented.Spider(), new Reach("f3", 0, 0.5, Path: [[-1.6, -0.6, 0.6], [-1.8, 0, 0.7], [-1.6, -0.6, 0.9]]), new Reach("f3", 0.5, 1));
        AssertAt(spider, "f3", 0.5, [-1.6, -0.6, 0.9]);
        AssertAt(spider, "f3", 0.9, [-1.6, -0.6, 0.9]);
        for (var frame = 1; frame <= 60; frame++)
            Assert.True(Vector3.Distance(Where(spider, "f3", frame / 60.0), Where(spider, "f3", (frame - 1) / 60.0)) < 0.15f, $"jumps at frame {frame}");
    }

    [PersonFact]
    public void PathsSurviveTheFileAndAnotherLength()
    {
        var animation = new Animation(1, Leaning, Reach: [new Reach("RightHand", 0.2, 0.8, Path: [Arc[0], [1.4, 1, 1, 0.4], Arc[2]], Ease: Ease.Linear)]);
        var read = Animation.Parse(animation.Write(), "test");
        Assert.Equal(animation.Write(), read.Write());
        Assert.Equal((0.4, Ease.Linear), (read.Reach![0].Path![1][3], read.Reach[0].Ease));
        Assert.Equal(0.8, animation.WithLength(2).Reach![0].Path![1][3], 4);
        Assert.Equal(0.8, animation.Tune(new Tuning(0, 1, Speed: 0.5), Data.R15).Reach![0].Path![1][3], 4);
        Assert.Equal(0.4, animation.Reach![0].Path![1][3]);
    }

    [PersonFact]
    public void MistakesAreExplained()
    {
        string Mistake(Reach reach) => Assert.Throws<ProjectProblem>(() => Play(Data.R15, reach)).Message;
        Assert.Contains("from 2 to 60 places", Mistake(new("RightHand", 0, 1, Path: [[1, 1, 1]])));
        Assert.Contains("only one of \"place\" and \"path\"", Mistake(new("RightHand", 0, 1, [1, 1, 1], Path: Arc)));
        Assert.Contains("three numbers", Mistake(new("RightHand", 0, 1, Path: [[1, 1], [1, 2]])));
        Assert.Contains("have no time", Mistake(new("RightHand", 0, 1, Path: [[1, 1, 1, 0], [1, 2, 1]])));
        Assert.Contains("in order", Mistake(new("RightHand", 0, 0.5, Path: [[1, 1, 1], [1, 2, 1, 0.7], [1, 1, 0]])));
        Assert.Contains("not both", Mistake(new("RightHand", 0, 1, Path: [[1, 1, 1], [1, 2, 1, 0.5], [1, 1, 0]], Ease: Ease.Accelerate)));
        Assert.Contains("in a row are the same", Mistake(new("RightHand", 0, 1, Path: [[1, 1, 1], [1, 1, 1], [1, 2, 0]])));
        Assert.Contains("needs a \"path\"", Mistake(new("RightHand", 0, 1, [1, 1, 1], Ease: Ease.Linear)));
    }

    private static readonly KeyPose[] Leaning = [new(0, Parts: new Dictionary<string, PartPose> { ["RightLowerArm"] = new(40), ["LeftLowerArm"] = new(60) })];

    private static Take Play(Rig body, params Reach[] reaches) => new Animation(1,
        body.Joints.Any(j => j.Part == "RightHand") ? Leaning : [new(0, Parts: new Dictionary<string, PartPose> { [body.Joints[0].Part] = new() })], Reach: reaches).Play("Test", body);

    private static Vector3 Place(double[] p) => new((float)p[0], (float)p[1], (float)-p[2]);

    private static Vector3 Where(Take take, string point, double time)
    {
        var found = new Anatomy(take.Body).Find(point)!;
        return take.Place(time)[found.Part].Apply(found.Offset.Position);
    }

    private static void AssertAt(Take take, string point, double time, double[] place) =>
        Assert.True(Vector3.Distance(Where(take, point, time), Place(place)) < 0.02f, $"{Where(take, point, time)} instead of {Place(place)} at {time}");
}
