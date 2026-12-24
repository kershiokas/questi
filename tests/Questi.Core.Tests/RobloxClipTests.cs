using Questi.Cli;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class RobloxClipTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;
    private readonly Library _library = Library.Load();

    public void Dispose() => Directory.Delete(_folder, true);

    [Theory]
    [InlineData(PoseEasing.Linear, PoseDirection.Out, 0.3, 0.3)]
    [InlineData(PoseEasing.Constant, PoseDirection.In, 0.05, 1)]
    [InlineData(PoseEasing.Constant, PoseDirection.Out, 0.99, 0)]
    [InlineData(PoseEasing.Constant, PoseDirection.InOut, 0.45, 0)]
    [InlineData(PoseEasing.Constant, PoseDirection.InOut, 0.5, 1)]
    [InlineData(PoseEasing.Cubic, PoseDirection.In, 0.5, 0.125)]
    [InlineData(PoseEasing.Cubic, PoseDirection.Out, 0.5, 0.875)]
    [InlineData(PoseEasing.Cubic, PoseDirection.InOut, 0.25, 0.0625)]
    [InlineData(PoseEasing.ReversedCubic, PoseDirection.In, 0.5, 0.875)]
    [InlineData(PoseEasing.ReversedCubic, PoseDirection.Out, 0.5, 0.125)]
    [InlineData(PoseEasing.Bounce, PoseDirection.In, 0.5, 0.234375)]
    [InlineData(PoseEasing.Bounce, PoseDirection.Out, 0.5, 0.765625)]
    [InlineData(PoseEasing.Bounce, PoseDirection.InOut, 0.75, 0.6171875)]
    [InlineData(PoseEasing.Elastic, PoseDirection.InOut, 0.6, 1.11746156)]
    [InlineData(PoseEasing.Elastic, PoseDirection.In, 0.5, -0.015625)]
    [InlineData(PoseEasing.Elastic, PoseDirection.Out, 0.5, 1.015625)]
    public void EasingIsAsMeasuredInRoblox(PoseEasing easing, PoseDirection direction, double time, double expected) =>
        Assert.Equal(expected, RobloxClip.Progress(easing, direction, time), 6);

    [Fact]
    public void EveryEasingStartsAtTheFirstPoseAndIsSteady()
    {
        foreach (var easing in Enum.GetValues<PoseEasing>())
            foreach (var direction in Enum.GetValues<PoseDirection>())
            {
                Assert.Equal(0, RobloxClip.Progress(easing, direction, 0), 6);
                Assert.Equal(1, RobloxClip.Progress(easing, direction, 1), 6);
                if (easing == PoseEasing.Constant) continue;
                for (var i = 1; i <= 1000; i++)
                    Assert.True(Math.Abs(RobloxClip.Progress(easing, direction, i / 1000.0) - RobloxClip.Progress(easing, direction, (i - 1) / 1000.0)) < 0.03, $"{easing} {direction} at {i}");
            }
    }

    [PersonFact]
    public void EachPartMovesBetweenItsOwnKeys()
    {
        var body = Body("R15 blocks");
        var clip = Assert.Single(RobloxClip.Read(Write("a.rbxmx", Sequence("Wave",
            Frame(0, Pose("Head", 0) + Pose("LeftHand", 0, 0, 0) + Pose("RightHand", 0, 1, 1, 1)),
            Frame(0.5, Pose("LeftHand", 70, 0, 0) + Pose("RightHand", 60)),
            Frame(1, Pose("Head", 80))))));
        Assert.Equal(["Head", "RightHand"], clip.Parts.Order());
        var take = clip.Play("Wave", body);
        double Degrees(string part, double time) => take.Pose(time)[part].DegreesTo(Xf.Identity);
        Assert.Equal(40, Degrees("Head", 0.5), 2);
        Assert.Equal(0, Degrees("RightHand", 0.4), 2);
        Assert.Equal(60, Degrees("RightHand", 0.6), 2);
        Assert.Equal(60, Degrees("RightHand", 1), 2);
    }

    [PersonFact]
    public void OnlyMarkersWithStartAndEndBecomeStretches()
    {
        var clip = RobloxClip.Read(Write("a.rbxmx", Sequence("Hit",
            Frame(0, Pose("Head", 0) + Marker("Step", "")), Frame(0.2, Marker("hit", "start")), Frame(0.4, Marker("hit", "end") + Marker("hold", "start")), Frame(1, Pose("Head", 5)))))[0];
        Assert.Equal([new Stretch("hit", 0.2, 0.4)], clip.Stretches);
        Assert.Equal(["Step", "hold"], clip.LostMarkers);
        Assert.Contains("Step", clip.LeftOutOn(Body("R15 blocks")));
    }

    [PersonFact]
    public void AnImportedMoveCanBeChangedAndExportedAgain()
    {
        var file = Write("Two moves.rbxmx", Sequence("Bow", Frame(0, Pose("UpperTorso", 0)), Frame(0.5, Pose("UpperTorso", 50) + Pose("Sword", 5)), Frame(1, Pose("UpperTorso", 0)))
            + Sequence("KeyframeSequence", Frame(0, Pose("Torso", 30) + Pose("Left Arm", 20))));
        var project = Project.Create(Path.Combine(_folder, "p"), new ProjectDescription("P", ""));
        var said = Import(project, file);
        Assert.Contains("Sword", said);
        var (bow, still) = (project.ReadMoves()[0], project.ReadMoves()[1]);
        Assert.Equal(("Bow", 1.0, "Two moves.rbxmx"), (bow.Description.Name, bow.Description.Length, bow.Description.From));
        Assert.Contains("UpperTorso", Body(bow.Description.Body).Parts.Keys);
        Assert.Equal(("Two moves", 1.0), (still.Description.Name, still.Description.Length));
        Assert.Contains("Left Arm", Body(still.Description.Body).Parts.Keys);
        Assert.False(bow.IsEmpty);
        File.Delete(file);

        double Lean(Take take, double time) => take.Pose(time)["UpperTorso"].DegreesTo(Xf.Identity);
        Assert.Equal(50, Lean(bow.Play(_library), 0.5), 1);
        Assert.Equal(25, Lean(bow.Play(_library), 0.25), 1);
        Assert.InRange(still.Play(_library).Pose(0.5)["Torso"].DegreesTo(Xf.Identity), 29.9, 30.1);
        Assert.Equal(30, Lean(RobloxClip.Read(bow.ExportToRoblox(_library))[0].Play("", Body("R15 blocks")), 0.3), 0);

        bow.StartDraft(_library);
        Assert.Equal(2, bow.SaveVersion(_library, bow.ReadDraft(), "Test", "Same"));
        Assert.InRange(Lean(bow.Play(_library, 2), 0.25), 22, 28);
        Assert.Equal(3, bow.GoBackTo(_library, 1));
        Import(project, Write("Bow.rbxmx", Sequence("Bow", Frame(0, Pose("Head", 0)))));
        Assert.Contains("Bow 2", project.ReadMoves().Select(m => m.Description.Name));
    }

    [PersonFact]
    public void TheBodyIsFoundByItsPartsOrChosen()
    {
        var project = Project.Create(Path.Combine(_folder, "p"), new ProjectDescription("P", ""));
        var file = Write("nod.rbxmx", Sequence("Nod", Frame(0, Pose("Head", 0)), Frame(1, Pose("Head", 20))));
        var chosen = _library.Bodies.Last(b => b.Parts.ContainsKey("Left Arm")).Name;
        Import(project, file, ("body", chosen));
        Assert.Equal(chosen, project.ReadMoves()[0].Description.Body);
        Import(project, file, ("name", "Again"));
        Assert.Equal(chosen, project.ReadMoves()[0].Description.Body);
        var arms = Write("arms.rbxmx", Sequence("Arms", Frame(0, Pose("LeftHand", 0) + Pose("RightHand", 0))));
        Assert.Contains("does not fit", Assert.Throws<Mistake>(() => Import(project, arms, ("body", chosen))).Message);
        Assert.Contains("No body", Assert.Throws<ProjectProblem>(() => Import(project, Write("dog.rbxmx", Sequence("Dog", Frame(0, Pose("Tail", 0) + Pose("Paw", 0) + Pose("Head", 0)))))).Message);
        Assert.Equal(2, project.ReadMoves().Count);
    }

    [Fact]
    public void FilesWithoutAnAnimationAreExplained()
    {
        string Refusal(string name, string content) => Assert.Throws<ProjectProblem>(() => RobloxClip.Read(Write(name, content))).Message;
        Assert.Contains("contains: Floor (Part)", Refusal("part.rbxmx", "<Item class=\"Part\"><Properties><string name=\"Name\">Floor</string></Properties></Item>"));
        Assert.Contains("uploaded animation", Refusal("link.rbxmx", "<Item class=\"Animation\"><Properties /></Item>"));
        Assert.Contains("CurveAnimation", Refusal("curve.rbxmx", "<Item class=\"CurveAnimation\"><Properties /></Item>"));
        Assert.Contains("no animation", Refusal("empty.rbxmx", Sequence("Empty")));
        Assert.Contains("longer than 60", Refusal("long.rbxmx", Sequence("Long", Frame(61, Pose("Head", 0)))));
        Assert.Contains("cannot be read", Refusal("cut.rbxmx", "<Item class="));
        Assert.Contains("Only .rbxm", Refusal("a.fbx", ""));
        Assert.Contains("no file", Assert.Throws<ProjectProblem>(() => RobloxClip.Read(Path.Combine(_folder, "missing.rbxm"))).Message);
    }

    private Rig Body(string name) => _library.BodyCalled(name);

    private string Import(Project project, string file, params (string Name, string Value)[] options) =>
        new Commands(_library, new CommandSpeech()).Import(new Arguments(options.Append(("project", project.Folder)).ToDictionary(o => o.Item1, o => o.Item2), file)).Text;

    private string Write(string name, string items)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, $"<roblox version=\"4\">{items}</roblox>");
        return path;
    }

    private static string Sequence(string name, params string[] frames) =>
        $"<Item class=\"KeyframeSequence\"><Properties><string name=\"Name\">{name}</string></Properties>{string.Concat(frames)}</Item>";

    private static string Frame(double time, string children) =>
        FormattableString.Invariant($"<Item class=\"Keyframe\"><Properties><string name=\"Name\">Keyframe</string><float name=\"Time\">{time}</float></Properties>{children}</Item>");

    private static string Marker(string name, string value) =>
        $"<Item class=\"KeyframeMarker\"><Properties><string name=\"Name\">{name}</string><string name=\"Value\">{value}</string></Properties></Item>";

    private static string Pose(string part, double degrees, int style = 0, int weight = 1, int direction = 0)
    {
        var (cos, sin) = (Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180));
        return FormattableString.Invariant($"""
            <Item class="Pose"><Properties><string name="Name">{part}</string><float name="Weight">{weight}</float><token name="EasingStyle">{style}</token><token name="EasingDirection">{direction}</token>
            <CoordinateFrame name="CFrame"><X>0</X><Y>0</Y><Z>0</Z><R00>1</R00><R01>0</R01><R02>0</R02><R10>0</R10><R11>{cos:0.0000000}</R11><R12>{-sin:0.0000000}</R12><R20>0</R20><R21>{sin:0.0000000}</R21><R22>{cos:0.0000000}</R22></CoordinateFrame></Properties></Item>
            """);
    }
}
