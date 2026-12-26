using System.Globalization;

namespace Questi.Core;

public sealed record Engine(string Name, string Unit, double Meters, double RealGravity, double Gravity)
{
    private const string FileName = "engines.json";
    private const double Same = 0.01;

    public double OwnGravityInTimes => Math.Abs(Gravity - RealGravity) > RealGravity * Same ? new Units(Name, Meters, Gravity).Times : 1;

    public static IReadOnlyList<Engine> ReadAll(string folder)
    {
        var path = Path.Combine(folder, FileName);
        return File.Exists(path) ? ProjectFiles.Read<List<Engine>>(path) : [];
    }
}

public sealed record Units(string? Engine, double Meters, double Gravity)
{
    public const double LeastMeters = 0.0001;
    public const double MostMeters = 1000;
    public const double LeastTimes = 0.01;
    public const double MostTimes = 100;

    private const double EarthGravity = 9.81;
    private const double Same = 0.005;

    public static SliderRange UsualMeters { get; } = new(0.001, 10);

    public static SliderRange UsualTimes { get; } = new(0.1, 10);

    public static Units Of(Engine engine) => new Units(engine.Name, engine.Meters, engine.RealGravity).Checked();

    public static Units Custom(double meters, double times = 1) => new Units(null, meters, meters > 0 ? Math.Round(EarthGravity * times / meters, 6) : 0).Checked();

    public double Times => Gravity * Meters / EarthGravity is var times && Math.Abs(times - 1) <= Same ? 1 : Math.Round(times, 4);

    public string UnitInWords(IReadOnlyList<Engine> engines) => FormattableString.Invariant($"1 {NameOfUnit(engines)} is {Meters:0.####} m");

    public string NameOfUnit(IReadOnlyList<Engine> engines) => engines.FirstOrDefault(e => e.Name == Engine)?.Unit ?? "unit";

    public string GravityInWords => FormattableString.Invariant($"{Gravity:0.###}{(Times == 1 ? ", as in reality" : $", {Times:0.##} times reality")}");

    public string InWords(IReadOnlyList<Engine> engines) => $"{Engine ?? "Custom"}, {UnitInWords(engines)}, gravity {GravityInWords}";

    public string HeightOf(Rig body) => (BodyFit.HeightOf(body) * Meters).ToString("0.0##", CultureInfo.InvariantCulture) + " m";

    internal Units Checked()
    {
        if (Meters is not (>= LeastMeters and <= MostMeters)) throw new ProjectProblem(FormattableString.Invariant($"A unit must be from {LeastMeters} to {MostMeters} meters."));
        if (Times is not (>= LeastTimes and <= MostTimes)) throw new ProjectProblem(FormattableString.Invariant($"Gravity must be from {LeastTimes} to {MostTimes}, 1 is real."));
        return this;
    }
}
