using System.ComponentModel;
using System.Diagnostics;

namespace Questi.Core;

public enum AiEnd
{
    Done,
    Stopped,
    Failed,
}

public sealed record AiResult(AiEnd End, string? Problem, AiUsage? Usage, AiPlanUse? PlanUse, TimeSpan Took);

public sealed class AiRun
{
    private readonly Process _process;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private volatile bool _stopped;

    private AiRun(Process process, AiReader reader, Action<AiNews> tell, Action cleanUp)
    {
        _process = process;
        Finished = Task.Run(() => Follow(reader, tell, cleanUp));
    }

    public Task<AiResult> Finished { get; }

    public TimeSpan Took => _clock.Elapsed;

    public static AiRun Start(AiProgram ai, AiJob job, Action<AiNews> tell)
    {
        var program = ai.Find() ?? throw new ProjectProblem($"{ai.Name} is not installed.");
        var folder = Path.Combine(AiProgram.WorkFolder, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        void CleanUp()
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
            }
        }

        try
        {
            var process = Process.Start(AiProgram.Hidden(program, ai.Arguments(job, folder), folder)) ?? throw new ProjectProblem($"{ai.Name} did not start.");
            var run = new AiRun(process, ai.NewReader(), tell, CleanUp);
            process.StandardInput.Write(job.Message);
            process.StandardInput.Close();
            return run;
        }
        catch (Win32Exception problem)
        {
            CleanUp();
            throw new ProjectProblem($"{ai.Name} did not start. {problem.Message}");
        }
    }

    public void Stop()
    {
        _stopped = true;
        try
        {
            _process.Kill(true);
        }
        catch (Exception problem) when (problem is InvalidOperationException or Win32Exception or AggregateException)
        {
        }
    }

    private async Task<AiResult> Follow(AiReader reader, Action<AiNews> tell, Action cleanUp)
    {
        try
        {
            var complaints = _process.StandardError.ReadToEndAsync();
            while (await _process.StandardOutput.ReadLineAsync() is { } line)
                foreach (var news in reader.Read(line)) tell(news);
            await _process.WaitForExitAsync();
            AiResult End(AiEnd end, string? problem) => new(end, problem, reader.Usage, reader.PlanUse, _clock.Elapsed);
            if (_stopped) return End(AiEnd.Stopped, null);
            if (reader.Problem is { } problem) return End(AiEnd.Failed, problem);
            if (reader.Finished) return End(AiEnd.Done, null);
            var complaint = (await complaints).Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
            return End(AiEnd.Failed, complaint ?? $"It ended before it was done, with code {_process.ExitCode}.");
        }
        catch (Exception trouble) when (trouble is IOException or InvalidOperationException)
        {
            return new AiResult(_stopped ? AiEnd.Stopped : AiEnd.Failed, _stopped ? null : trouble.Message, reader.Usage, reader.PlanUse, _clock.Elapsed);
        }
        finally
        {
            _clock.Stop();
            _process.Dispose();
            cleanUp();
        }
    }
}
