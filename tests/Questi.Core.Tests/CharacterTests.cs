using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class CharacterTests : IDisposable
{
    private const string Partner = "Partner";
    private static readonly Library Library = Library.Load();
    private static readonly Rig Person = Library.BodyCalled("R15 blocks");
    private static readonly Xf Opposite = new(new Vector3(0.4f, 0, -4), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 2.4f));
    private static readonly double Ground = Math.Round(Person.LowestPoint(Person.Solve(new Dictionary<string, Xf>())), 3);

    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private static Rig Two(Rig first, Rig second) => Rig.Together(first, [new Member(Partner, second, Opposite)]);

    private static string Pose(string at, string prefix, string parts) => $"{{ \"at\": {at}, \"parts\": {{ {string.Join(", ", parts.Split(';').Select(p => $"\"{prefix}{p.Trim()}"))} }} }}";

    private static Animation Written(string prefix, string extra, string who = "")
    {
        var poses = string.Join(",\n", new[]
        {
            Pose("0", prefix, "LowerTorso\": {}; LeftUpperArm\": {}; RightUpperLeg\": {}; RightLowerLeg\": {}; LeftUpperLeg\": {}; LeftLowerLeg\": {}; UpperTorso\": {}"),
            Pose("0.4", prefix, "LowerTorso\": { \"move\": [0.3, -0.4, 0.5], \"twist\": 20 }; LeftUpperArm\": { \"bend\": 80, \"side\": 25 }; RightUpperLeg\": { \"bend\": 30 }; RightLowerLeg\": { \"bend\": -50 }; UpperTorso\": { \"side\": 15 }"),
            Pose("1", prefix, "LowerTorso\": { \"move\": [0.6, 0, 1.1] }; LeftUpperArm\": { \"bend\": 10 }; RightUpperLeg\": {}; RightLowerLeg\": {}; UpperTorso\": {}"),
        });
        return Animation.Parse($"{{ \"length\": 1, \"floor\": {Ground.ToString(System.Globalization.CultureInfo.InvariantCulture)}, {extra.Replace("@", prefix).Replace("#", who)} \"poses\": [{poses}] }}", "test");
    }

    private static void SameMotion(Take alone, Take together, Member member, float close = 2e-3f, double turned = 0.2)
    {
        foreach (var time in alone.Times(30))
        {
            var (own, all) = (alone.Place(time), together.Place(time));
            foreach (var part in alone.Body.Parts.Keys)
            {
                var (wanted, found) = (member.Place * own[part], all[member.Prefix + part]);
                Assert.True((wanted.Position - found.Position).Length() < close, $"{part} at {time}: {wanted.Position} and {found.Position}");
                Assert.True(wanted.DegreesTo(found) < turned, $"{part} at {time}: {wanted.DegreesTo(found)} degrees");
            }
        }
    }

    [PersonTheory]
    [InlineData("")]
    [InlineData("\"planted\": [{ \"part\": \"@LeftFoot\", \"from\": 0, \"to\": 1 }, { \"part\": \"@RightFoot\", \"from\": 0, \"to\": 0.5, \"toes\": true }],")]
    [InlineData("\"flight\": [{ \"from\": 0.4, \"to\": 0.8#}],")]
    [InlineData("\"planted\": [{ \"part\": \"@LeftFoot\", \"from\": 0.1, \"to\": 0.9, \"carries\": true }],")]
    [InlineData("\"reach\": [{ \"point\": \"@RightHand\", \"from\": 0.2, \"to\": 0.8, \"on\": \"@Head\", \"place\": [0.4, 0.1, 0.8] }], \"turn\": [{ \"point\": \"@Head\", \"from\": 0.1, \"to\": 0.9, \"on\": \"@LeftHand\" }],")]
    [InlineData("\"repeat\": [{ \"limb\": \"@LeftUpperArm\", \"on\": \"@RightUpperArm\", \"later\": 0.1 }], \"delays\": { \"@UpperTorso\": 0.03 },")]
    public void ASecondCharacterMovesAsItWouldAlone(string extra)
    {
        var body = Two(Person, Person);
        var alone = Written("", extra).Play("alone", Person);
        var together = Written("Partner ", extra, ", \"who\": \"Partner\" ").Play("together", body);
        SameMotion(alone, together, body.Members[1]);
        SameMotion(Take.Empty("rest", Person, 1), together, body.Members[0]);
        var first = Written("", extra).Play("first", body);
        SameMotion(alone, first, body.Members[0], 1e-4f);
    }

    [PersonFact]
    public void BothMayMoveAtOnceEachInItsOwnFlight()
    {
        var body = Two(Person, Person);
        var one = Written("", "\"flight\": [{ \"from\": 0.4, \"to\": 0.8 }],");
        var other = Written("Partner ", "");
        var both = one with
        {
            Poses = one.Poses.Zip(other.Poses, (a, b) => a with { Parts = a.Parts!.Concat(b.Parts!).ToDictionary() }).ToList(),
            Flight = [.. one.Flight!, new Flight(0.5, 0.9, null, Partner)],
        };
        var take = both.Play("both", body);
        SameMotion(one.Play("one", Person), take, body.Members[0]);
        SameMotion(Written("", "\"flight\": [{ \"from\": 0.5, \"to\": 0.9 }],").Play("other", Person), take, body.Members[1]);
        Assert.Equal(both.Write(), Animation.Parse(both.Write(), "again").Write());
        Assert.Contains("nobody", Assert.Throws<ProjectProblem>(() => (one with { Flight = [new Flight(0.4, 0.8, null, "nobody")] }).Play("x", body)).Message);
        Assert.Equal([Partner], both.WithLength(2).Flight!.Select(f => f.Who).OfType<string>());
    }

    [PersonFact]
    public void ChecksFindTheSameMistakesOnBoth()
    {
        const string extra = "\"planted\": [{ \"part\": \"@LeftFoot\", \"from\": 0, \"to\": 1 }],";
        var body = Two(Person, Person);
        var alone = new MotionCheck(Written("", extra).Play("alone", Person), Library.Limits).Run().Where(f => f.Kind != "still").Select(f => (f.Kind, f.Part, f.From)).Order().ToList();
        var together = new MotionCheck(Written("Partner ", extra).Play("together", body), Library.Limits).Run().Where(f => f.Kind != "still").Select(f => (f.Kind, body.OwnName(f.Part), f.From)).Order().ToList();
        Assert.NotEmpty(alone);
        Assert.Equal(alone, together);
    }

    [PersonFact]
    public void BodiesGoingThroughEachOtherAreFound()
    {
        var close = Rig.Together(Person, [new Member(Partner, Person, Opposite with { Position = new Vector3(0, 0, -0.6f) })]);
        var walk = Animation.Parse("{ \"length\": 1, \"poses\": [{ \"at\": 0, \"parts\": { \"LowerTorso\": { \"move\": [0, 0, -2] } } }, { \"at\": 1, \"parts\": { \"LowerTorso\": {} } }] }", "walk").Play("walk", close);
        Assert.Contains(new MotionCheck(walk, Library.Limits).Run(), f => f.Kind == "through" && f.Text.Contains("Partner "));
    }

    [PersonFact]
    public void AHandReachesTheOtherCharacter()
    {
        var body = Rig.Together(Person, [new Member(Partner, Person, Opposite with { Position = new Vector3(0, 0, -1.5f), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI) })]);
        var take = Animation.Parse("{ \"length\": 1, \"reach\": [{ \"point\": \"RightHand\", \"from\": 0.3, \"to\": 1, \"on\": \"Partner UpperTorso\" }], \"poses\": [{ \"at\": 0, \"parts\": { \"RightUpperArm\": { \"bend\": 60 }, \"RightLowerArm\": { \"bend\": 30 } } }] }", "touch").Play("touch", body);
        Assert.True(take.Missing("RightHand", 0.7) < 0.05);
    }

    [PersonFact]
    public void TwoMayLookAtEachOtherButNotChaseEachOther()
    {
        var body = Rig.Together(Person, [new Member(Partner, Person, new Xf(new Vector3(0.8f, 0, -3), Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI)))]);
        Take Play(string held) => Animation.Parse($"{{ \"length\": 1, {held}, \"poses\": [{{ \"at\": 0, \"parts\": {{ \"UpperTorso\": {{ \"side\": 10 }}, \"Partner UpperTorso\": {{ \"bend\": 15 }} }} }}] }}", "x").Play("x", body);
        var take = Play("\"turn\": [{ \"point\": \"Head\", \"from\": 0, \"to\": 1, \"on\": \"Partner Head\" }, { \"point\": \"Partner Head\", \"from\": 0, \"to\": 1, \"on\": \"Head\" }]");
        var world = take.Place(0.5);
        foreach (var (eyes, other) in new[] { ("Head", "Partner Head"), ("Partner Head", "Head") })
        {
            Assert.True(take.MissingTurn(eyes, 0.5) < MotionCheck.SmallTurnMiss, $"{eyes} misses by {take.MissingTurn(eyes, 0.5)}");
            var way = Vector3.Normalize(world[other].Position - world[eyes].Position);
            Assert.True(Vector3.Dot(world[eyes].Turn(-Vector3.UnitZ), way) > 0.97f);
        }
        Assert.Contains("wait for each other", Assert.Throws<ProjectProblem>(() => Play("\"reach\": [{ \"point\": \"RightHand\", \"from\": 0, \"to\": 1, \"on\": \"Partner RightHand\" }, { \"point\": \"Partner RightHand\", \"from\": 0, \"to\": 1, \"on\": \"RightHand\" }]")).Message);
    }

    [PersonFact]
    public void OtherBodiesCanStandTogetherOnOneFloor()
    {
        var spider = Invented.Spider();
        var body = new Characters(1, []).Add("Friend", Person, spider).With(Person, n => n == spider.Name ? spider : Person);
        var rest = body.Solve(new Dictionary<string, Xf>());
        float LowestOf(string who) => body.PartsOf(who).SelectMany(p => Enumerable.Range(0, 8).Select(i => rest[p.Key].Apply(Box.Corner(p.Value, i)).Y)).Min();
        Assert.Equal(LowestOf(""), LowestOf("Friend"), 4);
        Assert.Equal(Person.Parts.Count + spider.Parts.Count, body.Parts.Count);
        var (alone, both) = (new Anatomy(spider), new Anatomy(body));
        Assert.Equal(spider.Joints.Select(j => alone.TwinOf(j.Part)), spider.Joints.Select(j => both.TwinOf($"Friend {j.Part}")?["Friend ".Length..]));
        Assert.Equal(spider.Joints.Select(j => alone.IsLeft(j.Part)), spider.Joints.Select(j => both.IsLeft($"Friend {j.Part}")));
        Assert.Contains(both.InWords(), l => l.StartsWith("Friend, another character, Invented"));
        Assert.Equal(body.Size, Math.Max(Person.Size, spider.Size));
    }

    [PersonFact]
    public void AMoveKeepsItsCharactersAndRefusesWhatBreaksVersions()
    {
        var move = MakeMove();
        move.ChangeCharacters(Library, c => c.Add(Partner, Person, Person));
        var read = Move.Open(move.Project, move.Folder);
        Assert.Equal(Partner, Assert.Single(read.ReadCharacters().Others).Name);
        Assert.Equal(Person.Parts.Count * 2, read.Play(Library).Body.Parts.Count);
        Assert.Contains("already", Assert.Throws<ProjectProblem>(() => read.ChangeCharacters(Library, c => c.Add("partner", Person, Person))).Message);
        Assert.Throws<ProjectProblem>(() => read.ChangeCharacters(Library, c => c.Add("Head", Person, Person)));
        Assert.Throws<ProjectProblem>(() => read.ChangeCharacters(Library, c => c.Add("  ", Person, Person)));
        var character = read.ReadCharacters().Others[0];
        var moved = read.ChangeCharacters(Library, c => c.Change(character.At(Opposite))).Others[0];
        Assert.True(moved.Stands(0).DegreesTo(Opposite) < 0.1 && (moved.Stands(0).Position - Opposite.Position).Length() < 2e-3f);
        read.ChangeObjects(Library, o => o.Add("Sword", "Partner RightHand", Xf.Identity));
        Assert.Contains("Sword", Assert.Throws<ProjectProblem>(() => read.ChangeCharacters(Library, c => c.Remove(character.Id))).Message);
        read.ChangeObjects(Library, o => o.Remove(1));
        read.SaveVersion(Library, Written("Partner ", ""), "Test", "moves");
        Assert.Contains("version 2", Assert.Throws<ProjectProblem>(() => read.ChangeCharacters(Library, c => c.Remove(character.Id))).Message, StringComparison.OrdinalIgnoreCase);
        Assert.Single(read.ReadCharacters().Others);
    }

    [PersonFact]
    public void EveryCharacterIsExportedAsItsOwnBody()
    {
        var move = MakeMove();
        move.ChangeCharacters(Library, c => c.Add(Partner, Person, Person).Change(c.Add(Partner, Person, Person).Others[0].At(Opposite)));
        var both = Written("", "") is var one && Written("Partner ", "\"flight\": [{ \"from\": 0.4, \"to\": 0.8, \"who\": \"Partner\" }],") is var other
            ? other with { Poses = one.Poses.Zip(other.Poses, (a, b) => a with { Parts = a.Parts!.Concat(b.Parts!).ToDictionary() }).ToList() } : null!;
        move.SaveVersion(Library, both, "Test", "both");
        var file = move.Export(Library);
        var second = Assert.Single(file.Others);
        Assert.EndsWith("m_partner.rbxmx", second.Path);
        Assert.Contains("CFrame.new(0.4, 0, -4)", Assert.Single(file.Places));
        var frames = RobloxFrames.On(Person);
        var alone = Written("", "\"flight\": [{ \"from\": 0.4, \"to\": 0.8 }],").Play("alone", Person);
        var clip = Assert.Single(RobloxClip.Read(second.Path));
        Assert.Equal("M Partner", clip.Name);
        foreach (var (path, wanted) in new[] { (file.Path, Written("", "").Play("one", Person)), (second.Path, alone) })
            SameMotion(wanted, RobloxClip.Read(path)[0].Play("read", frames), new Member("", Person, Xf.Identity), 0.03f, 2);
        Assert.Equal(2, RobloxClip.Read(Assert.Single(move.Project.ExportToRoblox(Library, [move])).Path).Count);
        var inPlace = move.Export(Library, inPlace: true);
        Assert.All(inPlace.Others.Append(inPlace), f => Assert.True(File.Exists(f.Travel)));
    }

    [PersonFact]
    public void AnObjectGoesFromOneToTheOther()
    {
        var move = MakeMove();
        move.ChangeCharacters(Library, c => c.Add(Partner, Person, Person));
        move.ChangeObjects(Library, o => o.Add("Sword", "RightHand", Xf.Identity));
        move.SaveVersion(Library, Animation.Parse("{ \"length\": 1, \"objects\": [{ \"object\": \"Sword\", \"from\": 0.5, \"on\": \"Partner LeftHand\" }], \"poses\": [{ \"at\": 0, \"parts\": { \"RightUpperArm\": { \"bend\": 80 }, \"Partner LeftUpperArm\": { \"bend\": 80 } } }] }", "pass"), "Test", "pass");
        var take = move.Play(Library);
        Assert.Equal(("RightHand", "Partner LeftHand"), (take.ObjectTracks[0].HolderAt(0.2), take.ObjectTracks[0].HolderAt(0.8)));
        var files = move.Export(Library);
        Assert.Contains(RobloxClip.Read(files.Path)[0].Parts, p => p == "Sword");
        Assert.DoesNotContain(RobloxClip.Read(files.Others[0].Path)[0].Parts, p => p == "Sword");
    }

    [PersonFact]
    public void LayersMayUseOnlyOneCharacter()
    {
        var body = Two(Person, Person);
        var take = Written("Partner ", "\"flight\": [{ \"from\": 0.4, \"to\": 0.8, \"who\": \"Partner\" }],").Play("x", body);
        Assert.Single(take.Only(Person.Joints.Select(j => $"Partner {j.Part}").ToList()).Flights);
        Assert.Empty(take.Only(Person.Joints.Select(j => j.Part).ToList()).Flights);
        Assert.Empty(take.Only(Person.Joints.Select(j => j.Part).ToList()).Alone(body.Members[1]).Used!);
    }

    private Move MakeMove() => Project.Create(Path.Combine(_folder, "p"), new ProjectDescription("P", "")).AddMove(new MoveDescription("M", "", null, Person.Name));
}
