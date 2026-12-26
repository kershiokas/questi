using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class ThrowingTests
{
    private const string Ball = "Ball";
    private const string Axe = "Axe";

    [PersonFact]
    public void AThrownObjectFollowsGravityIntoTheOtherHand()
    {
        foreach (var (rig, from, to) in new[] { (Data.R15, "RightHand", "LeftHand"), (Invented.Spider(), "f0", "f1") })
        {
            var take = Moving(rig, [new ObjectHold(Ball, 0.3, Flight: true), new ObjectHold(Ball, 0.7, to)]).Play("T", With(rig, from, Round));
            Same(take.Place(0.3)[from] * Grip, Object(take, Ball, 0.3));
            Same(take.Place(0.7)[to] * new Anatomy(rig).Mirrored(from, Grip), Object(take, Ball, 0.7));
            var middles = Enumerable.Range(0, 5).Select(i => Object(take, Ball, 0.32 + i * 0.08).Position).ToList();
            foreach (var bend in Enumerable.Range(0, 3).Select(i => (middles[i] - 2 * middles[i + 1] + middles[i + 2]) / (0.08f * 0.08f)))
                Assert.True(Vector3.Distance(new Vector3(0, -196.2f, 0), bend) < 0.5f, $"{bend}");
            Assert.Null(take.ObjectTracks[0].HolderAt(0.5));
        }
    }

    [PersonFact]
    public void NothingJumpsBetweenFrames()
    {
        var take = Moving(Data.R15, [new ObjectHold(Axe, 0.3, Flight: true, Turns: 1), new ObjectHold(Axe, 0.7, "LeftHand")]).Play("T", With(Data.R15, "RightHand", Long));
        var times = Enumerable.Range(0, 1001).Select(i => i / 1000.0).ToList();
        foreach (var (before, now) in times.Zip(times.Skip(1)))
        {
            var (a, b) = (Object(take, Axe, before), Object(take, Axe, now));
            Assert.True(Vector3.Distance(a.Position, b.Position) < 0.12f && a.DegreesTo(b) < 3, $"{now}: {a} then {b}");
        }
    }

    [PersonFact]
    public void ASpinningObjectTurnsAroundItsMiddle()
    {
        var take = Moving(Data.R15, [new ObjectHold(Axe, 0.3, Flight: true, Turns: 2), new ObjectHold(Axe, 0.7, Place: [1, -2, 8], Way: [0, 0, 1])]).Play("T", With(Data.R15, "RightHand", Long));
        var flight = Assert.Single(take.ObjectTracks[0].Flights());
        foreach (var time in new[] { 0.35, 0.45, 0.6 }) Assert.True(Vector3.Distance(flight.Arc.At(time), Object(take, Axe, time).Apply(new Vector3(0, 0, -0.8f))) < 0.002f);
        Assert.True(Vector3.Distance(new Vector3(1, -2, -8), Object(take, Axe, 0.9).Position) < 0.002f);
        Assert.True(Vector3.Distance(-Vector3.UnitZ, Object(take, Axe, 0.9).Turn(-Vector3.UnitZ)) < 0.002f);
        Assert.True(Vector3.Dot(flight.Axis, -Vector3.UnitX) > 0.9f);
        var turned = Enumerable.Range(0, 400).Sum(i => Object(take, Axe, 0.3 + i / 1000.0).DegreesTo(Object(take, Axe, 0.3 + (i + 1) / 1000.0)));
        Assert.InRange(turned, 540, 900);
    }

    [PersonFact]
    public void AnAxisAndPartOfATurnAreKept()
    {
        var take = Moving(Data.R15, [new ObjectHold(Axe, 0.3, Flight: true, Turns: 0.25, Axis: [0, 1, 0]), new ObjectHold(Axe, 0.7, Place: [1, -2, 8])]).Play("T", With(Data.R15, "RightHand", Long));
        Assert.InRange(Object(take, Axe, 0.3).DegreesTo(Object(take, Axe, 0.7)), 89, 91);
        Assert.True(Vector3.Distance(new Vector3(1, -2, -8), Object(take, Axe, 0.7).Position) < 0.002f);
    }

    [PersonFact]
    public void AnObjectThatNobodyCatchesFliesOnAndStopsOnTheFloor()
    {
        var free = Swinging([new ObjectHold(Ball, 0.3, Flight: true)]);
        var take = free.Play("T", With(Data.R15, "RightHand", Round));
        var flight = Assert.Single(take.ObjectTracks[0].Flights());
        Assert.True(flight is { IsFree: true, HitsTheFloor: true });
        Assert.InRange(flight.To, 0.35, 1.4);
        Assert.InRange(take.ObjectTracks[0].Shape.LowestAt(Object(take, Ball, 1.5)), -3.01f, -2.99f);
        Same(Object(take, Ball, flight.To), Object(take, Ball, 1.5));
        var (before, after) = ((Object(take, Ball, 0.3).Position - Object(take, Ball, 0.295).Position) / 0.005f, (Object(take, Ball, 0.305).Position - Object(take, Ball, 0.3).Position) / 0.005f);
        Assert.True(Vector3.Distance(before, after) < before.Length() * 0.2f, $"{before} then {after}");
        var endless = (free with { Floor = null }).Play("T", With(Data.R15, "RightHand", Round)).ObjectTracks[0].Flights()[0];
        Assert.True(endless is { HitsTheFloor: false, To: 1.5 });
    }

    [PersonFact]
    public void AnObjectFliesInFromAPlaceAndIsHitAway()
    {
        var take = Moving(Data.R15, [new ObjectHold(Ball, 0, Flight: true, Place: [0, 1, 15]), new ObjectHold(Ball, 0.4, Flight: true, Place: [0, 0, 2], Height: 1), new ObjectHold(Ball, 0.8, Place: [3, -2, 20])]).Play("T", With(Data.R15, "RightHand", Round));
        foreach (var (time, place) in new[] { (0.0, new Vector3(0, 1, -15)), (0.4, new Vector3(0, 0, -2)), (0.8, new Vector3(3, -2, -20)), (1.0, new Vector3(3, -2, -20)) })
            Assert.True(Vector3.Distance(place, Object(take, Ball, time).Position) < 0.002f, $"{time}: {Object(take, Ball, time)}");
        Assert.InRange(Object(take, Ball, 0.6).Position.Y, -0.001f, 0.001f);
    }

    [PersonFact]
    public void ALimbWithoutAGripCatchesAtItsEnd()
    {
        foreach (var part in new[] { "Head", "LeftFoot" })
        {
            var take = Moving(Data.R15, [new ObjectHold(Ball, 0.3, Flight: true), new ObjectHold(Ball, 0.7, part)]).Play("T", With(Data.R15, "RightHand", Round));
            var limb = take.Place(0.7)[part];
            var end = limb.Apply(new Anatomy(Data.R15).Find(part)!.Offset.Position);
            Assert.InRange(Vector3.Distance(end, Object(take, Ball, 0.7).Position), 0.49f, 0.88f);
            Assert.True(Vector3.Distance(limb.Position, Object(take, Ball, 0.7).Position) > Vector3.Distance(limb.Position, end));
            Assert.True(Vector3.Distance((limb.Inverse() * Object(take, Ball, 0.7)).Position, (take.Place(1)[part].Inverse() * Object(take, Ball, 1)).Position) < 0.002f);
        }
    }

    [PersonFact]
    public void TheHeadFollowsTheFlyingObjectAndTheCatchingHandMayNot()
    {
        ObjectHold[] thrown = [new ObjectHold(Ball, 0.3, Flight: true), new ObjectHold(Ball, 0.7, "LeftHand")];
        var plain = Moving(Data.R15, thrown).Play("T", With(Data.R15, "RightHand", Round));
        var take = (Moving(Data.R15, thrown) with { Turn = [new Turn("Head", 0, 1, Ball)] }).Play("T", With(Data.R15, "RightHand", Round));
        foreach (var time in new[] { 0.1, 0.35, 0.5, 0.65, 0.7, 0.9 }) Same(Object(plain, Ball, time), Object(take, Ball, time));
        Assert.True(take.MissingTurn("Head", 0.65) < 60);
        Assert.Contains("flies to", Problem(Moving(Data.R15, thrown) with { Reach = [new Reach("LeftHand", 0.5, 0.7, On: Ball)] }));
        Assert.Contains("fewer \"joints\"", Problem(Moving(Data.R15, thrown) with { Turn = [new Turn("Head", 0.4, 0.9, Ball, Joints: 2)] }));
        var ahead = (Moving(Data.R15, thrown) with { Reach = [new Reach("LeftHand", 0.5, 0.9, [-0.8, 0.8, 1.2])] }).Play("T", With(Data.R15, "RightHand", Round));
        Same(ahead.Place(0.7)["LeftHand"] * new Anatomy(Data.R15).Mirrored("RightHand", Grip), Object(ahead, Ball, 0.7));
    }

    [PersonFact]
    public void TheCheckSeesAHandThatDoesNotThrowAndAnObjectThatFliesThroughThings()
    {
        IEnumerable<Finding> Run(Animation animation) => new MotionCheck(animation.Play("T", With(Data.R15, "RightHand", Round))).Run();
        Assert.Contains(Run(Moving(Data.R15, [new ObjectHold(Ball, 0.3, Flight: true), new ObjectHold(Ball, 0.7, "LeftHand")])), f => f.Kind == "object" && f.Text.Contains("that way. Swing it"));
        Assert.DoesNotContain(Run(Swinging([new ObjectHold(Ball, 0.3, Flight: true)])), f => f.Text.Contains("that way. Swing it"));
        Assert.Contains(Run(Moving(Data.R15, [new ObjectHold(Ball, 0, Flight: true, Place: [0, 0, 5], Height: 0.2), new ObjectHold(Ball, 0.4, Place: [0, 0, -5])])), f => f.Kind == "through" && f.Text.Contains("flies"));
        Assert.Contains(Run(Moving(Data.R15, [new ObjectHold(Ball, 0, Flight: true, Place: [4, 0, 5]), new ObjectHold(Ball, 0.4, Place: [4, -4, -5])]) with { Floor = -3 }), f => f.Kind == "floor" && f.Text.Contains("flies"));
        Assert.DoesNotContain(Run(Moving(Data.R15, [new ObjectHold(Ball, 0, Flight: true, Place: [4, 0, 5]), new ObjectHold(Ball, 0.4, Place: [4, -2.3, -5])]) with { Floor = -3 }), f => f.Text.Contains("flies"));
    }

    [PersonFact]
    public void ARoundObjectLiesOnItsSurfaceAndNotOnTheCornerOfItsBox()
    {
        var round = ObjectModel.Build("Globe", [Globe()], TipEnd.Auto);
        var body = With(Data.R15, "RightHand", round);
        var shape = new ObjectShape(body.Objects[0], body);
        foreach (var turn in new[] { 0, 0.4f, 0.8f }) Assert.InRange(shape.LowestAt(new Xf(Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitX, turn))), -1.01f, -0.97f);
        var (solid, cube) = (new ObjectSolid(body.Objects[0], body), PartShape.OfBox(Vector3.One));
        Assert.Equal(0, solid.Into(new Xf(new Vector3(1.4f, 1.4f, 0), Quaternion.Identity), Xf.Identity, cube));
        Assert.InRange(solid.Into(new Xf(new Vector3(1.2f, 0, 0), Quaternion.Identity), Xf.Identity, cube), 0.27f, 0.31f);
        var take = Swinging([new ObjectHold("Globe", 0.3, Flight: true)]).Play("T", body);
        Assert.InRange(Object(take, "Globe", 1.5).Position.Y, -2.03f, -1.97f);
    }

    [PersonFact]
    public void MistakesAreExplained()
    {
        string Wrong(params ObjectHold[] holds) => Problem(Moving(Data.R15, holds));
        Assert.Contains("no \"approach\" after a flight", Wrong(new ObjectHold(Ball, 0.3, Flight: true), new ObjectHold(Ball, 0.7, "LeftHand", Approach: 0.2)));
        Assert.Contains("need \"flight\"", Wrong(new ObjectHold(Ball, 0.3, "LeftHand", Turns: 1)));
        Assert.Contains("at least 0.05", Wrong(new ObjectHold(Ball, 0.3, Flight: true), new ObjectHold(Ball, 0.32, "LeftHand")));
        Assert.Contains("at least 0.05", Wrong(new ObjectHold(Ball, 1, Flight: true)));
        Assert.Contains("who catches it", Wrong(new ObjectHold(Ball, 0.3, "LeftHand", Flight: true)));
        Assert.Contains("where it is held", Wrong(new ObjectHold(Ball, 0.3, Flight: true, Place: [0, 0, 0])));
        Assert.Contains("where the first one ends", Wrong(new ObjectHold(Ball, 0.3, Flight: true), new ObjectHold(Ball, 0.5, Flight: true), new ObjectHold(Ball, 0.8, "LeftHand")));
        Assert.Contains("must say who catches", Wrong(new ObjectHold(Ball, 0.3, Flight: true), new ObjectHold(Ball, 0.5, Flight: true, Place: [0, 0, 5])));
        Assert.Contains("needs a catch", Wrong(new ObjectHold(Ball, 0.3, Flight: true, Height: 2)));
        Assert.Contains("needs \"turns\"", Wrong(new ObjectHold(Ball, 0.3, Flight: true, Axis: [0, 1, 0])));
        Assert.Contains("too fast", Wrong(new ObjectHold(Ball, 0.3, Flight: true, Turns: 30)));
        Assert.Contains("whole number", Wrong(new ObjectHold(Ball, 0.3, Flight: true, Turns: 1.5), new ObjectHold(Ball, 0.7, "LeftHand")));
        Assert.Contains("no single limb", Problem(Moving(Data.R15, [new ObjectHold(Ball, 0.3, Flight: true)]) with { Reach = [new Reach(Ball, 0.2, 0.6, [0, 0, 1])] }));
    }

    [PersonFact]
    public void TheFileKeepsTheFlightAndItsHeight()
    {
        var animation = Moving(Data.R15, [new ObjectHold(Ball, 0.3, Flight: true, Turns: 2, Axis: [0, 1, 0]), new ObjectHold(Ball, 0.7, "LeftHand")]);
        Assert.Equal(animation.Write(), Animation.Parse(animation.Write(), "T").Write());
        var high = FlightArc.HeightOf(196.2, 0.4);
        foreach (var slower in new[] { animation.WithLength(2), animation.Tune(new Tuning(0, 1, 0.5), With(Data.R15, "RightHand", Round)) })
        {
            Assert.Equal(high, slower.Objects![0].Height!.Value, 2);
            Assert.Equal(high, slower.Play("T", With(Data.R15, "RightHand", Round)).ObjectTracks[0].Flights()[0].Arc.Height, 2);
        }
        Assert.Null(animation.WithLength(1).Objects![0].Height);
        Assert.Null(Moving(Data.R15, [new ObjectHold(Ball, 0.3, Flight: true)]).WithLength(2).Objects![0].Height);
    }

    private static readonly Xf Grip = new(new Vector3(0.05f, -0.1f, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.4f));

    private static readonly HeldObject Round = new(Ball, [new Prop("Body", "", Vector3.One, Xf.Identity, null, null)]);

    private static readonly HeldObject Long = new(Axe, [new Prop("Body", "", new Vector3(0.1f, 0.1f, 2), new Xf(new Vector3(0, 0, -0.8f), Quaternion.Identity), new Vector3(0, 0, 0.5f), new Vector3(0, 0, -1))]);

    private static Rig With(Rig rig, string limb, HeldObject model)
    {
        var placed = PlacedObjects.None.Add(model.Name, limb, Grip);
        return rig with { Props = placed.Objects.SelectMany(o => o.Pieces(model)).ToList(), ObjectPoints = placed.PointsOn(rig, _ => model), Objects = placed.InRig(rig, _ => model) };
    }

    private static string Problem(Animation animation) => Assert.Throws<ProjectProblem>(() => animation.Play("T", With(Data.R15, "RightHand", Round))).Message;

    private static Animation Moving(Rig rig, ObjectHold[] holds)
    {
        var carrier = rig.Joints.First(j => j.Parent == rig.Root).Part;
        KeyPose Pose(double at, double twist) => new(at, Parts: new Dictionary<string, PartPose> { [carrier] = new(twist / 4, 0, twist) });
        return new Animation(1, [Pose(0, 0), Pose(1, 20)], Objects: holds);
    }

    private static Animation Swinging(ObjectHold[] holds)
    {
        KeyPose Arm(double at, double bend) => new(at, Parts: new Dictionary<string, PartPose> { ["RightUpperArm"] = new(bend, 10), ["RightLowerArm"] = new(20) });
        return new Animation(1.5, [Arm(0, -40), Arm(0.4, 130), Arm(1.5, 100)], -3, Objects: holds);
    }

    internal static Mesh Globe(float radius = 1)
    {
        Vector3 At(int ring, int step) => new(MathF.Sin(ring * MathF.PI / 24) * MathF.Cos(step * MathF.PI / 24), MathF.Cos(ring * MathF.PI / 24), MathF.Sin(ring * MathF.PI / 24) * MathF.Sin(step * MathF.PI / 24));
        var round = Enumerable.Range(0, 24).SelectMany(r => Enumerable.Range(0, 48).SelectMany(s => new[] { At(r, s), At(r + 1, s), At(r + 1, s + 1), At(r, s), At(r + 1, s + 1), At(r, s + 1) })).ToArray();
        var points = round.Select(p => p * radius).ToArray();
        return new Mesh(points, round, new Vector2[points.Length], Enumerable.Range(0, points.Length).ToArray(), Vector3.One, null, false);
    }

    private static Xf Object(Take take, string name, double time) => take.Place(time)[$"{name} itself"];

    private static void Same(Xf wanted, Xf found) => Assert.True(Vector3.Distance(wanted.Position, found.Position) < 0.002f && wanted.DegreesTo(found) < 0.2, $"{found} instead of {wanted}");
}
