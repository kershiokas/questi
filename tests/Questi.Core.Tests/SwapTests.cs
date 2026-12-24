using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class SwapTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;
    private readonly Library _library;
    private readonly Project _project;

    public SwapTests()
    {
        var known = Library.Load();
        _library = known with { Objects = [.. known.Objects, Rod("Lance", -Vector3.UnitZ, 6), Rod("Torch", Vector3.UnitY, 1.5f), new HeldObject("Ball", [new Prop("Ball", "", Vector3.One, Xf.Identity, null, null)])] };
        _project = Project.Create(Path.Combine(_folder, "swap"), new ProjectDescription("Swap", ""));
    }

    public void Dispose() => Directory.Delete(_folder, true);

    [PersonFact]
    public void AllVersionsKeepPlayingAfterASwap()
    {
        var move = Passing(new ObjectHold("Sword", 0.5, "LeftHand"));
        var before = move.Play(_library);
        move.SwapObject(_library, 1, "Lance");
        var after = move.Play(_library);
        Assert.Equal(("Lance", "Sword"), (move.ReadObjects().Objects[0].Object, move.ReadObjects().Objects[0].Called));
        foreach (var time in new[] { 0, 0.3, 0.8 })
        {
            Assert.Equal(before.Place(time)["LeftHand"], after.Place(time)["LeftHand"]);
            Assert.True(Vector3.Distance(before.Place(time)["Sword itself"].Position, after.Place(time)["Sword itself"].Position) < 0.001f);
            Assert.True(Vector3.Distance(Direction(before, time), Direction(after, time)) < 0.001f, $"{Direction(before, time)} and {Direction(after, time)}");
        }
        Assert.Contains(after.Body.Props, p => p.Name == "Lance");
    }

    [PersonFact]
    public void TheGripStaysWhereTheHandExpectsItWhateverTheLength()
    {
        var move = Passing(new ObjectHold("Sword", 0, Place: [1.5, -0.5, 1], Way: [0, -0.6, 0.8]), new ObjectHold("Sword", 0.5, "RightHand"));
        foreach (var name in new[] { "Lance", "Torch", "Ball", "Sword" })
        {
            move.SwapObject(_library, 1, name);
            var take = move.Play(_library);
            Assert.True(Vector3.Distance(new Vector3(1.5f, -0.5f, -1), take.Place(0.2)["Sword itself"].Position) < 0.001f, name);
            if (name != "Ball") Assert.True(Vector3.Distance(Vector3.Normalize(new Vector3(0, -0.6f, -0.8f)), Direction(take, 0.2)) < 0.001f, name);
        }
    }

    [PersonFact]
    public void AChangeThatBreaksAVersionIsRefused()
    {
        var move = Passing(new ObjectHold("Sword", 0.5, "LeftHand"));
        Assert.Contains("Version 2 uses Sword. Swap it", Assert.Throws<ProjectProblem>(() => move.ChangeObjects(_library, o => o.Remove(1))).Message);
        Assert.Equal("Sword", Assert.Single(move.ReadObjects().Objects).Object);
        Assert.Contains("Banana", Assert.Throws<ProjectProblem>(() => move.SwapObject(_library, 1, "Banana")).Message);
        var other = _project.AddMove(new MoveDescription("Other", "", null, "R15 blocks"));
        other.ChangeObjects(_library, o => o.Add("Sword", "RightHand", Xf.Identity));
        other.SwapObject(_library, 1, "Ball");
        other.ChangeObjects(_library, o => o.Remove(1));
        Assert.Empty(other.ReadObjects().Objects);
    }

    [PersonFact]
    public void ASecondObjectDoesNotRenameTheFirst()
    {
        var move = Passing(new ObjectHold("Sword", 0.5, "LeftHand"));
        move.ChangeObjects(_library, o => o.Add("Sword", "Head", Xf.Identity));
        Assert.Equal(["Sword", "Sword on Head"], move.Play(_library).Body.Objects.Select(o => o.Name));
        move.ChangeObjects(_library, o => o.Change(o.Objects[1].Moved(Xf.Identity, "LeftFoot")));
        Assert.Equal(["Sword", "Sword on Head"], move.ReadObjects().Objects.Select(o => o.Called));
        move.SwapObject(_library, 1, "Lance");
        move.ChangeObjects(_library, o => o.Add("Lance", "LeftHand", Xf.Identity));
        Assert.Equal(["Sword", "Sword on Head", "Lance on LeftHand"], move.ReadObjects().Objects.Select(o => o.Called));
    }

    private Move Passing(params ObjectHold[] holds)
    {
        var move = _project.AddMove(new MoveDescription("Pass", "", null, "R15 blocks"));
        move.ChangeObjects(_library, o => o.Add("Sword", "RightHand", new Xf(new Vector3(0.1f, 0, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f))));
        move.SaveVersion(_library, new Animation(1, [new KeyPose(0, Parts: new Dictionary<string, PartPose> { ["UpperTorso"] = new(), ["RightUpperArm"] = new(20) }), new KeyPose(1, Parts: new Dictionary<string, PartPose> { ["UpperTorso"] = new(5, 0, 20) })], Objects: holds), "Test", "Passes");
        return move;
    }

    private static Vector3 Direction(Take take, double time) => Vector3.Normalize(take.Place(time)["Sword itself"].Turn(take.Body.Objects[0].Tip!.Value));

    private static HeldObject Rod(string name, Vector3 way, float length) => new(name, [new Prop(name, "", Vector3.One * 0.2f + Vector3.Abs(way) * length, new Xf(way * length / 2, Quaternion.Identity), -way * length / 2, way * length / 2)]);
}
