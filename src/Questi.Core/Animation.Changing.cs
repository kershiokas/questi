using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Questi.Core;

public sealed record ChangedAnimation(Animation Animation, IReadOnlyList<string> InWords);

public sealed partial record Animation
{
    private const string Removing = "remove";
    private const string MovingTo = "to";
    private const double SameTime = 5e-4;
    private const double AlmostSameTime = 0.03;

    private static readonly string[] Angle = ["bend", "side", "twist"];

    private static readonly Dictionary<string, (string Name, bool HasTime)> Lists = new(StringComparer.OrdinalIgnoreCase)
    {
        ["stretches"] = ("name", false), ["planted"] = ("part", true), ["flight"] = ("who", true), ["carried"] = ("who", true), ["reach"] = ("point", true),
        ["turn"] = ("point", true), ["objects"] = ("object", true), ["repeat"] = ("on", false),
    };

    public ChangedAnimation ChangedBy(string text, Rig body)
    {
        var anatomy = new Anatomy(body);
        var opened = Opened(body);
        var whole = ReadObject(Write(), "The animation");
        var said = new List<string>();
        try
        {
            foreach (var (key, value) in ReadObject(text, "The change").ToList())
            {
                if (key.Equals("poses", StringComparison.OrdinalIgnoreCase)) opened.ChangePoses(ListIn(whole, "poses"), Entries(value, key), anatomy, CoveredBy, said);
                else if (Lists.TryGetValue(key, out var list) && value is not null) ChangeEntries(ListIn(whole, key), Entries(value, key), key, list.Name, list.HasTime, said);
                else ChangeValue(whole, key, value, key, said);
            }
        }
        catch (Exception problem) when (problem is InvalidOperationException or FormatException or ArgumentException)
        {
            throw new ProjectProblem($"The change cannot be read. {problem.Message}");
        }
        IEnumerable<string> CoveredBy(string part, string pose)
        {
            var member = body.MemberOf(part);
            return member.Body.Poses.GetValueOrDefault(pose)?.For(member.Own(part), new Anatomy(member.Body))?.Parts.Keys.Select(p => member.Prefix + p).Where(p => p != part) ?? [];
        }

        if (said.Count == 0) throw new ProjectProblem("The change is the same as what is there already.");
        foreach (var empty in Lists.Keys.Where(k => whole[k] is JsonArray { Count: 0 }).ToList()) whole.Remove(empty);
        return new ChangedAnimation(Parse(whole.ToJsonString(), "The changed animation"), said);
    }

    public IReadOnlyList<string> SpreadFrom(Animation before, Rig body)
    {
        var anatomy = new Anatomy(body);
        var said = new List<string>();
        var (was, now) = (before.Poses.Zip(FullPoses(before.Poses, anatomy)).ToList(), Poses.Zip(FullPoses(Poses, anatomy)).ToList());
        var changed = new HashSet<string>();
        foreach (var (pose, parts) in now)
        {
            var old = was.FirstOrDefault(w => Math.Abs(w.First.At - pose.At) < SameTime);
            var different = parts.Keys.Union(old.Second?.Keys ?? Enumerable.Empty<string>()).Where(p => !IsSame(parts.GetValueOrDefault(p), old.Second?.GetValueOrDefault(p))).ToList();
            changed.UnionWith(different);
            var copied = different.Where(p => old.First is not null && pose.Like == old.First.Like && pose.Mirror == old.First.Mirror && IsSame(pose.Parts?.GetValueOrDefault(p), old.First.Parts?.GetValueOrDefault(p))).ToList();
            if (copied.Count > 0) said.Add($"The pose at {Number(pose.At)} changed as well, it is like \"{pose.Like}\": {string.Join(", ", copied)}.");
        }
        foreach (var (repeat, follower) in Repeats.Zip(Followers(anatomy)))
            if (follower.Parts.Where(p => changed.Contains(p.Key)).Select(p => p.Value).ToList() is { Count: > 0 } parts)
                said.Add($"{string.Join(", ", parts)} changed as well, {repeat.On} repeats {repeat.Limb}.");
        return said;
    }

    private static bool IsSame(PartPose? one, PartPose? other) => one is null || other is null ? one is null && other is null
        : one.Pose == other.Pose && one.Amount == other.Amount && one.Bend == other.Bend && one.Side == other.Side && one.Twist == other.Twist && (one.Move ?? [0, 0, 0]).SequenceEqual(other.Move ?? [0, 0, 0]);

    private void ChangePoses(JsonArray poses, IEnumerable<JsonObject> changes, Anatomy anatomy, Func<string, string, IEnumerable<string>> coveredBy, List<string> said)
    {
        var tracks = Tracks(anatomy);
        foreach (var change in changes)
        {
            var name = change["name"]?.GetValue<string>();
            var time = change["at"]?.GetValue<double>();
            var pose = time is { } at ? poses.OfType<JsonObject>().FirstOrDefault(p => Math.Abs(TimeOf(p, "at") - at) < SameTime)
                : poses.OfType<JsonObject>().FirstOrDefault(p => p["name"]?.GetValue<string>() == (name ?? throw new ProjectProblem("Every pose of a change needs \"at\", or the \"name\" of a pose.")))
                    ?? throw new ProjectProblem($"No pose is called \"{name}\". For a new one add \"at\".");
            var (removes, moves) = (IsRemoved(change), change.ContainsKey(MovingTo));
            if (pose is null && (removes || moves)) throw new ProjectProblem($"There is no pose at {Number(time!.Value)}. There are poses at {string.Join(", ", poses.Select(p => Number(TimeOf(p!, "at"))))}.");
            if (removes)
            {
                said.Add($"pose at {Number(TimeOf(pose!, "at"))} removed");
                poses.Remove(pose);
                continue;
            }
            var isNew = pose is null;
            if (isNew)
            {
                var near = poses.Select(p => TimeOf(p!, "at")).Where(t => Math.Abs(t - time!.Value) < AlmostSameTime).ToList();
                said.Add($"pose at {Number(time!.Value)} added{(near.Count > 0 ? $", very close to the one at {string.Join(" and ", near.Select(Number))}" : "")}");
                Insert(poses, pose = NewObject("at", time.Value), "at");
            }
            var here = TimeOf(pose!, "at");
            foreach (var (key, value) in change.ToList())
            {
                if (key.ToLowerInvariant() is "at" or MovingTo or Removing or "parts") continue;
                if (!isNew) ChangeValue(pose!, key, value, $"{Number(here)} s, {key}", said);
                else if (value is not null) pose![key] = value.DeepClone();
            }
            if (change["parts"] is { } parts) ChangeParts(pose!, parts.AsObject(), Standing(pose!, tracks, anatomy, change.ContainsKey("like") || change.ContainsKey("mirror")), coveredBy, said);
            else if (change.ContainsKey("parts")) throw new ProjectProblem("\"parts\" cannot be null, name the parts to take away.");
            if (!moves) continue;
            var there = change[MovingTo]!.GetValue<double>();
            pose!["at"] = there;
            poses.Remove(pose);
            Insert(poses, pose, "at");
            said.Add($"pose at {Number(here)} moved to {Number(there)}");
        }
    }

    private Func<string, PartPose?> Standing(JsonObject pose, Dictionary<string, Track> tracks, Anatomy anatomy, bool copiesAnew)
    {
        if (copiesAnew && pose["like"]?.GetValue<string>() is { } like && Poses.Zip(FullPoses(Poses, anatomy)).FirstOrDefault(p => p.First.Name == like) is { Second: { } known })
        {
            var copied = FullPoses([new KeyPose(0, like, Parts: known), new KeyPose(1, Like: like, Mirror: pose["mirror"]?.GetValue<bool>() == true)], anatomy)[1];
            return copied.GetValueOrDefault;
        }
        var time = TimeOf(pose, "at");
        return part =>
        {
            if (!tracks.TryGetValue(part, out var track)) return null;
            var v = track.At(time);
            var move = v[3..].Select(x => Math.Round(x, 4) + 0.0).ToArray();
            return new PartPose(Math.Round(v[0], 2) + 0.0, Math.Round(v[1], 2) + 0.0, Math.Round(v[2], 2) + 0.0, move.Any(m => m != 0) ? move : null);
        };
    }

    private static void ChangeParts(JsonObject pose, JsonObject changes, Func<string, PartPose?> standing, Func<string, string, IEnumerable<string>> coveredBy, List<string> said)
    {
        var where = $"{Number(TimeOf(pose, "at"))} s, ";
        if (pose["parts"] is not JsonObject parts) pose["parts"] = parts = new JsonObject(IgnoringCase);
        foreach (var (part, value) in changes.ToList())
        {
            if (value is null)
            {
                if (!parts.Remove(part)) throw new ProjectProblem($"The pose at {Number(TimeOf(pose, "at"))} does not write {part}, so it cannot be taken away.");
                said.Add($"{where}{part} removed");
                continue;
            }
            if (value is JsonObject && value["pose"] is { } named)
            {
                var covered = coveredBy(part, named.GetValue<string>()).Where(p => !changes.ContainsKey(p) && parts.Remove(p)).ToList();
                if (covered.Count > 0) said.Add($"{where}{part}: \"{named.GetValue<string>()}\" replaces {string.Join(", ", covered)}");
            }
            var isWritten = parts[part] is JsonObject;
            if (parts[part] is not JsonObject written) parts[part] = written = standing(part) is { } now ? ReadObject(JsonSerializer.Serialize(now, Format), part) : new JsonObject(IgnoringCase);
            var different = new List<string>();
            foreach (var (key, wanted) in value.AsObject().ToList())
            {
                var old = InWords(written, key);
                if (wanted is null) written.Remove(key);
                else written[key] = wanted.DeepClone();
                if (InWords(written, key) is var fresh && fresh != old) different.Add($"{key} {old} to {fresh}");
            }
            if (different.Count > 0 || !isWritten) said.Add($"{where}{part}: {(different.Count > 0 ? string.Join(", ", different) : "written as it stands there")}");
        }
        if (parts.Count == 0) pose.Remove("parts");
    }

    private static string InWords(JsonObject pose, string key) => pose[key] is { } value ? value is JsonValue ? value.GetValueKind() == JsonValueKind.Number ? Number(value.GetValue<double>()) : value.ToJsonString() : value.ToJsonString()
        : Angle.Contains(key, StringComparer.OrdinalIgnoreCase) ? "0" : "none";

    private static void ChangeEntries(JsonArray list, IEnumerable<JsonObject> changes, string what, string name, bool hasTime, List<string> said)
    {
        string NameOf(JsonNode entry) => entry[name]?.GetValue<string>() ?? "";
        foreach (var change in changes)
        {
            var wanted = NameOf(change);
            if (wanted.Length == 0 && name != "who") throw new ProjectProblem($"Every entry of \"{what}\" needs \"{name}\".");
            var from = hasTime && change["from"] is { } start ? start.GetValue<double>() : (double?)null;
            var known = list.OfType<JsonObject>().Where(e => NameOf(e).Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
            var meant = from is { } time ? known.Where(e => Math.Abs(TimeOf(e, "from") - time) < SameTime).ToList() : known;
            var title = $"{what}{(wanted.Length > 0 ? $", {wanted}" : "")}";
            if (meant.Count > 1) throw new ProjectProblem($"\"{what}\" has several entries for {(wanted.Length > 0 ? wanted : "the first character")}. Add \"from\": {string.Join(" or ", known.Select(e => Number(TimeOf(e, "from"))))}.");
            var entry = meant.FirstOrDefault();
            if (entry is not null && hasTime) title += $" from {Number(TimeOf(entry, "from"))}";
            if (IsRemoved(change))
            {
                if (entry is null) throw new ProjectProblem($"There is no such entry to remove: {title}{(known.Count > 0 ? $". It begins at {string.Join(", ", known.Select(e => Number(TimeOf(e, "from"))))}" : "")}.");
                list.Remove(entry);
                said.Add($"{title} removed");
            }
            else if (entry is null)
            {
                entry = new JsonObject(change.Where(c => c.Value is not null).Select(c => KeyValuePair.Create(c.Key, (JsonNode?)c.Value!.DeepClone())), IgnoringCase);
                if (hasTime && from is not null) Insert(list, entry, "from");
                else list.Add(entry);
                said.Add($"{title}{(from is { } begins ? $" from {Number(begins)}" : "")} added");
            }
            else
                foreach (var (key, value) in change.ToList())
                    if (!key.Equals(name, StringComparison.OrdinalIgnoreCase)) ChangeValue(entry, key, value, $"{title}: {key}", said);
        }
    }

    private static void ChangeValue(JsonObject on, string key, JsonNode? value, string title, List<string> said)
    {
        if (value is JsonObject inside && on[key] is JsonObject known)
        {
            foreach (var (name, one) in inside.ToList()) ChangeValue(known, name, one, $"{title} {name}", said);
            return;
        }
        var old = on[key];
        if (value is null)
        {
            if (on.Remove(key)) said.Add($"{title} removed");
        }
        else if (!JsonNode.DeepEquals(old, value))
        {
            var before = old?.ToJsonString(Format);
            on[key] = value.DeepClone();
            said.Add($"{title} {(before is null ? "" : $"{before} to ")}{value.ToJsonString(Format)}");
        }
    }

    private static bool IsRemoved(JsonObject change) => change[Removing]?.GetValue<bool>() == true;

    private static double TimeOf(JsonNode entry, string key) => entry[key]?.GetValue<double>() ?? 0;

    private static JsonNodeOptions IgnoringCase => new() { PropertyNameCaseInsensitive = true };

    private static JsonObject NewObject(string key, double value) => new(IgnoringCase) { [key] = value };

    private static void Insert(JsonArray list, JsonObject entry, string time)
    {
        var place = 0;
        while (place < list.Count && TimeOf(list[place]!, time) <= TimeOf(entry, time)) place++;
        list.Insert(place, entry);
    }

    private static JsonArray ListIn(JsonObject whole, string key)
    {
        if (whole[key] is not JsonArray list) whole[key] = list = new JsonArray(IgnoringCase);
        return list;
    }

    private static IEnumerable<JsonObject> Entries(JsonNode? value, string key) =>
        (value as JsonArray)?.Select(e => e as JsonObject ?? throw new ProjectProblem($"Every entry of \"{key}\" must be in {{ }}.")).ToList() ?? throw new ProjectProblem($"\"{key}\" must be a list in [ ].");

    private static JsonObject ReadObject(string text, string name)
    {
        try
        {
            return JsonNode.Parse(text, IgnoringCase, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject
                ?? throw new JsonException("It must be one object in { }.");
        }
        catch (JsonException problem)
        {
            throw new ProjectProblem($"{name} cannot be read. {problem.Message}");
        }
    }
}
