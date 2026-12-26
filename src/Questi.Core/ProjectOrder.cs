namespace Questi.Core;

public enum ProjectOrder
{
    Changed,
    Newest,
    Oldest,
    Name,
}

public static class ProjectOrders
{
    private static readonly string[] NotWork = [".lock", ".tmp"];

    public static IReadOnlyList<string> Sorted(this IReadOnlyList<string> folders, ProjectOrder order) => order switch
    {
        ProjectOrder.Newest => folders.OrderByDescending(Made).ToList(),
        ProjectOrder.Oldest => folders.OrderBy(Made).ToList(),
        ProjectOrder.Name => folders.OrderBy(NameOf, StringComparer.CurrentCultureIgnoreCase).ToList(),
        _ => folders.OrderByDescending(Changed).ToList(),
    };

    private static DateTime Made(string folder) => Safely(() => Directory.GetCreationTimeUtc(folder), default);

    private static DateTime Changed(string folder) => Safely(() => new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)
        .Where(f => !NotWork.Contains(f.Extension.ToLowerInvariant())).Select(f => f.LastWriteTimeUtc).DefaultIfEmpty().Max(), default);

    private static string NameOf(string folder) => Safely(() => Project.Open(folder).Description.Name, Path.GetFileName(folder));

    private static T Safely<T>(Func<T> read, T otherwise)
    {
        try
        {
            return read();
        }
        catch (Exception problem) when (problem is ProjectProblem or IOException or UnauthorizedAccessException)
        {
            return otherwise;
        }
    }
}
