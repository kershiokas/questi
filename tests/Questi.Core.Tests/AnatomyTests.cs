using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public class AnatomyTests
{
    [PersonFact]
    public void ReadsAPersonFromItsJoints()
    {
        var person = new Anatomy(Data.R15);
        Assert.Equal(["LowerTorso", "UpperTorso"], person.Trunk);
        Assert.Equal(5, person.Chains.Count);
        Assert.Equal(["LeftFoot", "RightFoot"], person.Chains.Where(c => c.OnFloor).Select(c => c.Parts[^1]).Order());
        Assert.Equal(["RightUpperArm", "RightLowerArm", "RightHand"], person.LimbOf("RightLowerArm"));
        Assert.Equal(("LeftHand", null), (person.TwinOf("RightHand"), person.TwinOf("Head")));
        foreach (var part in Data.R15.Joints.Select(j => j.Part)) Assert.Equal(part.StartsWith("Left"), person.IsLeft(part));
    }

    [PersonFact]
    public void NamesDoNotMatter()
    {
        var number = 0;
        var names = Data.R15.Joints.ToDictionary(j => j.Part, _ => $"bone_{number++:000}");
        var renamed = new Anatomy(Renamed(Data.R15, names));
        var person = new Anatomy(Data.R15);
        Assert.Equal(person.Trunk.Select(p => names[p]), renamed.Trunk);
        foreach (var part in names.Keys)
        {
            Assert.Equal(person.TwinOf(part) is { } twin ? names[twin] : null, renamed.TwinOf(names[part]));
            Assert.Equal(person.IsLeft(part), renamed.IsLeft(names[part]));
        }
    }

    [PersonFact]
    public void MirrorWorksWithoutLeftAndRightInTheNames()
    {
        var names = Data.R15.Joints.ToDictionary(j => j.Part, j => $"x{j.Part.GetHashCode():x}");
        var body = Renamed(Data.R15, names);
        Animation Pose(Func<string, string> name) => new(1,
        [
            new KeyPose(0, "a", Parts: new Dictionary<string, PartPose> { [name("RightUpperArm")] = new(50, 20, 10), [name("UpperTorso")] = new(5, 8, 15) }),
            new KeyPose(1, Like: "a", Mirror: true),
        ]);
        var (plain, renamed) = (Pose(p => p).Play("T", Data.R15).Pose(1), Pose(p => names[p]).Play("T", body).Pose(1));
        foreach (var (part, place) in plain) Assert.Equal(0, place.DegreesTo(renamed[names[part]]), 2);
    }

    [Fact]
    public void ReadsASpider()
    {
        var spider = new Anatomy(Invented.Spider());
        Assert.Equal(["belly"], spider.Trunk);
        Assert.Equal(8, spider.Chains.Count);
        Assert.All(spider.Chains, c => Assert.True(c.OnFloor && c.Parts.Count == 3));
        Assert.Equal(("f3", "f7"), (spider.TwinOf("f2"), spider.TwinOf("f6")));
        Assert.True(spider.IsLeft("m5") && !spider.IsLeft("m4"));
        Assert.Equal(4, spider.InWords().Count(l => l.StartsWith("Pair on belly, stands on the floor")));
    }

    [Fact]
    public void FingersBelongToTheArm()
    {
        var parts = new List<(string, string, Vector3, Vector3, Vector3)> { ("chest", "root", new(0, 0, 0), new(0, 0.5f, 0), new(1, 1, 0.5f)) };
        foreach (var (letter, side) in new[] { ("a", 1f), ("b", -1f) })
        {
            parts.Add(($"{letter}arm", "chest", new(side * 0.6f, 0.9f, 0), new(side * 1.2f, 0.9f, 0), new(1.2f, 0.3f, 0.3f)));
            parts.Add(($"{letter}palm", $"{letter}arm", new(side * 1.8f, 0.9f, 0), new(side * 2, 0.9f, 0), new(0.4f, 0.1f, 0.4f)));
            for (var finger = 0; finger < 3; finger++)
                parts.Add(($"{letter}{finger}", $"{letter}palm", new(side * 2.2f, 0.9f, finger * 0.15f - 0.15f), new(side * 2.4f, 0.9f, finger * 0.15f - 0.15f), new(0.4f, 0.1f, 0.1f)));
        }
        var body = new Anatomy(Invented.Build(parts));
        Assert.Equal(["chest"], body.Trunk);
        Assert.Equal(["aarm", "apalm", "a0", "a1", "a2"], body.LimbOf("a1"));
        Assert.Equal(("bpalm", "b2"), (body.TwinOf("apalm"), body.TwinOf("a2")));
        Assert.Equal(8, body.Chains.Count);
    }

    [PersonFact]
    public void ReadsBodiesWithoutPairsAndOneSidedOnes()
    {
        var links = Enumerable.Range(0, 5).Select(i => ($"link{i}", i == 0 ? "root" : $"link{i - 1}", new Vector3(0, i, 0), new Vector3(0, i + 0.5f, 0), new Vector3(0.3f, 1, 0.3f))).ToList();
        var arm = new Anatomy(Invented.Build(links));
        Assert.Empty(arm.Trunk);
        var chain = Assert.Single(arm.Chains);
        Assert.Equal(5, chain.Parts.Count);
        Assert.Equal(5, chain.Reach, 2);
        Assert.False(chain.OnFloor);
        Assert.Equal("Single on root, reach 5.0: link0 > link1 > link2 > link3 > link4", Assert.Single(arm.InWords()));

        var oneArmed = Data.R15 with { Joints = Data.R15.Joints.Where(j => j.Part is not ("LeftUpperArm" or "LeftLowerArm" or "LeftHand")).ToList() };
        var read = new Anatomy(oneArmed with { Parts = Data.R15.Parts.Where(p => oneArmed.Joints.Any(j => j.Part == p.Key)).ToDictionary() });
        Assert.Null(read.TwinOf("RightHand"));
        Assert.False(read.IsLeft("RightHand"));
        Assert.Equal("LeftFoot", read.TwinOf("RightFoot"));
    }

    [PersonFact]
    public void AWholeLimbIsKeptInTheCommentAndNamedFromEndToEnd()
    {
        var target = new Target("RightLowerArm", 0, 0.5) { Parts = new Anatomy(Data.R15).LimbOf("RightLowerArm") };
        Assert.Equal("RightUpperArm to RightHand, 0.000 to 0.500 s", target.InWords);
        Assert.Equal(["RightLowerArm"], new Target("RightLowerArm", 0, 0.5).AllParts);
        var folder = Directory.CreateTempSubdirectory("questi_test_").FullName;
        try
        {
            var move = Project.Create(folder, new ProjectDescription("P", "")).AddMove(new MoveDescription("M", "", null, "R15"));
            move.ChangeNotes(n => n.Add(target, "Softer", 1).Add(new Target("Head", null, null), "Up", 1));
            var read = move.ReadNotes().Comments;
            Assert.Equal(target.AllParts, read[0].Target.AllParts);
            Assert.Null(read[1].Target.Parts);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [PersonFact]
    public void AGoodLimbIsWatchedFromEndToEnd()
    {
        Take Hand(double bend) => new Animation(1, [new KeyPose(0, Parts: new Dictionary<string, PartPose> { ["RightHand"] = new(bend) })]).Play("T", Data.R15);
        IEnumerable<Finding> Changed(Target target) => new MotionCheck(Hand(30), JointLimits.None, [(new GoodPart(1, 1, target, "", default), Hand(0))]).Run().Where(f => f.Kind == "good");
        Assert.Empty(Changed(new Target("RightUpperArm", null, null)));
        Assert.Equal("RightHand", Assert.Single(Changed(new Target("RightUpperArm", null, null) { Parts = new Anatomy(Data.R15).LimbOf("RightUpperArm") })).Part);
    }

    private static Rig Renamed(Rig body, Dictionary<string, string> names) => body with
    {
        Joints = body.Joints.Select(j => j with { Part = names[j.Part], Parent = names.GetValueOrDefault(j.Parent, j.Parent) }).ToList(),
        Parts = body.Parts.ToDictionary(p => names[p.Key], p => p.Value),
    };
}
