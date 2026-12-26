namespace Questi.Core;

public sealed record Settings(string? Ai = null, string? Model = null, string? Effort = null, ProjectOrder Projects = ProjectOrder.Changed)
{
    public const string OwnChat = "chat";

    public static string UsualPath { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Questi", "settings.json");

    public static Settings Read(string path)
    {
        try
        {
            return File.Exists(path) ? ProjectFiles.Read<Settings>(path) : new Settings();
        }
        catch (Exception problem) when (problem is ProjectProblem or IOException or UnauthorizedAccessException)
        {
            return new Settings();
        }
    }

    public void Write(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        ProjectFiles.Write(path, this);
    }
}
