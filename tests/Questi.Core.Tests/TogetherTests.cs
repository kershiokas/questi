using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class TogetherTests
{
    private const string Ball = "Ball";
    private const string Crate = "Crate";
    private const string Stick = "Stick";
    private static readonly Limbs Both = Limbs.Of("RightHand", "LeftHand");

    [PersonFact]
    public void BothHandsTouchTheirOwnSideWhileTheObjectMoves()
    {
        foreach (var model in new[] { Round, Box })
        {
            var take = Front([new ObjectHold(model.Name, 0, Both)], [new Reach(model.Name, 0, 1.2, Path: [[0, 0, 1.3], [0.1, 0.5, 1.2]])]).Play("T", With(Data.R15, "RightHand", model));
            foreach (var time in new[] { 0, 0.3, 0.7, 1.2 })
            {
                var (right, left) = (Palm(take, "RightHand", time), Palm(take, "LeftHand", time));
                var item = Object(take, model.Name, time);
                foreach (var palm in new[] { right, left }) Assert.True(Vector3.Distance(palm.Position, item.Position) is > 0.45f and < 0.62f, $"{model.Name} {time}: {palm.Position} {item} missing {take.Missing("inner side of LeftHand", time)} {take.Missing(model.Name, time)}");
                Assert.True(Vector3.Dot(Vector3.Normalize(right.Position - item.Position), Vector3.Normalize(left.Position - item.Position)) < -0.75f, $"{model.Name} {time}: {right.Position} {left.Position} {item.Position}");
                Assert.True(Vector3.Dot(Vector3.Normalize(item.Position - left.Position), left.Turn(-Vector3.UnitZ)) > 0.8f, $"{model.Name} {time}: palm looks {left.Turn(-Vector3.UnitZ)}");
            }
            Assert.Equal([], (Run(take).Where(f => f.Kind == "reach").Select(f => f.Text)));
        }
    }

    [PersonFact]
    public void AnObjectFliesBetweenBothHandsAndIsThrownByBoth()
    {
        var take = Front([new ObjectHold(Ball, 0, Flight: true, Place: [0, 0, 20], Turns: 1.5), new ObjectHold(Ball, 0.5, Both), new ObjectHold(Ball, 0.9, Flight: true), new ObjectHold(Ball, 1.2, Place: [0, 0, 20])],
            [new Reach(Ball, 0.5, 0.7, [0, 0.4, 1.35])]).Play("T", With(Data.R15, "RightHand", Round));
        Assert.True(Vector3.Distance(new Vector3(0, 0.4f, -1.35f), Object(take, Ball, 0.5).Position) < 0.03f, $"{Object(take, Ball, 0.5)}");
        Assert.InRange(Vector3.Distance(Palm(take, "LeftHand", 0.5).Position, Object(take, Ball, 0.5).Position), 0.45f, 0.55f);
        NothingJumps(take, Ball, 0.2f);
        Assert.DoesNotContain(Run(take), f => f.Kind == "snap");
        Assert.Equal(["RightHand", "LeftHand"], take.ObjectTracks[0].LimbsAt(0.6));
        Assert.Empty(take.ObjectTracks[0].LimbsAt(1));
    }

    [PersonFact]
    public void ACrateIsPickedUpFromItsPlaceWithoutTurningOver()
    {
        var take = Front([new ObjectHold(Crate, 0, Place: [0, 0, 1.35], Way: [0, 0, 1]), new ObjectHold(Crate, 0.5, Both, Approach: 0.4), new ObjectHold(Crate, 1.1, Place: [0, 0.5, 1.35])], [new Reach(Crate, 0.7, 1.1, [0, 0.5, 1.35])])
            .Play("T", With(Data.R15, "RightHand", Box));
        NothingJumps(take, Crate, 0.05f);
        foreach (var time in new[] { 0.49, 0.499, 0.501, 0.55, 0.65 })
            foreach (var hand in new[] { "RightHand", "LeftHand" }) Assert.True(Vector3.Distance(Palm(take, hand, time).Position, (Object(take, Crate, time) * take.ObjectTracks[0].SideFor(hand, 0.5)).Position) < 0.02f, $"{hand} at {time}");
        Assert.True(Object(take, Crate, 0.4).DegreesTo(Object(take, Crate, 0.75)) < 20, $"{string.Join(" / ", new[] { 0.3, 0.45, 0.5, 0.55, 0.65, 0.75, 1 }.Select(t => $"{t}: {Object(take, Crate, 0.3).DegreesTo(Object(take, Crate, t)):0} {Object(take, Crate, t).Position:0.00} R {Palm(take, "RightHand", t).Position:0.00} L {Palm(take, "LeftHand", t).Position:0.00}"))}");
        foreach (var hand in new[] { "RightHand", "LeftHand" }) Assert.True(Vector3.Distance(Palm(take, hand, 0.5).Position, Object(take, Crate, 0.5).Position) is > 0.45f and < 0.6f, $"{hand}: {Palm(take, hand, 0.5)} {Object(take, Crate, 0.5)} missing {take.Missing($"inner side of {hand}", 0.5)}");
        Assert.Equal("", string.Join("\n", Run(take).Where(f => f.Kind is "object" or "reach" or "snap").Select(f => f.Text)));
    }

    [PersonFact]
    public void AnObjectWithoutATipStandsUprightAtTheStart()
    {
        var take = Front([new ObjectHold(Crate, 0, Place: [0, 0, 1.35]), new ObjectHold(Crate, 0.5, Both, Approach: 0.4)], []).Play("T", With(Data.R15, "RightHand", Box));
        foreach (var time in new[] { 0, 0.3 }) Assert.True(Object(take, Crate, time).DegreesTo(Xf.Identity) < 0.1, $"{Object(take, Crate, time)}");
    }

    [PersonFact]
    public void OneHandBecomesTwoAndTwoBecomeTheOther()
    {
        var take = Front([new ObjectHold(Ball, 0.4, Both), new ObjectHold(Ball, 0.8, "LeftHand")], []).Play("T", With(Data.R15, "RightHand", Round));
        NothingJumps(take, Ball, 0.12f);
        Assert.InRange(Vector3.Distance(Palm(take, "LeftHand", 0.7).Position, Object(take, Ball, 0.7).Position), 0.45f, 0.55f);
        Same(take.Place(1.2)["LeftHand"] * new Anatomy(Data.R15).Mirrored("RightHand", Grip), Object(take, Ball, 1.2));
    }

    [PersonFact]
    public void TheHandThatHeldItCanBecomeTheSecondOne()
    {
        foreach (var model in new[] { Round, Long })
        {
            var take = Front([new ObjectHold(model.Name, 0.4, Limbs.Of("LeftHand", "RightHand"), Approach: model == Long ? 0.3 : null), new ObjectHold(model.Name, 1, "RightHand")], []).Play("T", With(Data.R15, "RightHand", model));
            Same(take.Place(0.39)["RightHand"] * Grip, Object(take, model.Name, 0.39));
            NothingJumps(take, model.Name, 0.12f);
            Assert.True(model == Long || Run(take).All(f => f.Kind != "snap"), $"{model.Name}: " + string.Join(" / ", Run(take).Where(f => f.Kind is "snap" or "reach").Select(f => $"{f.From:0.00} {f.Text}")));
        }
        var ball = Front([new ObjectHold(Ball, 0.4, Limbs.Of("LeftHand", "RightHand"))], []).Play("T", With(Data.R15, "RightHand", Round));
        foreach (var hand in new[] { "RightHand", "LeftHand" }) Assert.InRange(Vector3.Distance(Palm(ball, hand, 0.8).Position, Object(ball, Ball, 0.8).Position), 0.45f, 0.6f);
    }

    [PersonFact]
    public void MarkedGripsAreUsedByTheHandNearestToThem()
    {
        var sides = Marked(Box, Mark("a", new Vector3(-0.5f, 0.2f, 0), -Vector3.UnitX), Mark("b", new Vector3(0.5f, 0.2f, 0), Vector3.UnitX));
        foreach (var on in new[] { Both, Limbs.Of("LeftHand", "RightHand") })
        {
            var take = Front([new ObjectHold(Crate, 0, on)], [new Reach(Crate, 0, 1.2, [0, 0.2, 1.35])]).Play("T", With(Data.R15, "RightHand", sides));
            foreach (var (hand, spot) in new[] { ("LeftHand", new Vector3(-0.5f, 0.2f, 0)), ("RightHand", new Vector3(0.5f, 0.2f, 0)) })
                Assert.True(Vector3.Distance(Object(take, Crate, 0.6).Apply(spot), Palm(take, hand, 0.6).Position) < 0.05f, $"{on.Lead} first, {hand}: {Object(take, Crate, 0.6).Apply(spot)} and {Palm(take, hand, 0.6).Position}");
        }
    }

    [PersonFact]
    public void OneMarkedGripIsForTheSecondHandAndTheFirstKeepsItsOwn()
    {
        var rifle = Marked(Long, Mark("front", new Vector3(0, -0.05f, -0.9f), -Vector3.UnitY));
        var take = Front([new ObjectHold(Stick, 0, Both)], []).Play("T", With(Data.R15, "RightHand", rifle));
        Same(take.Place(0.6)["RightHand"] * Grip, Object(take, Stick, 0.6));
Assert.Contains(take.Targets(0.6), t => t.Point == "inner side of LeftHand" && Vector3.Distance(t.Place, Object(take, Stick, 0.6).Apply(new Vector3(0, -0.05f, -0.9f))) < 0.01f);
        Assert.Equal((Touch.Own, Touch.Spot), (HoldingOf(rifle).LeadBy, HoldingOf(rifle).Others[0].By));
        Assert.Equal((Touch.Own, Touch.Beside), (HoldingOf(Long).LeadBy, HoldingOf(Long).Others[0].By));
        Assert.Equal((Touch.Surface, Touch.Surface), (HoldingOf(Round).LeadBy, HoldingOf(Round).Others[0].By));
    }

    [PersonFact]
    public void AMarkedPalmReplacesTheGuess()
    {
        var palm = new Xf(new Vector3(0, -0.15f, 0), Xf.Between(-Vector3.UnitZ, -Vector3.UnitY));
        var body = Data.R15 with { Setup = Setup.None with { Points = [NamedPoint.New("palm", "RightHand", palm, true) with { Grip = true }] } };
        Assert.Equal(-Vector3.UnitX, Round3(new Anatomy(Data.R15).InnerSideOf("RightHand").Turn(-Vector3.UnitZ)));
        Assert.Equal(Vector3.UnitX, Round3(new Anatomy(Data.R15).InnerSideOf("LeftHand").Turn(-Vector3.UnitZ)));
        foreach (var hand in new[] { "RightHand", "LeftHand" }) Assert.Equal(-Vector3.UnitY, Round3(new Anatomy(body).InnerSideOf(hand).Turn(-Vector3.UnitZ)));
    }

    [Fact]
    public void ManyLegsHoldSomethingToo()
    {
        var spider = Invented.Spider();
        var animation = new Animation(1, [new(0, Parts: new Dictionary<string, PartPose> { ["belly"] = new() }), new(1, Parts: new Dictionary<string, PartPose> { ["belly"] = new(0, 0, 20) })], Objects: [new ObjectHold(Ball, 0.3, Limbs.Of("f0", "f1"))]);
        var take = animation.Play("T", With(spider, "f0", Round));
        Assert.Equal(["f0", "f1"], take.ObjectTracks[0].LimbsAt(0.5));
        NothingJumps(take, Ball, 0.2f);
    }

    [PersonFact]
    public void AHandThatTouchesStopsAtTheSurface()
    {
        foreach (var holds in new[] { Array.Empty<ObjectHold>(), [new ObjectHold(Crate, 0, Place: [0.1, 0.3, 1.8])] })
        {
            var take = Front(holds, [new Reach("LeftHand", 0.4, 1, On: Crate), new Reach("RightHand", 0, 1.2, [0.3, 0.3, 1.6])]).Play("T", With(Data.R15, "RightHand", Box));
            var place = holds.Length > 0 ? Object(take, Crate, 0.7) : take.Place(0.7)["RightHand"] * Grip;
            var tip = take.Place(0.7)["LeftHand"].Apply(new Anatomy(Data.R15).Find("LeftHand")!.Offset.Position);
            var inside = Vector3.Abs(place.Inverse().Apply(tip));
            Assert.True(MathF.Max(inside.X, MathF.Max(inside.Y, inside.Z)) is > 0.47f and < 0.53f, $"{holds.Length}: {inside}, tip {tip}, crate {place.Position}, missing {take.Missing("LeftHand", 0.7)}");
        }
    }

    [PersonFact]
    public void TheCheckSeesAHandThatCannotGetToItsSide()
    {
        var wide = new HeldObject(Crate, [new Prop("Body", "", new Vector3(6, 1, 1), Xf.Identity, null, null)]);
        var take = Front([new ObjectHold(Crate, 0, Both)], []).Play("T", With(Data.R15, "RightHand", wide));
        Assert.Contains(Run(take), f => f.Kind == "reach" && f.Text.Contains("inner side of LeftHand"));
        Assert.Contains(Run(Front([new ObjectHold(Crate, 0, Both)], [new Reach(Crate, 0, 1.2, [0, 0.2, 0.6])]).Play("T", With(Data.R15, "RightHand", Box))), f => f.Text.Contains("inside UpperTorso"));
    }

    [PersonFact]
    public void MistakesAreExplained()
    {
        string Problem(HeldObject model, params ObjectHold[] holds) => Assert.Throws<ProjectProblem>(() => Front(holds, []).Play("T", With(Data.R15, "RightHand", model))).Message;
        Assert.Contains("no part \"Tail\"", Problem(Round, new ObjectHold(Ball, 0, Limbs.Of("RightHand", "Tail"))));
        Assert.Contains("same limb", Problem(Round, new ObjectHold(Ball, 0, Limbs.Of("RightHand", "RightLowerArm"))));
        Assert.Contains("single part", Problem(Round, new ObjectHold(Ball, 0, Both, Keep: true)));
        Assert.Contains("needs a \"place\"", Problem(Round, new ObjectHold(Ball, 0), new ObjectHold(Ball, 0.5, Both)));
        Assert.Contains("whole number", Problem(Marked(Round, Mark("a", new Vector3(0.5f, 0, 0), Vector3.UnitX), Mark("b", new Vector3(-0.5f, 0, 0), -Vector3.UnitX)), new ObjectHold(Ball, 0, Flight: true, Turns: 0.5), new ObjectHold(Ball, 0.5, Both)));
        Assert.Contains("a list", Assert.Throws<ProjectProblem>(() => Animation.Parse("{ \"length\": 1, \"poses\": [], \"objects\": [ { \"object\": \"Ball\", \"from\": 0, \"on\": [] } ] }", "T")).Message);
    }

    [Fact]
    public void TheFileKeepsTheLimbs()
    {
        var animation = Front([new ObjectHold(Ball, 0.4, Both), new ObjectHold(Ball, 0.8, "LeftHand")], []);
        Assert.Contains("\"on\": [\"RightHand\", \"LeftHand\"]", animation.Write());
        Assert.Contains("\"on\": \"LeftHand\"", animation.Write());
        Assert.Equal(animation.Write(), Animation.Parse(animation.Write(), "T").Write());
    }

    private static readonly Xf Grip = new(new Vector3(0.05f, -0.4f, 0), Quaternion.Identity);

    private static readonly HeldObject Round = new(Ball, [new Prop("Body", "", new Vector3(1.05f), Xf.Identity, null, null, [ThrowingTests.Globe(0.525f)])]);

    private static readonly HeldObject Box = new(Crate, [new Prop("Body", "", Vector3.One, Xf.Identity, null, null)]);

    private static readonly HeldObject Long = new(Stick, [new Prop("Body", "", new Vector3(0.1f, 0.1f, 2), new Xf(new Vector3(0, 0, -0.8f), Quaternion.Identity), new Vector3(0, 0, 0.5f), new Vector3(0, 0, -1))]);

    private static NamedPoint Mark(string name, Vector3 at, Vector3 way) => NamedPoint.New(name, "", new Xf(at, Xf.Between(-Vector3.UnitZ, way)), false) with { Grip = true };

    private static HeldObject Marked(HeldObject model, params NamedPoint[] points) => model with { Setup = Setup.None with { Points = points } };

    private static Holding HoldingOf(HeldObject model) => With(Data.R15, "RightHand", model) is var body ? Holding.Of(body.Objects[0], Both, body, new Anatomy(body))! : null!;

    private static Rig With(Rig rig, string limb, HeldObject model)
    {
        var placed = PlacedObjects.None.Add(model.Name, limb, Grip);
        return rig with { Props = placed.Objects.SelectMany(o => o.Pieces(model)).ToList(), ObjectPoints = placed.PointsOn(rig, _ => model), Objects = placed.InRig(rig, _ => model) };
    }

    private static Animation Front(ObjectHold[] holds, Reach[] reach)
    {
        KeyPose Arms(double at, double lift) => new(at, Parts: new Dictionary<string, PartPose>
        {
            ["UpperTorso"] = new(3), ["RightUpperArm"] = new(35 + lift, -5), ["RightLowerArm"] = new(50), ["LeftUpperArm"] = new(35 + lift, -5), ["LeftLowerArm"] = new(50),
        });
        return new Animation(1.2, [Arms(0, 0), Arms(1.2, 15)], Objects: holds, Reach: reach);
    }

    private static IReadOnlyList<Finding> Run(Take take) => new MotionCheck(take, JointLimits.None).Run();

    private static Xf Palm(Take take, string hand, double time) => take.Place(time)[hand] * new Anatomy(Data.R15).InnerSideOf(hand);

    private static Xf Object(Take take, string name, double time) => take.Place(time)[$"{name} itself"];

    private static Vector3 Round3(Vector3 v) => new(MathF.Round(v.X, 3) + 0f, MathF.Round(v.Y, 3) + 0f, MathF.Round(v.Z, 3) + 0f);

    private static void NothingJumps(Take take, string name, float most)
    {
        for (var i = 1; i <= take.Length * 500; i++)
        {
            var (a, b) = (Object(take, name, (i - 1) / 500.0), Object(take, name, i / 500.0));
            Assert.True(Vector3.Distance(a.Position, b.Position) < most && a.DegreesTo(b) < 8, $"{name} at {i / 500.0}: {a} then {b}");
        }
    }

    private static void Same(Xf wanted, Xf found) => Assert.True(Vector3.Distance(wanted.Position, found.Position) < 0.002f && wanted.DegreesTo(found) < 0.2, $"{found} instead of {wanted}");
}
