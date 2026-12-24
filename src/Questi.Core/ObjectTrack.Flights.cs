using System.Numerics;

namespace Questi.Core;

public sealed partial class ObjectTrack
{
    public const double MostTurnsPerSecond = 20;
    private const double SwingTime = 1.0 / 120;
    private const double LandingStep = 1.0 / 240;
    private const float NoWay = 1e-3f;

    private readonly Anatomy _anatomy;
    private readonly double _gravity;
    private readonly double? _floor;
    private readonly Lazy<ObjectShape> _shape;

    private readonly record struct Arrival(Vector3 Place, Quaternion? Turned, Func<Quaternion, Vector3> Middle);

    public ObjectShape Shape => _shape.Value;

    public IReadOnlyList<ObjectFlight> Flights() => _spans.Select((span, index) => (span, index)).Where(s => s.span.Flies).Select(s => FlightOf(s.index)).ToList();

    public IEnumerable<(double From, double To, string Catcher)> Catches() => _spans.Zip(_spans.Skip(1)).Where(p => p.First.Flies && p.Second.Limb is not null)
        .Select(p => (p.First.From, p.Second.From, p.Second.Limb!));

    private static bool HasAnEnd(ObjectHold? next) => next is not null && (next.On ?? (object?)next.Place) is not null;

    private static IEnumerable<string> FindFlightProblems(Rig body, IReadOnlyList<ObjectHold> holds, double length)
    {
        var anatomy = new Anatomy(body);
        foreach (var entries in holds.GroupBy(h => h.Object, StringComparer.OrdinalIgnoreCase).Select(g => g.OrderBy(h => h.From).ToList()))
            for (var i = 0; i < entries.Count; i++)
            {
                var (entry, next, afterAFlight) = (entries[i], entries.ElementAtOrDefault(i + 1), i > 0 && entries[i - 1].Flight);
                var which = Say($"The entry of {entry.Object} at {entry.From} in \"objects\"");
                if (afterAFlight && entry.Approach is not null) yield return $"{which}: no \"approach\" after a flight, the object flies to the hand. Pose the hand where it catches, or give the hand a reach with a \"place\".";
                if (!entry.Flight)
                {
                    if (entry.Height is not null || entry.Turns is not null || entry.Axis is not null) yield return $"{which}: \"height\", \"turns\" and \"axis\" need \"flight\": true.";
                    continue;
                }
                var seconds = (next?.From ?? length) - entry.From;
                if (seconds < Questi.Core.Flights.Shortest - SameMoment) yield return Say($"{which} must fly for at least {Questi.Core.Flights.Shortest} s before it is caught, lands or the move ends.");
                if (entry.On is not null || entry.Keep || entry.Approach is not null) yield return $"{which} flies, so it has no \"on\", \"keep\" or \"approach\". The next entry says who catches it, or where it lands.";
                if (entry.Place is not null && entry.From > SameMoment && !afterAFlight) yield return $"{which} flies from where it is held, so it has no \"place\". The next entry says where it lands.";
                if (afterAFlight && entry.Place is null) yield return $"{which} follows another flight, so it needs the \"place\" where the first one ends.";
                if (afterAFlight && !HasAnEnd(next)) yield return $"{which} follows another flight, so the next entry must say who catches it or where it lands.";
                if (entry.Height is <= 0 or > Questi.Core.Flights.Highest) yield return Say($"{which}: \"height\" must be above 0 and at most {Questi.Core.Flights.Highest}.");
                if (entry.Height is not null && !HasAnEnd(next)) yield return $"{which}: \"height\" needs a catch or a landing in the next entry.";
                if (entry.Axis is { } axis && (entry.Turns is null || axis.Length != 3 || axis.All(n => Math.Abs(n) < 1e-6))) yield return $"{which}: \"axis\" needs \"turns\" and three numbers, right, up, forward, not all 0.";
                if (entry.Turns is not { } turns) continue;
                if (Math.Abs(turns) > MostTurnsPerSecond * seconds) yield return Say($"{which}: {Math.Abs(turns)} turns in {seconds:0.##} s are too fast to be seen, {MostTurnsPerSecond} per second are the most.");
                if (Math.Abs(turns - Math.Round(turns)) > 1e-6 && next is not null && (next.Way is not null || next is { On: { } taker, Keep: false } && body.ObjectCalled(entry.Object)! is var item && (Holding.Of(item, taker, body, anatomy)?.LeadBy ?? Touch.Own) switch
                    {
                        Touch.Own => item.GripIn(taker.Lead, anatomy) is not null, Touch.Spot => true, _ => false,
                    }))
                    yield return $"{which}: \"turns\" must be a whole number, because the next entry says how the object is turned when it arrives.";
            }
    }

    private ObjectFlight FlightOf(int index)
    {
        var span = _spans[index];
        if (span.Flight is { } known) return known;
        var written = span.Written!;
        var start = Target(index) ?? Before(index);
        var from = start.Apply(Shape.Middle);
        var swing = SwingInto(index);
        var end = index + 1 < _spans.Count ? _spans[index + 1].From : _length;
        span.IsOpen = true;
        var arrival = ArrivalAt(index + 1, start.Rotation);
        span.IsOpen = false;
        var turns = written.Turns ?? 0;
        var axis = AxisOf(written, arrival is { } there ? there.Place - start.Position : swing);
        var seconds = end - span.From;
        var last = arrival is { } found ? found.Middle(found.Turned ?? Quaternion.Normalize(ObjectFlight.Spin(axis, turns) * start.Rotation))
            : from + swing * (float)seconds - Vector3.UnitY * (float)(_gravity * seconds * seconds / 2);
        var arc = new FlightArc(span.From, end, from, last, written.Height is { } height ? 8 * height / (seconds * seconds) : _gravity);
        var flight = new ObjectFlight(Object.Name, written.Place is null ? _spans[index - 1].Limb : null, arrival is null ? null : _spans[index + 1].Limb, arc, swing)
        {
            To = end, Middle = Shape.Middle, Start = start.Rotation, End = arrival?.Turned is { } arrives ? Quaternion.Normalize(ObjectFlight.Spin(axis, -turns) * arrives) : start.Rotation, Axis = axis, Turns = turns, IsFree = arrival is null,
        };
        if (flight.IsFree && LandingOf(flight) is { } landing) flight = flight with { To = landing, HitsTheFloor = true };
        span.Flight = flight;
        return flight;
    }

    private Vector3 SwingInto(int index)
    {
        var (span, holder) = (_spans[index], _spans[index - 1]);
        if (span.Written!.Place is not null || holder.Limb is null || span.From - SwingTime < Math.Max(0, holder.From)) return Vector3.Zero;
        Vector3 MiddleAt(double time) => Value(index - 1, time, limb => _limbAt(time, limb)).Apply(Shape.Middle);
        return (MiddleAt(span.From) - MiddleAt(span.From - SwingTime)) / (float)SwingTime;
    }

    private Arrival? ArrivalAt(int index, Quaternion turned)
    {
        if (index >= _spans.Count) return null;
        var span = _spans[index];
        if (span.Limb is not { } limb)
            return span.Written?.Place is not [var right, var up, var forward] ? null : new Vector3((float)right, (float)up, (float)-forward) is var place
                ? new Arrival(place, span.Written.Way is null ? null : Facing(span.Written, turned), end => place + Vector3.Transform(Shape.Middle, end)) : null;
        var world = _limbAt(span.From, limb);
        if (span.Holding is { IsFound: true }) return world * GripOf(index)!.Value is var pressed ? new Arrival(world.Position, pressed.Rotation, _ => pressed.Apply(Shape.Middle)) : null;
        if ((span.Grip ?? Object.GripIn(limb, _anatomy)) is { } grip)
            return world * grip is var held ? new Arrival(held.Position, span.Grip is null ? null : held.Rotation, _ => held.Apply(Shape.Middle)) : null;
        var outer = _anatomy.Find(limb)!.Offset.Position;
        var outward = outer.Length() < NoWay ? Vector3.UnitY : Vector3.Normalize(world.Turn(outer));
        return new Arrival(world.Apply(outer), null, end => world.Apply(outer) + outward * Shape.ReachAgainst(outward, end));
    }

    private static Vector3 AxisOf(ObjectHold written, Vector3 way)
    {
        if (written.Axis is [var x, var y, var z]) return Vector3.Normalize(new Vector3((float)x, (float)y, (float)-z));
        var along = way with { Y = 0 };
        return Vector3.Normalize(Vector3.Cross(Vector3.UnitY, along.Length() < NoWay ? -Vector3.UnitZ : along));
    }

    private double? LandingOf(ObjectFlight flight)
    {
        if (_floor is not { } floor || Shape.Outline.Count == 0) return null;
        bool IsDown(double time) => flight.Arc.SpeedAt(time).Y <= 0 && Shape.LowestAt(flight.At(time)) <= floor;
        var before = flight.From;
        for (var time = flight.From; ; time = Math.Min(time + LandingStep, flight.To))
        {
            if (IsDown(time))
            {
                for (var i = 0; i < 20 && time > before; i++)
                {
                    var middle = (before + time) / 2;
                    if (IsDown(middle)) time = middle;
                    else before = middle;
                }
                return time;
            }
            if (time >= flight.To) return null;
            before = time;
        }
    }
}
