using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Questi.Core;

namespace Questi.Cli;

public sealed class Tools(string? onlyProject, string? signature = null)
{
    private const string AboutProject = "Only needed when there are several projects";
    private const string AboutVersion = "An older version, otherwise the newest";
    private const string AboutDraft = "The draft instead of a saved version";
    private const string AboutTimes = "Exact times in seconds";
    private const string AboutViews = "From front, back, left, right, top, corner. Normally front, right, top";
    private const string AboutClose = "Zoom in on the body";
    private const string AboutTrail = "Points whose way is shown as one dot per frame, at most 4: parts, named points or \"object on RightHand\". Normally the two ends that travel furthest, [\"none\"] for no trails";
    private const string AboutHeight = "Height in units, otherwise as in the file. A Roblox person is 5 high, Blender files are often in metres";
    private const string AboutTurn = "0, 90, 180 or 270 degrees from the file, if it faces the wrong way";
    private const string AboutFrames = "How many frames, spread to where most happens";
    private const string AboutComment = "Only the moment and body part of this comment. For a drawing or reference: that picture with the wanted version";

    public IEnumerable<McpServerTool> All()
    {
        yield return Tool("how_to_animate", HowToAnimate, true);
        yield return Tool("list_moves", ListMoves, true);
        yield return Tool("add_move", AddMove, false);
        yield return Tool("set_layer", SetLayer, false);
        yield return Tool("read_comments", ReadComments, true);
        yield return Tool("get_animation", GetAnimation, true);
        yield return Tool("try_animation", TryAnimation, false);
        yield return Tool("look", Look, true);
        yield return Tool("measure", Measure, true);
        yield return Tool("save_version", SaveVersion, false);
        yield return Tool("reply", Reply, false);
        yield return Tool("look_at_reference", LookAtReference, true);
        yield return Tool("compare", Compare, true);
        yield return Tool("export", Export, false);
        if (onlyProject is not null) yield break;
        yield return Tool("import_animation", ImportAnimation, false);
        yield return Tool("import_body", ImportBody, false);
        yield return Tool("set_body", SetBody, false);
    }

    private McpServerTool Tool(string name, Delegate work, bool onlyReads)
    {
        var tool = McpServerTool.Create(work, new McpServerToolCreateOptions { Name = name, ReadOnly = onlyReads, Destructive = false, OpenWorld = false });
        tool.ProtocolTool.InputSchema = Shorten(tool.ProtocolTool.InputSchema);
        return new CarefulTool(tool);
    }

    private JsonElement Shorten(JsonElement schema)
    {
        var whole = JsonNode.Parse(schema.GetRawText())!.AsObject();
        whole["additionalProperties"] = false;
        if (whole["properties"] is JsonObject properties)
        {
            if (onlyProject is not null) properties.Remove("project");
            if (signature is not null) properties.Remove("by");
            else if (properties.ContainsKey("by")) whole["required"]!.AsArray().Add("by");
            foreach (var (name, about) in properties)
            {
                about!.AsObject().Remove("default");
                WithoutNull(about.AsObject());
                if (name == "animation") about["type"] = "object";
            }
        }
        return JsonSerializer.SerializeToElement(whole);
    }

    private static void WithoutNull(JsonObject about)
    {
        if (about["type"] is JsonArray types) about["type"] = types.Select(t => t!.GetValue<string>()).First(t => t != "null");
        if (about["items"] is JsonObject items) WithoutNull(items);
    }

    [Description("The steps, the animation format, the meaning of the angles, and what makes motion look alive. Read it before changing an animation.")]
    private CallToolResult HowToAnimate() => Result([Text(Guide.ForTools)]);

    [Description("The moves of the project, or of all projects, with goals, versions and open comments.")]
    private CallToolResult ListMoves([Description("Only this project")] string? project = null) =>
        ForProjects(project, _ => true, (commands, chosen) => commands.ListMoves(Options(chosen, null)));

    [Description("Adds a move that starts from an empty pose. Only when the user wants a new move.")]
    private CallToolResult AddMove(
        string name,
        [Description("What the move should be")] string? goal = null,
        [Description("Seconds, only if the user asked for a certain length")] double? length = null,
        [Description("Body, otherwise like the last move")] string? body = null,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, (commands, chosen) => [commands.AddMove(Options(chosen, null, [name], ("goal", goal), ("length", length), ("body", body)))]);

    [Description("Which limbs a move uses and which move wins when two play at the same time. For moves that play together, such as something the arms do during a walk. Replaces what was set before.")]
    private CallToolResult SetLayer(
        string move,
        [Description("Parts it uses, each with everything that hangs on it: UpperTorso is chest, head and arms. Leave out for the whole body")] string[]? parts = null,
        [Description("Parts to leave out again, each with everything that hangs on it")] string[]? without = null,
        [Description("1 to 6, the higher one wins where both use a part. Normally 3")] int? layer = null,
        [Description("Another move that is shown underneath, for the user and in your pictures")] string? over = null,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, (commands, chosen) => [commands.SetLayer(Options(chosen, move, [], ("parts", parts), ("without", without), ("layer", layer), ("over", over)))]);

    [Description("The user's open comments with their drawings and reference pictures, and what is good and must not change. Without a project: all projects with open comments.")]
    private CallToolResult ReadComments(
        [Description("Only this project")] string? project = null,
        [Description("Only this move. Needs the project when there are several")] string? move = null,
        [Description("Also answered and closed comments")] bool all = false)
    {
        Answer Show(Commands commands, Project chosen) => commands.ShowComments(Options(chosen, move, [], ("all", all)));
        return move is null
            ? ForProjects(project, p => all || CountOpen(p) > 0, Show)
            : ForProject(project, (commands, chosen) => [Show(commands, chosen)]);
    }

    [Description("The animation of a move as key poses, to change and give to try_animation.")]
    private CallToolResult GetAnimation(
        string move,
        [Description(AboutVersion)] int? version = null,
        [Description(AboutDraft)] bool draft = false,
        [Description("Seconds. Makes the whole move slower or faster")] double? length = null,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, (commands, chosen) => [commands.ReadAnimation(Options(chosen, move, [], ("version", version), ("draft", draft), ("length", length)))]);

    [Description("Keeps your changed animation as the draft of the move and shows its mistakes and a picture. The user does not see drafts.")]
    private CallToolResult TryAnimation(
        string move,
        [Description("The whole animation in the format of how_to_animate, not only the changed poses")] JsonElement animation,
        [Description("Start of the stretch in the picture, seconds")] double? from = null,
        [Description("End of the stretch in the picture, seconds")] double? to = null,
        [Description(AboutViews)] string[]? views = null,
        [Description(AboutClose)] bool close = false,
        [Description(AboutTrail)] string[]? trail = null,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, (commands, chosen) =>
        {
            var text = animation.ValueKind == JsonValueKind.String ? animation.GetString()! : animation.GetRawText();
            var kept = commands.KeepDraft(Options(chosen, move), Animation.Parse(text, "The animation"));
            var draft = Options(chosen, move, [], ("draft", true));
            return [kept, commands.Check(draft), Picture()];

            Answer Picture()
            {
                try
                {
                    return commands.DrawSheet(Options(chosen, move, [], ("draft", true), ("from", from), ("to", to), ("views", views), ("close", close), ("trail", trail)));
                }
                catch (Mistake mistake)
                {
                    var say = new Answer();
                    say.Line($"No picture. {mistake.Message}");
                    return say;
                }
            }
        });

    [Description("A picture of a move: columns are moments, rows are angles.")]
    private CallToolResult Look(
        string move,
        [Description(AboutVersion)] int? version = null,
        [Description(AboutDraft)] bool draft = false,
        [Description(AboutComment)] int? comment = null,
        [Description(AboutTimes)] double[]? at = null,
        [Description("Seconds")] double? from = null,
        [Description("Seconds")] double? to = null,
        [Description(AboutFrames)] int? frames = null,
        [Description(AboutViews)] string[]? views = null,
        [Description(AboutClose)] bool close = false,
        [Description(AboutTrail)] string[]? trail = null,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, (commands, chosen) => [commands.DrawSheet(Options(chosen, move, [], ("version", version), ("draft", draft), ("comment", comment),
            ("at", at), ("from", from), ("to", to), ("frames", frames), ("views", views), ("close", close), ("trail", trail)))]);

    [Description("Numbers of a move: where hands, feet and blade are over time, how the body is turned, what is fastest, and its mistakes.")]
    private CallToolResult Measure(
        string move,
        [Description(AboutVersion)] int? version = null,
        [Description(AboutDraft)] bool draft = false,
        [Description("Only the moment of this comment")] int? comment = null,
        [Description(AboutTimes)] double[]? at = null,
        [Description("Seconds")] double? from = null,
        [Description("Seconds")] double? to = null,
        [Description(AboutFrames)] int? frames = null,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, (commands, chosen) =>
        [
            commands.Info(Options(chosen, move, [], ("version", version), ("draft", draft), ("comment", comment), ("at", at), ("from", from), ("to", to), ("frames", frames))),
            commands.Check(Options(chosen, move, [], ("version", version), ("draft", draft))),
        ]);

    [Description("Makes the draft the next version. The user sees it right away.")]
    private CallToolResult SaveVersion(
        string move,
        [Description("What is different, in a few words")] string changes,
        [Description("Your name and model")] string by = "",
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, (commands, chosen) => [commands.Save(Options(chosen, move, [], ("by", signature ?? by), ("changes", changes)))]);

    [Description("Answers a comment, saying what you did about it.")]
    private CallToolResult Reply(
        string move,
        [Description("Number of the comment in this move")] int comment,
        string text,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, (commands, chosen) => [commands.Reply(Options(chosen, move, [comment.ToString(CultureInfo.InvariantCulture), text]))]);

    [Description("Frames of a reference video or picture in one picture. Without a number: the list of references.")]
    private CallToolResult LookAtReference(
        [Description("Number of the reference")] int? reference = null,
        [Description(AboutTimes)] double[]? at = null,
        [Description("Seconds")] double? from = null,
        [Description("Seconds")] double? to = null,
        [Description(AboutFrames)] int? frames = null,
        [Description("Only this part: x, y, width, height, each from 0 to 1")] double[]? crop = null,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, (commands, chosen) => [reference is null
            ? commands.ListReferences(Options(chosen, null))
            : commands.DrawWall(Options(chosen, null, [], ("ref", reference), ("at", at), ("from", from), ("to", to), ("frames", frames), ("crop", crop)))]);

    [Description("Frames of a reference above the same share of a move.")]
    private CallToolResult Compare(
        string move,
        [Description("Number of the reference")] int reference,
        [Description(AboutVersion)] int? version = null,
        [Description(AboutDraft)] bool draft = false,
        [Description("Times in the reference, otherwise those the user picked")] double[]? at = null,
        [Description("Start of the stretch of the move, seconds")] double? from = null,
        [Description("End of the stretch of the move, seconds")] double? to = null,
        [Description("front, back, left, right, top or corner. Normally right")] string? view = null,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, (commands, chosen) => [commands.Compare(Options(chosen, move, [], ("ref", reference), ("version", version), ("draft", draft),
            ("at", at), ("from", from), ("to", to), ("view", view)))]);

    [Description("Writes a move, or all moves in one file, as Roblox animations. Only when the user asks for it.")]
    private CallToolResult Export(
        [Description("Otherwise all moves")] string? move = null,
        [Description(AboutVersion)] int? version = null,
        [Description("The body stays over its spot, a second file tells the game how to move it")] bool in_place = false,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, (commands, chosen) => move is null && version is not null
            ? throw new Mistake("version needs a move.")
            : [commands.Export(Options(chosen, move, [], ("version", version), ("all", move is null), ("in-place", in_place)))]);

    [Description("Adds the Roblox animations of a file as moves.")]
    private CallToolResult ImportAnimation(
        [Description("Full path of a .rbxmx or .rbxm file")] string file,
        [Description("Otherwise the name in the file. Only for a single animation")] string? name = null,
        [Description("Otherwise the body that fits")] string? body = null,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, (commands, chosen) => [commands.Import(Options(chosen, null, [file], ("name", name), ("body", body)))]);

    [Description("Adds a character, animal, machine or other body from a file, for all projects. Shows it next to a known body, and its parts.")]
    private CallToolResult ImportBody(
        [Description("Full path of a .glb with bones, or a Roblox .rbxm or .rbxmx")] string file,
        [Description("Otherwise the name of the file")] string? name = null,
        [Description(AboutHeight)] double? height = null,
        [Description(AboutTurn)] int? turn = null) =>
        Safely(() => [new Commands(Library.Load(), new ToolSpeech(false)).ImportBody(Given([file], ("name", name), ("height", height), ("turn", turn)))]);

    [Description("Shows a body, or changes its size and front. Only possible while no move with an animation uses it.")]
    private CallToolResult SetBody(
        string body,
        [Description(AboutHeight)] double? height = null,
        [Description(AboutTurn)] int? turn = null) =>
        Safely(() => [new Commands(Library.Load(), new ToolSpeech(false)).Body(Given([body], ("height", height), ("turn", turn)))]);

    private CallToolResult ForProject(string? wanted, Func<Commands, Project, IReadOnlyList<Answer>> work) => Safely(() =>
    {
        var library = Library.Load();
        var projects = Reachable(library, wanted);
        return projects.Count == 1
            ? work(new Commands(library, new ToolSpeech(onlyProject is not null)), projects[0])
            : throw new Mistake($"Which project? Give one of: {InWords(projects)}.");
    });

    private CallToolResult ForProjects(string? wanted, Func<Project, bool> matters, Func<Commands, Project, Answer> work) => Safely(() =>
    {
        var library = Library.Load();
        var projects = Reachable(library, wanted);
        var chosen = projects.Count == 1 ? projects : projects.Where(matters).ToList();
        var commands = new Commands(library, new ToolSpeech(onlyProject is not null));
        if (chosen.Count > 0) return chosen.Select(p => work(commands, p)).ToList();
        var say = new Answer();
        say.Line($"No open comments in any project: {InWords(projects)}.");
        return [say];
    });

    private IReadOnlyList<Project> Reachable(Library library, string? wanted)
    {
        if (onlyProject is not null)
        {
            var only = Project.Open(onlyProject);
            if (wanted is not null) Arguments.Pick([only], NameOf, wanted, "project here");
            return [only];
        }
        var known = library.FindProjects().Select(Project.Open).ToList();
        if (known.Count == 0) throw new Mistake("There are no projects yet. The user makes one in the window.");
        return wanted is null ? known : [Arguments.Pick(known, NameOf, wanted, "project")];
    }

    private static string InWords(IReadOnlyList<Project> projects) => string.Join(", ", projects.Select(p => $"{NameOf(p)} ({Commands.CommentCount(CountOpen(p))})"));

    private static string NameOf(Project project) => Path.GetFileName(project.Folder);

    private static int CountOpen(Project project) => project.ReadMoves().Sum(Commands.CountOpen);

    private static Arguments Options(Project project, string? move, string[]? words = null, params (string Name, object? Value)[] options)
    {
        (string, object?)[] place = [("project", project.Folder), ("move", move)];
        return Given(words ?? [], [.. place, .. options]);
    }

    private static Arguments Given(string[] words, params (string Name, object? Value)[] options)
    {
        var given = new Dictionary<string, string>();
        foreach (var (name, value) in options)
        {
            if (value is null or false) continue;
            given[name] = value switch
            {
                true => "",
                double[] numbers => string.Join(',', numbers.Select(n => n.ToString(CultureInfo.InvariantCulture))),
                string[] texts => string.Join(',', texts),
                _ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
            };
        }
        return new Arguments(given, words);
    }

    private static CallToolResult Safely(Func<IReadOnlyList<Answer>> work)
    {
        try
        {
            return Result(work().SelectMany(ToContent));
        }
        catch (Exception problem) when (problem is Mistake or ProjectProblem or IOException or UnauthorizedAccessException)
        {
            return Failure(problem.Message);
        }
        catch (Exception problem)
        {
            Console.Error.WriteLine(problem);
            return Failure($"Questi had an unexpected problem: {problem.Message}");
        }
    }

    private static IEnumerable<ContentBlock> ToContent(Answer answer)
    {
        if (answer.Text.Length > 0) yield return Text(answer.Text);
        if (answer.Picture is { } picture) yield return ImageContentBlock.FromBytes(picture.ToPng(), "image/png");
        foreach (var attachment in answer.Attachments)
        {
            yield return Text(attachment.Caption);
            yield return ImageContentBlock.FromBytes(File.ReadAllBytes(attachment.Path), "image/png");
        }
    }

    private static TextContentBlock Text(string text) => new() { Text = text.ReplaceLineEndings("\n").TrimEnd() };

    private static CallToolResult Result(IEnumerable<ContentBlock> content) => new() { Content = content.ToList() };

    internal static CallToolResult Failure(string message) => new() { Content = [Text(message)], IsError = true };
}
