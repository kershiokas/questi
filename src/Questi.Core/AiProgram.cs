using System.Diagnostics;
using System.Text;

namespace Questi.Core;

public enum AiState
{
    Missing,
    SignedOut,
    Ready,
}

public sealed record AiModel(string Id, string Name, string About, IReadOnlyList<string> Efforts);

public sealed record AiStatus(AiState State, string About, IReadOnlyList<AiModel> Models);

public sealed record AiJob(string ProjectFolder, string ToolServer, string Orders, string Message, AiModel Model, string? Effort);

public enum AiNewsKind
{
    Now,
    Step,
    Thought,
    Said,
    Mistake,
}

public sealed record AiNews(AiNewsKind Kind, string Text);

public sealed record AiUsage(long Read, long ReadAgain, long Written)
{
    public string InWords => $"{Short(Read)} in, {Short(ReadAgain)} cached, {Short(Written)} out";

    private static string Short(long count) => count < 1000 ? $"{count}" : FormattableString.Invariant($"{count / 1000.0:0.#}k");
}

public sealed record AiPlanUse(double Share, DateTime? Resets, bool CostsExtra);

public abstract class AiProgram
{
    protected const string EveryEffort = "low medium high xhigh max";

    private static readonly TimeSpan LongestQuestion = TimeSpan.FromSeconds(20);

    public abstract string Name { get; }

    public abstract string HowToInstall { get; }

    public abstract string HowToSignIn { get; }

    public abstract string? Find();

    public abstract Task<AiStatus> Examine();

    public abstract AiReader NewReader();

    public abstract IReadOnlyList<string> Arguments(AiJob job, string workFolder);

    public string Signature(AiModel model) => model.Name.StartsWith(Name, StringComparison.OrdinalIgnoreCase) ? model.Name : $"{Name} {model.Name}";

    public static string WorkFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Questi", "work");

    protected static string? FindOnPath(string command, params string[] otherFolders) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Concat(otherFolders)
            .SelectMany(folder => new[] { ".exe", ".cmd" }.Select(ending => Path.Combine(folder.Trim('"'), command + ending)))
            .FirstOrDefault(File.Exists);

    internal static ProcessStartInfo Hidden(string program, IEnumerable<string> arguments, string folder)
    {
        Directory.CreateDirectory(folder);
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }

    protected static async Task<string?> Ask(string program, IEnumerable<string> arguments, string? question, Func<string, bool> isAnswer)
    {
        using var process = Process.Start(Hidden(program, arguments, WorkFolder));
        if (process is null) return null;
        using var patience = new CancellationTokenSource(LongestQuestion);
        try
        {
            var complaints = process.StandardError.ReadToEndAsync(patience.Token);
            if (question is not null) await process.StandardInput.WriteLineAsync(question.AsMemory(), patience.Token);
            else process.StandardInput.Close();
            await process.StandardInput.BaseStream.FlushAsync(patience.Token).ConfigureAwait(false);
            while (await process.StandardOutput.ReadLineAsync(patience.Token) is { } line)
                if (isAnswer(line)) return line;
            return null;
        }
        catch (Exception problem) when (problem is OperationCanceledException or IOException or ObjectDisposedException)
        {
            return null;
        }
        finally
        {
            if (!process.HasExited) process.Kill(true);
        }
    }
}

public abstract class AiReader
{
    public bool Finished { get; protected set; }

    public string? Problem { get; protected set; }

    public AiUsage? Usage { get; protected set; }

    public AiPlanUse? PlanUse { get; protected set; }

    public abstract IReadOnlyList<AiNews> Read(string line);
}
