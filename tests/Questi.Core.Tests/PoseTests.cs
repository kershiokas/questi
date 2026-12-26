using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class PoseTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private static BodyPose Curled { get; } = new("a2", new Dictionary<string, PartPose> { ["a3"] = new(40, 6, 3), ["a4"] = new(20) });

    private static Rig Beast { get; } = Invented.Animal() with { Name = "Beast", Poses = new Dictionary<string, BodyPose>(StringComparer.OrdinalIgnoreCase) { ["curled"] = Curled } };

    private static Animation With(params (double At, Dictionary<string, PartPose> Parts)[] poses) => new Animation(1, poses.Select(p => new KeyPose(p.At, Parts: p.Parts)).ToList()).MarkedAlongTheLimb();

    private static Animation One(string part, PartPose pose) => With((0, new() { [part] = pose }));

    private static void AreSame(Animation one, Animation other, Rig body, double time = 0)
    {
        var (a, b) = (one.Play("A", body).Place(time), other.Play("B", body).Place(time));
        foreach (var part in a.Keys) Assert.InRange(Vector3.Distance(a[part].Position, b[part].Position), 0, 1e-4);
    }

    [Fact]
    public void OneWordPosesEverythingThatHangsOnThePart()
    {
        AreSame(One("a2", new(10, Pose: "curled")), With((0, new() { ["a2"] = new(10), ["a3"] = new(40, 6, 3), ["a4"] = new(20) })), Beast);
        AreSame(One("b2", new(Pose: "Curled")), With((0, new() { ["b3"] = new(40, 6, 3), ["b4"] = new(20) })), Beast);
        AreSame(One("a2", new(Pose: "curled", Amount: 0.5)), With((0, new() { ["a3"] = new(20, 3, 1.5), ["a4"] = new(10) })), Beast);
        AreSame(With((0, new() { ["a2"] = new(Pose: "curled"), ["a4"] = new(5) })), With((0, new() { ["a3"] = new(40, 6, 3), ["a4"] = new(5) })), Beast);
    }

    [Fact]
    public void LaterPosesCopyMirrorAndMoveBetweenThem()
    {
        var animation = new Animation(1, [new(0, "held", Parts: new Dictionary<string, PartPose> { ["a2"] = new(Pose: "curled"), ["b2"] = new(Pose: "curled", Amount: 0) }), new(1, Like: "held", Mirror: true)]).MarkedAlongTheLimb();
        AreSame(animation, With((0, new() { ["b3"] = new(40, 6, 3), ["b4"] = new(20) })), Beast, 1);
        AreSame(animation, With((0, new() { ["a3"] = new(20, 3, 1.5), ["a4"] = new(10), ["b3"] = new(20, 3, 1.5), ["b4"] = new(10) })), Beast, 0.5);
    }

    [Theory]
    [InlineData("a2", "open", null, "There is: curled")]
    [InlineData("c2", "curled", null, "is for a2 and b2, not for c2")]
    [InlineData("a2", "curled", 1.5, "from 0 to 1")]
    [InlineData("a2", null, 0.5, "needs a \"pose\"")]
    public void MistakesSayWhatThereIs(string part, string? pose, double? amount, string why) =>
        Assert.Contains(why, Assert.Throws<ProjectProblem>(() => One(part, new(Pose: pose, Amount: amount)).Play("T", Beast)).Message);

    [Fact]
    public void TheFileKeepsTheWordAndABodyWithoutPosesSaysSo()
    {
        var read = Animation.Parse(One("a2", new(Pose: "curled", Amount: 0.5)).Write(), "T");
        Assert.Equal(new PartPose(Pose: "curled", Amount: 0.5), read.Poses[0].Parts!["a2"]);
        Assert.Contains("none for this body", Assert.Throws<ProjectProblem>(() => read.Play("T", Invented.Animal())).Message);
    }

    [Fact]
    public void AChangeOnTopKeepsTheOtherAnglesOfThePose()
    {
        var before = One("a2", new(Pose: "curled"));
        var after = before.ChangedBy("""{ "poses": [ { "at": 0, "parts": { "a3": { "side": 9 } } } ] }""", Beast).Animation;
        Assert.Equal(new PartPose(40, 9, 3), after.Poses[0].Parts!["a3"]);
        Assert.Equal("curled", after.Poses[0].Parts!["a2"].Pose);
        var (other, said) = before.ChangedBy("""{ "poses": [ { "at": 0, "parts": { "a2": { "amount": 0.3 } } } ] }""", Beast);
        Assert.Equal(["0 s, a2: amount none to 0.3"], said);
        AreSame(other, One("a2", new(Pose: "curled", Amount: 0.3)), Beast);
    }

    [Fact]
    public void SettingAPoseReplacesWhatWasWrittenBeforeButNotWhatComesWithIt()
    {
        var before = With((0, new() { ["b2"] = new(5), ["b3"] = new(1), ["b4"] = new(2), ["a3"] = new(9) }));
        var (after, said) = before.ChangedBy("""{ "poses": [ { "at": 0, "parts": { "b2": { "pose": "curled" }, "b4": { "bend": 11 } } } ] }""", Beast);
        Assert.Equal(["b2", "b4", "a3"], after.Poses[0].Parts!.Keys);
        Assert.Equal((new PartPose(5, Pose: "curled"), new PartPose(11)), (after.Poses[0].Parts!["b2"], after.Poses[0].Parts!["b4"]));
        Assert.Contains("0 s, b2: \"curled\" replaces b3", said);
    }

    [Fact]
    public void ASavedVersionKeepsThePoseItWasMadeWith()
    {
        var library = new Library(_folder, [Beast], [], [], [], []);
        var move = library.AddProject("P", "", "Beast", Units.Custom(1)).AddMove(library, new MoveDescription("Walk", "", null, "Beast"));
        move.SaveVersion(library, One("b2", new(Pose: "curled")), "Test", "Curls");
        Assert.Equal("curled", move.ReadAsAnimation(library).Poses[0].Parts!["b2"].Pose);
        var changed = library with { Bodies = [Beast with { Poses = new Dictionary<string, BodyPose> { ["curled"] = new("a2", new Dictionary<string, PartPose> { ["a3"] = new(-10) }) } }] };
        var without = library with { Bodies = [Beast with { Poses = new Dictionary<string, BodyPose>() }] };
        var expected = move.Play(library).Place(0)["b4"].Position;
        foreach (var later in new[] { changed, without })
        {
            Assert.InRange(Vector3.Distance(expected, move.Play(later).Place(0)["b4"].Position), 0, 1e-4);
            var draft = move.StartDraft(later);
            Assert.Null(draft.Poses[0].Parts!["b2"].Pose);
            Assert.InRange(Vector3.Distance(expected, move.PlayDraft(later).Place(0)["b4"].Position), 0, 1e-3);
        }
    }

    [Fact]
    public void EveryCharacterHasItsOwnPoses()
    {
        var both = Rig.Together(Beast, [new Member("Partner", Beast, new Xf(new Vector3(5, 0, 0), Quaternion.Identity))]);
        AreSame(One("Partner b2", new(Pose: "curled")), With((0, new() { ["Partner b3"] = new(40, 6, 3), ["Partner b4"] = new(20) })), both);
    }

    [Fact]
    public void AdjustingWorksWithPosesToo()
    {
        var animation = With((0, new() { ["a2"] = new(Pose: "curled", Amount: 0) }), (0.5, new() { ["a2"] = new(Pose: "curled") }), (1, new() { ["a2"] = new(Pose: "curled", Amount: 0) }));
        var slower = animation.Tune(new Tuning(0, 1, 0.5), Beast);
        AreSame(slower, With((0, new() { ["a3"] = new(40, 6, 3), ["a4"] = new(20) })), Beast, 1);
    }

    [Fact]
    public void AnyPartIsSavedFromWhereItIsNow()
    {
        var take = With((0, new() { ["barrel"] = new(12), ["c2"] = new(30), ["c3"] = new(-20, 5), ["c4"] = new(7) })).Play("T", Beast);
        var made = BodyPose.From(Beast, ["c2"], take.Pose(0));
        Assert.Equal("c2", made.On);
        Assert.Equal(["c3", "c4"], made.Parts.Keys);
        Assert.Equal((-20, 5, 0), (made.Parts["c3"].Bend, made.Parts["c3"].Side, made.Parts["c3"].Twist));
        Assert.Equal(["c4"], BodyPose.From(Beast, ["c4"], take.Pose(0)).Parts.Keys);
        Assert.Equal(["c2", "c3", "c4"], BodyPose.From(Beast, ["c3", "c2"], take.Pose(0)).Parts.Keys);
        AreSame(One("d2", new(Pose: "own")), With((0, new() { ["d3"] = new(-20, 5), ["d4"] = new(7) })), Beast with { Poses = new Dictionary<string, BodyPose> { ["own"] = made } });
    }

    [Fact]
    public void ShippedPosesFitBothHandsAndOwnOnesAreAddedAndDeleted()
    {
        foreach (var name in new[] { "Male", "Female" })
        {
            Directory.CreateDirectory(Path.Combine(_folder, "rigs"));
            File.Copy(Path.Combine(Data.Folder, "rigs", $"{name}.glb"), Path.Combine(_folder, "rigs", $"{name}.glb"));
        }
        File.Copy(Path.Combine(_folder, "rigs", "Male.glb"), Path.Combine(_folder, "rigs", "Hero.glb"));
        var ready = Directory.EnumerateFiles(Path.Combine(Data.Folder, "poses"), "*.json").Select(ReadyPoses.Load).ToList();
        var limits = Directory.EnumerateFiles(Path.Combine(Data.Folder, "limits"), "*.json").Select(ReadyLimits.Load).ToList();
        var library = (new Library(_folder, [], [], [], limits, []) { ReadyPoses = ready }).WithFreshBodies();
        foreach (var body in library.Bodies)
            foreach (var (name, pose) in body.Poses)
                foreach (var (part, turn) in pose.Parts)
                    if (body.Limits.For(part) is { } limit)
                        Assert.True(limit.Bend.Beyond(turn.Bend) + limit.Side.Beyond(turn.Side) + limit.Twist.Beyond(turn.Twist) == 0, $"{name} of {body.Name}, {part}");
        string[] all = ["relaxed", "flat", "spread", "fist", "grip", "trigger", "point", "pinch", "hold wide"];
        Assert.All(library.Bodies, b => Assert.Equal(all, b.Poses.Keys));
        foreach (var body in library.Bodies)
            foreach (var pose in all)
            {
                var world = With((0, new() { ["hand_l"] = new(Pose: pose), ["hand_r"] = new(Pose: pose) })).Play("T", body).Place(0);
                foreach (var tip in new[] { "thumb_04_leaf", "index_04_leaf", "pinky_04_leaf" })
                    Assert.InRange(Vector3.Distance(world[$"{tip}_l"].Position * new Vector3(-1, 1, 1), world[$"{tip}_r"].Position), 0, 0.05);
                if (pose == "pinch") Assert.InRange(Vector3.Distance(world["thumb_04_leaf_r"].Position, world["index_04_leaf_r"].Position), 0, 0.03);
            }
        var hero = library.BodyCalled("Hero");
        library = library.SavePose(hero, " Two ", new BodyPose("hand_l", new Dictionary<string, PartPose> { ["ring_01_l"] = new(Side: -60) }));
        Assert.Equal([.. all, "Two"], library.BodyCalled("Hero").Poses.Keys);
        Assert.DoesNotContain("Two", library.BodyCalled("Male").Poses.Keys);
        Assert.Throws<ProjectProblem>(() => library.SavePose(library.BodyCalled("Hero"), "FIST", hero.Poses["flat"]));
        Assert.Throws<ProjectProblem>(() => library.SavePose(library.BodyCalled("Hero"), " ", hero.Poses["flat"]));
        Assert.Throws<ProjectProblem>(() => library.DeletePose(hero, "fist"));
        Assert.Equal(all, library.DeletePose(hero, "Two").BodyCalled("Hero").Poses.Keys);
        Assert.Equal(library.Bodies.Count, library.Bodies.Select(b => BodyPicture.Poses(b, b.Poses.Keys.ToList(), 40)).Count());
    }
}
