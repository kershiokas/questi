using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class VersionLayersTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;
    private readonly Library _library = Library.Load() is var all ? all with { Bodies = all.Skeletons } : null!;
    private readonly Project _project;
    private readonly Move _walk;
    private readonly Move _tired;

    public VersionLayersTests()
    {
        _project = Project.Create(Path.Combine(_folder, "p"), new ProjectDescription("P", ""));
        (_walk, _tired) = (Add("Walk"), Add("Tired"));
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private static Layering Added(string over) => new(Over: over, Additive: true);

    private Move Add(string name) => _project.AddMove(new MoveDescription(name, "", null, "R15 blocks"));

    private static Animation Nod(double bend) => new Animation(1, [new KeyPose(0, Parts: new Dictionary<string, PartPose> { ["Head"] = new(bend) })], Loop: true).MarkedAlongTheLimb();

    private void Save(Move move, double bend) => move.SaveVersion(_library, Nod(bend), "AI", "x");

    private double Head(Move move, int? version = null) => Math.Round(new BodyAngles(_library.BodyCalled("R15 blocks")).Read("Head", move.PlayShown(_library, version).Pose(0)["Head"].Rotation).Bend);

    [PersonFact]
    public void AFinishedMoveKeepsPlayingWhenTheAiSwitches()
    {
        Save(_walk, 10);
        Save(_tired, 40);
        _tired.ChangeLayering(_library, _ => Added("walk"), true);
        Assert.Equal(40, Head(_tired));
        Assert.Contains("Version 2 is not additive", _tired.MeansSomethingElse(2));
        Assert.Contains("Write the whole animation anew", Assert.Throws<ProjectProblem>(() => _tired.ChangeDraft(_library, "{\"poses\":[{\"at\":0,\"parts\":{\"Head\":{\"bend\":3}}}]}")).Message);
        _tired.KeepDraft(_library, Nod(5));
        Assert.Equal(15, Math.Round(new BodyAngles(_library.BodyCalled("R15 blocks")).Read("Head", _tired.Shown(_library, _tired.PlayDraft(_library)).Pose(0)["Head"].Rotation).Bend));
        _tired.ChangeDraft(_library, "{\"poses\":[{\"at\":0,\"parts\":{\"Head\":{\"bend\":7}}}]}");
        _tired.SaveVersion(_library, _tired.ReadDraft(), "AI", "x");
        Assert.Equal((40, 17), (Head(_tired, 2), Head(_tired, 3)));
        Assert.Null(_tired.MeansSomethingElse(3));
        _tired.ChangeLayering(_library, _ => Layering.None, true);
        Assert.Equal((40, 17, true), (Head(_tired, 2), Head(_tired, 3), _tired.NewestLayers.Additive));
        _tired.ChangeLayering(_library, _ => Added("walk"), true);
        Assert.Null(_tired.MeansSomethingElse(3));
    }

    [PersonFact]
    public void GoingBackBringsTheSettingBack()
    {
        Save(_walk, 10);
        Save(_tired, 40);
        _tired.ChangeLayering(_library, _ => Added("walk"), true);
        Save(_tired, 5);
        Assert.Equal(4, _tired.GoBackTo(_library, 2));
        Assert.Equal((40, 15, 40), (Head(_tired, 2), Head(_tired, 3), Head(_tired, 4)));
        Assert.Null(_tired.BuiltOn);
        _tired.SaveTuned(_library, _tired.ReadPrecisely(_library, 3), 3, ["slower"]);
        Assert.Equal((40, 15), (Head(_tired, 4), Head(_tired, 5)));
        Assert.Equal("Added to Walk", _tired.BuiltOn);
    }

    [PersonFact]
    public void ASwitchByTheUserCountsFromTheNextVersionToo()
    {
        Save(_walk, 10);
        _tired.ChangeLayering(_library, _ => Added("walk"), false);
        Save(_tired, 5);
        Save(_tired, 6);
        _tired.ChangeLayering(_library, l => l with { Parts = ["Head"] }, false);
        Assert.Equal((null, "Head"), (_tired.LayeringOf(2).Parts, Assert.Single(_tired.NewestLayers.Parts!)));
        _tired.ChangeLayering(_library, l => l with { Additive = false }, false);
        Assert.Equal((15, 16), (Head(_tired, 2), Head(_tired, 3)));
        Assert.False(_tired.NextLayers!.Additive);
        Assert.Contains(_tired.WishesInWords(), w => w.Contains("Version 3 is added to \"walk\", the next one is not"));
        _tired.ChangeLayering(_library, l => l with { Layer = 5 }, false);
        Assert.Equal((16, 5, false), (Head(_tired), _tired.NextLayers!.Layer, _tired.NextLayers!.Additive));
        _tired.ChangeLayering(_library, l => l with { Parts = null, Additive = true }, false);
        Assert.Null(_tired.NextLayers);
        Assert.Null(_tired.ReadLayering().Versions);
    }

    [PersonFact]
    public void MergingMakesAMoveOfItsOwn()
    {
        Save(_walk, 10);
        Assert.Contains("nothing to merge", Assert.Throws<ProjectProblem>(() => _walk.MergeLayers(_library)).Message);
        _walk.ChangeObjects(_library, o => o.Add("Sword", "RightHand", Xf.Identity));
        _walk.SaveVersion(_library, new Animation(1, [new KeyPose(0, Parts: Arms(40, 60)), new KeyPose(0.5, Parts: Arms(50, 75))], -3, Loop: true, Planted: [new Planted("LeftFoot", 0, 0.6)],
            Objects: [new ObjectHold("Sword", 0, new Limbs("RightHand", ["LeftHand"]))]).MarkedAlongTheLimb(), "AI", "x");
        _tired.ChangeLayering(_library, _ => Added("walk"), false);
        _tired.SaveVersion(_library, new Animation(1, [new KeyPose(0, Parts: new Dictionary<string, PartPose> { ["UpperTorso"] = new(15), ["LowerTorso"] = new(0, 0, 0, [0, -0.2, 0]) }), new KeyPose(0.5, Parts: new Dictionary<string, PartPose> { ["Head"] = new(20) })], Loop: true).MarkedAlongTheLimb(), "AI", "x");
        var before = _tired.PlayShown(_library);
        var places = Places(before);
        Assert.Equal(3, _tired.MergeLayers(_library));
        Assert.Equal((null, null, true), (_tired.BuiltOn, _tired.NextLayers, _tired.LayeringOf(2).Additive));
        Assert.Equal("Merged with Walk", _tired.ReadVersion(3)!.Changes);
        Close(places, Places(_tired.PlayShown(_library)), 0.05f);
        Close(places, Places(_tired.PlayShown(_library, 2)), 1e-3f);
        Save(_walk, 80);
        Close(places, Places(_tired.PlayShown(_library)), 0.05f);
        Assert.Equal(4, _tired.GoBackTo(_library, 2));
        Assert.Equal("Added to Walk", _tired.BuiltOn);

        static Dictionary<string, PartPose> Arms(double upper, double lower) => new() { ["RightUpperArm"] = new(upper), ["RightLowerArm"] = new(lower), ["LeftUpperArm"] = new(upper), ["LeftLowerArm"] = new(lower) };
        static List<(string Name, Vector3 Place)> Places(Take take) => new[] { 0, 0.2, 0.45, 0.8 }.SelectMany(t => take.Place(t) is var world
            ? take.Body.Parts.Keys.Select(p => (Name: $"{p} at {t}", world[p].Position)).Append(($"Sword at {t}", take.Body.Objects.Single() is { IsLoose: true } loose ? world[loose.Key].Position : (world["RightHand"] * take.Body.Objects[0].Offset).Position)) : []).ToList();
        static void Close(List<(string Name, Vector3 Place)> was, List<(string Name, Vector3 Place)> now, float near)
        {
            foreach (var (one, other) in was.Zip(now)) Assert.True(Vector3.Distance(one.Place, other.Place) <= near, $"{one.Name} is {Vector3.Distance(one.Place, other.Place)} off");
        }
    }

    [PersonFact]
    public void AMergedWalkStillTravels()
    {
        _walk.SaveVersion(_library, Nod(10) with { Travels = [0.5, 3] }, "AI", "x");
        _tired.ChangeLayering(_library, _ => Added("walk"), false);
        Save(_tired, 5);
        var before = Travel.PerRound(_tired.PlayShown(_library));
        _tired.MergeLayers(_library);
        Assert.True(Vector3.Distance(new Vector3(0.5f, 0, -3), before) < 0.01f);
        Assert.True(Vector3.Distance(before, Travel.PerRound(_tired.PlayShown(_library))) < 0.01f);
        Assert.Equal(15, Head(_tired));
        Assert.DoesNotContain(_tired.Check(_library, _tired.Play(_library)).Findings, f => f.Level == Level.Problem);
        Assert.Contains("per second", Assert.Single(_tired.Export(_library, inPlace: true).Speeds));
    }

    [PersonFact]
    public void AnOldSettingThatWouldGoInACircleIsRefused()
    {
        Save(_walk, 10);
        _tired.ChangeLayering(_library, _ => Added("walk"), true);
        Save(_tired, 5);
        _tired.ChangeLayering(_library, _ => Layering.None, true);
        Save(_tired, 40);
        _walk.ChangeLayering(_library, _ => Added("tired"), true);
        Save(_walk, 1);
        Assert.Equal(41, Head(_walk));
        Assert.Contains("cannot be added to any more", Assert.Throws<ProjectProblem>(() => _tired.GoBackTo(_library, 2)).Message);
        Assert.Equal((3, 40), (_tired.LatestVersion, Head(_tired)));
    }

    [PersonFact]
    public void AGoodPartIsComparedAsItLooks()
    {
        Save(_walk, 10);
        Save(_tired, 40);
        _tired.ChangeNotes(n => n.MarkGood(new Target("Head", null, null), "", 2));
        _tired.ChangeLayering(_library, _ => Added("walk"), true);
        Save(_tired, 30);
        Assert.DoesNotContain(_tired.Check(_library, _tired.Play(_library)).Findings, f => f.Kind == "good");
        Save(_tired, 5);
        Assert.Contains(_tired.Check(_library, _tired.Play(_library)).Findings, f => f is { Kind: "good", Part: "Head" });
    }

    [PersonFact]
    public void MovesStandUnderTheirBase()
    {
        var (nod, alone) = (Add("Deep nod"), Add("Bow"));
        _tired.ChangeLayering(_library, _ => Added("walk"), false);
        nod.ChangeLayering(_library, _ => new Layering(["Head"], Over: "tired"), false);
        foreach (var move in new[] { _walk, _tired, nod, alone }) Save(move, 5);
        Assert.Equal([("Bow", 0), ("Walk", 0), ("Tired", 1), ("Deep nod", 2)], _project.ReadMoveTree().Select(m => (m.Move.Description.Name, m.Depth)));
        Assert.Equal("Over Tired", nod.BuiltOn);
        Directory.Delete(_walk.Folder, true);
        Assert.Equal([("Bow", 0), ("Tired", 0), ("Deep nod", 1)], _project.ReadMoveTree().Select(m => (m.Move.Description.Name, m.Depth)));
    }
}
