using Questi.Core;

namespace Questi.Core.Tests;

public sealed class ChangingTests
{
    private static readonly Rig Beast = Invented.Animal();

    private static Animation Nod { get; } = new Animation(1,
    [
        new(0, "ready", Parts: new Dictionary<string, PartPose> { ["neck"] = new(10, 5, 3), ["skull"] = new(4) }),
        new(0.5, "low", Parts: new Dictionary<string, PartPose> { ["neck"] = new(30, 5, 3) }),
        new(1, Like: "ready"),
    ], Stretches: [new Stretch("dip", 0.2, 0.6)], Delays: new Dictionary<string, double> { ["skull"] = 0.02 }).MarkedAlongTheLimb();

    private static ChangedAnimation Change(string text, Animation? on = null) => (on ?? Nod).ChangedBy(text, Beast);

    private static PartPose Part(Animation of, int pose, string part) => of.Poses[pose].Parts![part];

    private static string Problem(string text, Animation? on = null) => Assert.Throws<ProjectProblem>(() => Change(text, on)).Message;

    [Fact]
    public void OnlyTheGivenAngleChanges()
    {
        var (after, said) = Change("""{ "poses": [ { "at": 0.5, "parts": { "neck": { "twist": 20 } } } ] }""");
        Assert.Equal(new PartPose(30, 5, 20), Part(after, 1, "neck"));
        Assert.Equal(["0.5 s, neck: twist 3 to 20"], said);
        var expected = Nod with { Poses = [Nod.Poses[0], Nod.Poses[1] with { Parts = new Dictionary<string, PartPose> { ["neck"] = new(30, 5, 20) } }, Nod.Poses[2]] };
        Assert.Equal(expected.Write(), after.Write());
    }

    [Fact]
    public void APartThatOnlyPassesThroughKeepsItsOtherAngles()
    {
        var (after, _) = Change("""{ "poses": [ { "at": 0.25, "parts": { "neck": { "side": 9 } } } ] }""");
        Assert.Equal([0, 0.25, 0.5, 1], after.Poses.Select(p => p.At));
        var neck = Part(after, 1, "neck");
        Assert.InRange(neck.Bend, 19, 21);
        Assert.Equal((9, 3), (neck.Side, neck.Twist));
    }

    [Fact]
    public void APartThatIsCopiedKeepsItsOtherAngles()
    {
        var (after, _) = Change("""{ "poses": [ { "at": 1, "parts": { "neck": { "bend": 15 } } } ] }""");
        Assert.Equal(new PartPose(15, 5, 3), Part(after, 2, "neck"));
        Assert.Equal("ready", after.Poses[2].Like);
        var copied = Change("""{ "poses": [ { "at": 0.8, "like": "low", "parts": { "neck": { "twist": 1 } } } ] }""").Animation;
        Assert.Equal(new PartPose(30, 5, 1), Part(copied, 2, "neck"));
    }

    [Fact]
    public void PosesAreAddedMovedAndRemoved()
    {
        var (after, said) = Change("""{ "poses": [ { "name": "low", "to": 0.6 }, { "at": 0.51, "parts": { "skull": { "bend": 8 } } }, { "at": 1, "remove": true } ] }""");
        Assert.Equal([0, 0.51, 0.6], after.Poses.Select(p => p.At));
        Assert.Equal(["pose at 0.5 moved to 0.6", "pose at 0.51 added", "0.51 s, skull: bend 4 to 8", "pose at 1 removed"], said);
        Assert.Contains("very close to the one at 0.5", Change("""{ "poses": [ { "at": 0.51, "parts": { "skull": { "bend": 8 } } } ] }""").InWords[0]);
    }

    [Fact]
    public void NullTakesAway()
    {
        var after = Change("""{ "delays": { "skull": null, "neck": 0.01 }, "stretches": [ { "name": "dip", "remove": true } ], "poses": [ { "at": 0, "parts": { "skull": null, "neck": { "twist": null } } } ] }""").Animation;
        Assert.Equal(["neck"], after.Delays!.Keys);
        Assert.Null(after.Stretches);
        Assert.Equal(new PartPose(10, 5), Part(after, 0, "neck"));
        Assert.False(after.Poses[0].Parts!.ContainsKey("skull"));
    }

    [Fact]
    public void EntriesAreFoundByNameAndStart()
    {
        var on = Nod with { Planted = [new("paw0", 0, 0.3), new("paw0", 0.6, 1), new("paw1", 0, 1)], Reach = [new("skull", 0.2, 0.4, [0, 1, 2])] };
        var after = Change("""{ "planted": [ { "part": "paw1", "to": 0.8 }, { "part": "paw0", "from": 0.6, "remove": true }, { "part": "paw2", "from": 0.1, "to": 0.5 } ], "reach": [ { "point": "skull", "place": null, "on": "paw1" } ] }""", on).Animation;
        Assert.Equal([new("paw0", 0, 0.3), new("paw1", 0, 0.8), new("paw2", 0.1, 0.5)], after.Planted!);
        Assert.Equal((null, "paw1", 0.2, 0.4), (after.Reach![0].Place, after.Reach[0].On, after.Reach[0].From, after.Reach[0].To));
        Assert.Contains("0 or 0.6", Problem("""{ "planted": [ { "part": "paw0", "to": 0.2 } ] }""", on));
        Assert.Contains("begins at 0, 0.6", Problem("""{ "planted": [ { "part": "paw0", "from": 0.4, "remove": true } ] }""", on));
    }

    [Fact]
    public void SettingsChangeOneByOne()
    {
        var after = Change("""{ "loop": true, "travel": [0, 2] }""").Animation;
        Assert.True(after.Loop);
        Assert.Equal([0, 2], after.Travels!);
        var back = Change("""{ "loop": null, "travel": null, "delays": null }""", after).Animation;
        Assert.Equal((false, null, null), (back.Loop, back.Travels, back.Delays));
    }

    [Fact]
    public void WhatElseChangesIsSaid()
    {
        var after = Change("""{ "poses": [ { "name": "ready", "parts": { "skull": { "bend": 12 } } } ] }""").Animation;
        Assert.Equal(["The pose at 1 changed as well, it is like \"ready\": skull."], after.SpreadFrom(Nod, Beast));
        var spider = Invented.Spider();
        var walk = new Animation(1, [new(0, Parts: new Dictionary<string, PartPose> { ["k0"] = new(5) }), new(0.5, Parts: new Dictionary<string, PartPose> { ["k0"] = new(20) })], Loop: true, Repeat: [new Repeat("k0", "k1", 0.5)]).MarkedAlongTheLimb();
        var changed = walk.ChangedBy("""{ "poses": [ { "at": 0.5, "parts": { "k0": { "bend": 25 } } } ] }""", spider).Animation;
        Assert.Contains("k1 changed as well, k1 repeats k0", Assert.Single(changed.SpreadFrom(walk, spider)));
    }

    [Theory]
    [InlineData("""{ "poses": [ { "at": 0.4, "remove": true } ] }""", "0, 0.5, 1")]
    [InlineData("""{ "poses": [ { "name": "high", "parts": { "neck": {} } } ] }""", "\"high\"")]
    [InlineData("""{ "poses": [ { "parts": { "neck": {} } } ] }""", "\"at\"")]
    [InlineData("""{ "poses": [ { "at": 0.5, "parts": { "skull": null } } ] }""", "does not write skull")]
    [InlineData("""{ "poses": { "at": 0.5 } }""", "list")]
    [InlineData("""{ "poses": [ 3 ] }""", "{ }")]
    [InlineData("""{ "poses": [ { "at": "soon" } ] }""", "cannot be read")]
    [InlineData("""{ "poses": [ { "at": 0.5, "parts": { "neck": { "twist": 3 } } } ] }""", "same")]
    [InlineData("""{ "poses": [ { "at": 0.5, "parts": { "neck": { "bnd": 3 } } } ] }""", "bnd")]
    [InlineData("""{ "speed": 3 }""", "speed")]
    [InlineData("""{ "stretches": [ { "from": 3 } ] }""", "needs \"name\"")]
    [InlineData("[]", "{ }")]
    [InlineData("nothing", "cannot be read")]
    public void AWrongChangeSaysWhy(string text, string why) => Assert.Contains(why, Problem(text));
}
