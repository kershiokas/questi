using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class ZoomTests
{
    private static readonly View Front = View.All.First(v => v.Name == "front");

    [Fact]
    public void ThePictureFollowsTheEndOfAnyLimb()
    {
        var take = new Animation(1, [new KeyPose(0, Parts: Leg(0)), new KeyPose(1, Parts: Leg(60))]).Play("T", Invented.Spider());
        var zoom = Zoom.On(take.Body, ["f3"]);
        var worlds = new[] { 0.0, 0.5, 1 }.Select(take.Place).ToList();
        var camera = zoom.Fit(worlds, 180, 5);
        Assert.True(camera.Distance < Camera.Fit(take.Body.Outline(worlds[0], false).ToList(), 180, 5).Distance / 2);
        foreach (var world in worlds)
        {
            var place = DrawingReader.Project(zoom.At(camera, world), world["f3"].Position);
            Assert.True(place is { } p && p.Length() < 0.5f);
        }

        static Dictionary<string, PartPose> Leg(double side) => new() { ["k3"] = new(Side: side) };
    }

    [Fact]
    public void SmallPartsThatHangOnAPartComeAlongButLongLimbsDoNot()
    {
        var body = WithFingers();
        var world = body.RestOnItsOwn();
        float Lowest(string part) => Zoom.On(body, [part]).Points(world).Min(p => p.Y);
        Assert.Equal(-3.4f, Lowest("palm"), 2);
        Assert.Equal(-1f, Lowest("trunk"), 2);
        Assert.True(Zoom.OnSmall(body, ["palm"]) is not null);
        Assert.Null(Zoom.OnSmall(body, ["trunk"]));
    }

    [Fact]
    public void SeparateSmallPartsAreShownOneByOne()
    {
        var body = WithFingers();
        Assert.Equal([["palm", "finger"]], Zoom.OnEachSmall(body, ["palm", "finger"]).Select(z => z.Names));
        Assert.Equal([["finger"], ["thumb"]], Zoom.OnEachSmall(body, ["finger", "thumb"]).Select(z => z.Names));
        Assert.Empty(Zoom.OnEachSmall(body, ["finger", "trunk"]));
        Assert.Empty(Zoom.OnEachSmall(body, []));
        Assert.Empty(Zoom.OnEachSmall(body, ["gone"]));
    }

    [Fact]
    public void AnObjectCanBeZoomedOn()
    {
        var ball = new Prop("ball", "f3", Vector3.One * 0.4f, new Xf(new Vector3(0, -2, 0), Quaternion.Identity), null, null);
        var body = Invented.Spider() with { Props = [ball] };
        var world = body.RestOnItsOwn();
        var expected = (world["f3"] * ball.Offset).Position;
        Assert.InRange(Vector3.Distance(expected, Zoom.On(body, ["OBJECT ON f3"]).Middle(world)), 0, 0.001);
    }

    [Fact]
    public void AnUnknownPartIsNamedWithThoseThereAre()
    {
        var problem = Assert.Throws<ProjectProblem>(() => Zoom.On(Invented.Spider(), ["hand"]));
        Assert.Contains("\"hand\"", problem.Message);
        Assert.Contains("f3", problem.Message);
    }

    [Fact]
    public void ASideWithSomethingInFrontIsAvoidedAndReported()
    {
        var body = Invented.Build(
        [
            ("wall", "root", Vector3.Zero, Vector3.Zero, new Vector3(4, 4, 0.2f)),
            ("knob", "wall", new Vector3(0, 0, 0.1f), new Vector3(0, 0, 0.3f), new Vector3(0.3f, 0.3f, 0.3f)),
        ]);
        var worlds = new[] { body.RestOnItsOwn() };
        var zoom = Zoom.On(body, ["knob"]);
        Assert.Equal([0], zoom.HardlySeen(worlds, Front));
        Assert.Empty(zoom.HardlySeen(worlds, View.All.First(v => v.Name == "back")));
        Assert.Contains("back", zoom.ClearViews(worlds, 3).Select(v => v.Name));
        Assert.DoesNotContain("front", zoom.ClearViews(worlds, 3).Select(v => v.Name));
        Assert.True(zoom.FitClearly(worlds[0], 180, 5).Forward.Z < 0.5f);
        Assert.Equal(0, zoom.FitClearly(worlds[0], 0, 5).Yaw);
    }

    [Fact]
    public void SomethingLargeRightInFrontOfTheCameraIsNotLeftOut()
    {
        var body = Invented.Build([("floor", "root", Vector3.Zero, Vector3.Zero, new Vector3(40, 1, 40)), ("nut", "floor", new Vector3(0, -2, 0), new Vector3(0, -2, 0), Vector3.One)]);
        var renderer = new Renderer();
        renderer.Draw(new Picture(100, 100), new Camera(20, 30, 1, new Vector3(0, 1, 0)), body, body.RestOnItsOwn(), null);
        Assert.Equal("floor", renderer.PartAt(50, 50));
        Assert.Equal("floor", renderer.PartAt(50, 95));
        Assert.Equal(0, renderer.CountOf(new HashSet<string> { "nut" }));
    }

    [Fact]
    public void ZoomedRowsShowThePartLargerThanTheOthers()
    {
        var take = Take.Empty("T", WithFingers(), 1);
        var picture = Sheet.Draw(take, [0], [Front, Front], 200, highlight: ["palm"], zooms: [null, Zoom.On(take.Body, ["palm"])]);
        int Edges(int row) => Enumerable.Range(0, 200 * 200).Count(i => picture.Pixels[(row * 226 + 24 + i / 200) * picture.Width + i % 200] is var p && (p >> 16 & 255) > 200 && (p & 255) < 90);
        Assert.True(Edges(0) > 0);
        Assert.Equal(0, Edges(1));
        int Palm(Camera camera)
        {
            var renderer = new Renderer();
            renderer.Draw(new Picture(200, 200), camera, take.Body, take.Place(0), null);
            return renderer.CountOf(new HashSet<string> { "palm" });
        }
        Assert.True(Palm(Zoom.On(take.Body, ["palm"]).Fit(take.Place(0), 180, 5)) > 8 * Palm(Camera.Fit(take.Body.Outline(take.Place(0), false).ToList(), 180, 5)));
    }

    [Fact]
    public void ScrollingReachesSmallPartsAndLargeBodies()
    {
        var near = Enumerable.Range(0, 80).Aggregate(Camera.Default, (c, _) => c.Zoom(0.9f, 6));
        Assert.InRange(near.Distance, 0.1f, 0.5f);
        Assert.InRange(Enumerable.Range(0, 80).Aggregate(Camera.Default, (c, _) => c.Zoom(1.1f, 60)).Distance, 300, 400);
        Assert.True((near with { Distance = 0.05f }).Zoom(0.9f, 6).Distance <= 0.05f);
    }

    private static Rig WithFingers() => Invented.Build(
    [
        ("trunk", "root", Vector3.Zero, Vector3.Zero, new Vector3(2, 2, 1)),
        ("arm", "trunk", new Vector3(1.2f, 0.8f, 0), new Vector3(1.2f, -0.9f, 0), new Vector3(0.4f, 3.4f, 0.4f)),
        ("palm", "arm", new Vector3(1.2f, -2.6f, 0), new Vector3(1.2f, -2.8f, 0), new Vector3(0.4f, 0.4f, 0.2f)),
        ("finger", "palm", new Vector3(1.3f, -3, 0), new Vector3(1.3f, -3.2f, 0), new Vector3(0.1f, 0.4f, 0.1f)),
        ("thumb", "palm", new Vector3(1, -2.8f, 0), new Vector3(0.9f, -2.9f, 0), new Vector3(0.1f, 0.2f, 0.1f)),
    ]);
}
