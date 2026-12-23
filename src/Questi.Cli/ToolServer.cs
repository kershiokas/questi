using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Questi.Core;

namespace Questi.Cli;

public static class ToolServer
{
    private const string Instructions = """
        Questi is a desktop program in which the user reviews animations and you make them. The user sees every saved version at once.
        Start with read_comments. Read how_to_animate once before you change or make an animation.
        """;

    public static async Task Run(Arguments args)
    {
        if (args.Words.Count > 0) throw new Mistake("Write: questi mcp, or questi mcp --project <name or folder>.");
        Console.SetOut(Console.Error);
        var only = args.Has("project") ? new Commands(Library.Load(), new CommandSpeech()).NeedProject(args).Folder : null;
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = "questi", Title = "Questi", Version = typeof(ToolServer).Assembly.GetName().Version?.ToString(3) ?? "1.0.0" },
            ServerInstructions = Instructions,
            ToolCollection = [.. new Tools(only, args.Text("by")).All()],
        };
        await using var transport = new StdioServerTransport(options);
        await using var server = McpServer.Create(transport, options);
        await server.RunAsync();
    }
}
