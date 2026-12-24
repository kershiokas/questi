using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class PassingTests
{
    private const string Stick = "Stick";

    [PersonFact]
    public void WithoutEntriesTheObjectStaysInItsLimb()
    {
        var body = With(Data.R15, "RightHand");
        var take = Moving([]).Play("T", body);
        Assert.Empty(take.ObjectTracks);
        Assert.Equal("RightHand", take.Body.Props[0].Owner);
        Assert.False(take.Place(0.5).ContainsKey("Stick itself"));
    }

    [PersonFact]
    public void TheOtherHandHoldsItMirroredAndNothingJumps()
    {
        foreach (var (rig, from, to, carrier) in new[] { (Data.R15, "RightHand", "LeftHand", "UpperTorso"), (Invented.Spider(), "f0", "f1", "belly") })
        {
            var body = With(rig, from);
            var animation = new Animation(1.2, [Pose(0, carrier, 0), Pose(1.2, carrier, 20)], Objects: [new ObjectHold(Stick, 0.6, to)]);
            var take = animation.Play("T", body);
            var anatomy = new Anatomy(rig);
            foreach (var time in new[] { 0, 0.3, 0.59 }) Same(take.Place(time)[from] * Grip, Object(take, time));
            foreach (var time in new[] { 0.75, 1, 1.2 }) Same(take.Place(time)[to] * anatomy.Mirrored(from, Grip), Object(take, time));
            Assert.True(Vector3.Distance(Object(take, 0.6 - 1e-4).Position, Object(take, 0.6 + 1e-4).Position) < 0.02f);
            Assert.Contains(new MotionCheck(take, JointLimits.None).Run(), f => f is { Kind: "object", Level: Level.Problem } && f.Part == to);
        }
    }

    [PersonFact]
    public void TheTakingHandGoesToTheObjectByItself()
    {
        var take = (Near([new ObjectHold(Stick, 0.6, "LeftHand", Approach: 0.4)]) with { Reach = [new Reach(Stick, 0.4, 0.6, [0.6, 0.3, 1.1], Blend: 0.3)], Turn = [new Turn(Stick, 0.4, 0.6, Way: [1, 0.3, 0.4], Blend: 0.3)] }).Play("T", With(Data.R15, "RightHand"));
        var change = Assert.Single(take.ObjectTracks[0].Switches());
        Assert.InRange(change.Gap, 0, 0.12);
        Assert.InRange(change.Degrees, 0, 30);
        Assert.DoesNotContain(new MotionCheck(take, JointLimits.None).Run(), f => f.Kind is "object" or "reach" or "snap");
        for (var i = 1; i <= 72; i++) Assert.True(take.Pose(i / 60.0)["LeftUpperArm"].DegreesTo(take.Pose((i - 1) / 60.0)["LeftUpperArm"]) < 15, $"frame {i}");
    }

    [PersonFact]
    public void AnObjectIsLetGoAndStays()
    {
        var take = Moving([new ObjectHold(Stick, 0.4)]).Play("T", With(Data.R15, "RightHand"));
        var there = take.Place(0.4)["RightHand"] * Grip;
        foreach (var time in new[] { 0.4, 0.45, 0.8, 1 }) Same(there, Object(take, time));
        Assert.Contains(new MotionCheck(take with { Floor = -3 }, JointLimits.None).Run(), f => f.Kind == "object" && f.Text.Contains("nothing holds it"));
    }

    [PersonFact]
    public void AnObjectLiesWhereItWillBeTaken()
    {
        var take = Moving([new ObjectHold(Stick, 0), new ObjectHold(Stick, 0.5, "RightHand")]).Play("T", With(Data.R15, "RightHand"));
        var there = take.Place(0.5)["RightHand"] * Grip;
        foreach (var time in new[] { 0, 0.2, 0.5 }) Same(there, Object(take, time));
        Same(take.Place(1)["RightHand"] * Grip, Object(take, 1));
        Assert.DoesNotContain(new MotionCheck(take, JointLimits.None).Run(), f => f.Kind == "object");
    }

    [PersonFact]
    public void AnObjectStandsWhereItIsPutAndPointsThatWay()
    {
        var take = Moving([new ObjectHold(Stick, 0, Place: [2, -1, 3], Way: [0, -1, 0])]).Play("T", With(Data.R15, "RightHand"));
        foreach (var time in new[] { 0, 0.5, 1 })
        {
            Assert.True(Vector3.Distance(new Vector3(2, -1, -3), Object(take, time).Position) < 0.001f);
            Assert.True(Vector3.Distance(-Vector3.UnitY, Object(take, time).Turn(-Vector3.UnitZ)) < 0.001f);
        }
    }

    [PersonFact]
    public void AnObjectIsPickedUpAndPutDownAtAPlace()
    {
        var take = Near([new ObjectHold(Stick, 0, Place: [0.9, 0.3, 1.5], Way: [0, 0, 1]), new ObjectHold(Stick, 0.5, "RightHand", Approach: 0.4), new ObjectHold(Stick, 1.1, Place: [0.4, 0.2, 1.6], Approach: 0.3)])
            .Play("T", With(Data.R15, "RightHand"));
        Assert.All(take.ObjectTracks[0].Switches(), s => Assert.InRange(s.Gap, 0, 0.15));
        Assert.True(Vector3.Distance(new Vector3(0.4f, 0.2f, -1.6f), Object(take, 1.2).Position) < 0.001f);
    }

    [PersonFact]
    public void AHandAndTheHeadFollowAnObjectThatChangesHands()
    {
        var take = (Near([new ObjectHold(Stick, 0.6, "LeftHand", Approach: 0.4)]) with { Turn = [new Turn("Head", 0, 1.2, Stick)] }).Play("T", With(Data.R15, "RightHand"));
        foreach (var time in new[] { 0.2, 0.55, 0.62, 0.9, 1.15 }) Assert.True(take.MissingTurn("Head", time) < 3, $"{take.MissingTurn("Head", time)} at {time}");
        var second = (Near([new ObjectHold(Stick, 0.6, "LeftHand", Approach: 0.4)]) with { Reach = [new Reach(Stick, 0.4, 0.6, [-0.1, 0.4, 1], Blend: 0.3), new Reach(Stick, 1, 1.2, [-0.1, 0.4, 1]), new Reach("RightHand", 1, 1.2, On: Stick)] }).Play("T", With(Data.R15, "RightHand"));
        Assert.True(second.Missing("RightHand", 1.1) < 0.1, $"{second.Missing("RightHand", 1.1)} missing, {Object(second, 1.1)}, {second.Place(1.1)["RightHand"]}, {second.Place(1.1)["LeftHand"]}");
        Assert.True(Vector3.Distance(Object(second, 1.1).Position, second.Place(1.1)["RightHand"].Apply(new Anatomy(Data.R15).Find("RightHand")!.Offset.Position)) < 0.15f);
    }

    [PersonFact]
    public void TheObjectItselfCanBeBroughtSomewhereByWhoeverHoldsIt()
    {
        var take = (Near([new ObjectHold(Stick, 0.4, "LeftHand", Approach: 0.3)]) with { Reach = [new Reach(Stick, 0.8, 1.2, [-0.6, 0.6, 1.5])] }).Play("T", With(Data.R15, "RightHand"));
        Assert.True(Vector3.Distance(new Vector3(-0.6f, 0.6f, -1.5f), Object(take, 1).Position) < 0.05f);
    }

    [PersonFact]
    public void ALoopMustBringTheObjectBack()
    {
        IEnumerable<Finding> Run(params ObjectHold[] holds) => new MotionCheck(new Animation(1, [Pose(0, "UpperTorso", 0), Pose(0.5, "UpperTorso", 40)], Loop: true, Objects: holds).Play("T", With(Data.R15, "RightHand")), JointLimits.None).Run();
        Assert.Contains(Run(new ObjectHold(Stick, 0.5, "LeftHand")), f => f.Kind == "loop" && f.Text.Contains(Stick));
        Assert.DoesNotContain(Run(new ObjectHold(Stick, 0.4, "LeftHand"), new ObjectHold(Stick, 0.7, "RightHand")), f => f.Kind == "loop" && f.Text.Contains(Stick));
    }

    [PersonFact]
    public void MistakesAreExplained()
    {
        string Problem(Animation animation, Rig? body = null) => Assert.Throws<ProjectProblem>(() => animation.Play("T", body ?? With(Data.R15, "RightHand"))).Message;
        Assert.Contains("There is: Stick", Problem(Moving([new ObjectHold("Ball", 0)])));
        Assert.Contains("Only the user adds", Problem(Moving([new ObjectHold("Ball", 0)]), Data.R15));
        Assert.Contains("no part \"Tail\"", Problem(Moving([new ObjectHold(Stick, 0, "Tail")])));
        Assert.Contains("either", Problem(Moving([new ObjectHold(Stick, 0, "LeftHand", [0, 0, 0])])));
        Assert.Contains("fit before", Problem(Moving([new ObjectHold(Stick, 0.1, "LeftHand", Approach: 0.4)])));
        Assert.Contains("known grip", Problem(Moving([new ObjectHold(Stick, 0.5, "Head", Approach: 0.2)])));
        Assert.Contains("same time", Problem(Moving([new ObjectHold(Stick, 0.5, "Head"), new ObjectHold(Stick, 0.5)])));
        Assert.Contains("Give it a \"place\"", Problem(Moving([new ObjectHold(Stick, 0), new ObjectHold(Stick, 0.5, "RightHand")]) with { Reach = [new Reach("LeftHand", 0.1, 0.3, On: Stick)] }));
        Assert.Contains("no single limb", Problem(Moving([new ObjectHold(Stick, 0.5, "LeftHand")]) with { Reach = [new Reach(Stick, 0.3, 0.8, [0, 0, 1])] }));
    }

    [PersonFact]
    public void TheFileKeepsTheEntriesAndTheirTimes()
    {
        var animation = Moving([new ObjectHold(Stick, 0.5, "LeftHand", Approach: 0.2), new ObjectHold(Stick, 0.8, Place: [1, 0, 1], Way: [0, 1, 0]), new ObjectHold(Stick, 0.9, "Head", Keep: true)]);
        Assert.Equal(animation.Write(), Animation.Parse(animation.Write(), "T").Write());
        var slower = animation.WithLength(2);
        Assert.Equal((1.0, 0.4), (slower.Objects![0].From, slower.Objects[0].Approach!.Value));
        Assert.Equal(1.0, animation.Tune(new Tuning(0, 1, 0.5), With(Data.R15, "RightHand")).Objects![0].From, 3);
        Assert.DoesNotContain("objects", Moving([]).Write());
    }

    [PersonFact]
    public void AShownTakeCanBePlayedAgain()
    {
        var animation = Moving([new ObjectHold(Stick, 0.4, "LeftHand"), new ObjectHold(Stick, 0.8)]);
        var first = animation.Play("T", With(Data.R15, "RightHand"));
        var again = animation.Tune(new Tuning(0, 1, 0.5), first.Body).Play("T", first.Body);
        foreach (var time in new[] { 0, 0.3, 0.6, 1 }) Same(Object(first, time), Object(again, time * 2));
    }

    [PersonFact]
    public void TwoOfTheSameKindHaveTheirOwnNames()
    {
        var placed = PlacedObjects.None.Add(Stick, "RightHand", Grip).Add(Stick, "LeftHand", Grip);
        Assert.Equal(["Stick on RightHand", "Stick on LeftHand"], placed.InRig(Data.R15, _ => Model).Select(o => o.Name));
        var body = With(Data.R15, "RightHand", placed);
        var take = Moving([new ObjectHold("Stick on RightHand", 0.4)]).Play("T", body);
        Assert.Equal(["Stick on RightHand itself", "LeftHand"], take.Body.Props.Select(p => p.Owner));
        Assert.Equal("object on RightHand", take.Body.Props[0].PlaceName);
    }

    private static readonly Xf Grip = new(new Vector3(0.05f, -0.1f, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.4f));

    private static readonly HeldObject Model = new(Stick, [new Prop("Body", "", new Vector3(0.1f, 0.1f, 2), new Xf(new Vector3(0, 0, -0.8f), Quaternion.Identity), new Vector3(0, 0, 0.5f), new Vector3(0, 0, -1))]);

    private static Rig With(Rig rig, string limb, PlacedObjects? several = null)
    {
        var placed = several ?? PlacedObjects.None.Add(Stick, limb, Grip);
        return rig with { Props = placed.Objects.SelectMany(o => o.Pieces(Model)).ToList(), ObjectPoints = placed.PointsOn(rig, _ => Model), Objects = placed.InRig(rig, _ => Model) };
    }

    private static Animation Moving(ObjectHold[] holds) => new(1, [Pose(0, "UpperTorso", 0), Pose(1, "UpperTorso", 40)], Objects: holds);

    private static Animation Near(ObjectHold[] holds) => new(1.2, [Front(0, 0), Front(0.6, 10), Front(1.2, 5)], Objects: holds);

    private static KeyPose Front(double at, double turn) => new(at, Parts: new Dictionary<string, PartPose>
    {
        ["UpperTorso"] = new(5, 0, turn), ["RightUpperArm"] = new(50, -5, 25), ["RightLowerArm"] = new(60), ["LeftUpperArm"] = new(45, -5, 25), ["LeftLowerArm"] = new(60),
    });

    private static KeyPose Pose(double at, string part, double twist) => new(at, Parts: new Dictionary<string, PartPose> { [part] = new(twist / 2, 0, twist) });

    private static Xf Object(Take take, double time) => take.Place(time)["Stick itself"];

    private static void Same(Xf wanted, Xf found) => Assert.True(Vector3.Distance(wanted.Position, found.Position) < 0.002f && wanted.DegreesTo(found) < 0.2, $"{found} instead of {wanted}");
}
