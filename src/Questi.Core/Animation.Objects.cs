using System.Text.Json;

namespace Questi.Core;

public sealed partial record Animation
{
    private const double TakingTime = 0.05;
    private const double LongestLeaving = 0.2;
    private const double ShortestHold = 0.02;
    private const double JoiningTime = 0.2;
    private const double ShortestStay = 0.03;

    public string? ProblemWith(Rig body) => FindProblems(body.AsPlaced ?? body).FirstOrDefault();

    private Rig WithGrips(Rig body, Anatomy anatomy) => Objects is not { Count: > 0 } ? body : body with
    {
        ObjectPoints = [.. body.ObjectPoints, .. Objects.Where(o => o is { Approach: not null, On: not null }).SelectMany(o => new[]
        {
            body.ObjectCalled(o.Object)?.GripPoint(o.On!.Lead, anatomy), HolderBefore(o, body.ObjectCalled(o.Object)?.Limb) is { } holder ? body.ObjectCalled(o.Object)?.BesidePoint(o.On!.Lead, holder, body, anatomy) : null,
        }).OfType<BodyPoint>().Concat(Objects.SelectMany(o => HoldingOf(o, body, anatomy)?.Points(body, anatomy) ?? [])).DistinctBy(p => p.Name)],
    };

    private Limbs? LimbsBefore(ObjectHold entry, string? first) =>
        Objects!.Where(o => o.Object.Equals(entry.Object, StringComparison.OrdinalIgnoreCase) && o.From < entry.From).MaxBy(o => o.From) is { } before ? before.On : first is { } limb ? (Limbs)limb : null;

    private string? HolderBefore(ObjectHold entry, string? first) => LimbsBefore(entry, first)?.Lead;

    private static Holding? HoldingOf(ObjectHold entry, Rig body, Anatomy anatomy) => body.ObjectCalled(entry.Object) is { } item ? Holding.Of(item, entry.On, body, anatomy) : null;

    private Held WithTaking(Held held, Rig body, Anatomy anatomy)
    {
        var (reaches, turns) = (new List<Reach>(held.Reach), new List<Turn>(held.Turn));
        foreach (var entry in Objects ?? [])
        {
            var name = anatomy.Find(entry.Object)!.Name;
            var holding = HoldingOf(entry, body, anatomy);
            if (holding is not null) HoldTogether(entry, holding);
            if (holding is { IsFound: true } && HasTwoJoints(holding.Lead)) KeepLevel(name, entry);
            if (entry.Approach is not { } approach) continue;
            var start = Math.Max(entry.From - TakingTime, entry.From - approach / 2);
            var blend = approach - (entry.From - start);
            if (holding is { IsFound: true })
            {
                if (LimbsBefore(entry, holding.Item.Limb)?.All.Contains(holding.Lead) != true) Hold(holding, holding.Lead, start, entry.From, blend);
                continue;
            }
            var point = entry.On is null ? name : $"{entry.On.Lead} on {name}";
            reaches.Add(new Reach(point, start, entry.From, entry.Place, entry.On is null ? null : anatomy.Find($"{name} beside {entry.On.Lead}")?.Name ?? name, Blend: blend) { Leaving = Math.Min(blend, LongestLeaving) });
            if (entry.On is null && entry.Way is null || !HasAWrist(entry)) continue;
            turns.Add(new Turn(point, start, entry.From, Like: entry.On is null ? null : name, Way: entry.Way, Blend: blend) { Leaving = Math.Min(blend, LongestLeaving), IsExact = entry.On is not null && !HasTip(entry) });
        }
        return held with { Reach = reaches, Turn = turns };

        void KeepLevel(string name, ObjectHold entry)
        {
            var takes = entry.Approach is not null && LimbsBefore(entry, anatomy.Find(entry.Object)!.Part)?.All.Contains(entry.On!.Lead) != true;
            foreach (var moved in held.Reach.Where(r => r.Point.Equals(name, StringComparison.OrdinalIgnoreCase) && r.From >= entry.From - 1e-6 && r.From < EndOf(entry)).OrderBy(r => r.From))
            {
                var from = moved.From;
                if (takes && moved.To - entry.From > 2 * ShortestStay)
                {
                    from = entry.From;
                    var begins = Math.Max(moved.From, entry.From + ShortestStay);
                    if (begins > moved.From) reaches[reaches.IndexOf(moved)] = moved with { From = begins };
                    reaches.Add(new Reach(name, entry.From, begins, Joints: moved.Joints) { Leaving = 0, TakesOver = true });
                }
                if (!held.Turn.Any(t => t.Point.Equals(name, StringComparison.OrdinalIgnoreCase) && t.From < moved.To && t.To > from)) turns.Add(new Turn(name, from, moved.To, Blend: moved.Blend) { IsHelp = true, TakesOver = takes });
                takes = false;
            }
        }

        double EndOf(ObjectHold entry) => Objects!.Where(o => o.Object.Equals(entry.Object, StringComparison.OrdinalIgnoreCase) && o.From > entry.From).Select(o => o.From).DefaultIfEmpty(Length).Min();

        void HoldTogether(ObjectHold entry, Holding holding)
        {
            var end = EndOf(entry);
            if (end - entry.From < ShortestHold) return;
            foreach (var (limb, by) in holding.Others)
            {
                var slides = entry.From > 1e-6 && HolderBefore(entry, holding.Item.Limb) == limb;
                var blend = slides ? Math.Min(JoiningTime, (end - entry.From) / 2) : entry.Approach ?? JoiningTime;
                var from = slides ? entry.From + blend : entry.From;
                if (by == Touch.Beside) Follow(holding.Item.GripName(limb), holding.Item.BesideName(limb), limb, from, end, blend, true);
                else Hold(holding, limb, from, end, blend);
            }
        }

        void Hold(Holding holding, string limb, double from, double to, double blend) => Follow(Holding.InnerSide(limb), Holding.SideName(holding.Item, limb), limb, from, to, blend, false);

        void Follow(string point, string on, string limb, double from, double to, double blend, bool alike)
        {
            var leaving = Math.Min(blend, LongestLeaving);
            reaches.Add(new Reach(point, from, to, On: on, Blend: blend) { Leaving = leaving, Joins = true });
            if (HasTwoJoints(limb)) turns.Add(new Turn(point, from, to, Like: alike ? on : null, Against: alike ? null : on, Blend: blend) { Leaving = leaving, IsHelp = true, Joins = true });
        }

        bool HasTwoJoints(string limb)
        {
            var chain = anatomy.LimbOf(limb);
            return anatomy.UpFrom(limb).Count(chain.Contains) > 1;
        }

        bool HasTip(ObjectHold entry) => body.ObjectCalled(entry.Object)?.Tip is not null;

        bool HasAWrist(ObjectHold entry)
        {
            return HasTwoJoints(entry.On?.Lead ?? HolderBefore(entry, null) ?? anatomy.Find(entry.Object)!.Part);
        }
    }

    private Take WithObjects(Take take, Anatomy anatomy, Rig asPlaced, InverseKinematics? solver = null)
    {
        if (Objects is not { Count: > 0 }) return take;
        var (body, pose) = (take.Body, take.Pose);
        var tracks = solver?.Tracks ?? ObjectTrack.AllOf(body, anatomy, Objects, Length, Loop, Floor, (time, limb) => body.Solve(pose(time))[limb]);
        return take with { Body = body.WithLoose(tracks.Select(t => t.Object.Id).ToHashSet()) with { AsPlaced = asPlaced }, ObjectTracks = tracks, ObjectHolds = Objects };
    }

    private List<ObjectHold>? MovedObjects(Func<double, double> moved, Func<ObjectHold, double, double> approach, double gravity) => Objects?.Select(o =>
    {
        var later = o with { From = moved(o.From), Approach = o.Approach is { } before ? approach(o, before) : null };
        if (!o.Flight || o.Height is not null || Objects.Where(n => n.Object.Equals(o.Object, StringComparison.OrdinalIgnoreCase) && n.From > o.From).MinBy(n => n.From) is not { } next || (next.On ?? (object?)next.Place) is null) return later;
        return Math.Abs(moved(next.From) - later.From - (next.From - o.From)) < 1e-6 ? later : later with { Height = Math.Round(FlightArc.HeightOf(gravity, next.From - o.From), 3) };
    }).ToList();

    private static string WriteObject(ObjectHold entry)
    {
        var said = new List<string> { $"\"object\": {JsonSerializer.Serialize(entry.Object, Format)}", $"\"from\": {Number(entry.From)}" };
        if (entry.On is not null) said.Add($"\"on\": {entry.On.Write(l => JsonSerializer.Serialize(l, Format))}");
        foreach (var (word, numbers) in new[] { ("place", entry.Place), ("way", entry.Way) })
            if (numbers is not null) said.Add($"\"{word}\": [{string.Join(", ", numbers.Select(Number))}]");
        if (entry.Keep) said.Add("\"keep\": true");
        if (entry.Approach is { } approach) said.Add($"\"approach\": {Number(approach)}");
        if (entry.Flight) said.Add("\"flight\": true");
        if (entry.Height is { } height) said.Add($"\"height\": {Number(height)}");
        if (entry.Turns is { } turns) said.Add($"\"turns\": {Number(turns)}");
        if (entry.Axis is { } axis) said.Add($"\"axis\": [{string.Join(", ", axis.Select(Number))}]");
        return $"{{ {string.Join(", ", said)} }}";
    }
}
