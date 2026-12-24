using System.Numerics;
using Questi.Cli;

namespace Questi.Core.Tests;

public sealed class WithoutBodiesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void QuestiStartsEmptyAndAsksForABody()
    {
        var library = new Library(_folder, [], [], [], JointLimits.None, []);
        Assert.Empty(library.WithFreshBodies().Bodies);
        var project = Project.Create(Path.Combine(_folder, "zoo"), new ProjectDescription("Zoo", ""));
        var commands = new Commands(library, new CommandSpeech());
        var options = new Dictionary<string, string> { ["project"] = project.Folder };
        Assert.Contains("Import one first", Assert.Throws<ProjectProblem>(() => commands.AddMove(new Arguments(options, "Walk"))).Message);
        Assert.Contains("Import one first", Assert.Throws<ProjectProblem>(() => commands.Body(new Arguments(new Dictionary<string, string>()))).Message);
        Assert.Empty(project.FindMoves());
    }

    [Fact]
    public void ABodyOfSixPartsGetsTheJointDirectionsOfRoblox()
    {
        var names = new[] { "Torso", "Head", "Right Arm", "Left Arm", "Right Leg", "Left Leg" };
        var body = Invented.Build(names.Select((n, i) => (n, i == 0 ? "root" : "Torso", new Vector3(i, 0, 0), new Vector3(i, 1, 0), Vector3.One)).ToList());
        var turned = RobloxFrames.On(body).Joints.ToDictionary(j => j.Part, j => j.Frame);
        Assert.True(Vector3.Distance(Vector3.Transform(Vector3.UnitZ, turned["Torso"]), Vector3.UnitY) < 1e-5f);
        Assert.True(Vector3.Distance(Vector3.Transform(Vector3.UnitZ, turned["Right Arm"]), Vector3.UnitX) < 1e-5f);
        Assert.True(Vector3.Distance(Vector3.Transform(Vector3.UnitZ, turned["Left Leg"]), -Vector3.UnitX) < 1e-5f);
        Assert.Same(Invented.Spider().Name, RobloxFrames.On(Invented.Spider()).Name);
        Assert.All(RobloxFrames.On(Invented.Spider()).Joints, j => Assert.Equal(Quaternion.Identity, j.Frame));
    }
}
