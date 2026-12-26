using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Questi.Core;

namespace Questi.Cli;

public static class Program
{
    private const string Help = """
        questi info                 which bodies and objects there are
        questi info --move <name>   length, stretches, and where hands, feet and blade are over time
        questi animate              how to change an animation, read this first when you are asked to
        questi draft                writes the current animation of a move to a file you can change
        questi change <file.json>   puts only what the file holds into the draft and checks it. questi animate explains it, SMALL CHANGES
        questi save                 makes the draft the new version: --by "name and model" --changes "what changed"
        questi versions             all versions of a move and what changed
        questi check                snaps, jerks, impossible bends, twisted or still limbs, sliding feet, parts going through each other
                                    --loop also looks at the seam of a move that is not marked as a loop
        questi sheet                one picture with several frames from several angles
        questi projects             projects in the projects folder. A project holds many moves
        questi moves                the moves of a project
        questi new-project "Farm"   makes a project: --goal <text> --body <name>, its main body
                                    --engine <name|custom> what it is for, sets the unit and real gravity, otherwise as in the last project
                                    --gravity <n> times real gravity, normally 1   --meters <n> the length of 1 unit, for custom
        questi new "Kick"           adds a move that starts from an empty pose
        questi layer                which limbs a move uses and which move wins: --parts UpperTorso --without Head --layer 4 --over walk, or --over walk --additive
        questi import <file>        Roblox animations from a .rbxmx or .rbxm as moves. --name <text> --body <name> --goal <text>
        questi import-body <file>   a character, animal or machine from a .glb, .rbxm or .rbxmx, with a picture of it
                                    --name <text> --height <units> --turn 90 or 180 or 270 if it faces the wrong way
        questi body [name]          the bodies, or one with its picture. --height and --turn change it while no move uses it
        questi limits <body>        how far its joints normally turn, with a picture. --file <limits.json> sets some of them:
                                    { "LeftLowerArm": { "bend": [-5, 150], "side": [-15, 15] }, "Head": null }  null takes one away
        questi poses <body>         the ready poses of its parts, such as hands, with a picture. --move X for the bodies of a move
        questi main-body <name>     the body that new moves of the project take, the one the game uses. none for no main body
        questi comments             open comments of all moves, and what is good and must not change
        questi reply 3 "text"       says what was changed for comment 3 of a move
        questi refs                 the project's references, each with one picture of its frames
        questi wall --ref 2         a new picture of frames, for a closer look at a reference
        questi wall <video>         the same for any video, GIF or pictures, without a project
        questi compare --ref 2      the reference's frames above ours
        questi export               a move as a Roblox animation, a .rbxmx file for Studio. --loop --version <n> --out <file.rbxmx>
                                    --in-place takes the travel out and writes it to a second file
                                    --merge puts a move and all moves below it into one finished animation
        questi export --all         all moves of a project in one file, one per kind of body
        questi mcp                  the same as tools for an AI program. --project <name|folder> allows only that project, --by <name> signs all versions

        For wall:
          --from <s> --to <s> --frames <count> --even --at <times> --out <file.png>
          --crop x,y,width,height   only this part of the picture, each from 0 to 1

        For compare:
          --at <times>              which reference frames, otherwise those the user picked
          --from <s> --to <s>       which stretch of ours, otherwise the whole move
          --view <name>             from where ours is seen, right if not given

        Projects:
          --project <name|folder>   not needed inside the project's folder
          --move <name>             which move of the project. Not needed when it has only one. For comments: only this move
          --joints                  for info: also where every joint is, --at 0 for the start
          --version <number>        for info, check, sheet, compare and draft: an older version, otherwise the newest
          --draft                   for info, check, sheet and compare: the draft that is not saved yet
          --fresh                   for draft and change: start over although a draft exists
          --length <s>              for draft: the whole move slower or faster, all times are changed
          --comment <number>        for info and sheet: only the moment and body part of that comment
          --all                     for comments: also the answered and closed ones
          --file <text.txt>         for reply: reads a longer answer from a file

        For new:
          --goal <text> --body <name>    the body is otherwise the one of the project's last move
          --length <s>              only if a certain length is wanted

        For most commands:
          --json                    numbers for programs

        For info and sheet:
          --at 0.1,0.15             exact times in seconds
          --frames <count>          how many frames, spread to where most happens
          --even                    spread the frames evenly instead
          --from <s> --to <s>       only this stretch

        For sheet:
          --views front,right,top   from front, back, left, right, top, corner
          --close                   zoom in on the body, objects and trails may leave the picture
          --zoom LeftHand,Ball      fill the picture with these parts, points or objects and follow them. Without --views from where they are
                                    seen well. A comment on a small part does it by itself, none turns that off
          --trail RightHand,Head    the way of these points, one dot per frame, otherwise the two ends that travel furthest. none for no trails
          --cell <pixels>           size of one frame, 256 if it fits
          --out <file.png>          where to save, otherwise in the sheets folder
        """;

    private static readonly string[] MoveOptions = ["project", "move", "version"];
    private static readonly string[] WallOptions = ["from", "to", "frames", "at", "crop", "out"];
    private static readonly string[] TimeOptions = ["at", "frames", "from", "to", "comment"];

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static async Task<int> Main(string[] args)
    {
        try
        {
            if (args is ["mcp", ..])
            {
                await ToolServer.Run(new Arguments(args.Skip(1), ["project", "by"], []));
                return 0;
            }
            Console.OutputEncoding = new UTF8Encoding(false);
            if (args.Length == 0 || args[0] is "help" or "--help" or "-h") Console.WriteLine(Help);
            else if (args[0] == "animate") Console.WriteLine(Guide.ForCommands);
            else Print(Run(args[0], args.Skip(1)));
            return 0;
        }
        catch (Exception problem) when (problem is Mistake or ProjectProblem or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(problem.Message);
            return 2;
        }
    }

    private static Answer Run(string command, IEnumerable<string> rest)
    {
        Answer With(Func<Commands, Func<Arguments, Answer>> choose, string[] withValue, string[] switches)
        {
            var args = new Arguments(rest, withValue, switches);
            return choose(new Commands(Library.Load(), new CommandSpeech()))(args);
        }

        return command switch
        {
            "info" => With(c => c.Info, [.. MoveOptions, .. TimeOptions], ["json", "even", "draft", "joints"]),
            "check" => With(c => c.Check, MoveOptions, ["json", "draft", "loop"]),
            "sheet" => With(c => c.DrawSheet, [.. MoveOptions, .. TimeOptions, "views", "cell", "out", "trail", "zoom"], ["json", "even", "close", "draft"]),
            "projects" => With(c => c.ListProjects, [], ["json"]),
            "draft" => With(c => c.StartDraft, ["project", "move", "version", "length"], ["fresh"]),
            "change" => With(c => c.ChangeFrom, ["project", "move"], ["fresh"]),
            "save" => With(c => c.Save, ["project", "move", "by", "changes"], []),
            "export" => With(c => c.Export, ["project", "move", "version", "out"], ["loop", "all", "in-place", "merge"]),
            "versions" => With(c => c.ListVersions, ["project", "move"], ["json"]),
            "moves" => With(c => c.ListMoves, ["project"], ["json"]),
            "new-project" => With(c => c.AddProject, ["goal", "body", "engine", "gravity", "meters"], []),
            "new" => With(c => c.AddMove, ["project", "goal", "length", "body"], []),
            "layer" => With(c => c.SetLayer, ["project", "move", "parts", "without", "layer", "over"], ["additive"]),
            "import" => With(c => c.Import, ["project", "name", "body", "goal"], []),
            "import-body" => With(c => c.ImportBody, ["name", "height", "turn", "beside", "out"], []),
            "body" => With(c => c.Body, ["height", "turn", "beside", "out", "project"], []),
            "limits" => With(c => c.Limits, ["file", "out"], []),
            "poses" => With(c => c.ListPoses, ["project", "move", "out"], []),
            "main-body" => With(c => c.SetMainBody, ["project"], []),
            "comments" => With(c => c.ShowComments, ["project", "move"], ["json", "all"]),
            "reply" => With(c => c.Reply, ["project", "move", "file"], []),
            "refs" => With(c => c.ListReferences, ["project"], ["json"]),
            "wall" => With(c => c.DrawWall, ["project", "ref", .. WallOptions], ["json", "even"]),
            "compare" => With(c => c.Compare, ["project", "move", "version", "ref", "at", "from", "to", "view", "out"], ["json", "draft"]),
            _ => throw new Mistake($"Unknown command \"{command}\".\n\n{Help}"),
        };
    }

    private static void Print(Answer answer)
    {
        if (answer is { Picture: { } picture, File: { } file })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            picture.SavePng(file);
        }
        if (answer.Data is not null)
        {
            Console.WriteLine(JsonSerializer.Serialize(answer.Data, Format));
            return;
        }
        if (answer.File is not null) Console.WriteLine(answer.File);
        Console.Write(answer.Text);
    }
}
