using Questi.Core;

namespace Questi.Core.Tests;

public static class Data
{
    public static string Folder { get; } = FindFolder();

    public static Rig R15 => Rig.Load(Path.Combine(Folder, "skeletons", "r15.json"));

    public static string? NoPerson => File.Exists(Path.Combine(Folder, "skeletons", "r15.json")) ? null : "The bodies for this test are not on this computer.";

    public static string BlenderBody { get; } = Path.Combine(FindFolder(), "rigs", "R15.glb");

    private static string FindFolder()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !Directory.Exists(Path.Combine(folder.FullName, "limits"))) folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("The limits folder was not found above the test folder.");
    }
}

public sealed class BlenderBodyFactAttribute : FactAttribute
{
    public BlenderBodyFactAttribute()
    {
        if (!File.Exists(Data.BlenderBody)) Skip = "The downloaded Blender body is not on this computer.";
    }
}

public sealed class PersonFactAttribute : FactAttribute
{
    public PersonFactAttribute() => Skip = Data.NoPerson;
}

public sealed class PersonTheoryAttribute : TheoryAttribute
{
    public PersonTheoryAttribute() => Skip = Data.NoPerson;
}
