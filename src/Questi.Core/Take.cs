namespace Questi.Core;

public sealed record Stretch(string Name, double From, double To);

public sealed record Take(
    string Title,
    Rig Body,
    double Length,
    float? Floor,
    IReadOnlyList<Stretch> Stretches,
    Func<double, IReadOnlyDictionary<string, Xf>> Pose)
{
    public const double FrameRate = 60;

    public IReadOnlyList<Planted> Planted { get; init; } = [];

    public Func<string, double, double> Missing { get; init; } = (_, _) => 0;

    public static Take Empty(string title, Rig body, double length)
    {
        var rest = new Dictionary<string, Xf>();
        return new Take(title, body, length, body.LowestPoint(body.Solve(rest)), [], _ => rest);
    }

    public double TypicalMoment => Stretches.Count > 0 ? (Stretches[0].From + Stretches[0].To) / 2 : Length / 2;

    public Dictionary<string, Xf> Place(double time) => Body.Solve(Pose(time));

    public IReadOnlyList<double> Times(double perSecond)
    {
        var count = Math.Max(1, (int)Math.Ceiling(Length * perSecond - 1e-6));
        return Enumerable.Range(0, count + 1).Select(i => Math.Min(i / perSecond, Length)).ToList();
    }
}
