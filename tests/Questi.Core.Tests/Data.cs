using Questi.Core;

namespace Questi.Core.Tests;

public static class Data
{
    public static string Folder { get; } = FindFolder();

    public static bool HasGameData => Directory.Exists(Path.Combine(Folder, "moves")) && Directory.Exists(Path.Combine(Folder, "library"));

    public static Rig R15 => Rig.Load(Path.Combine(Folder, "rigs", "r15.json"));

    public static string BlenderBody { get; } = Path.Combine(FindFolder(), "rigs", "MrXen0_R15.glb");

    public static Rig GameBody => Rig.Load(Path.Combine(Folder, "library", "rig.json"));

    public static GameMove Move(string folder) =>
        GameMove.Load(Path.Combine(Folder, "moves", folder, "move.json"), Path.Combine(Folder, "library", "clips"));

    private static string FindFolder()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "rigs", "r15.json"))) folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("rigs/r15.json was not found above the test folder.");
    }
}

public sealed class GameDataFactAttribute : FactAttribute
{
    public GameDataFactAttribute()
    {
        if (!Data.HasGameData) Skip = "The private game data is not on this computer.";
    }
}

public sealed class BlenderBodyFactAttribute : FactAttribute
{
    public BlenderBodyFactAttribute()
    {
        if (!Data.HasGameData || !File.Exists(Data.BlenderBody)) Skip = "The downloaded Blender body is not on this computer.";
    }
}
