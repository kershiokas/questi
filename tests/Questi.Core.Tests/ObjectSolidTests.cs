using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public class ObjectSolidTests
{
    [Fact]
    public void AHoopAroundABodyTouchesNothingAndADiscDoes()
    {
        var arm = Invented.RobotArm();
        var around = new Xf(new Vector3(0, -1.5f, 0), Quaternion.Identity);
        Assert.DoesNotContain(Check(arm, Ring(1.6f, 2), "link3", around), f => f.Text.StartsWith("Thing goes"));
        Assert.Contains(Check(arm, Ring(0, 2), "link3", around), f => f.Text.StartsWith("Thing goes") && f.Text.Contains("link1"));
    }

    [PersonFact]
    public void AHeldObjectWithoutATipIsCheckedAllTheTime()
    {
        var box = Block(new Vector3(1.6f, 0.6f, 1.6f));
        Assert.Contains(Check(Data.R15, box, "RightHand", new Xf(new Vector3(-1.5f, 1, 0), Quaternion.Identity)), f => f is { Kind: "through", Level: Level.Problem } && f.Text.Contains("Torso"));
        Assert.DoesNotContain(Check(Data.R15, box, "RightHand", new Xf(new Vector3(1.1f, 0, 0), Quaternion.Identity)), f => f.Kind == "through");
        Assert.Contains(Check(Data.R15, box, "RightHand", new Xf(new Vector3(1.1f, -2.4f, 0), Quaternion.Identity)), f => f.Kind == "floor" && f.Text.StartsWith("Thing"));
    }

    [PersonFact]
    public void WhatIsWornOnTheTrunkMayTouchItsNeighbours() =>
        Assert.DoesNotContain(Check(Data.R15, Block(new Vector3(2.4f, 1.5f, 1.4f)), "UpperTorso", Xf.Identity), f => f.Text.StartsWith("Thing goes"));

    [PersonFact]
    public void TheSecondHandMayTouchAHandleButTheHeadMayNot()
    {
        var staff = ObjectModel.Build("Thing", [Slab(new Vector3(0, 1.2f, 0), new Vector3(0.3f, 4, 0.3f))], TipEnd.Far);
        var hands = Data.R15.Solve(new Dictionary<string, Xf>());
        Xf Reaching(string part) => new(hands[part].Position - hands["RightHand"].Position, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI));
        Assert.DoesNotContain(Check(Data.R15, staff, "RightHand", Reaching("LeftHand")), f => f.Text.StartsWith("Thing goes") && f.Part == "LeftHand");
        Assert.Contains(Check(Data.R15, staff, "RightHand", Reaching("Head")), f => f.Text.StartsWith("Thing goes") && f.Part == "Head");
    }

    [PersonFact]
    public void ABodyOfAnySizeGetsTheSameReports()
    {
        List<string> Reports(float size)
        {
            var body = BodyFit.Fitted(Data.R15, 0, size);
            var moved = new Animation(1, [new KeyPose(0, Parts: Pose(-45)), new KeyPose(1, Parts: Pose(20))]).Play("T", body);
            var take = moved with
            {
                Floor = body.LowestPoint(body.Solve(new Dictionary<string, Xf>())),
                Pose = time => body.Shifted(moved.Pose(time), new Vector3((float)time * 0.6f, -0.2f, (float)time) * size),
            };
            return new MotionCheck(take).Run().Select(f => $"{f.Level} {f.Kind} {f.Part} {f.From:0.00} {f.To:0.00}").Order().ToList();
        }
        var usual = Reports(1);
        Assert.Contains(usual, r => r.Contains("through"));
        Assert.Contains(usual, r => r.Contains("floor"));
        Assert.Contains(usual, r => r.Contains("slide"));
        Assert.Equal(usual, Reports(0.1f));
        Assert.Equal(usual, Reports(12));

        static Dictionary<string, PartPose> Pose(double arm) => new() { ["RightUpperArm"] = new(0, arm, 0), ["RightLowerArm"] = new(20) };
    }

    private static IReadOnlyList<Finding> Check(Rig rig, HeldObject model, string limb, Xf grip)
    {
        var placed = PlacedObjects.None.Add(model.Name, limb, grip);
        var body = rig with { Props = placed.Objects.SelectMany(o => o.Pieces(model)).ToList(), ObjectPoints = placed.PointsOn(rig, _ => model), Objects = placed.InRig(rig, _ => model) };
        return new MotionCheck(Take.Empty("T", body, 0.5)).Run();
    }

    private static HeldObject Block(Vector3 size) => ObjectModel.Build("Thing", [Slab(Vector3.Zero, size)], TipEnd.None);

    private static HeldObject Ring(float inner, float outer)
    {
        var (points, corners) = (new List<Vector3>(), new List<int>());
        const int steps = 24;
        for (var i = 0; i < steps; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / steps);
            foreach (var (far, height) in new[] { (inner, -0.2f), (outer, -0.2f), (outer, 0.2f), (inner, 0.2f) }) points.Add(new Vector3(cos * far, height, sin * far));
            for (var side = 0; side < 4; side++)
            {
                int At(int step, int corner) => step % steps * 4 + corner % 4;
                corners.AddRange([At(i, side), At(i + 1, side), At(i + 1, side + 1), At(i, side), At(i + 1, side + 1), At(i, side + 1)]);
            }
        }
        return ObjectModel.Build("Thing", [Made(points, corners)], TipEnd.None);
    }

    private static Mesh Slab(Vector3 middle, Vector3 size) => Made(Enumerable.Range(0, 8).Select(i => middle + Box.Corner(size, i)).ToList(),
        [0, 1, 3, 0, 3, 2, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4, 2, 3, 7, 2, 7, 6, 0, 2, 6, 0, 6, 4, 1, 3, 7, 1, 7, 5]);

    private static Mesh Made(List<Vector3> points, List<int> corners) => new(points.ToArray(), points.ToArray(), new Vector2[points.Count], corners.ToArray(), Vector3.One, null, false);
}
