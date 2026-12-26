using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class BaseChangeTests : IDisposable
{
    private static readonly string[] Arm = ["RightUpperArm", "RightLowerArm", "RightHand"];

    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;
    private readonly Library _library = Library.Load() is var all ? all with { Bodies = all.Skeletons } : null!;
    private readonly Project _project;
    private readonly Move _walk;
    private readonly Move _tired;
    private readonly Move _wave;

    public BaseChangeTests()
    {
        _project = Project.Create(Path.Combine(_folder, "p"), new ProjectDescription("P", ""));
        (_walk, _tired, _wave) = (Add("Walk"), Add("Tired"), Add("Wave"));
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private Move Add(string name) => _project.AddMove(new MoveDescription(name, "", null, "R15 blocks"));

    private void Save(Move move, double length, params (string Part, double Bend)[] bends) => move.SaveVersion(_library, new Animation(length,
        [new KeyPose(0, Parts: bends.ToDictionary(b => b.Part, b => new PartPose(b.Bend))), new KeyPose(length / 2, Parts: bends.ToDictionary(b => b.Part, b => new PartPose(b.Bend + 5)))], Loop: true).MarkedAlongTheLimb(), "AI", "x");

    private void Build()
    {
        Save(_walk, 1, ("LeftUpperLeg", 20), ("Head", 0));
        _tired.ChangeLayering(_library, _ => new Layering(Over: "walk", Additive: true), false);
        Save(_tired, 1, ("Head", 30));
        Save(_wave, 1, ("RightUpperArm", 60));
        _wave.ChangeLayering(_library, _ => new Layering(Arm, 4, "tired"), true);
    }

    [PersonFact]
    public void OnlyWhatIsNewIsReported()
    {
        Build();
        Assert.Equal(["Tired", "Wave"], _walk.FindBuiltOnThis().Select(m => m.Description.Name));
        Assert.Null(_tired.SinceBasesChanged(_library));
        Save(_walk, 1, ("LeftUpperLeg", 25), ("Head", 1));
        var calm = _tired.SinceBasesChanged(_library)!;
        Assert.Equal((2, 3), (Assert.Single(calm.Changes).From, calm.Changes[0].To));
        Assert.Empty(calm.Findings);
        Save(_walk, 1, ("LeftUpperLeg", 25), ("Head", 40));
        foreach (var move in new[] { _tired, _wave })
        {
            var after = move.SinceBasesChanged(_library)!;
            Assert.Equal((2, 4), (Assert.Single(after.Changes).From, after.Changes[0].To));
            Assert.Equal(move == _tired, after.Findings.Any(f => f is { Kind: "bend", Part: "Head" }));
        }
        Assert.Null(_walk.SinceBasesChanged(_library));
        Save(_tired, 1, ("Head", 5));
        Assert.Null(_tired.SinceBasesChanged(_library));
        Assert.Equal(["Tired", "Walk"], _wave.SinceBasesChanged(_library)!.Changes.Select(c => c.Base.Description.Name));
    }

    [PersonFact]
    public void ANewLengthAndAGoodPartAreReported()
    {
        Build();
        _tired.ChangeNotes(n => n.MarkGood(new Target("Head", null, null), "", 2));
        Save(_walk, 1.2, ("LeftUpperLeg", 20), ("Head", 12));
        var findings = _tired.SinceBasesChanged(_library)!.Findings;
        Assert.Contains(findings, f => f.Kind == "layer" && f.Text.Contains("Use 1.2"));
        Assert.Contains(findings, f => f is { Kind: "good", Level: Level.Look, Part: "Head" });
        _tired.AcceptBases();
        Assert.Null(_tired.SinceBasesChanged(_library));
        Assert.True(_tired.ReadLayering() is { Additive: true, Over: "walk", ByAi: false });
    }

    [PersonFact]
    public void AMergedExportHoldsTheWholeMotion()
    {
        Build();
        Assert.Equal((false, false, true), (_walk.CanMerge(), _tired.CanMerge(), _wave.CanMerge()));
        var (own, merged) = (_wave.Export(_library), _wave.Export(_library, merge: true));
        Assert.NotEqual(own.Path, merged.Path);
        Assert.Equal(Arm.Order(), Assert.Single(RobloxClip.Read(own.Path)).Parts.Order());
        var clip = Assert.Single(RobloxClip.Read(merged.Path));
        Assert.Equal("Wave merged", clip.Name);
        var body = RobloxFrames.On(_library.BodyCalled("R15 blocks"));
        var (read, shown) = (clip.Play("T", body), _wave.Layered(_library, _wave.Play(_library)));
        foreach (var time in new[] { 0, 0.3, 0.5, 0.9 })
            foreach (var part in new[] { "RightUpperArm", "Head", "LeftUpperLeg" }) Assert.InRange(read.Pose(time).GetValueOrDefault(part, Xf.Identity).DegreesTo(shown.Pose(time).GetValueOrDefault(part, Xf.Identity)), 0, 1);
        var all = Assert.Single(_project.ExportToRoblox(_library, _project.ReadMoves(), merge: true));
        Assert.Equal(["Tired", "Walk", "Wave merged"], RobloxClip.Read(all.Path).Select(c => c.Name).Order());
        Assert.Empty(merged.Jumps);
        Save(_walk, 0.8, ("LeftUpperLeg", 20));
        Assert.Contains(_wave.Export(_library, merge: true).Jumps, j => j.Contains("drift apart"));
        Assert.Empty(_wave.Export(_library).Jumps);
    }

    [PersonFact]
    public void ABaseOfAnAdditiveMoveIsNotDeleted()
    {
        Build();
        Assert.Contains("Tired would lose", Assert.Throws<ProjectProblem>(_walk.Delete).Message);
        Directory.Delete(_walk.Folder, true);
        Assert.Contains("is missing", Assert.Throws<ProjectProblem>(() => _tired.Export(_library)).Message);
    }
}
