using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public class PartShapeTests
{
    [Fact]
    public void RoundPartsOnlyMeetWhereTheirSurfacesDo()
    {
        var shapes = PartShape.Of(Balls(new Vector3(5, 0, 0)));
        var (a, b) = (shapes["a"], shapes["b"]);
        var corner = Vector3.Normalize(Vector3.One);
        Assert.True(Box.Overlap(Xf.Identity, a.Size, At(corner * 2.2f), b.Size) > 0.5f);
        Assert.Equal(0, PartShape.Overlap(Xf.Identity, a, At(corner * 2.2f), b));
        Assert.InRange(PartShape.Overlap(Xf.Identity, a, At(corner * 1.5f), b), 0.4f, 0.55f);
        Assert.InRange(PartShape.Overlap(Xf.Identity, a, At(new Vector3(1.5f, 0, 0)), b), 0.4f, 0.55f);
    }

    [Fact]
    public void BoxesGiveTheSameAsBefore()
    {
        var size = new Vector3(1, 2, 0.5f);
        var shape = PartShape.OfBox(size);
        foreach (var turn in new[] { 0f, 20, 45, 80 })
        {
            var there = Xf.FromRotationVector(new Vector3(turn, turn / 2, 0), new Vector3(0.4f, 0.9f, 0.1f));
            Assert.Equal(Box.Overlap(Xf.Identity, size, there, size), PartShape.Overlap(Xf.Identity, shape, there, shape), 2);
        }
    }

    [Fact]
    public void TheCheckFindsRoundPartsThatMeetAndLeavesOutThoseThatPass()
    {
        IEnumerable<Finding> Run(Vector3 end)
        {
            var body = Balls(new Vector3(5, 0, 0));
            var from = new Vector3(5, 0, 0);
            return new MotionCheck(new Take("T", body, 1, null, [], t => new Dictionary<string, Xf> { ["b"] = At((end - from) * (float)t) })).Run().Where(f => f.Kind == "through");
        }
        var corner = Vector3.Normalize(Vector3.One);
        Assert.Empty(Run(corner * 2.1f));
        Assert.Single(Run(corner * 1.2f));
    }

    [PersonFact]
    public void FeetOnTheSpotShareOneLine()
    {
        var body = Data.R15;
        var floor = body.LowestPoint(body.Solve(new Dictionary<string, Xf>()));
        IReadOnlyDictionary<string, Xf> Sway(double t) => new Dictionary<string, Xf> { ["LowerTorso"] = At(new Vector3(MathF.Sin((float)t * MathF.Tau) * 0.5f, 0, 0)) };
        List<Finding> Slides(bool loops) => new MotionCheck(new Take("T", body, 1, floor, [], Sway) { Loops = loops }).Run().Where(f => f.Kind == "slide").ToList();
        Assert.Equal(2, Slides(false).Count);
        var line = Assert.Single(Slides(true));
        Assert.Contains("LeftFoot", line.Text);
        Assert.Contains("RightFoot", line.Text);
        Assert.Contains("on the spot", line.Text);
    }

    private static Xf At(Vector3 place) => new(place, Quaternion.Identity);

    private static Rig Balls(Vector3 apart)
    {
        var points = Enumerable.Range(0, 400).Select(i =>
        {
            var up = 1 - 2 * (i + 0.5f) / 400;
            var around = i * MathF.PI * (3 - MathF.Sqrt(5));
            return new Vector3(MathF.Cos(around) * MathF.Sqrt(1 - up * up), up, MathF.Sin(around) * MathF.Sqrt(1 - up * up));
        }).ToArray();
        IReadOnlyList<Mesh> ball = [new Mesh(points, points, new Vector2[points.Length], [0, 1, 2], Vector3.One, null, false)];
        return new Rig
        {
            Name = "Balls",
            Root = "Root",
            Joints = [new Joint("a", "Root", "a", Xf.Identity, Xf.Identity), new Joint("post", "Root", "post", Xf.Identity, Xf.Identity), new Joint("b", "post", "b", At(apart), Xf.Identity)],
            Parts = new Dictionary<string, Vector3> { ["a"] = new(2), ["b"] = new(2) },
            Meshes = new Dictionary<string, IReadOnlyList<Mesh>> { ["a"] = ball, ["b"] = ball },
        };
    }
}
