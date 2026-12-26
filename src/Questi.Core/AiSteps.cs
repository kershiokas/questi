using System.Text.Json;

namespace Questi.Core;

public static class AiSteps
{
    public static string InWords(string tool, JsonElement? input)
    {
        var move = input?.Text("move")?.Replace('_', ' ') is { Length: > 0 } name ? $"\"{name}\"" : "a move";
        var what = input is { } given && given.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True ? $"its change of {move}" : move;
        string Number(string key) => input is { } values && values.TryGetProperty(key, out var number) && number.ValueKind == JsonValueKind.Number ? $" {number}" : "";
        return tool switch
        {
            "how_to_animate" => "Reading how to animate",
            "list_moves" => "Looking at the list of moves",
            "read_comments" => "Reading your comments",
            "get_animation" => $"Reading the animation of {move}",
            "try_animation" or "change_animation" => $"Trying a change of {move}",
            "list_poses" => "Looking at the poses",
            "look" => $"Looking at {what}",
            "measure" => $"Measuring {what}",
            "set_layer" => $"Setting the layer of {move}",
            "save_version" => $"Saving {move}" + (input?.Text("changes") is { } changes ? $": {changes}" : ""),
            "reply" => $"Answering comment{Number("comment")} of {move}",
            "look_at_reference" => $"Looking at reference{Number("reference")}",
            "compare" => $"Comparing {what} with reference{Number("reference")}",
            "add_move" => "Adding a move" + (input?.Text("name") is { } added ? $" called \"{added}\"" : ""),
            _ => tool.Replace('_', ' '),
        };
    }
}
