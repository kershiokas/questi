using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Questi.Core;

public readonly record struct Range(double Low, double High)
{
    public const double Most = 180;

    public static Range Free { get; } = new(-Most, Most);

    private const double OneWayShare = 0.2;

    public bool FoldsOneWay => Math.Min(Math.Abs(Low), Math.Abs(High)) <= OneWayShare * Math.Max(Math.Abs(Low), Math.Abs(High));

    public bool IsFree => Low <= -Most && High >= Most;

    public double Beyond(double value) => Math.Max(0, Math.Max(Low - value, value - High));

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Low:0.#} to {High:0.#}");
}

public sealed record JointLimit(Range Bend, Range Side, Range Twist)
{
    public string InWords => string.Join(", ", new[] { ("bend", Bend), ("side", Side), ("twist", Twist) }.Select(a => $"{a.Item1} {(a.Item2.IsFree ? "free" : a.Item2.ToString())}"));
}

public sealed record WrittenLimit(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? Bend = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? Side = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double[]? Twist = null)
{
    public static WrittenLimit Of(JointLimit limit)
    {
        static double[]? Ends(Range range) => range.IsFree ? null : [range.Low, range.High];
        return new WrittenLimit(Ends(limit.Bend), Ends(limit.Side), Ends(limit.Twist));
    }

    public JointLimit Read(string part) => new(Ends(part, "bend", Bend), Ends(part, "side", Side), Ends(part, "twist", Twist));

    private static Range Ends(string part, string angle, double[]? ends) => ends switch
    {
        null => Range.Free,
        [var low, var high] when low >= -Range.Most && high <= Range.Most && low <= 0 && high >= 0 => new Range(low, high),
        _ => throw new ProjectProblem($"The limit of {part}, {angle}, needs two numbers from -180 to 180 with the rest pose 0 between them, such as [-10, 130]."),
    };
}

public sealed class JointLimits
{
    public static JointLimits None { get; } = new([]);

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
    };

    private readonly Dictionary<string, JointLimit> _limits;

    public JointLimits(Dictionary<string, JointLimit> limits) => _limits = limits;

    public bool IsEmpty => _limits.Count == 0;

    public JointLimit? For(string part) => _limits.GetValueOrDefault(part);

    public static IReadOnlyDictionary<string, WrittenLimit?> Parse(string text, string name)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, WrittenLimit?>>(text, Format) ?? throw new JsonException("It is empty.");
        }
        catch (JsonException problem)
        {
            throw new ProjectProblem($"{name} cannot be read. {problem.Message}");
        }
    }

    public static JointLimits Of(Rig body, IReadOnlyDictionary<string, WrittenLimit> written)
    {
        var anatomy = new Anatomy(body);
        var known = body.Joints.Select(j => j.Part).ToHashSet();
        var limits = new Dictionary<string, JointLimit>();
        foreach (var (part, limit) in written.Where(w => known.Contains(w.Key)))
        {
            var read = limit.Read(part);
            limits[part] = read;
            if (anatomy.TwinOf(part) is { } twin) limits[twin] = read;
        }
        return new JointLimits(limits);
    }

    public IReadOnlyDictionary<string, WrittenLimit> Write(Rig body) => PerPair(body).ToDictionary(p => p.Part, p => WrittenLimit.Of(p.Limit));

    public IReadOnlyList<(string Part, JointLimit Limit)> PerPair(Rig body)
    {
        var anatomy = new Anatomy(body);
        var said = new HashSet<string>();
        return body.Joints.Select(j => j.Part).Where(p => said.Add(p) && (anatomy.TwinOf(p) is not { } twin || said.Add(twin)))
            .Where(_limits.ContainsKey).Select(p => (p, _limits[p])).ToList();
    }
}

public sealed record ReadyLimits(string Name, IReadOnlyDictionary<string, WrittenLimit> Parts, bool ForOldVersions = false)
{
    public static ReadyLimits Load(string path) => ProjectFiles.Read<ReadyLimits>(path);

    public bool Fits(Rig body) => Parts.Count > 0 && Parts.Keys.All(p => body.Joints.Any(j => j.Part == p));

    public static JointLimits For(Rig body, IEnumerable<ReadyLimits> all) =>
        all.Where(r => r.Fits(body)).MaxBy(r => r.Parts.Count) is { } best ? JointLimits.Of(body, best.Parts) : JointLimits.None;
}
