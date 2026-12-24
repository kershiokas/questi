using System.Numerics;
using System.Text.Json.Serialization;

namespace Questi.Core;

public sealed record Member(string Name, Rig Body, Xf Place)
{
    public string Prefix => Name.Length == 0 ? "" : $"{Name} ";

    public string Root => Prefix + Body.Root;

    public string Own(string part) => Prefix.Length > 0 && part.StartsWith(Prefix, StringComparison.Ordinal) ? part[Prefix.Length..] : part;
}

public sealed record Character(int Id, string Name, string Body, double[] Place, double Turn)
{
    [JsonIgnore]
    public string InWords => $"{Name}, {Body}";

    public static double TurnOf(Xf place)
    {
        var front = place.Turn(-Vector3.UnitZ);
        return Math.Round(Math.Atan2(-front.X, -front.Z) * 180 / Math.PI, 1) is var turn && turn <= -180 ? 180 : turn + 0.0;
    }

    public Character At(Xf place)
    {
        return this with
        {
            Place = [Math.Round(place.Position.X, 3) + 0.0, Math.Round(-place.Position.Z, 3) + 0.0],
            Turn = TurnOf(place),
        };
    }

    public Xf Stands(float height) => Place is [var right, var forward]
        ? new Xf(new Vector3((float)right, height, (float)-forward), Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)(Turn * Math.PI / 180)))
        : throw new ProjectProblem($"The place of {Name} cannot be read.");
}

public sealed record Characters(int NextId, IReadOnlyList<Character> Others)
{
    private const float ShareApart = 0.6f;

    public static Characters None { get; } = new(1, []);

    public Characters Add(string name, Rig first, Rig body)
    {
        var added = new Character(NextId, name.Trim(), body.Name, [0, 0], 0);
        var all = new Characters(NextId + 1, [.. Others, added]);
        return all.Change(all.ToStart(added, first, body));
    }

    public Character ToStart(Character character, Rig first, Rig body)
    {
        var apart = (first.Size + body.Size) / 2 * ShareApart;
        return character with { Place = [0, Math.Round(apart * (Others.TakeWhile(c => c.Id != character.Id).Count() + 1), 2)], Turn = 180 };
    }

    public Characters Change(Character changed) => this with { Others = Others.Select(c => c.Id == changed.Id ? changed : c).ToList() };

    public Characters Remove(int id) => this with { Others = Others.Where(c => c.Id != id).ToList() };

    public Rig With(Rig first, Func<string, Rig> find)
    {
        if (Others.Count == 0) return first;
        FindProblems(first, find);
        var ground = LowestOf(first);
        return Rig.Together(first, Others.Select(c => find(c.Body) is var body ? new Member(c.Name, body, c.Stands(ground - LowestOf(body))) : null!).ToList());
    }

    private void FindProblems(Rig first, Func<string, Rig> find)
    {
        foreach (var character in Others)
        {
            if (!character.Name.Any(char.IsLetterOrDigit)) throw new ProjectProblem("The character needs a name with at least one letter or number.");
            if (Others.Count(c => c.Name.Equals(character.Name, StringComparison.OrdinalIgnoreCase)) > 1) throw new ProjectProblem($"There is already a character called \"{character.Name}\".");
            var parts = Others.Select(c => find(c.Body)).Prepend(first).SelectMany(b => b.Joints.Select(j => j.Part).Append(b.Root));
            if (parts.FirstOrDefault(p => $"{p} ".StartsWith($"{character.Name} ", StringComparison.OrdinalIgnoreCase)) is { } part)
                throw new ProjectProblem($"\"{character.Name}\" is too close to the part {part}. Choose another name.");
        }
    }

    private static float LowestOf(Rig body) => body.Parts.Count == 0 ? 0 : body.LowestPoint(body.Solve(new Dictionary<string, Xf>()));
}
