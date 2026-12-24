using Microsoft.VisualBasic.FileIO;

namespace Questi.Core;

public static class Trash
{
    public static Action<string> Take { get; set; } = ToTheRecycleBin;

    private static void ToTheRecycleBin(string path)
    {
        try
        {
            if (Directory.Exists(path)) FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            else if (File.Exists(path)) FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        }
        catch (Exception problem) when (problem is OperationCanceledException or PlatformNotSupportedException)
        {
            throw new ProjectProblem($"{path} was not deleted. {problem.Message}");
        }
    }
}
