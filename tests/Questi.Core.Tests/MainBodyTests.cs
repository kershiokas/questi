using System.Numerics;
using Questi.Cli;

namespace Questi.Core.Tests;

public sealed class MainBodyTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void NewMovesTakeTheMainBodyBeforeThatOfTheLastMove()
    {
        var (library, project) = Zoo();
        Assert.Null(project.UsualBody(library));
        project.AddMove(library, new MoveDescription("Crawl", "", null, "Spider"));
        Assert.Equal("Spider", project.UsualBody(library)!.Name);
        project = project.WithBody(library, "Animal");
        Assert.Equal("Animal", Project.Open(project.Folder).UsualBody(library)!.Name);
        Assert.Equal("Spider", project.WithBody(library, null).UsualBody(library)!.Name);
        Assert.Contains("not in Questi", Assert.Throws<ProjectProblem>(() => project.WithBody(library, "Dragon")).Message);
        project = project.WithBody(library, "Animal").WithUnits(new Units(null, 1, 50));
        Assert.Contains("Import it", Assert.Throws<ProjectProblem>(() => project.UsualBody(library with { Bodies = [library.Bodies[0]] })).Message);
    }

    [Fact]
    public void TheAiIsAskedInsteadOfGuessingABody()
    {
        var (library, project) = Zoo();
        var commands = new Commands(library, new ToolSpeech(false));
        Arguments With(params string[] words) => new(new Dictionary<string, string> { ["project"] = project.Folder }, words);
        var mistake = Assert.Throws<Mistake>(() => commands.AddMove(With("Walk")));
        Assert.Contains("Spider, Animal", mistake.Message);
        Assert.Empty(project.FindMoves());
        commands.SetMainBody(With("animal"));
        Assert.Contains("Animal", commands.AddMove(With("Walk")).Text);
        Assert.Contains("Main body: Animal", commands.ListMoves(With()).Text);
        var list = commands.ListBodies(With());
        Assert.Contains("stands on 8 limbs", list.Text);
        Assert.Contains("main body of Zoo", list.Text);
        Assert.NotNull(list.Picture);
        var other = commands.AddMove(new Arguments(new Dictionary<string, string> { ["project"] = project.Folder, ["body"] = "Spider" }, "Crawl"));
        Assert.Contains("The main body of Zoo is Animal", other.Text);
        commands.SetMainBody(With("none"));
        Assert.Null(Project.Open(project.Folder).Description.Body);
    }

    [Fact]
    public void RobloxCharactersAreRecognisedByTheirJoints()
    {
        Rig Of(params string[] names) => Invented.Build(names.Select((n, i) => (n, i == 0 ? "root" : names[0], new Vector3(i, 0, 0), new Vector3(i, 1, 0), Vector3.One)).ToList());
        var six = Of("Torso", "Head", "Left Arm", "Right Arm", "Left Leg", "Right Leg");
        Assert.Equal("R6", RobloxKind.Of(six));
        Assert.Equal("R6", RobloxKind.Of(Of("Torso", "Head", "Left Arm", "Right Arm", "Left Leg", "Right Leg", "Tail")));
        Assert.Null(RobloxKind.Of(Of("Torso", "Head", "Left Arm")));
        Assert.Null(RobloxKind.WarningFor([six]));
        Assert.Contains("Spider and Animal are not", RobloxKind.WarningFor([six, .. Zoo().Library.Bodies]));
    }

    [PersonFact]
    public void ABodyWithRobloxJointsIsExportedWithoutAWarning()
    {
        Assert.Equal("R15", RobloxKind.Of(Data.R15));
        var (library, project) = Zoo();
        library = library with { Bodies = [.. library.Bodies, Data.R15 with { Name = "Person" }] };
        Assert.Null(project.AddMove(library, new MoveDescription("Wave", "", null, "Person")).Export(library).Warning);
        Assert.Contains("Spider is not", project.AddMove(library, new MoveDescription("Crawl", "", null, "Spider")).Export(library).Warning);
    }

    private (Library Library, Project Project) Zoo()
    {
        var folder = Path.Combine(_folder, Guid.NewGuid().ToString("N"));
        var library = new Library(folder, [Invented.Spider() with { Name = "Spider" }, Invented.Animal() with { Name = "Animal" }], [], [], [], []);
        return (library, Project.Create(Path.Combine(folder, "projects", "zoo"), new ProjectDescription("Zoo", "")));
    }
}
