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
    private const string AboutProject = "Only needed when several projects have such a move, or for a new one";
    private const string AboutVersion = "An older version, otherwise the newest";
    private const string AboutDraft = "The draft instead of a saved version";
    private const string AboutTimes = "Exact times in seconds";
    private const string AboutViews = "From front, back, left, right, top, corner. Normally front, right, top";
    private const string AboutClose = "Only the whole body, objects and trails may leave the picture";
    private const string AboutZoom = "Fills the picture with these parts, named points or objects and follows them, for hands, feet, faces, grips. Leave views out to see them from their clear sides. A comment on a small part does it by itself, [\"none\"] turns that off";
    private const string AboutTrail = "Points whose way is shown as one dot per frame, at most 4: parts, named points or \"object on RightHand\". Normally the two ends that travel furthest, [\"none\"] for no trails";
    private const string AboutHeight = "Height in units, otherwise as in the file. A Roblox person is 5 high, Blender files are often in metres";
    private const string AboutTurn = "0, 90, 180 or 270 degrees from the file, if it faces the wrong way";
    private const string AboutFrames = "How many frames, spread to where most happens";
    private const string AboutComment = "Only the moment and body part of this comment. For a drawing or reference: that picture with the wanted version";

    public IEnumerable<McpServerTool> All()
    {
        yield return Tool("how_to_animate", HowToAnimate, true);
        yield return Tool("list_moves", ListMoves, true);
        yield return Tool("list_bodies", ListBodies, true);
        yield return Tool("add_move", AddMove, false);
        yield return Tool("set_layer", SetLayer, false);
        yield return Tool("read_comments", ReadComments, true);
        yield return Tool("get_animation", GetAnimation, true);
        yield return Tool("change_animation", ChangeAnimation, false);
        yield return Tool("try_animation", TryAnimation, false);
        yield return Tool("look", Look, true);
        yield return Tool("list_poses", ListPoses, true);
        yield return Tool("measure", Measure, true);
        yield return Tool("save_version", SaveVersion, false);
        yield return Tool("reply", Reply, false);
        yield return Tool("look_at_reference", LookAtReference, true);
        yield return Tool("compare", Compare, true);
        yield return Tool("export", Export, false);
        if (onlyProject is not null) yield break;
        yield return Tool("add_project", AddProject, false);
        yield return Tool("import_animation", ImportAnimation, false);
        yield return Tool("import_body", ImportBody, false);
        yield return Tool("set_body", SetBody, false);
        yield return Tool("set_limits", SetLimits, false);
        yield return Tool("set_main_body", SetMainBody, false);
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
                if (name is "animation" or "limits" or "change") about["type"] = "object";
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

    [Description("All bodies with a picture, their size, and which fit Roblox characters. Look here before choosing one.")]
    private CallToolResult ListBodies([Description(AboutProject)] string? project = null) => Safely(() =>
    {
        var library = Library.Load();
        var known = Reachable(library, project, true);
        var given = known.Count == 1 ? [("project", (object?)known[0].Folder)] : Array.Empty<(string, object?)>();
        return [new Commands(library, new ToolSpeech(onlyProject is not null)).ListBodies(Given([], given))];
    });

    [Description("Makes a new, empty project in Questi's projects folder. Only when the user wants a new one.")]
    private CallToolResult AddProject(
        string name,
        [Description("What the moves in it are for")] string? goal = null,
        [Description("Its main body, see list_bodies")] string? body = null,
        [Description("The engine or program it is for, or custom. Sets the unit and the gravity. Otherwise that of the last project")] string? engine = null,
        [Description("Times real gravity, normally 1")] double? gravity = null,
        [Description("Only for custom: the length of 1 unit in meters")] double? meters = null) =>
        Safely(() => [new Commands(Library.Load(), new ToolSpeech(false)).AddProject(Given([name], ("goal", goal), ("body", body), ("engine", engine), ("gravity", gravity), ("meters", meters)))]);

    [Description("Adds a move that starts from an empty pose. Only when the user wants a new move.")]
    private CallToolResult AddMove(
        string name,
        [Description("What the move should be")] string? goal = null,
        [Description("Seconds, only if the user asked for a certain length")] double? length = null,
        [Description("Otherwise the main body of the project, or that of its last move. See list_bodies")] string? body = null,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, (commands, chosen) => [commands.AddMove(Options(chosen, null, [name], ("goal", goal), ("length", length), ("body", body)))]);

    [Description("For moves that play together, such as something the arms do during a walk, and for variants of a move: which limbs it uses, which one wins, what is below. Replaces what was set before.")]
    private CallToolResult SetLayer(
        string move,
        [Description("Parts it uses, with all that hangs on them: UpperTorso is chest, head and arms. Otherwise the whole body")] string[]? parts = null,
        [Description("Parts to leave out again, with all that hangs on them")] string[]? without = null,
        [Description("1 to 6, the higher one wins where both use a part. Normally 3")] int? layer = null,
        [Description("The move below, also shown in your pictures")] string? over = null,
        [Description("A variant: it holds only differences to \"over\"")] bool additive = false,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, move, (commands, chosen) => [commands.SetLayer(Options(chosen, move, [], ("parts", parts), ("without", without), ("layer", layer), ("over", over), ("additive", additive)))]);

    [Description("The user's open comments with their drawings and reference pictures, and what is good and must not change. Without a project: all projects with open comments.")]
    private CallToolResult ReadComments(
        [Description("Only this project")] string? project = null,
        [Description("Only this move")] string? move = null,
        [Description("Also answered and closed comments")] bool all = false)
    {
        Answer Show(Commands commands, Project chosen) => commands.ShowComments(Options(chosen, move, [], ("all", all)));
        return move is null
            ? ForProjects(project, p => all || CountOpen(p) > 0, Show)
            : ForProject(project, move, (commands, chosen) => [Show(commands, chosen)]);
    }

    [Description("The animation of a move as key poses, to read before you change it.")]
    private CallToolResult GetAnimation(
        string move,
        [Description(AboutVersion)] int? version = null,
        [Description(AboutDraft)] bool draft = false,
        [Description("Seconds. Makes the whole move slower or faster")] double? length = null,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, move, (commands, chosen) => [commands.ReadAnimation(Options(chosen, move, [], ("version", version), ("draft", draft), ("length", length)))]);

    [Description("Keeps a whole animation as the draft of the move and shows its mistakes and a picture. For new moves and when most of it changes, otherwise take change_animation. The user does not see drafts.")]
    private CallToolResult TryAnimation(
        string move,
        [Description("The whole animation in the format of how_to_animate")] JsonElement animation,
        [Description("Start of the stretch in the picture, seconds")] double? from = null,
        [Description("End of the stretch in the picture, seconds")] double? to = null,
        [Description(AboutViews)] string[]? views = null,
        [Description(AboutClose)] bool close = false,
        [Description(AboutZoom)] string[]? zoom = null,
        [Description(AboutTrail)] string[]? trail = null,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, move, (commands, chosen) =>
        {
            var text = animation.ValueKind == JsonValueKind.String ? animation.GetString()! : animation.GetRawText();
            var kept = commands.KeepDraft(Options(chosen, move), Animation.Parse(text, "The animation"));
            return [kept, .. ShowDraft(commands, chosen, move, from, to, views, close, zoom, trail)];
        });

    [Description("Changes only what you give and leaves the rest as it is. For comments and other small changes. Goes on with the draft, otherwise with the newest version. Shows what changed, the mistakes and a picture.")]
    private CallToolResult ChangeAnimation(
        string move,
        [Description("Only what changes, in the format of how_to_animate, see SMALL CHANGES there. { \"poses\": [ { \"at\": 0.3, \"parts\": { \"Head\": { \"twist\": 20 } } } ] } turns only that part, only there, only its twist")] JsonElement change,
        [Description("Leave the draft and start from the newest version")] bool fresh = false,
        [Description("Start of the stretch in the picture, seconds")] double? from = null,
        [Description("End of the stretch in the picture, seconds")] double? to = null,
        [Description(AboutViews)] string[]? views = null,
        [Description(AboutClose)] bool close = false,
        [Description(AboutZoom)] string[]? zoom = null,
        [Description(AboutTrail)] string[]? trail = null,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, move, (commands, chosen) =>
        [
            commands.Change(Options(chosen, move, [], ("fresh", fresh)), change.ValueKind == JsonValueKind.String ? change.GetString()! : change.GetRawText()),
            .. ShowDraft(commands, chosen, move, from, to, views, close, zoom, trail),
        ]);

    private static IEnumerable<Answer> ShowDraft(Commands commands, Project chosen, string move, double? from, double? to, string[]? views, bool close, string[]? zoom, string[]? trail)
    {
        yield return commands.Check(Options(chosen, move, [], ("draft", true)));
        yield return Picture();

        Answer Picture()
        {
            try
            {
                return commands.DrawSheet(Options(chosen, move, [], ("draft", true), ("from", from), ("to", to), ("views", views), ("close", close), ("zoom", zoom), ("trail", trail)));
            }
            catch (Mistake mistake)
            {
                var say = new Answer();
                say.Line($"No picture. {mistake.Message}");
                return say;
            }
        }
    }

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
        [Description(AboutZoom)] string[]? zoom = null,
        [Description(AboutTrail)] string[]? trail = null,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, move, (commands, chosen) => [commands.DrawSheet(Options(chosen, move, [], ("version", version), ("draft", draft), ("comment", comment),
            ("at", at), ("from", from), ("to", to), ("frames", frames), ("views", views), ("close", close), ("zoom", zoom), ("trail", trail)))]);

    [Description("Ready poses for parts of the body, such as a fist, with a picture of each. get_animation names them.")]
    private CallToolResult ListPoses(string move, [Description(AboutProject)] string? project = null) =>
        ForProject(project, move, (commands, chosen) => [commands.ListPoses(Options(chosen, move))]);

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
        [Description("Also where every joint is. With at [0] on an empty move: the body at rest")] bool joints = false,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, move, (commands, chosen) =>
        [
            commands.Info(Options(chosen, move, [], ("version", version), ("draft", draft), ("comment", comment), ("at", at), ("from", from), ("to", to), ("frames", frames), ("joints", joints))),
            commands.Check(Options(chosen, move, [], ("version", version), ("draft", draft))),
        ]);

    [Description("Makes the draft the next version. The user sees it right away.")]
    private CallToolResult SaveVersion(
        string move,
        [Description("What is different, in a few words")] string changes,
        [Description("Your name and model")] string by = "",
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, move, (commands, chosen) => [commands.Save(Options(chosen, move, [], ("by", signature ?? by), ("changes", changes)))]);

    [Description("Answers a comment, saying what you did about it.")]
    private CallToolResult Reply(
        string move,
        [Description("Number of the comment in this move")] int comment,
        string text,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, move, (commands, chosen) => [commands.Reply(Options(chosen, move, [comment.ToString(CultureInfo.InvariantCulture), text]))]);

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
        ForProject(project, move, (commands, chosen) => [commands.Compare(Options(chosen, move, [], ("ref", reference), ("version", version), ("draft", draft),
            ("at", at), ("from", from), ("to", to), ("view", view)))]);

    [Description("Writes a move, or all moves in one file, as Roblox animations. Only when the user asks for it.")]
    private CallToolResult Export(
        [Description("Otherwise all moves")] string? move = null,
        [Description(AboutVersion)] int? version = null,
        [Description("The body stays over its spot, a second file has the way. For loops that travel")] bool in_place = false,
        [Description("Finished together with the moves below")] bool merge = false,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, move, (commands, chosen) => move is null && version is not null
            ? throw new Mistake("version needs a move.")
            : [commands.Export(Options(chosen, move, [], ("version", version), ("all", move is null), ("in-place", in_place), ("merge", merge)))]);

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

    [Description("How far the joints of a body normally turn, so that the check finds impossible bends and limbs fold the right way. Shows each end in a picture. Look at the body first, then set every joint you are sure about.")]
    private CallToolResult SetLimits(
        string body,
        [Description("{ \"LeftLowerArm\": { \"bend\": [-5, 150], \"side\": [-15, 15], \"twist\": [-90, 90] } } in degrees, angles as in how_to_animate, 0 is the rest pose. One of a pair is enough. An angle left out is free, null takes the limit of a joint away. Without this, only shows them")] JsonElement? limits = null) =>
        Safely(() => [new Commands(Library.Load(), new ToolSpeech(false)).LimitJoints(Given([body]), limits is not { } given ? null
            : JointLimits.Parse(given.ValueKind == JsonValueKind.String ? given.GetString()! : given.GetRawText(), "\"limits\""))]);

    [Description("Sets the body that new moves of a project take: the one the game uses. Existing moves keep theirs.")]
    private CallToolResult SetMainBody(
        [Description("Name from list_bodies, or none")] string body,
        [Description(AboutProject)] string? project = null) =>
        ForProject(project, (commands, chosen) => [commands.SetMainBody(Options(chosen, null, [body]))]);

    private CallToolResult ForProject(string? wanted, Func<Commands, Project, IReadOnlyList<Answer>> work) => ForProject(wanted, null, work);

    private CallToolResult ForProject(string? wanted, string? move, Func<Commands, Project, IReadOnlyList<Answer>> work) => Safely(() =>
    {
        var library = Library.Load();
        var projects = Reachable(library, wanted);
        if (projects.Count > 1 && move is not null && Commands.ProjectWith(move, projects) is { } only) projects = [only];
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

    private IReadOnlyList<Project> Reachable(Library library, string? wanted, bool mayBeNone = false)
    {
        if (onlyProject is not null)
        {
            var only = Project.Open(onlyProject);
            if (wanted is not null) Arguments.Pick([only], NameOf, wanted, "project here");
            return [only];
        }
        var known = library.FindProjects().Select(Project.Open).ToList();
        if (known.Count == 0 && mayBeNone && wanted is null) return known;
        if (known.Count == 0) throw new Mistake(onlyProject is null ? "There are no projects yet. Make one with add_project." : "There are no projects yet.");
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
