using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class CarriedTests : IDisposable
{
    private static readonly Library Library = Library.Load();
    private static readonly Rig Person = Library.BodyCalled("R15 blocks");
    private static readonly Rig Animal = Invented.Animal();
    private static readonly Xf Facing = new(new Vector3(0.5f, 0, -3), Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI));

    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private static Rig Pair => Rig.Together(Person, [new Member("Partner", Person, Facing)]);

    private static Rig Rider => Rig.Together(Animal, [new Member("Rider", Person, new Xf(new Vector3(0, 0, 2), Quaternion.Identity))]);

    private static Take Play(Rig body, string held, string poses, double length = 2) =>
        Animation.Parse($"{{ \"length\": {length}, \"floor\": -3, {held} \"poses\": [{poses}] }}", "test").Play("test", body);

    private const string Turning = "{ \"at\": 0, \"parts\": { \"LowerTorso\": {}, \"UpperTorso\": {}, \"Partner LeftUpperArm\": {} } }, { \"at\": 1, \"parts\": { \"LowerTorso\": { \"move\": [1, 0, 2], \"twist\": 80 }, \"UpperTorso\": { \"bend\": 40 }, \"Partner LeftUpperArm\": { \"bend\": 60 } } }, { \"at\": 2, \"parts\": { \"LowerTorso\": { \"move\": [2, 0, 3], \"twist\": 120 }, \"UpperTorso\": { \"bend\": 10 } } }";

    private static void Smooth(Take take, string part, float most = 0.25f, double degrees = 25)
    {
        var before = take.Place(0)[part];
        foreach (var time in take.Times(60).Skip(1))
        {
            var now = take.Place(time)[part];
            Assert.True(Vector3.Distance(before.Position, now.Position) < most && before.DegreesTo(now) < degrees, $"{part} jumps {Vector3.Distance(before.Position, now.Position)} and {before.DegreesTo(now)} at {time}");
            before = now;
        }
    }

    [PersonFact]
    public void TheWholeBodyFollowsThePartThatCarriesIt()
    {
        var take = Play(Pair, "\"carried\": [{ \"who\": \"Partner\", \"on\": \"UpperTorso\", \"from\": 0.4, \"to\": 1.4 }],", Turning);
        var plain = Play(Pair, "", Turning);
        Xf Held(double time) => take.Place(time) is var w ? w["UpperTorso"].Inverse() * w["Partner LowerTorso"] : default;
        foreach (var time in new[] { 0.4, 0.7, 1.0, 1.4 })
        {
            Assert.True(Vector3.Distance(Held(0.4).Position, Held(time).Position) < 1e-3f && Held(0.4).DegreesTo(Held(time)) < 0.1);
            Assert.True(take.Place(time)["LeftHand"].DegreesTo(plain.Place(time)["LeftHand"]) < 0.01);
        }
        Assert.True(Vector3.Distance(take.Place(0.3)["Partner Head"].Position, plain.Place(0.3)["Partner Head"].Position) < 1e-4f);
        var after = take.Place(2)["Partner LowerTorso"];
        Assert.True(Math.Abs(after.Position.Y - plain.Place(2)["Partner LowerTorso"].Position.Y) < 1e-3f);
        Assert.True(Vector3.Dot(after.Turn(Vector3.UnitY), Vector3.UnitY) > 0.9999f);
        Assert.True(Vector3.Distance(after.Position, plain.Place(2)["Partner LowerTorso"].Position) > 1);
        Smooth(take, "Partner LowerTorso");
    }

    [PersonFact]
    public void ARiderSitsWhereThePlaceSaysAlsoOnAJumpingAnimal()
    {
        const string poses = "{ \"at\": 0, \"parts\": { \"barrel\": {}, \"Rider RightUpperArm\": {} } }, { \"at\": 0.6, \"parts\": { \"barrel\": { \"move\": [0, 0, 2], \"bend\": -20 } } }, { \"at\": 1.1, \"parts\": { \"barrel\": { \"move\": [0, 0, 6], \"bend\": 10 }, \"Rider RightUpperArm\": { \"bend\": 90 } } }, { \"at\": 2, \"parts\": { \"barrel\": { \"move\": [0, 0, 7] } } }";
        const string held = "\"flight\": [{ \"from\": 0.6, \"to\": 1.1 }], \"carried\": [{ \"who\": \"Rider\", \"on\": \"barrel\", \"from\": 0.3, \"to\": 2, \"place\": [0, 2, 0], \"blend\": 0.3 }], \"reach\": [{ \"point\": \"Rider LeftHand\", \"from\": 0.5, \"to\": 1.8, \"on\": \"barrel\", \"place\": [-0.5, 2.2, 1] }],";
        var take = Play(Rider, held, poses);
        var end = new Anatomy(Rider).Find("barrel")!;
        foreach (var time in new[] { 0.3, 0.8, 1.5, 2 })
        {
            var world = take.Place(time);
            Assert.True(Vector3.Distance(world["barrel"].Inverse().Apply(world["Rider LowerTorso"].Position), end.Offset.Position + new Vector3(0, 2, 0)) < 2e-3f, $"at {time}");
        }
        Assert.True(take.Place(0.85)["Rider Head"].Position.Y > take.Place(0.6)["Rider Head"].Position.Y + 3);
        Assert.True(take.Missing("Rider LeftHand", 1) < 0.3, $"misses {take.Missing("Rider LeftHand", 1)}, end {end.Offset.Position}");
        Assert.Equal("", Assert.Single(take.Flights).Who);
        Assert.DoesNotContain(new MotionCheck(take, Library.Limits).Run(), f => f.Kind == "balance" && f.Text.Contains("Rider"));
    }

    [PersonFact]
    public void AThrownBodyFliesFromWhereItIsLetGo()
    {
        var take = Play(Pair, "\"carried\": [{ \"who\": \"Partner\", \"on\": \"UpperTorso\", \"from\": 0.2, \"to\": 1, \"place\": [0, 1.5, 0.5], \"blend\": 0.2 }], \"flight\": [{ \"who\": \"Partner\", \"from\": 1, \"to\": 1.4 }],",
            "{ \"at\": 0, \"parts\": { \"UpperTorso\": {}, \"Partner LowerTorso\": {} } }, { \"at\": 1, \"parts\": { \"UpperTorso\": { \"bend\": 20 }, \"Partner LowerTorso\": {} } }, { \"at\": 1.4, \"parts\": { \"Partner LowerTorso\": { \"move\": [0, -0.3, -2] } } }");
        Smooth(take, "Partner LowerTorso", 0.9f);
        Assert.Equal("Partner", Assert.Single(take.Flights).Who);
        Assert.Equal(take.Place(0)["Partner LowerTorso"].Position.Y - 0.3f, take.Place(1.8)["Partner LowerTorso"].Position.Y, 2);
    }

    [PersonFact]
    public void ArmsMayReachForTheBodyTheyCarry()
    {
        var take = Play(Pair, "\"carried\": [{ \"who\": \"Partner\", \"on\": \"UpperTorso\", \"from\": 0, \"to\": 2, \"place\": [0, 0.2, -0.7] }], \"reach\": [{ \"point\": \"RightHand\", \"from\": 0.5, \"to\": 1.4, \"on\": \"Partner RightLowerLeg\", \"blend\": 0.5 }], \"planted\": [{ \"part\": \"LeftFoot\", \"from\": 0, \"to\": 2 }],",
            "{ \"at\": 0, \"parts\": { \"LowerTorso\": {}, \"Partner RightUpperLeg\": { \"bend\": 70 } } }, { \"at\": 2, \"parts\": { \"LowerTorso\": { \"move\": [0, -0.3, 0.3] } } }");
        Smooth(take, "RightHand", 0.4f);
        Assert.True(Vector3.Distance(take.Place(0.1)["LeftFoot"].Position, take.Place(1.9)["LeftFoot"].Position) < 0.02f);
    }

    [PersonTheory]
    [InlineData("\"who\": \"Partner\", \"on\": \"Partner Head\"", "same character")]
    [InlineData("\"who\": \"Nobody\", \"on\": \"Head\"", "Nobody")]
    [InlineData("\"who\": \"Partner\", \"on\": \"Tail\"", "Tail")]
    [InlineData("\"who\": \"Partner\", \"on\": \"Head\", \"place\": [1, 2]", "three numbers")]
    public void MistakesAreExplained(string entry, string said) =>
        Assert.Contains(said, Assert.Throws<ProjectProblem>(() => Play(Pair, $"\"carried\": [{{ {entry}, \"from\": 0, \"to\": 1 }}],", Turning)).Message);

    [PersonFact]
    public void ACarriedBodyCannotStandFlyOrCarryItsCarrier()
    {
        const string entry = "{ \"who\": \"Partner\", \"on\": \"Head\", \"from\": 0.2, \"to\": 1 }";
        Assert.Contains("planted", Assert.Throws<ProjectProblem>(() => Play(Pair, $"\"carried\": [{entry}], \"planted\": [{{ \"part\": \"Partner LeftFoot\", \"from\": 0, \"to\": 0.5 }}],", Turning)).Message);
        Assert.Contains("flies", Assert.Throws<ProjectProblem>(() => Play(Pair, $"\"carried\": [{entry}], \"flight\": [{{ \"who\": \"Partner\", \"from\": 0.5, \"to\": 1.5 }}],", Turning)).Message);
        Assert.Contains("carry each other", Assert.Throws<ProjectProblem>(() => Play(Pair, $"\"carried\": [{entry}, {{ \"on\": \"Partner Head\", \"from\": 1.2, \"to\": 1.5 }}],", Turning)).Message);
        Assert.Contains("overlaps", Assert.Throws<ProjectProblem>(() => Play(Pair, $"\"carried\": [{entry}, {{ \"who\": \"Partner\", \"on\": \"UpperTorso\", \"from\": 0.8, \"to\": 1.5 }}],", Turning)).Message);
        Assert.Throws<ProjectProblem>(() => Play(Person, "\"carried\": [{ \"on\": \"Head\", \"from\": 0, \"to\": 1 }],", "{ \"at\": 0, \"parts\": { \"Head\": {} } }"));
    }

    [Fact]
    public void TheEntrySurvivesWritingAndAnotherLength()
    {
        var written = Animation.Parse("{ \"length\": 2, \"carried\": [{ \"who\": \"Partner\", \"on\": \"UpperTorso\", \"from\": 0.4, \"to\": 1, \"place\": [0, 1, -0.5], \"blend\": 0.3 }], \"poses\": [{ \"at\": 0, \"parts\": { \"Head\": {} } }] }", "x");
        Assert.Equal(written.Write(), Animation.Parse(written.Write(), "y").Write());
        var longer = Assert.Single(written.WithLength(4).Carried!);
        Assert.Equal((0.8, 2.0, 0.3), (longer.From, longer.To, longer.Blend));
    }

    [PersonTheory]
    [InlineData("RightHand", "Partner RightHand", false)]
    [InlineData("RightHand", "Partner LeftHand", true)]
    [InlineData("Partner LeftHand", "LeftHand", false)]
    public void TheOtherOneHoldsAnObjectInTheSameGrip(string from, string to, bool mirrored)
    {
        var grip = new Xf(new Vector3(0.1f, -0.2f, 0.1f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.7f));
        var body = PlacedObjects.None.Add("Sword", from, grip).On(Pair, Library.ObjectCalled);
        var take = Play(body, $"\"objects\": [{{ \"object\": \"Sword\", \"from\": 1, \"on\": \"{to}\", \"approach\": 0.3 }}],", Turning);
        var world = take.Place(1.6);
        var held = world[to].Inverse() * world[take.ObjectTracks[0].Object.Key];
        var wanted = mirrored ? new Anatomy(body).Mirrored(from, grip) : grip;
        Assert.True(Vector3.Distance(held.Position, wanted.Position) < 1e-3f && held.DegreesTo(wanted) < 0.1, $"{held} and {wanted}");
    }

    [PersonFact]
    public void TwoCarryOneBoxEachOnTheNearestSide()
    {
        var box = new HeldObject("Box", [new Prop("Box", "", new Vector3(2.4f, 1.4f, 1.4f), Xf.Identity, null, null)]);
        var two = Rig.Together(Person, [new Member("Partner", Person, new Xf(new Vector3(0, 0, -5), Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI)))]);
        var body = PlacedObjects.None.Add("Box", "RightHand", Xf.Identity).On(two, _ => box);
        string Arms(string who) => string.Join(", ", new[] { "Left", "Right" }.Select(s => $"\"{who}{s}UpperArm\": {{ \"bend\": 60, \"side\": 20 }}, \"{who}{s}LowerArm\": {{ \"bend\": 30 }}"));
        var take = Play(body, "\"reach\": [{ \"point\": \"Box\", \"from\": 0.8, \"to\": 2, \"path\": [[0, 0, 2.5], [0.3, 0.6, 2.5]] }], \"objects\": [{ \"object\": \"Box\", \"from\": 0, \"place\": [0, 0, 2.5] }, { \"object\": \"Box\", \"from\": 0.7, \"on\": [\"RightHand\", \"LeftHand\", \"Partner RightHand\", \"Partner LeftHand\"], \"approach\": 0.4 }],",
            $"{{ \"at\": 0, \"parts\": {{ {Arms("")}, {Arms("Partner ")} }} }}");
        var hands = new[] { "RightHand", "LeftHand", "Partner RightHand", "Partner LeftHand" };
        Assert.Equal(hands, take.ObjectTracks[0].LimbsAt(1.5));
        foreach (var time in new[] { 0.8, 1.4, 1.9 })
        {
            var world = take.Place(time);
            var place = world[take.ObjectTracks[0].Object.Key];
            foreach (var hand in hands)
            {
                Assert.True(take.Missing(Holding.InnerSide(hand), time) < 0.35, $"{hand} at {time} misses by {take.Missing(Holding.InnerSide(hand), time)}");
                Assert.Equal(hand.StartsWith("Partner"), place.Inverse().Apply(world[hand].Position).Z < 0);
            }
            foreach (var other in hands.Skip(1)) Assert.True(Vector3.Distance(world["RightHand"].Position, world[other].Position) > 0.6f);
        }
    }

    [PersonFact]
    public void ABallFliesFromOneToTheOther()
    {
        var body = PlacedObjects.None.Add("Sword", "RightHand", Xf.Identity).On(Pair, Library.ObjectCalled);
        var take = Play(body, "\"objects\": [{ \"object\": \"Sword\", \"from\": 0.6, \"flight\": true }, { \"object\": \"Sword\", \"from\": 1, \"on\": \"Partner LeftHand\" }],", Turning);
        var track = take.ObjectTracks[0];
        Assert.Equal(("RightHand", null, "Partner LeftHand"), (track.HolderAt(0.3), track.HolderAt(0.8), track.HolderAt(1.5)));
        Smooth(take, track.Object.Key, 1.5f, 60);
    }

    [PersonFact]
    public void TheExportOfBothKeepsTheRide()
    {
        var move = Project.Create(Path.Combine(_folder, "p"), new ProjectDescription("P", "")).AddMove(new MoveDescription("M", "", null, Person.Name));
        move.ChangeCharacters(Library, c => c.Add("Partner", Person, Person));
        move.SaveVersion(Library, Animation.Parse($"{{ \"length\": 2, \"carried\": [{{ \"who\": \"Partner\", \"on\": \"UpperTorso\", \"from\": 0.4, \"to\": 1.4 }}], \"poses\": [{Turning}] }}", "x"), "Test", "ride");
        var (take, file) = (move.Play(Library), move.Export(Library));
        var member = take.Body.Members[1];
        var read = RobloxClip.Read(file.Others[0].Path)[0].Play("read", RobloxFrames.On(Person));
        foreach (var time in take.Times(20))
            Assert.True(Vector3.Distance((member.Place * read.Place(time)["Head"]).Position, take.Place(time)["Partner Head"].Position) < 0.06f, $"at {time}");
    }
}
