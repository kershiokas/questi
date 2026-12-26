namespace Questi.Core;

public sealed record Stretch(string Name, double From, double To);

public sealed partial record Take(
    string Title,
    Rig Body,
    double Length,
    float? Floor,
    IReadOnlyList<Stretch> Stretches,
    Func<double, IReadOnlyDictionary<string, Xf>> Pose)
{
    public const double FrameRate = 60;

    public bool Loops { get; init; }

    internal Animation? Written { get; init; }

    public Layering? Layers { get; init; }

    public bool Travels { get; init; }

    public IReadOnlyDictionary<string, IReadOnlyList<double>>? WrittenMoments { get; init; }

    public IReadOnlyList<Repeat> Repeats { get; init; } = [];

    public IReadOnlyList<Planted> Planted { get; init; } = [];

    public IReadOnlyList<Reach> Reaches { get; init; } = [];

    public IReadOnlyList<Turn> Turns { get; init; } = [];

    public IReadOnlyList<FlightArc> Flights { get; init; } = [];

    public IReadOnlyList<Carried> Carried { get; init; } = [];

    public IReadOnlyList<CarryStart> CarryStarts { get; init; } = [];

    public Func<string, double, double> MissingTurn { get; init; } = (_, _) => 0;

    public Func<double, IReadOnlyList<TurnTarget>> TurnTargets { get; init; } = _ => [];

    public Func<string, double, double> Missing { get; init; } = (_, _) => 0;

    public Func<double, IReadOnlyList<ReachTarget>> Targets { get; init; } = _ => [];

    public static Take Empty(string title, Rig body, double length)
    {
        var rest = new Dictionary<string, Xf>();
        return new Take(title, body, length, body.LowestPoint(body.Solve(rest)), [], _ => rest);
    }

    public double TypicalMoment => Stretches.Count > 0 ? (Stretches[0].From + Stretches[0].To) / 2 : Length / 2;

    public IReadOnlyList<ObjectHold> ObjectHolds { get; init; } = [];

    public IReadOnlyList<ObjectTrack> ObjectTracks { get; init; } = [];

    public Dictionary<string, Xf> Place(double time)
    {
        var world = Body.Solve(Pose(time));
        foreach (var track in ObjectTracks) world[track.Object.Key] = track.At(time, limb => world[limb]);
        return world;
    }

    public IReadOnlyList<double> Times(double perSecond)
    {
        var count = Math.Max(1, (int)Math.Ceiling(Length * perSecond - 1e-6));
        return Enumerable.Range(0, count + 1).Select(i => Math.Min(i / perSecond, Length)).ToList();
    }
}
