using Questi.Core;

namespace Questi.Core.Tests;

public sealed class ProjectOrderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void ProjectsAreSortedByChangeAgeAndName()
    {
        var day = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var folders = new[] { ("a", "Crane", 2, 5), ("b", "Beetle", 1, 9), ("c", "Door", 3, 4) }.Select(p =>
        {
            var folder = Project.Create(Path.Combine(_folder, p.Item1), new ProjectDescription(p.Item2, "")).Folder;
            foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(file, day.AddDays(p.Item4));
            File.WriteAllText(Path.Combine(folder, "x.lock"), "");
            Directory.SetCreationTimeUtc(folder, day.AddDays(p.Item3));
            return folder;
        }).ToList();
        string Order(ProjectOrder order) => string.Concat(folders.Sorted(order).Select(Path.GetFileName));
        Assert.Equal("bac", Order(ProjectOrder.Changed));
        Assert.Equal("cab", Order(ProjectOrder.Newest));
        Assert.Equal("bac", Order(ProjectOrder.Oldest));
        Assert.Equal("bac", Order(ProjectOrder.Name));
    }

    [Fact]
    public void TheChoiceIsRememberedAndOldSettingsStillOpen()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, "{ \"ai\": \"chat\" }");
        Assert.Equal(ProjectOrder.Changed, Settings.Read(path).Projects);
        (Settings.Read(path) with { Projects = ProjectOrder.Oldest }).Write(path);
        Assert.Equal(("chat", ProjectOrder.Oldest), (Settings.Read(path).Ai, Settings.Read(path).Projects));
    }
}
