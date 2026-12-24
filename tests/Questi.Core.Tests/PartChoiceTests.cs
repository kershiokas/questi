using Questi.Core;

namespace Questi.Core.Tests;

public sealed class PartChoiceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;
    private readonly Anatomy _anatomy = new(Data.R15);

    public void Dispose() => Directory.Delete(_folder, true);

    [PersonFact]
    public void ClicksAddAndTakeAwayParts()
    {
        var choice = PartChoice.Only("LeftFoot").Toggled("RightFoot", _anatomy).Toggled("Head", _anatomy);
        Assert.Equal(["LeftFoot", "RightFoot", "Head"], choice.Parts(_anatomy));
        Assert.Equal("LeftFoot, RightFoot and Head", choice.On(Target.Everything, _anatomy).Named);
        choice = choice.Toggled("RightFoot", _anatomy);
        Assert.Equal("LeftFoot and Head, whole move", choice.On(Target.Everything, _anatomy).InWords);
        choice = choice.Toggled("Head", _anatomy);
        Assert.Equal(new Target("LeftFoot", null, null), choice.On(Target.Everything, _anatomy));
        Assert.Equal(Target.Everything, choice.Toggled("LeftFoot", _anatomy).On(Target.Everything, _anatomy));
    }

    [PersonFact]
    public void WholeLimbsWorkForSeveral()
    {
        var choice = PartChoice.Only("LeftHand").Toggled("RightLowerLeg", _anatomy) with { WholeLimbs = true };
        Assert.True(choice.HasMore(_anatomy));
        Assert.Equal(["LeftUpperArm", "LeftLowerArm", "LeftHand", "RightUpperLeg", "RightLowerLeg", "RightFoot"], choice.Parts(_anatomy));
        Assert.Equal("LeftUpperArm to LeftHand and RightUpperLeg to RightFoot", choice.Name(_anatomy));
        Assert.Equal(["RightUpperLeg", "RightLowerLeg", "RightFoot"], choice.Toggled("LeftUpperArm", _anatomy).Parts(_anatomy));
        var named = new Anatomy(Data.R15 with { Setup = Setup.None.Named(["LeftUpperArm", "RightUpperArm"], "arm") });
        Assert.Equal("left arm and right arm", (PartChoice.Only("LeftHand").Toggled("RightHand", named) with { WholeLimbs = true }).Name(named));
    }

    [PersonFact]
    public void ACommentKeepsSeveralParts()
    {
        var target = PartChoice.Only("LeftFoot").Toggled("RightFoot", _anatomy).On(new Target(null, 0.2, 0.4), _anatomy);
        var project = Project.Create(Path.Combine(_folder, "p"), new ProjectDescription("P", ""));
        var move = project.AddMove(new MoveDescription("M", "", null, "R15 blocks"));
        move.ChangeNotes(n => n.Add(target, "higher", 1));
        var read = Assert.Single(move.ReadNotes().Comments).Target;
        Assert.Equal(["LeftFoot", "RightFoot"], read.AllParts);
        Assert.Equal("LeftFoot and RightFoot, 0.200 to 0.400 s", read.InWords);
    }

    [PersonFact]
    public void VersionsRememberWhatTheyCost()
    {
        var library = Library.Load();
        var project = Project.Create(Path.Combine(_folder, "p"), new ProjectDescription("P", ""));
        var (first, second) = (project.AddMove(new MoveDescription("A", "", null, "R15 blocks")), project.AddMove(new MoveDescription("B", "", null, "R15 blocks")));
        void Save(Move move, string by) => move.SaveVersion(library, new Animation(1, [new KeyPose(0, Parts: new Dictionary<string, PartPose> { ["Head"] = new(5) })]), by, "x");
        Save(first, "AI");
        var before = project.LatestVersions();
        Save(first, "AI");
        Save(first, "User");
        project.AddCosts(before, "AI", new AiUsage(9100, 80_000, 950), TimeSpan.FromSeconds(12));
        Assert.Equal([3], first.ReadCosts().Keys);
        Assert.Equal("9.1k in, 80k cached, 950 out", first.ReadCosts()[3].InWords);
        Assert.Empty(second.ReadCosts());
        before = project.LatestVersions();
        Save(first, "AI");
        Save(second, "AI");
        project.AddCosts(before, "AI", new AiUsage(15_000, 0, 2000), TimeSpan.FromSeconds(30));
        Assert.EndsWith("for 2 versions", second.ReadCosts()[2].InWords);
        Assert.Equal([3, 5], first.ReadCosts().Keys.Order());
        File.WriteAllText(Path.Combine(second.Folder, "costs.json"), "broken");
        Assert.Empty(second.ReadCosts());
    }
}
