using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Questi.Cli;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class ToolServerTests : IAsyncLifetime
{
    private static readonly string[] Names =
    [
        "add_move", "change_animation", "compare", "export", "get_animation", "how_to_animate", "list_bodies", "list_moves", "list_poses", "look", "look_at_reference",
        "measure", "read_comments", "reply", "save_version", "set_layer", "try_animation",
    ];

    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;
    private Move _kick = null!;
    private McpClient _client = null!;

    public async Task InitializeAsync()
    {
        var project = Project.Create(Path.Combine(_folder, "attacks"), new ProjectDescription("Attacks", "Fast"));
        _kick = project.AddMove(new MoveDescription("Kick", "High", null, "R15 blocks"));
        project.AddMove(new MoveDescription("Punch", "", null, "R15 blocks"));
        _kick.ChangeNotes(n => n.Add(new Target("RightUpperLeg", 0, 0.5), "Aukščiau, \"higher\"", 1).Add(Target.Everything, "Second", 1));
        project.SendDrafts();
        _kick.ChangeNotes(n => n.Add(Target.Everything, "Still being written", 1));
        _client = await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = Path.Combine(AppContext.BaseDirectory, "questi.exe"),
            Arguments = ["mcp", "--project", project.Folder],
        }));
    }

    public async Task DisposeAsync()
    {
        await _client.DisposeAsync();
        Directory.Delete(_folder, true);
    }

    [Fact]
    public async Task OffersShortToolsAndNoneThatBelongToTheUser()
    {
        var tools = await _client.ListToolsAsync();
        Assert.Equal(Names, tools.Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.All(tools, t => Assert.NotEmpty(t.Description));
        var definitions = string.Concat(tools.Select(t => t.JsonSchema.GetRawText()));
        Assert.DoesNotContain("null", definitions);
        Assert.DoesNotContain("\"project\"", definitions);
        Assert.InRange(definitions.Length, 1, 9000);
        Assert.Contains("read_comments", _client.ServerInstructions);
    }

    [PersonFact]
    public async Task ExportsOneMoveOrAllThatAreNotEmpty()
    {
        await ExpectMistake("only empty poses", "export");
        await Call("try_animation", ("move", "kick"), ("animation", Raised("RightUpperLeg", "bend")));
        await Call("save_version", ("move", "kick"), ("changes", "Higher"), ("by", "Test"));
        var all = Said(await Call("export"));
        Assert.Contains("Kick version 2", all);
        Assert.Contains("empty pose so far: Punch", all);
        var folder = Path.Combine(_folder, "attacks", "exports");
        Assert.Contains(Path.Combine(folder, "attacks_moves.rbxmx"), all);
        Assert.Contains(Path.Combine(folder, "kick.rbxmx"), Said(await Call("export", ("move", "kick"), ("version", 1))));
        Assert.Equal(["attacks_moves.rbxmx", "kick.rbxmx"], Directory.EnumerateFiles(folder).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal));
        await ExpectMistake("needs a move", "export", ("version", 1));
        Assert.Contains("does not travel", Said(await Call("export", ("move", "kick"), ("in_place", true))));
    }

    [Fact]
    public async Task OnlyAServerForAllProjectsImportsFiles()
    {
        await using var client = await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = Path.Combine(AppContext.BaseDirectory, "questi.exe"),
            Arguments = ["mcp"],
        }));
        var names = (await client.ListToolsAsync()).Select(t => t.Name).Order(StringComparer.Ordinal);
        Assert.Equal(Names.Concat(["add_project", "import_animation", "import_body", "set_body", "set_limits", "set_main_body"]).Order(StringComparer.Ordinal), names);
    }

    [Fact]
    public async Task TheGuideNamesToolsInsteadOfCommands()
    {
        var guide = Said(await Call("how_to_animate"));
        Assert.DoesNotContain("questi ", guide);
        Assert.DoesNotContain("--", guide);
        foreach (var name in new[] { "read_comments", "get_animation", "try_animation", "save_version", "reply" }) Assert.Contains(name, guide);
        Assert.Contains("questi draft", Guide.ForCommands);
    }

    [PersonFact]
    public async Task ACommentBecomesANewVersionAndAnAnswer()
    {
        var comments = Said(await Call("read_comments"));
        Assert.Contains("Aukščiau, \"higher\"", comments);
        Assert.DoesNotContain("Still being written", comments);

        var animation = Json(Said(await Call("get_animation", ("move", "kick"))));
        Assert.Equal(1, animation.GetProperty("length").GetDouble());

        var tried = await Call("try_animation", ("move", "kick"), ("animation", Raised("RightUpperLeg", "bend")));
        Assert.Contains("0 problems", Said(tried));
        var picture = Assert.Single(tried.Content.OfType<ImageContentBlock>());
        Assert.Equal("image/png", picture.MimeType);
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], picture.DecodedData.ToArray()[..4]);
        Assert.Equal(1, _kick.LatestVersion);

        Assert.Contains("version 2", Said(await Call("save_version", ("move", "kick"), ("by", "Test model"), ("changes", "Higher"))));
        Assert.Equal(("Test model", "Higher"), (_kick.ReadVersion(2)!.By, _kick.ReadVersion(2)!.Changes));
        Assert.False(_kick.HasDraft);

        Assert.Contains("answered", Said(await Call("reply", ("move", "kick"), ("comment", 1), ("text", "Leg goes higher"))));
        Assert.Equal([CommentState.Answered, CommentState.Open, CommentState.Draft], _kick.ReadNotes().Comments.Select(c => c.State));
    }

    [PersonFact]
    public async Task ASmallChangeGoesOnWithTheNewestStateAndKeepsTheRest()
    {
        await Call("try_animation", ("move", "kick"), ("animation", Raised("RightUpperLeg", "bend")));
        await Call("save_version", ("move", "kick"), ("by", "Test"), ("changes", "Higher"));
        var last = _kick.ReadVersion(2)!.Poses[^1];
        var change = JsonSerializer.Deserialize<JsonElement>($$"""{ "poses": [ { "at": {{last.At.ToString(System.Globalization.CultureInfo.InvariantCulture)}}, "parts": { "RightUpperLeg": { "side": 7 } } } ] }""");
        var changed = await Call("change_animation", ("move", "kick"), ("change", change));
        Assert.Contains("made from version 2", Said(changed));
        Assert.Contains("RightUpperLeg: side 0 to 7", Said(changed));
        Assert.Contains("0 problems", Said(changed));
        Assert.Single(changed.Content.OfType<ImageContentBlock>());
        Assert.Equal(last.Parts!["RightUpperLeg"] with { Side = 7 }, _kick.ReadDraft().Poses[^1].Parts!["RightUpperLeg"]);
        await ExpectMistake("same as what is there", "change_animation", ("move", "kick"), ("change", change));
        await ExpectMistake("RightLeg", "change_animation", ("move", "kick"), ("change", JsonSerializer.Deserialize<JsonElement>("""{ "poses": [ { "at": 0, "parts": { "RightLeg": { "bend": 3 } } } ] }""")));
        Assert.Contains("The draft of Kick was changed", Said(await Call("change_animation", ("move", "kick"), ("change", """{ "loop": true }"""))));
        Assert.True(_kick.ReadDraft() is { Loop: true } both && both.Poses[^1].Parts!["RightUpperLeg"].Side == 7);
        File.SetLastWriteTimeUtc(_kick.DraftPath, DateTime.UtcNow.AddHours(-1));
        Assert.Contains("newer than the last draft", Said(await Call("change_animation", ("move", "kick"), ("change", """{ "delays": { "Head": 0.02 } }"""))));
        Assert.False(_kick.ReadDraft().Loop);
        Assert.Contains("made from version 2", Said(await Call("change_animation", ("move", "kick"), ("change", """{ "loop": true }"""), ("fresh", true))));
        Assert.Null(_kick.ReadDraft().Delays);
    }

    [PersonFact]
    public async Task AnObjectChangesHandsThroughTheTools()
    {
        _kick.ChangeObjects(Library.Load(), o => o.Add("Sword", "RightHand", Xf.Identity));
        Assert.Contains("Object: Sword, held by RightHand", Said(await Call("get_animation", ("move", "kick"))));
        var animation = JsonSerializer.Deserialize<JsonElement>("""{ "length": 1, "objects": [ { "object": "Sword", "from": 0.5, "on": "LeftHand" } ], "poses": [ { "at": 0, "parts": { "Head": {} } } ] }""");
        Assert.Contains("into LeftHand", Said(await Call("try_animation", ("move", "kick"), ("animation", animation))));
        await Call("save_version", ("move", "kick"), ("changes", "Passes"), ("by", "Test"));
        Assert.Contains("Sword from 0.500 s, held by LeftHand", Said(await Call("measure", ("move", "kick"))));
        Assert.Contains("a part called \"Sword\" on a Motor6D. Part0 is RightHand", Said(await Call("export", ("move", "kick"))));
    }

    [PersonFact]
    public async Task AnimationsMayAlsoArriveAsText()
    {
        await Call("try_animation", ("move", "kick"), ("animation", Raised("RightUpperLeg", "bend").GetRawText()));
        Assert.Equal(2, _kick.ReadDraft().Poses.Count);
    }

    [PersonFact]
    public async Task MistakesComeBackAsWordsAndChangeNothing()
    {
        await ExpectMistake("RightLeg", "try_animation", ("move", "kick"), ("animation", Raised("RightLeg", "bend")));
        await ExpectMistake("bnd", "try_animation", ("move", "kick"), ("animation", Raised("RightUpperLeg", "bnd")));
        Assert.False(_kick.HasDraft);
        await ExpectMistake("try_animation makes one", "save_version", ("move", "kick"), ("by", "Test"), ("changes", "Nothing"));
        await ExpectMistake("kick, punch", "look", ("move", "slash"));
        await ExpectMistake("\"at\" must stay", "look", ("move", "kick"), ("at", new[] { 9.0 }));
        await ExpectMistake("no comment 7", "reply", ("move", "kick"), ("comment", 7), ("text", "Done"));
        await ExpectMistake("has not sent it", "reply", ("move", "kick"), ("comment", 3), ("text", "Done"));
        await ExpectMistake("already has a move", "add_move", ("name", "Kick"), ("body", "Male"));
        await ExpectMistake("Which body? Add", "add_move", ("name", "Jump"));
        await ExpectMistake("\"move\" is missing", "look");
        await ExpectMistake("\"view\" is not known", "look", ("move", "kick"), ("view", "right"));
        await ExpectMistake("\"by\" is missing", "save_version", ("move", "kick"), ("changes", "Nothing"));
        await ExpectMistake("wrong kind", "look", ("move", "kick"), ("at", "early"));
        await ExpectMistake("\"project\" is not known", "look", ("move", "kick"), ("project", "other"));
        Assert.Equal([1], _kick.FindVersions());
    }

    [PersonFact]
    public async Task TheAiKnowsWhetherTheLengthIsItsOwnChoice()
    {
        await Call("add_move", ("name", "Free"), ("body", "Male"));
        await Call("add_move", ("name", "Fixed"), ("body", "Male"), ("length", 0.7));
        Assert.Contains("yours to decide", Said(await Call("get_animation", ("move", "free"))));
        Assert.Contains("the user wants 0.7 s", Said(await Call("get_animation", ("move", "fixed"))));
        Assert.DoesNotContain("Length:", Said(await Call("get_animation", ("move", "kick"))));
        var moves = Project.Open(_kick.Project.Folder).ReadMoves().ToDictionary(m => m.Description.Name, m => m.Description);
        Assert.Equal((true, false, null), (moves["Free"].AutoLength, moves["Fixed"].AutoLength, moves["Kick"].AutoLength));
        var free = Project.Open(_kick.Project.Folder).ReadMoves().Single(m => m.Description.Name == "Free");
        free.ChangeNotes(n => n.Add(Target.Everything, "Make this move", 1));
        free.Project.SendDrafts();
        Assert.Contains("yours to decide", Said(await Call("read_comments", ("move", "free"))));
    }

    [PersonFact]
    public async Task VersionsCanBeSignedFromOutside()
    {
        await using var client = await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = Path.Combine(AppContext.BaseDirectory, "questi.exe"),
            Arguments = ["mcp", "--project", _kick.Project.Folder, "--by", "Claude Sonnet 5.6"],
        }));
        var save = (await client.ListToolsAsync()).Single(t => t.Name == "save_version");
        Assert.DoesNotContain("\"by\"", save.JsonSchema.GetRawText());
        await Call("try_animation", ("move", "kick"), ("animation", Raised("RightUpperLeg", "bend")));
        var saved = await client.CallToolAsync("save_version", new Dictionary<string, object?> { ["move"] = "kick", ["changes"] = "Higher" });
        Assert.Contains("version 2", Said(saved));
        Assert.Equal("Claude Sonnet 5.6", _kick.ReadVersion(2)!.By);
    }

    [PersonFact]
    public async Task ABadWishForThePictureDoesNotLoseTheDraft()
    {
        var tried = Said(await Call("try_animation", ("move", "kick"), ("animation", Raised("RightUpperLeg", "bend")), ("views", new[] { "below" })));
        Assert.Contains("No picture", tried);
        Assert.True(_kick.HasDraft);
        Assert.Contains("Kick, draft", Said(await Call("look", ("move", "kick"), ("draft", true), ("views", new[] { "right" }), ("at", new[] { 0, 0.5 }))));
        Assert.Contains("PROBLEM", Said(await Call("try_animation", ("move", "kick"), ("animation", Raised("RightLowerLeg", "bend")))));
    }

    private async Task ExpectMistake(string words, string tool, params (string, object)[] given)
    {
        var result = await _client.CallToolAsync(tool, given.ToDictionary(g => g.Item1, g => (object?)g.Item2));
        Assert.True(result.IsError, tool);
        Assert.Contains(words, Said(result));
    }

    private async Task<CallToolResult> Call(string tool, params (string, object)[] given)
    {
        var result = await _client.CallToolAsync(tool, given.ToDictionary(g => g.Item1, g => (object?)g.Item2));
        Assert.False(result.IsError is true, Said(result));
        return result;
    }

    private static string Said(CallToolResult result) => string.Join("\n", result.Content.OfType<TextContentBlock>().Select(t => t.Text));

    private static JsonElement Json(string text) => JsonDocument.Parse(text[text.IndexOf('{')..]).RootElement;

    private static JsonElement Raised(string part, string angle) => Json(
        $$"""{ "length": 1, "poses": [ { "at": 0, "parts": { "{{part}}": { "{{angle}}": 0 } } }, { "at": 1, "parts": { "{{part}}": { "{{angle}}": 80 } } } ] }""");
}
