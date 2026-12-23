using System.Diagnostics;
using System.Text.Json;
using Questi.Cli;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class AiTests : IDisposable
{
    private static readonly AiModel Model = new("sonnet", "Sonnet 5.6", "", ["low", "high"]);

    private static readonly string[] Recorded =
    [
        """{"type":"system","subtype":"init","tools":["mcp__questi__look"],"model":"claude-sonnet-5-6"}""",
        """{"type":"rate_limit_event","rate_limit_info":{"status":"allowed","isUsingOverage":false,"unifiedWindows":{"five_hour":{"utilization":0.29,"resetsAt":1798014000}}}}""",
        """{"type":"stream_event","event":{"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":""}}}""",
        """{"type":"assistant","message":{"content":[{"type":"thinking","thinking":"The hand is too low.\n"}]}}""",
        """{"type":"assistant","message":{"content":[{"type":"thinking","thinking":""}]}}""",
        """{"type":"stream_event","event":{"type":"content_block_start","index":1,"content_block":{"type":"tool_use","name":"mcp__questi__try_animation","input":{}}}}""",
        """{"type":"assistant","message":{"content":[{"type":"tool_use","name":"mcp__questi__try_animation","input":{"move":"front_kick","animation":{}}}]}}""",
        """{"type":"user","message":{"content":[{"type":"tool_result","is_error":true,"content":[{"type":"text","text":"The animation has mistakes"}]}]}}""",
        """{"type":"assistant","message":{"content":[{"type":"tool_use","name":"mcp__questi__save_version","input":{"move":"front_kick","changes":"Hand higher"}}]}}""",
        """{"type":"user","message":{"content":[{"type":"tool_result","content":[{"type":"text","text":"Saved"}]}]}}""",
        """{"type":"assistant","message":{"content":[{"type":"text","text":"Done, ąžuolas."}]}}""",
        "not json at all",
        """{"type":"something_new","surprise":[1,2]}""",
        """{"type":"result","subtype":"success","is_error":false,"result":"Done","usage":{"input_tokens":12,"cache_creation_input_tokens":17000,"cache_read_input_tokens":46000,"output_tokens":2948}}""",
    ];

    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void TheStreamBecomesShortNews()
    {
        var reader = new ClaudeReader();
        var news = Recorded.SelectMany(reader.Read).ToList();
        Assert.Equal(
        [
            new(AiNewsKind.Now, "Thinking"),
            new(AiNewsKind.Thought, "The hand is too low."),
            new(AiNewsKind.Now, "Trying a change of a move"),
            new(AiNewsKind.Step, "Trying a change of \"front kick\""),
            new(AiNewsKind.Mistake, "The animation has mistakes"),
            new(AiNewsKind.Step, "Saving \"front kick\": Hand higher"),
            new(AiNewsKind.Said, "Done, ąžuolas."),
        ], news);
        Assert.True(reader.Finished);
        Assert.Null(reader.Problem);
        Assert.Equal(new AiUsage(17012, 46000, 2948), reader.Usage);
        Assert.Equal((0.29, false), (reader.PlanUse!.Share, reader.PlanUse.CostsExtra));
    }

    [Fact]
    public void ModelsAreListedWithTheUsualOneFirstAndOnlyOnce()
    {
        var answer = """
            {"type":"control_response","response":{"subtype":"success","response":{"models":[
            {"value":"default","resolvedModel":"s6","displayName":"Default (recommended)","description":"x"},
            {"value":"opus","resolvedModel":"o6","displayName":"Opus 5.6","description":"Hard work","supportedEffortLevels":["low","high"]},
            {"value":"sonnet","resolvedModel":"s6","displayName":"Sonnet 5.6","description":"Simple work"}]}}}
            """;
        var models = ClaudeProgram.ReadModels(answer);
        Assert.Equal(["sonnet", "opus"], models.Select(m => m.Id));
        Assert.Equal(["low", "high"], models[1].Efforts);
        Assert.Empty(models[0].Efforts);
        Assert.Equal("Claude Opus 5.6", new ClaudeProgram().Signature(models[1]));
        foreach (var strange in new[] { null, "", "{}", "[1]", """{"response":{"response":{"models":5}}}""" }) Assert.Empty(ClaudeProgram.ReadModels(strange));
    }

    [Fact]
    public void KnowsWhetherSomeoneIsSignedIn()
    {
        Assert.Equal((true, "Installed and signed in. It uses your Pro plan."), ClaudeProgram.ReadAccount("""{"loggedIn":true,"subscriptionType":"pro"}"""));
        Assert.False(ClaudeProgram.ReadAccount("""{"loggedIn":false}""").SignedIn);
        Assert.Contains("cost money", ClaudeProgram.ReadAccount("""{"loggedIn":true,"authMethod":"api_key"}""").About);
        Assert.True(ClaudeProgram.ReadAccount("an old version without this command").SignedIn);
    }

    [Fact]
    public void ClaudeOnlyGetsQuestisToolsAndTheOpenProject()
    {
        var job = new AiJob("C:\\My \"moves\"", "C:\\q\\questi.exe", Guide.ForRuns, Guide.RunMessage, Model, "low");
        var arguments = new ClaudeProgram().Arguments(job, _folder).ToList();
        string After(string name) => arguments[arguments.IndexOf(name) + 1];
        Assert.Equal("", After("--tools"));
        Assert.Equal("", After("--setting-sources"));
        Assert.Contains("--strict-mcp-config", arguments);
        Assert.Equal("mcp__questi", After("--allowedTools"));
        Assert.Equal(("sonnet", "low"), (After("--model"), After("--effort")));
        Assert.DoesNotContain(arguments, a => a.Contains("dangerously") || a.Contains("bypass"));
        using var servers = JsonDocument.Parse(File.ReadAllText(After("--mcp-config")));
        var server = servers.RootElement.GetProperty("mcpServers").GetProperty("questi");
        Assert.Equal(["mcp", "--project", job.ProjectFolder, "--by", "Claude Sonnet 5.6"], server.GetProperty("args").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal(job.Orders, File.ReadAllText(After("--system-prompt-file")));
        Assert.DoesNotContain("--effort", new ClaudeProgram().Arguments(job with { Effort = null }, _folder));
    }

    [Fact]
    public async Task ARunTellsItsNewsAndItsEnd()
    {
        var recording = Path.Combine(_folder, "stream.jsonl");
        File.WriteAllLines(recording, Recorded);
        var news = new List<AiNews>();
        var result = await Start($"type \"{recording}\"", news.Add).Finished;
        Assert.Equal((AiEnd.Done, (string?)null), (result.End, result.Problem));
        Assert.Equal(7, news.Count);
        Assert.Equal("Done, ąžuolas.", news[^1].Text);
        Assert.Equal(2948, result.Usage!.Written);
    }

    [Fact]
    public async Task AFailureKeepsItsReason()
    {
        Assert.Equal((AiEnd.Failed, "No network"), Outcome(await Start("echo No network 1>&2 & exit 3", _ => { }).Finished));
        Assert.Contains("code 3", (await Start("exit 3", _ => { }).Finished).Problem);
        var recording = Path.Combine(_folder, "limit.jsonl");
        File.WriteAllText(recording, """{"type":"result","subtype":"success","is_error":true,"result":"You've hit your limit"}""");
        Assert.Equal((AiEnd.Failed, "You've hit your limit"), Outcome(await Start($"type \"{recording}\"", _ => { }).Finished));
        Assert.Throws<ProjectProblem>(() => AiRun.Start(new Missing(), Job("x"), _ => { }));
        static (AiEnd, string?) Outcome(AiResult result) => (result.End, result.Problem);
    }

    [Fact]
    public async Task StopEndsTheProgramAndWhatItStarted()
    {
        var before = Process.GetProcessesByName("PING").Select(p => p.Id).ToHashSet();
        var run = Start("ping -n 60 127.0.0.1", _ => { });
        int[] New() => Process.GetProcessesByName("PING").Select(p => p.Id).Where(id => !before.Contains(id)).ToArray();
        for (var i = 0; i < 100 && New().Length == 0; i++) await Task.Delay(50);
        Assert.NotEmpty(New());
        run.Stop();
        var result = await run.Finished.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(AiEnd.Stopped, result.End);
        for (var i = 0; i < 100 && New().Length > 0; i++) await Task.Delay(50);
        Assert.Empty(New());
        run.Stop();
    }

    [Fact]
    public void SettingsAreRememberedAndDamagedOnesForgotten()
    {
        var path = Path.Combine(_folder, "new", "settings.json");
        Assert.Equal(new Settings(), Settings.Read(path));
        new Settings("Claude", "opus", "low").Write(path);
        Assert.Equal(new Settings("Claude", "opus", "low"), Settings.Read(path));
        File.WriteAllText(path, "{ broken");
        Assert.Equal(new Settings(), Settings.Read(path));
    }

    private static AiJob Job(string message) => new("p", "questi.exe", "orders", message, Model, null);

    private static AiRun Start(string command, Action<AiNews> tell) => AiRun.Start(new StandIn(), Job(command), tell);

    private class StandIn : AiProgram
    {
        public override string Name => "Stand-in";
        public override string HowToInstall => "";
        public override string HowToSignIn => "";
        public override string? Find() => Environment.GetEnvironmentVariable("ComSpec");
        public override Task<AiStatus> Examine() => Task.FromResult(new AiStatus(AiState.Ready, "", [Model]));
        public override AiReader NewReader() => new ClaudeReader();

        public override IReadOnlyList<string> Arguments(AiJob job, string workFolder)
        {
            var script = Path.Combine(workFolder, "run.cmd");
            File.WriteAllText(script, "@" + job.Message + "\r\n");
            return ["/d", "/c", script];
        }
    }

    private sealed class Missing : StandIn
    {
        public override string? Find() => null;
    }
}
