using System.Globalization;
using System.Numerics;

namespace Questi.Core;

public sealed record Flight(double From, double To, double? Height = null, string? Who = null)
{
    public Flight Moved(Func<double, double> moved, double gravity)
    {
        var (from, to) = (moved(From), moved(To));
        return Height is not null || Math.Abs(to - from - (To - From)) < 1e-6 ? this with { From = from, To = to }
            : new Flight(from, to, Math.Round(FlightArc.HeightOf(gravity, To - From), 3), Who);
    }
}

public sealed record HeldEnd(string InWords, double From, double To, string Who = "");

public sealed record FlightArc(double From, double To, Vector3 Start, Vector3 End, double Gravity, string Who = "")
{
    public double Height => HeightOf(Gravity, Seconds);

    public double TakeOffSpeed => Gravity * Seconds / 2 + (End.Y - Start.Y) / Seconds;

    public double LandingSpeed => Gravity * Seconds / 2 - (End.Y - Start.Y) / Seconds;

    private double Seconds => To - From;

    public Vector3 At(double time)
    {
        var passed = Math.Clamp(time - From, 0, Seconds);
        return Vector3.Lerp(Start, End, (float)(passed / Seconds)) + Vector3.UnitY * (float)(Gravity / 2 * passed * (Seconds - passed));
    }

    public Vector3 SpeedAt(double time) => (End - Start) / (float)Seconds + Vector3.UnitY * (float)(Gravity / 2 * (Seconds - 2 * Math.Clamp(time - From, 0, Seconds)));

    public static double HeightOf(double gravity, double seconds) => gravity * seconds * seconds / 8;
}

public sealed class Flights
{
    public const double Shortest = 0.05;
    public const double Highest = 1000;

    private readonly Rig _body;
    private readonly Func<double, Dictionary<string, Xf>> _raw;

    public Flights(Rig body, IReadOnlyList<Flight> flights, Func<double, Dictionary<string, Xf>> raw)
    {
        (_body, _raw) = (body, raw);
        Arcs = flights.OrderBy(f => f.From).Select(f => new FlightArc(f.From, f.To, MiddleAt(f.From, f.Who ?? ""), MiddleAt(f.To, f.Who ?? ""),
            f.Height is { } height ? 8 * height / ((f.To - f.From) * (f.To - f.From)) : body.Gravity, f.Who ?? "")).ToList();
    }

    public IReadOnlyList<FlightArc> Arcs { get; }

    public Dictionary<string, Xf> Pose(double time)
    {
        var pose = _raw(time);
        foreach (var arc in Arcs.Where(a => time > a.From && time < a.To)) pose = _body.Shifted(pose, arc.At(time) - _body.MiddleOfWeight(_body.Solve(pose), arc.Who), arc.Who);
        return pose;
    }

    public static IEnumerable<string> FindProblems(Rig body, double length, IReadOnlyList<Flight> flights, IReadOnlyList<HeldEnd> held)
    {
        foreach (var each in flights.GroupBy(f => f.Who ?? ""))
        {
            if (body.Everyone.All(m => m.Name != each.Key)) yield return $"The flight from {Say($"{each.First().From}")} names \"{each.Key}\". Other characters: {string.Join(", ", body.Members.Skip(1).Select(m => m.Name).DefaultIfEmpty("none"))}.";
            else if (!body.CanMoveWhole(each.Key)) yield return $"\"flight\" does not work for this body, no joint moves {body.Everyone.First(m => m.Name == each.Key).Root}.";
            foreach (var problem in FindProblems(length, each.ToList(), held.Where(h => h.Who == each.Key).ToList())) yield return problem;
        }
    }

    private static IEnumerable<string> FindProblems(double length, IReadOnlyList<Flight> flights, IReadOnlyList<HeldEnd> held)
    {
        var before = double.NegativeInfinity;
        foreach (var flight in flights.OrderBy(f => f.From))
        {
            var which = Say($"The flight from {flight.From} to {flight.To}");
            if (flight.From < 0 || flight.To > length + 1e-6 || flight.To - flight.From < Shortest - 1e-6) yield return Say($"{which} must lie inside the length and last at least {Shortest} s.");
            if (flight.Height is <= 0 or > Highest) yield return Say($"{which}: \"height\" must be above 0 and at most {Highest}.");
            if (flight.From < before - 1e-6) yield return $"{which} begins before the one before it has landed.";
            before = flight.To;
            foreach (var end in held.Where(p => p.From < flight.To - 1e-6 && p.To > flight.From + 1e-6))
                yield return Say($"{end.InWords} from {end.From} to {end.To}, but the body is in the air from {flight.From} to {flight.To}.");
        }
    }

    private Vector3 MiddleAt(double time, string who) => _body.MiddleOfWeight(_body.Solve(_raw(time)), who);

    private static string Say(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
