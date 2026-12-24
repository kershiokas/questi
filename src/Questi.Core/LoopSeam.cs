using System.Globalization;
using System.Numerics;

namespace Questi.Core;

public static class LoopSeam
{
    private const double SmallTurn = 2;
    private const double BigTurn = 10;
    private const double SmallShift = 0.005;
    private const double BigShift = 0.025;
    private const double TurnSpeedChange = 60;
    private const double ShiftSpeedChange = 0.3;
    private const double UsualChangeTimes = 2.5;
    private const double Frame = 1 / Take.FrameRate;

    public static IEnumerable<Finding> FindMistakes(Take take)
    {
        if (!take.Loops) yield break;
        var size = Math.Max(1e-6, take.Body.Size);
        var (end, last) = (take.Length, Math.Max(0, take.Length - Frame));
        var (first, final) = (take.Pose(0), take.Pose(end));
        var carried = TravelOf(take, size);
        var landing = LandingLimbs(take);
        foreach (var away in carried)
            yield return new Finding(Level.Look, "loop", away.Part, last, end, end, away.Distance,
                Text($"{away.Part} ends {away.Distance:0.00} along the ground from where it starts, so every round jumps back. Export it in place, or bring it back to its start"));
        foreach (var joint in take.Body.Joints)
        {
            var (from, to) = (At(final, joint.Part), At(first, joint.Part));
            var (turn, shift) = (from.DegreesTo(to), (double)Difference(take.Body, joint, from, to, carried.Any(c => take.Body.WhoOf(c.Part) == take.Body.WhoOf(joint.Part))).Length());
            if (turn >= SmallTurn || shift >= SmallShift * size)
            {
                yield return new Finding(turn >= BigTurn || shift >= BigShift * size ? Level.Problem : Level.Look, "loop", joint.Part, last, end, end, turn,
                    Text($"{joint.Part} jumps {turn:0.#} degrees and {shift:0.00} from the end of the loop to its start"));
                continue;
            }
            if (end < 4 * Frame || landing.Contains(joint.Part)) continue;
            if (SpeedChange(take, joint.Part) is not { } change) continue;
            yield return new Finding(Level.Look, "loop", joint.Part, last, end, end, change.Degrees,
                Text($"{joint.Part} changes its speed by {change.Degrees:0} degrees/s and {change.Distance:0.0}/s where the loop starts again"));
        }
    }

    private static HashSet<string> LandingLimbs(Take take)
    {
        var anatomy = new Anatomy(take.Body);
        bool Begins(string part) => take.Planted.Any(p => p.Part == part && p.From < Frame);
        bool Ends(string part) => take.Planted.Any(p => p.Part == part && p.To > take.Length - Frame);
        return take.Planted.Select(p => p.Part).Distinct().Where(p => Begins(p) != Ends(p)).SelectMany(anatomy.LimbOf).ToHashSet();
    }

    private static List<(string Part, double Distance)> TravelOf(Take take, double size)
    {
        var (first, final) = (take.Place(0), take.Place(take.Length));
        var carriers = take.Body.Joints.Where(j => take.Body.IsRoot(j.Parent) && !take.Body.Parts.ContainsKey(j.Parent))
            .Select(j => (j.Part, Distance: (double)((final[j.Part].Position - first[j.Part].Position) with { Y = 0 }).Length())).ToList();
        return carriers.GroupBy(c => take.Body.WhoOf(c.Part)).Select(g => g.MaxBy(c => c.Distance)).Where(c => c.Distance >= size * Travel.LeastShareOfBody).ToList();
    }

    private static Vector3 Difference(Rig body, Joint joint, Xf from, Xf to, bool travels)
    {
        var shift = Vector3.Transform(to.Position - from.Position, joint.C0.Rotation);
        return travels && body.IsRoot(joint.Parent) ? new Vector3(0, shift.Y, 0) : shift;
    }

    private static (double Degrees, double Distance)? SpeedChange(Take take, string part)
    {
        var steps = new[] { (-3, -2), (-2, -1), (-1, 0), (0, 1), (1, 2), (2, 3) }.Select(s => Speed(take, part, s.Item1, s.Item2, s.Item1 < 0)).ToList();
        var changes = steps.Zip(steps.Skip(1), (a, b) => (Degrees: (double)(b.Turn - a.Turn).Length(), Distance: (double)(b.Shift - a.Shift).Length())).ToList();
        var seam = changes[2];
        var around = changes.Where((_, i) => i != 2).ToList();
        var turns = seam.Degrees >= TurnSpeedChange && seam.Degrees > UsualChangeTimes * around.Max(c => c.Degrees);
        var bounces = take.Flights.Any(f => f.From < Frame || f.To > take.Length - Frame);
        var shifts = !bounces && seam.Distance >= ShiftSpeedChange * take.Body.Size && seam.Distance > UsualChangeTimes * around.Max(c => c.Distance);
        return turns || shifts ? seam : null;
    }

    private static (Vector3 Turn, Vector3 Shift) Speed(Take take, string part, int from, int to, bool atTheEnd)
    {
        var start = atTheEnd ? take.Length : 0;
        var (a, b) = (At(take.Pose(start + from * Frame), part), At(take.Pose(start + to * Frame), part));
        return (a.TurnTo(b) / (float)Frame, (b.Position - a.Position) / (float)Frame);
    }

    private static Xf At(IReadOnlyDictionary<string, Xf> pose, string part) => pose.GetValueOrDefault(part, Xf.Identity);

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
