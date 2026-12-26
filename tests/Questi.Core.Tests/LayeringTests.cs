using Questi.Core;

namespace Questi.Core.Tests;

public sealed class LayeringTests : IDisposable
{
    private static readonly string[] UpperBody = ["UpperTorso", "Head", "LeftUpperArm", "LeftLowerArm", "LeftHand", "RightUpperArm", "RightLowerArm", "RightHand"];

    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;
    private readonly Library _library = OfferingBlocks(Library.Load());

    private static Library OfferingBlocks(Library all) => all with { Bodies = all.Skeletons };

    public void Dispose() => Directory.Delete(_folder, true);

    [PersonFact]
    public void APartBringsEverythingThatHangsOnIt()
    {
        var body = Data.R15;
        Assert.Equal(UpperBody.Order(), Layering.Chosen(body, ["UpperTorso"], [])!.Order());
        Assert.Equal(["LeftFoot", "LeftHand", "LeftLowerArm", "LeftLowerLeg", "LeftUpperArm", "LeftUpperLeg"], Layering.Chosen(body, ["LeftUpperArm", "LeftUpperLeg"], [])!.Order());
        Assert.DoesNotContain("RightHand", Layering.Chosen(body, [], ["RightUpperArm"])!);
        Assert.Null(Layering.Chosen(body, [], []));
        Assert.Contains("no part \"Tail\"", Assert.Throws<ProjectProblem>(() => Layering.Chosen(body, ["Tail"], [])).Message);
        Assert.Throws<ProjectProblem>(() => Layering.Chosen(body, ["Head"], ["UpperTorso"]));
        Assert.Equal(["k3", "m3", "f3"], Layering.Chosen(Invented.Spider(), ["k3"], []));
    }

    [PersonFact]
    public void ClicksAddAndTakeAwayParts()
    {
        var (body, anatomy) = (Data.R15, new Anatomy(Data.R15));
        var legs = Layering.None.With("UpperTorso", false, body, anatomy);
        Assert.Equal(7, legs.Parts!.Count);
        Assert.Contains("LowerTorso", legs.Parts);
        Assert.Equal(["Head"], legs.With("Head", true, body, anatomy).Parts!.Except(legs.Parts));
        Assert.Null(legs.With("UpperTorso", false, body, anatomy).Parts);
        var one = new Layering(["Head"]);
        Assert.Same(one, one.With("Head", false, body, anatomy));
    }

    [PersonFact]
    public void AMoveOnTopKeepsItsPartsAndTheOneBelowGoesOn()
    {
        var walk = Play(1, true, ("LeftUpperLeg", 30), ("RightUpperArm", 20));
        var wave = Play(1.5, false, ("RightUpperArm", 120), ("LeftUpperLeg", 80), ("LowerTorso", 45));
        var passed = 0.0;
        var both = Mixed(walk, wave, new Layering(UpperBody)).InPlace(() => passed);
        foreach (var time in new[] { 0.2, 0.75, 1.3 })
        {
            Assert.Equal(0, both.Pose(time)["RightUpperArm"].DegreesTo(wave.Pose(time)["RightUpperArm"]), 3);
            Assert.Equal(0, both.Pose(time)["LeftUpperLeg"].DegreesTo(walk.Pose(time % 1)["LeftUpperLeg"]), 3);
            Assert.False(both.Pose(time).ContainsKey("LowerTorso"));
        }
        passed = 1.5;
        Assert.Equal(0, both.Pose(0.2)["LeftUpperLeg"].DegreesTo(walk.Pose(0.7)["LeftUpperLeg"]), 3);
        Assert.False(wave.Only(UpperBody).Pose(0.5).ContainsKey("LeftUpperLeg"));
    }

    [PersonFact]
    public void HoldsThatNeedOtherPartsAreLeftOut()
    {
        var take = new Animation(1, [new KeyPose(0, Parts: new Dictionary<string, PartPose> { ["RightUpperArm"] = new(20) })], -3,
            Planted: [new Planted("LeftFoot", 0, 1)], Reach: [new Reach("RightHand", 0.2, 0.8, On: "Head")]).Play("T", Data.R15);
        Assert.Empty(take.Only(UpperBody).Planted);
        Assert.Empty(take.Only(UpperBody).Reaches);
        Assert.Single(take.Only(["LowerTorso", .. UpperBody]).Reaches);
    }

    [PersonFact]
    public void TheExportHoldsOnlyItsPartsAndItsLayer()
    {
        var (wave, _) = Moves();
        var whole = File.ReadAllText(wave.ExportToRoblox(_library));
        Assert.Contains("LeftFoot", whole);
        Assert.Contains("<token name=\"Priority\">2</token>", whole);
        wave.ChangeLayering(_library, _ => new Layering(UpperBody, 4), true);
        var path = wave.ExportToRoblox(_library);
        var text = File.ReadAllText(path);
        Assert.DoesNotContain("LeftFoot", text);
        Assert.Contains("<token name=\"Priority\">3</token>", text);
        var clip = Assert.Single(RobloxClip.Read(path));
        Assert.Equal(UpperBody.Order(), clip.Parts.Order());
        var body = RobloxFrames.On(_library.BodyCalled("R15 blocks"));
        Assert.InRange(clip.Play("T", body).Pose(0.5)["RightUpperArm"].DegreesTo(wave.Play(_library).Pose(0.5)["RightUpperArm"]), 0, 1);
    }

    [PersonFact]
    public void WhatTheUserSetStays()
    {
        var (wave, _) = Moves();
        Assert.True(wave.ChangeLayering(_library, _ => new Layering(UpperBody, 4, "walk"), true).ByAi);
        Assert.Contains("You may change that", string.Join(" ", wave.WishesInWords()));
        wave.ChangeLayering(_library, l => l with { Layer = 5 }, false);
        Assert.Contains("The user set the layers", Assert.Throws<ProjectProblem>(() => wave.ChangeLayering(_library, _ => Layering.None, true)).Message);
        Assert.Contains("keep it", string.Join(" ", wave.WishesInWords()));
        wave.LetTheAiChooseLayers();
        Assert.Equal((5, "walk"), (wave.ReadLayering().Layer, wave.ReadLayering().Over));
        Assert.Equal(2, wave.ChangeLayering(_library, _ => new Layering(Layer: 2), true).Layer);
    }

    [PersonFact]
    public void WhatCannotBeLayeredIsRefused()
    {
        var (wave, _) = Moves();
        void Refused(Layering wanted, string message) => Assert.Contains(message, Assert.Throws<ProjectProblem>(() => wave.ChangeLayering(_library, _ => wanted, true)).Message);
        Refused(new Layering(UpperBody, 7), "from 1 to 6");
        Refused(new Layering(["Tail"]), "Tail");
        Refused(new Layering(UpperBody, 4, "wave"), "cannot be shown over");
        Refused(new Layering(UpperBody, 4, "nothing"), "walk");
        Refused(new Layering(Over: "walk"), "whole body");
        Assert.True(wave.ReadLayering().IsUsual);
    }

    [PersonFact]
    public void AMoveThatIsGoneIsNoProblem()
    {
        var (wave, walk) = Moves();
        wave.ChangeLayering(_library, _ => new Layering(UpperBody, 4, "walk"), true);
        Assert.True(wave.Layered(_library, wave.Play(_library)).Pose(0.25).ContainsKey("LeftUpperLeg"));
        Directory.Delete(walk.Folder, true);
        Assert.False(wave.Layered(_library, wave.Play(_library)).Pose(0.25).ContainsKey("LeftUpperLeg"));
    }

    private static LayerMix Mixed(Take under, Take upper, Layering layering) => new([new StackedMove("Under", under, Layering.None), new StackedMove("Upper", upper, layering)]);

    private (Move Wave, Move Walk) Moves()
    {
        var project = Project.Create(Path.Combine(_folder, "p"), new ProjectDescription("P", ""));
        var (wave, walk) = (project.AddMove(new MoveDescription("Wave", "", null, _library.BodyCalled("R15 blocks").Name)), project.AddMove(new MoveDescription("Walk", "", null, _library.BodyCalled("R15 blocks").Name)));
        wave.SaveVersion(_library, Bends(1.5, false, ("RightUpperArm", 120), ("LeftUpperLeg", 80)), "AI", "x");
        walk.SaveVersion(_library, Bends(1, true, ("LeftUpperLeg", 30), ("RightUpperArm", 20)), "AI", "x");
        return (wave, walk);
    }

    private static Take Play(double length, bool loops, params (string Part, double Bend)[] bends) => Bends(length, loops, bends).Play("T", Data.R15);

    private static Animation Bends(double length, bool loops, params (string Part, double Bend)[] bends) => new(length,
        [new KeyPose(0, Parts: bends.ToDictionary(b => b.Part, _ => new PartPose())), new KeyPose(length / 2, Parts: bends.ToDictionary(b => b.Part, b => new PartPose(b.Bend)))], Loop: loops);
}
