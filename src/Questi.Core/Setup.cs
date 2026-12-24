using System.Numerics;
using System.Text.Json.Serialization;

namespace Questi.Core;

public sealed record NamedPoint(string Name, string Part, float[] Place, float[] Turn, bool BothSides = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Grip = false)
{
    [JsonIgnore]
    public Xf Offset => Place is [var x, var y, var z] && Turn is [var a, var b, var c, var d] && new Quaternion(a, b, c, d) is var turn && turn.LengthSquared() > 1e-6f
        ? new Xf(new Vector3(x, y, z), Quaternion.Normalize(turn))
        : throw new ProjectProblem($"The place of the point {Name} cannot be read.");

    public NamedPoint At(Xf offset)
    {
        static float Short(float number) => MathF.Round(number, 5);
        var (p, r) = (offset.Position, offset.Rotation);
        return this with { Place = [Short(p.X), Short(p.Y), Short(p.Z)], Turn = [Short(r.X), Short(r.Y), Short(r.Z), Short(r.W)] };
    }

    public static NamedPoint New(string name, string part, Xf offset, bool bothSides) => new NamedPoint(name, part, [], [], bothSides).At(offset);
}

public sealed record Setup(IReadOnlyDictionary<string, string> Limbs, IReadOnlyList<NamedPoint> Points)
{
    public const string Ending = ".setup";

    public static Setup None { get; } = new(new Dictionary<string, string>(), []);

    public static string PathFor(string file) => Path.ChangeExtension(file, Ending);

    public static Setup Read(string file) => File.Exists(PathFor(file)) ? ProjectFiles.Read<Setup>(PathFor(file)) : None;

    public Setup Named(IEnumerable<string> limbs, string name)
    {
        var all = new Dictionary<string, string>(Limbs);
        foreach (var limb in limbs)
            if (string.IsNullOrWhiteSpace(name)) all.Remove(limb);
            else all[limb] = name;
        return this with { Limbs = all };
    }

    public Setup Change(int index, NamedPoint point) => this with { Points = Points.Select((p, i) => i == index ? point : p).ToList() };

    public Setup Remove(int index) => this with { Points = Points.Where((_, i) => i != index).ToList() };

    public Setup Trimmed() => new(Limbs.ToDictionary(l => l.Key, l => l.Value.Trim()), Points.Select(p => p with { Name = p.Name.Trim() }).ToList());

    public void Write(string file)
    {
        Read(file);
        if (Limbs.Count == 0 && Points.Count == 0) File.Delete(PathFor(file));
        else ProjectFiles.Write(PathFor(file), this);
    }

    internal Setup Only(IReadOnlyCollection<string> parts) => new(
        Limbs.Where(l => parts.Contains(l.Key)).ToDictionary(), Points.Where(p => parts.Contains(p.Part)).ToList());
}

public sealed record BodyPoint(string Name, string Part, Xf Offset)
{
    public int? Object { get; init; }

    public string? Holder { get; init; }

    public bool Grips { get; init; }
}
