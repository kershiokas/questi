using Questi.Core;

namespace Questi.Core.Tests;

public sealed class DeletingTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;
    private readonly List<string> _thrown = [];
    private readonly Library _library;

    public DeletingTests()
    {
        _library = Library.Load() with { Folder = _folder };
        Trash.Take = path =>
        {
            _thrown.Add(Path.GetFileName(path));
            if (Directory.Exists(path)) Directory.Delete(path, true);
            else File.Delete(path);
        };
    }

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void ProjectsAndMovesGoAndTheOthersStay()
    {
        var (here, away) = (Make(Path.Combine(_library.ProjectsFolder, "here")), Make(Path.Combine(_folder, "away")));
        _library.Remember(away);
        here.ReadMoves()[0].Delete();
        Assert.Equal("Second", Assert.Single(here.ReadMoves()).Description.Name);
        Assert.Throws<ProjectProblem>(() => _library.Delete(Project.Open(here.Folder).ReadMoves()[0] is var move && Remove(move.Project) ? move.Project : null!));
        Assert.Equal(away.Folder, Assert.Single(_library.FindProjects()));
        _library.Delete(away);
        Assert.Empty(_library.FindProjects());
        Assert.DoesNotContain("away", File.ReadAllText(Path.Combine(_library.ProjectsFolder, "elsewhere.json")));
        Assert.Equal(["first", "away"], _thrown);

        static bool Remove(Project project)
        {
            Directory.Delete(project.Folder, true);
            return true;
        }
    }

    [PersonFact]
    public void AnObjectIsOnlyDeletedWhenNothingUsesIt()
    {
        var file = Path.Combine(_folder, "objects", "Sword.glb");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        foreach (var path in new[] { file, Path.ChangeExtension(file, ".settings"), Path.ChangeExtension(file, ".setup"), Path.Combine(_folder, "objects", "Ball.glb") }) File.WriteAllText(path, "");
        var sword = _library.Objects.Single(o => o.Name == "Sword") with { Source = file };
        var move = Make(Path.Combine(_library.ProjectsFolder, "here")).ReadMoves()[0];
        move.ChangeObjects(_library, o => o.Add("Sword", "Head", Xf.Identity));
        _library.Presets.Save("Set", _library.BodyCalled("R15 blocks"), move.ReadObjects());
        Assert.Equal(["First in P", "the preset Set"], _library.UsersOf("Sword"));
        Assert.Throws<ProjectProblem>(() => _library.Delete(sword));
        _library.Presets.Delete("Set");
        move.ChangeObjects(_library, o => o.Remove(1));
        _library.Delete(sword);
        Assert.Equal("Ball.glb", Path.GetFileName(Assert.Single(Directory.GetFiles(Path.Combine(_folder, "objects")))));
    }

    private static Project Make(string folder)
    {
        var project = Project.Create(folder, new ProjectDescription("P", ""));
        foreach (var name in new[] { "First", "Second" }) project.AddMove(new MoveDescription(name, "", null, "R15 blocks"));
        return project;
    }
}
