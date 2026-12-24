using Questi.Core;

namespace Questi.Core.Tests;

public static class Data
{
    public static string Folder { get; } = FindFolder();

    public static Rig R15 => Rig.Load(Path.Combine(Folder, "skeletons", "r15.json"));

    public static string BlenderBody { get; } = Path.Combine(FindFolder(), "rigs", "R15.glb");

    private static string FindFolder()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !Directory.Exists(Path.Combine(folder.FullName, "skeletons"))) folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("The skeletons folder was not found above the test folder.");
    }
}

public sealed class BlenderBodyFactAttribute : FactAttribute
{
    public BlenderBodyFactAttribute()
    {
        if (!File.Exists(Data.BlenderBody)) Skip = "The downloaded Blender body is not on this computer.";
    }
}
