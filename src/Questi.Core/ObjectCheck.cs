using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Questi.Core;

public static class ObjectCheck
{
    private const double SmallJump = 0.05;
    private const double BigJump = 0.15;
    private const double SmallTurn = 30;
    private const double BigTurn = 90;
    private const double FarAway = 0.06;
    private const double AboveFloor = 0.023;
    private const double LeastSwing = 0.2;
    private const double IntoFloor = 0.02;
    private const double IntoBody = 0.02;
    private const double DeepInside = 0.05;
    private const double ChecksPerSecond = 240;
    private const double Frame = 1 / Take.FrameRate;
    private const double ShortGap = 0.1;
    private const double Tiny = 1e-4;

    private static readonly ConditionalWeakTable<IReadOnlyList<Joint>, Dictionary<string, HashSet<string>>> Neighbours = [];

    public static IEnumerable<Finding> FindMistakes(Take take)
    {
        var size = Math.Max(1e-6, take.Body.Size);
        var shapes = PartShape.Of(take.Body);
        foreach (var finding in take.Body.Objects.SelectMany(item => InTheWay(take, item, shapes, size))) yield return finding;
        foreach (var track in take.ObjectTracks)
        {
            var solid = new ObjectSolid(take.Body.Objects.First(o => o.Id == track.Object.Id), take.Body);
            foreach (var change in track.Switches())
            {
                var end = Math.Min(take.Length, change.At + ObjectTrack.Settling);
                var where = change.To is null ? "to its place" : $"into {change.To}";
                if (change.Gap >= size * SmallJump || change.Degrees >= SmallTurn)
                    yield return new Finding(change.Gap >= size * BigJump || change.Degrees >= BigTurn ? Level.Problem : Level.Look, "object", change.To ?? track.HolderAt(change.At - Frame) ?? track.Object.Limb,
                        change.At, end, change.At, change.Gap, Text($"{change.Object} jumps {change.Gap:0.00} and {change.Degrees:0} degrees {where} at {change.At:0.00} s. Pose the body closer to it, or give the entry a longer \"approach\""));
                else if (change.To is { } limb && take.Place(change.At) is var world && DistanceTo(take, track, world, limb) is var away && away >= size * FarAway)
                    yield return new Finding(Level.Problem, "object", limb, change.At, end, change.At, away, Text($"{limb} takes {change.Object} at {change.At:0.00} s from {away:0.00} away. Bring them together first"));
                if (change is { To: null, HasPlace: false } && take.Floor is { } floor && Lowest(take, track, take.Place(change.At)) - floor is var high && high > size * AboveFloor)
                    yield return new Finding(Level.Look, "object", track.HolderAt(change.At - Frame) ?? track.Object.Limb, change.At, end, change.At, high,
                        Text($"{change.Object} is let go at {change.At:0.00} s and stays {high:0.00} above the floor, nothing holds it there"));
            }
            foreach (var flight in track.Flights())
                foreach (var finding in MistakesOf(take, track, solid, shapes, flight, size)) yield return finding;
            foreach (var (from, to) in track.HeldBySeveral())
                foreach (var finding in InsideWhileHeld(take, track, solid, shapes, from, to, size)) yield return finding;
            if (!take.Loops) continue;
            var (first, last) = (take.Place(0)[track.Object.Key], take.Place(take.Length)[track.Object.Key]);
            if (Vector3.Distance(first.Position, last.Position) is var gap && (gap >= size * SmallJump || first.DegreesTo(last) >= SmallTurn))
                yield return new Finding(Level.Problem, "loop", track.HolderAt(take.Length) ?? track.Object.Limb, take.Length - Frame, take.Length, take.Length, gap,
                    Text($"{track.Object.Name} jumps {gap:0.00} from the end of the loop to its start. Bring it back to where it begins"));
        }
    }

    private static IEnumerable<Finding> InTheWay(Take take, RigObject item, IReadOnlyDictionary<string, PartShape> shapes, double size)
    {
        var track = take.ObjectTracks.FirstOrDefault(t => t.Object.Id == item.Id);
        var solid = new ObjectSolid(item, take.Body, item.Tip is null);
        var flights = track?.Flights() ?? [];
        var several = item.Tip is null && track is not null ? track.HeldBySeveral().ToList() : [];
        var times = take.Times(Take.FrameRate).Where(t => !flights.Any(f => t >= f.From && t <= f.To) && !several.Any(s => t >= s.From && t < s.To)).ToList();
        if (times.Count == 0) yield break;
        var worlds = times.Select(take.Place).ToList();
        var limits = (Least: size * IntoBody, Deep: size * DeepInside);
        var anatomy = new Anatomy(take.Body);
        var (rest, trunk) = (take.Body.Solve(new Dictionary<string, Xf>()), anatomy.Trunk);
        foreach (var (part, shape) in shapes)
        {
            var worn = trunk.Contains(item.Limb) ? (double)solid.Into(rest[item.Limb] * item.Offset, rest[part], shape) : 0;
            var depths = times.Select((t, i) => IsHolding(take, item, part, t) || IsTaking(take, item, part, t) || item.Tip is not null && IsOtherHand(t, part) ? 0 : solid.Into(solid.PlaceIn(worlds[i]), worlds[i][part], shape, (float)(limits.Least + worn - Tiny)) - worn).ToList();
            foreach (var run in MotionCheck.Runs(times, depths, limits.Least, ShortGap))
                yield return new Finding(run.Worst >= limits.Deep ? Level.Problem : Level.Look, "through", part, run.From, run.To, run.At, run.Worst, Text($"{item.Name} goes {run.Worst:0.00} into {part}"));
        }
        bool IsOtherHand(double time, string part) => (track?.HolderAt(time) ?? (track is null ? item.Limb : null)) is { } holder && anatomy.TwinOf(holder) is { } twin && IsNextTo(take.Body, twin, part);
        if (item.Tip is not null || take.Floor is not { } floor) yield break;
        foreach (var run in MotionCheck.Runs(times, worlds.Select(w => (double)(floor - solid.LowestAt(solid.PlaceIn(w)))).ToList(), size * IntoFloor, ShortGap))
            yield return new Finding(Level.Look, "floor", track?.HolderAt(run.At) ?? item.Limb, run.From, run.To, run.At, run.Worst, Text($"{item.Name} goes {run.Worst:0.00} into the floor"));
    }

    private static IEnumerable<Finding> InsideWhileHeld(Take take, ObjectTrack track, ObjectSolid solid, IReadOnlyDictionary<string, PartShape> shapes, double from, double to, double size)
    {
        if (track.Object.Tip is not null) yield break;
        var times = take.Times(Take.FrameRate).Where(t => t >= from + ObjectTrack.Settling && t < to).ToList();
        var worlds = times.Select(take.Place).ToList();
        foreach (var (part, shape) in shapes)
        {
            var depths = worlds.Select(w => (double)solid.Into(w[track.Object.Key], w[part], shape)).ToList();
            if (depths.Count > 0 && depths.Max() is var deep && deep >= size * IntoBody && times[depths.IndexOf(deep)] is var at)
                yield return new Finding(deep >= size * DeepInside ? Level.Problem : Level.Look, "through", part, from, to, at, deep, Text($"{track.Object.Name} is {deep:0.00} inside {part} at {at:0.00} s. Hold it further away, or turn {track.Object.Name}"));
        }
    }

    private static IEnumerable<Finding> MistakesOf(Take take, ObjectTrack track, ObjectSolid solid, IReadOnlyDictionary<string, PartShape> shapes, ObjectFlight flight, double size)
    {
        var (name, limb) = (track.Object.Name, flight.Thrower ?? flight.Catcher ?? track.Object.Limb);
        var (leaving, speed) = (flight.Leaving, flight.Leaving.Length());
        if (flight is { Thrower: { } thrower, IsFree: false } && flight.From >= 2 * Frame && speed > 1e-3 && Vector3.Dot(flight.Swing, leaving) / speed is var along && along < speed * LeastSwing)
            yield return new Finding(Level.Look, "object", thrower, flight.From - Frame, flight.From, flight.From, speed - along,
                Text($"{name} leaves {thrower} at {flight.From:0.00} s with {speed:0}/s (right {leaving.X:0}, up {leaving.Y:0}, forward {-leaving.Z:0}), but {thrower} {(along < 1 ? "does not move" : Text($"moves only {along:0}/s"))} that way. Swing it there, with \"ease\": \"accelerate\" into the pose at {flight.From:0.00}"));
        var times = Enumerable.Range(0, (int)Math.Floor((flight.To - flight.From) * ChecksPerSecond) + 1).Select(i => flight.From + i / ChecksPerSecond).ToList();
        var worlds = times.Select(take.Place).ToList();
        if (track.Object.Tip is null && take.Floor is { } floor && times.Zip(worlds, (t, w) => (Time: t, Deep: floor - track.Shape.LowestAt(w[track.Object.Key]))).MaxBy(d => d.Deep) is var lowest && lowest.Deep >= size * IntoFloor)
            yield return new Finding(Level.Look, "floor", limb, flight.From, flight.To, lowest.Time, lowest.Deep, Text($"{name} flies {lowest.Deep:0.00} into the floor at {lowest.Time:0.00} s"));
        if (track.Object.Tip is not null) yield break;
        var (throwers, catchers) = (flight.Thrower is null ? [] : track.LimbsAt(flight.From - Frame), flight.Catcher is null ? [] : track.LimbsAt(flight.To));
        foreach (var (part, shape) in shapes)
        {
            var (deep, at) = (0.0, 0.0);
            for (var i = 0; i < times.Count; i++)
            {
                if (IsNear(throwers) && times[i] - flight.From < ObjectTrack.Settling || IsNear(catchers) && flight.To - times[i] < ObjectTrack.Settling) continue;
                var depth = (double)solid.Into(worlds[i][track.Object.Key], worlds[i][part], shape);
                if (depth > deep) (deep, at) = (depth, times[i]);
            }
            if (deep >= size * IntoBody) yield return new Finding(Level.Problem, "through", part, flight.From, flight.To, at, deep, Text($"{name} flies {deep:0.00} into {part} at {at:0.00} s"));

            bool IsNear(IReadOnlyList<string> hands) => hands.Any(hand => hand == part || take.Body.Joints.FirstOrDefault(j => j.Part == hand)?.Parent == part);
        }
    }

    public static bool IsHolding(Take take, Prop piece, string part, double time) => take.Body.Objects.FirstOrDefault(o => o.Id == piece.Object) is { } item
        ? IsHolding(take, item, part, time) : IsNextTo(take.Body, piece.Owner, part);

    private static bool IsHolding(Take take, RigObject item, string part, double time) => take.ObjectTracks.FirstOrDefault(t => t.Object.Id == item.Id) is { } track
        ? new[] { time, time - ObjectTrack.Sliding, time + Frame }.Any(t => track.LimbsAt(t).Any(limb => IsNextTo(take.Body, limb, part))) : IsNextTo(take.Body, item.Limb, part);

    private static bool IsTaking(Take take, RigObject item, string part, double time) => take.ObjectHolds.Any(h => h.On is not null && h.Object.Equals(item.Name, StringComparison.OrdinalIgnoreCase)
        && time >= h.From - (h.Approach ?? ObjectTrack.Sliding) && time <= h.From && h.On.All.Any(limb => IsNextTo(take.Body, limb, part)));

    private static bool IsNextTo(Rig body, string holder, string part) => part == holder || Neighbours.GetValue(body.Joints, _ => NeighboursIn(body)).TryGetValue(holder, out var near) && near.Contains(part);

    private static Dictionary<string, HashSet<string>> NeighboursIn(Rig body)
    {
        var trunk = new Anatomy(body).Trunk;
        var children = body.Joints.ToLookup(j => j.Parent, j => j.Part);
        IEnumerable<string> Below(string part) => children[part].SelectMany(c => Below(c).Prepend(c));
        return body.Joints.ToDictionary(j => j.Part, j => (trunk.Contains(j.Part) ? [] : Below(j.Part)).Append(j.Parent).ToHashSet());
    }

    public static string LimbOf(Take take, Prop piece, double time) => take.ObjectTracks.FirstOrDefault(t => t.Object.Id == piece.Object) is { } track ? track.HolderAt(time) ?? track.Object.Limb : piece.Owner;

    public static string NameOf(Take take, Prop piece) => take.Body.Objects.FirstOrDefault(o => o.Id == piece.Object) is { } item ? $"The tip side of {item.Name}" : $"The blade in {piece.Owner}";

    private static double DistanceTo(Take take, ObjectTrack track, Dictionary<string, Xf> world, string limb)
    {
        var middle = world[limb].Position;
        var thick = take.Body.Parts[limb].Length() / 2;
        return take.Body.Props.Where(p => p.Object == track.Object.Id).Select(p =>
        {
            var there = (world[p.Owner] * p.Offset).Inverse().Apply(middle);
            return Math.Max(0, Vector3.Distance(there, Vector3.Clamp(there, -p.Size / 2, p.Size / 2)) - thick);
        }).DefaultIfEmpty().Min();
    }

    private static float Lowest(Take take, ObjectTrack track, Dictionary<string, Xf> world) => take.Body.Props.Where(p => p.Object == track.Object.Id)
        .SelectMany(p => Enumerable.Range(0, 8).Select(i => (world[p.Owner] * p.Offset).Apply(Box.Corner(p.Size, i)).Y)).DefaultIfEmpty(float.MinValue).Min();

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
