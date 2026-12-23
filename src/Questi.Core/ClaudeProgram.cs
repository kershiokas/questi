using System.Text.Json;

namespace Questi.Core;

public sealed class ClaudeProgram : AiProgram
{
    private const string Models = """{"type":"control_request","request_id":"models","request":{"subtype":"initialize"}}""";

    private static readonly string[] Bare = ["--strict-mcp-config", "--tools", "", "--setting-sources", "", "--no-session-persistence"];

    private static readonly IReadOnlyList<AiModel> UsualModels = new[] { "Opus", "Sonnet", "Haiku", "Fable" }
        .Select(name => new AiModel(name.ToLowerInvariant(), name, "", EveryEffort.Split(' '))).ToList();

    public override string Name => "Claude";

    public override string HowToInstall => "Get Claude Code from claude.com/claude-code, then press CHECK AGAIN.";

    public override string HowToSignIn => "Open a terminal, write claude and sign in. Then press CHECK AGAIN.";

    public override string? Find() =>
        FindOnPath("claude", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"));

    public override AiReader NewReader() => new ClaudeReader();

    public override async Task<AiStatus> Examine()
    {
        if (Find() is not { } program) return new AiStatus(AiState.Missing, "Not installed on this computer.", []);
        try
        {
            var account = new List<string>();
            var asking = Ask(program, ["-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", .. Bare], Models, l => l.Contains("\"control_response\""));
            await Ask(program, ["auth", "status"], null, line =>
            {
                account.Add(line);
                return false;
            });
            var models = ReadModels(await asking);
            var (signedIn, about) = ReadAccount(string.Join('\n', account));
            return new AiStatus(signedIn ? AiState.Ready : AiState.SignedOut, about, models.Count > 0 ? models : UsualModels);
        }
        catch (System.ComponentModel.Win32Exception problem)
        {
            return new AiStatus(AiState.Missing, $"It is there but does not start. {problem.Message}", []);
        }
    }

    public static (bool SignedIn, string About) ReadAccount(string answer)
    {
        try
        {
            using var json = JsonDocument.Parse(answer);
            var signedIn = !json.RootElement.TryGetProperty("loggedIn", out var state) || state.ValueKind != JsonValueKind.False;
            if (!signedIn) return (false, "Installed, but not signed in.");
            return (true, json.RootElement.Text("subscriptionType") is { Length: > 0 } plan
                ? $"Installed and signed in. It uses your {char.ToUpperInvariant(plan[0])}{plan[1..]} plan."
                : "Installed and signed in. It may cost money for every use, see your account.");
        }
        catch (JsonException)
        {
            return (true, "Installed. Whether you are signed in is not known.");
        }
    }

    public static IReadOnlyList<AiModel> ReadModels(string? answer)
    {
        if (answer is null) return [];
        try
        {
            using var json = JsonDocument.Parse(answer);
            var listed = json.RootElement.GetProperty("response").GetProperty("response").GetProperty("models").EnumerateArray().Select(m => (
                Id: m.Text("value") ?? "", Real: m.Text("resolvedModel"), Name: m.Text("displayName") ?? "", About: m.Text("description") ?? "",
                Efforts: m.TryGetProperty("supportedEffortLevels", out var efforts) ? efforts.EnumerateArray().Select(e => e.GetString()!).ToList() : [])).ToList();
            return listed.Where(m => m.Id.Length > 0 && (m.Id != "default" || listed.All(o => o.Id == "default" || o.Real != m.Real)))
                .OrderBy(m => m.Real is null || m.Real != listed.FirstOrDefault(o => o.Id == "default").Real)
                .Select(m => new AiModel(m.Id, m.Name.Length > 0 ? m.Name : m.Id, m.About, m.Efforts)).ToList();
        }
        catch (Exception problem) when (problem is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return [];
        }
    }

    public override IReadOnlyList<string> Arguments(AiJob job, string workFolder)
    {
        string Keep(string name, string text)
        {
            var path = Path.Combine(workFolder, name);
            File.WriteAllText(path, text);
            return path;
        }

        var servers = JsonSerializer.Serialize(new
        {
            mcpServers = new { questi = new { command = job.ToolServer, args = new[] { "mcp", "--project", job.ProjectFolder, "--by", Signature(job.Model) } } },
        });
        List<string> arguments =
        [
            "-p", "--output-format", "stream-json", "--verbose", "--include-partial-messages", .. Bare,
            "--mcp-config", Keep("servers.json", servers),
            "--settings", Keep("settings.json", """{"showThinkingSummaries":true}"""),
            "--system-prompt-file", Keep("orders.txt", job.Orders),
            "--allowedTools", "mcp__questi", "--disallowedTools", "mcp__questi__how_to_animate",
            "--model", job.Model.Id,
        ];
        if (job.Effort is { } effort) arguments.AddRange(["--effort", effort]);
        return arguments;
    }
}

public sealed class ClaudeReader : AiReader
{
    private const string Prefix = "mcp__questi__";

    public override IReadOnlyList<AiNews> Read(string line)
    {
        try
        {
            using var json = JsonDocument.Parse(line);
            return Read(json.RootElement).ToList();
        }
        catch (Exception problem) when (problem is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return [];
        }
    }

    private IEnumerable<AiNews> Read(JsonElement message)
    {
        switch (message.Text("type"))
        {
            case "stream_event":
                if (message.Part("event") is { } part && part.Text("type") == "content_block_start" && part.Part("content_block") is { } block && Beginning(block) is { } now)
                    yield return new AiNews(AiNewsKind.Now, now);
                break;
            case "assistant":
                foreach (var content in Contents(message))
                {
                    if (content.Text("type") == "thinking" && Written(content.Text("thinking")) is { } thought) yield return new AiNews(AiNewsKind.Thought, thought);
                    else if (content.Text("type") == "text" && Written(content.Text("text")) is { } said) yield return new AiNews(AiNewsKind.Said, said);
                    else if (content.Text("type") == "tool_use") yield return new AiNews(AiNewsKind.Step, AiSteps.InWords(ToolName(content), content.Part("input")));
                }
                break;
            case "user":
                foreach (var content in Contents(message))
                    if (content.TryGetProperty("is_error", out var wrong) && wrong.ValueKind == JsonValueKind.True) yield return new AiNews(AiNewsKind.Mistake, Complaint(content));
                break;
            case "rate_limit_event":
                if (message.Part("rate_limit_info") is { } limit) PlanUse = ReadPlan(limit);
                break;
            case "result":
                Finished = true;
                if (message.TryGetProperty("is_error", out var failed) && failed.ValueKind == JsonValueKind.True)
                    Problem = Written(message.Text("result")) ?? $"It ended with a problem: {message.Text("subtype")}.";
                if (message.Part("usage") is { } usage)
                    Usage = new AiUsage(usage.Count("input_tokens") + usage.Count("cache_creation_input_tokens"), usage.Count("cache_read_input_tokens"), usage.Count("output_tokens"));
                break;
        }
    }

    private static string? Beginning(JsonElement block) => block.Text("type") switch
    {
        "thinking" => "Thinking",
        "tool_use" => AiSteps.InWords(ToolName(block), null),
        "text" => "Writing",
        _ => null,
    };

    private static string ToolName(JsonElement block) => (block.Text("name") ?? "").Replace(Prefix, "");

    private static IEnumerable<JsonElement> Contents(JsonElement message) =>
        message.Part("message") is { } inside && inside.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array ? content.EnumerateArray() : [];

    private static string Complaint(JsonElement result)
    {
        if (!result.TryGetProperty("content", out var content)) return "Something did not work.";
        return content.ValueKind == JsonValueKind.String ? content.GetString()!
            : string.Join("\n", content.EnumerateArray().Select(c => c.Text("text")).Where(t => t is not null));
    }

    private static AiPlanUse? ReadPlan(JsonElement limit)
    {
        var extra = limit.TryGetProperty("isUsingOverage", out var over) && over.ValueKind == JsonValueKind.True;
        if (limit.Part("unifiedWindows")?.Part("five_hour") is not { } window || !window.TryGetProperty("utilization", out var share)) return null;
        return new AiPlanUse(share.GetDouble(), window.Count("resetsAt") is > 0 and var at ? DateTimeOffset.FromUnixTimeSeconds(at).UtcDateTime : null, extra);
    }

    private static string? Written(string? text) => text?.Trim() is { Length: > 0 } written ? written : null;
}
