using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class ObjectBoneTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;
    private readonly Library _library;
    private readonly Project _project;

    public ObjectBoneTests()
    {
        var known = Library.Load();
        _library = known with { Objects = [.. known.Objects, new HeldObject("Ball", [new Prop("Ball", "", Vector3.One, Xf.Identity, null, null)])] };
        _project = Project.Create(Path.Combine(_folder, "bones"), new ProjectDescription("Bones", ""));
    }

    public void Dispose() => Directory.Delete(_folder, true);

    [PersonTheory]
    [InlineData("Sword", false)]
    [InlineData("Ball", false)]
    [InlineData("Sword", true)]
    [InlineData("Ball", true)]
    [InlineData("Ball", false, true)]
    public void TheObjectMovesInTheFileAsItDoesHere(string name, bool thrown, bool together = false)
    {
        var move = Passing(name, thrown, together);
        var take = move.Play(_library);
        foreach (var inPlace in new[] { false, true })
        {
            var file = move.Export(_library, inPlace: inPlace);
            var clip = Assert.Single(RobloxClip.Read(file.Path));
            var played = clip.Play("T", RobloxFrames.On(_library.BodyCalled("R15 blocks")));
            var (item, travel) = (take.Body.Objects[0], inPlace ? Travel.Of(take)?.Travel : null);
            Assert.Equal(inPlace, travel is not null);
            foreach (var time in take.Times(60))
            {
                var limb = played.Place(time)[item.Limb];
                limb = limb with { Position = limb.Position + (travel?.At(time) ?? Vector3.Zero) };
                var found = limb * item.Offset * TrackAt(clip, name, time);
                var wanted = take.Place(time)[item.Key];
                Assert.True(Vector3.Distance(wanted.Position, found.Position) < 0.035f && wanted.DegreesTo(found) < 1.5, $"{name}, in place {inPlace}, at {time}: {found} instead of {wanted}");
            }
            Assert.Contains($"called \"{name}\"", Assert.Single(file.Joints));
        }
    }

    [PersonFact]
    public void ItRestsWhileItsOwnLimbHoldsIt()
    {
        var clip = RobloxClip.Read(Passing("Ball").Export(_library).Path)[0];
        foreach (var time in new[] { 0, 0.2, 0.39 }) Assert.True(TrackAt(clip, "Ball", time).Position.Length() < 0.001f);
        Assert.True(TrackAt(clip, "Ball", 0.8).Position.Length() > 0.3f);
    }

    [PersonFact]
    public void AnObjectThatStaysInOneLimbIsNotInTheFile()
    {
        var move = _project.AddMove(new MoveDescription("Stays", "", null, "R15 blocks"));
        move.ChangeObjects(_library, o => o.Add("Ball", "RightHand", Xf.Identity));
        move.SaveVersion(_library, new Animation(1, Nodding), "Test", "Moves");
        var file = move.Export(_library);
        Assert.Empty(file.Joints);
        Assert.DoesNotContain("Ball", RobloxClip.Read(file.Path)[0].Parts);
    }

    [PersonFact]
    public void MovesWithAndWithoutObjectsShareOneFile()
    {
        var plain = _project.AddMove(new MoveDescription("Plain", "", null, "R15 blocks"));
        plain.SaveVersion(_library, new Animation(1, Nodding), "Test", "Moves");
        var file = Assert.Single(_project.ExportToRoblox(_library, [plain, Passing("Sword"), Passing("Ball")]));
        Assert.Equal([false, true, false], RobloxClip.Read(file.Path).Select(c => c.Parts.Contains("Sword")));
        Assert.Equal(2, file.Joints.Count);
    }

    [PersonFact]
    public void AMoveOnSomeLimbsBringsTheObjectOnlyWhenTheyHoldIt()
    {
        var move = Passing("Ball");
        IReadOnlyList<string> Used(params string[] parts)
        {
            move.ChangeLayering(_library, l => l with { Parts = parts }, false);
            return RobloxClip.Read(move.Export(_library).Path)[0].Parts.ToList();
        }
        Assert.Contains("Ball", Used("RightUpperArm", "RightLowerArm", "RightHand"));
        Assert.DoesNotContain("Ball", Used("Head"));
    }

    [Fact]
    public void TheJointIsDescribedInRobloxNumbers()
    {
        Assert.EndsWith("C0 is empty.", RobloxAnimation.JointInWords(new ObjectBone("Cup", "LeftHand", Xf.Identity, Quaternion.Identity)));
        Assert.Contains("CFrame.new(0, 0, 1, 0.7071, 0, 0, 0.7071)", RobloxAnimation.JointInWords(new ObjectBone("Cup", "LeftHand", new Xf(Vector3.UnitY, Quaternion.Identity), Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2))));
    }

    private static KeyPose[] Nodding => [new(0, Parts: One("Head", new PartPose())), new(1, Parts: One("Head", new PartPose(20)))];

    private Move Passing(string name, bool thrown = false, bool together = false)
    {
        var move = _project.AddMove(new MoveDescription($"Pass {name}", "", null, "R15 blocks"));
        move.ChangeObjects(_library, o => o.Add(name, "RightHand", new Xf(new Vector3(0.1f, -0.2f, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.4f))));
        move.SaveVersion(_library, new Animation(1.5,
        [
            new(0, Parts: new Dictionary<string, PartPose> { ["LowerTorso"] = new(), ["RightUpperArm"] = new(10) }),
            new(0.7, Parts: new Dictionary<string, PartPose> { ["LowerTorso"] = new(10, 0, 30, [0, 0, 1]), ["RightUpperArm"] = new(90, 20) }),
            new(1.5, Parts: new Dictionary<string, PartPose> { ["LowerTorso"] = new(0, 0, -20, [0, 0, 3]), ["RightUpperArm"] = new(40) }),
        ], Objects: together ? [new ObjectHold(name, 0.4, Limbs.Of("LeftHand", "RightHand")), new ObjectHold(name, 1.1, Flight: true)] : thrown ? [new ObjectHold(name, 0.3, Flight: true, Turns: 2), new ObjectHold(name, 0.75, "LeftHand"), new ObjectHold(name, 0.9, Flight: true)]
            : [new ObjectHold(name, 0.4, "LeftHand"), new ObjectHold(name, 0.9), new ObjectHold(name, 1.2, "RightHand")]), "Test", "Passes");
        return move;
    }

    private static Dictionary<string, PartPose> One(string part, PartPose pose) => new() { [part] = pose };

    private static Xf TrackAt(RobloxClip clip, string part, double time)
    {
        var keys = clip.Tracks[part];
        var next = keys.ToList().FindIndex(k => k.Time > time);
        if (next <= 0) return keys[next < 0 ? ^1 : 0].Place;
        var (from, to) = (keys[next - 1], keys[next]);
        return Xf.Blend(from.Place, to.Place, (float)((time - from.Time) / (to.Time - from.Time)));
    }
}
