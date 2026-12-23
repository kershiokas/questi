using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Questi.Core;

public sealed class ProjectProblem(string message) : Exception(message);

internal static class ProjectFiles
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static T Read<T>(string path)
    {
        var text = Patiently(() =>
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file);
            return reader.ReadToEnd();
        });
        try
        {
            return JsonSerializer.Deserialize<T>(text, Format) ?? throw new JsonException("The file is empty.");
        }
        catch (JsonException problem)
        {
            throw new ProjectProblem($"{path} is damaged and was left as it is. {problem.Message}");
        }
    }

    public static void Write<T>(string path, T value)
    {
        var fresh = $"{path}.{Guid.NewGuid():N}.new";
        File.WriteAllText(fresh, JsonSerializer.Serialize(value, Format) + "\n");
        try
        {
            Patiently(() =>
            {
                File.Move(fresh, path, true);
                return true;
            });
        }
        catch
        {
            File.Delete(fresh);
            throw;
        }
    }

    public static T Alone<T>(string path, Func<T> work)
    {
        using var turn = Patiently(() => new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
        return work();
    }

    private static T Patiently<T>(Func<T> work)
    {
        var until = DateTime.UtcNow + Patience;
        while (true)
        {
            try
            {
                return work();
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException
                && problem is not (FileNotFoundException or DirectoryNotFoundException) && DateTime.UtcNow < until)
            {
                Thread.Sleep(15);
            }
        }
    }
}
