using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Questi.Cli;

public sealed class CarefulTool(McpServerTool tool) : DelegatingMcpServerTool(tool)
{
    public override async ValueTask<CallToolResult> InvokeAsync(RequestContext<CallToolRequestParams> request, CancellationToken cancellationToken = default)
    {
        var given = request.Params?.Arguments?.Keys.ToHashSet() ?? [];
        var schema = ProtocolTool.InputSchema;
        var known = schema.TryGetProperty("properties", out var properties) ? properties.EnumerateObject().Select(p => p.Name).ToList() : [];
        var needed = schema.TryGetProperty("required", out var required) ? required.EnumerateArray().Select(r => r.GetString()!).ToList() : [];
        var problems = needed.Where(n => !given.Contains(n)).Select(n => $"\"{n}\" is missing.")
            .Concat(given.Where(g => !known.Contains(g)).Select(g => $"\"{g}\" is not known here."))
            .ToList();
        if (problems.Count > 0) return Tools.Failure($"{string.Join(' ', problems)} {ProtocolTool.Name} takes: {(known.Count == 0 ? "nothing" : string.Join(", ", known))}.");
        try
        {
            return await base.InvokeAsync(request, cancellationToken);
        }
        catch (Exception problem) when (problem is JsonException or ArgumentException)
        {
            return Tools.Failure($"A value has the wrong kind. {problem.Message}");
        }
    }
}
