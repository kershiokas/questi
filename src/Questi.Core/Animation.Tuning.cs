namespace Questi.Core;

public sealed partial record Animation
{
    private const double CloseDegrees = 1.5;
    private const double DegreesPerStud = 50;
    private const double SamePose = 0.001;
    private const double GoalsPerSecond = 4 * Take.FrameRate;
    private const int MostAdded = 60;

    public Animation Tune(Tuning tuning, Rig body)
    {
        if (tuning.ChangesNothing) return this;
        if (HasNamedPoses) return Opened(body).Tune(tuning, body);
        var anatomy = new Anatomy(body);
        if (Repeats.Count > 0 && !KeepsRepeats(tuning, anatomy)) return Unlinked(body).Tune(tuning, body);
        var before = Tracks(anatomy);
        var length = Math.Round(tuning.NewLength(Length), 4);
        double Moved(double time) => time > Length + 1e-6 ? Math.Round(length + Moved(time - Length), 4) : Math.Clamp(Math.Round(tuning.ToNew(time), 4), 0, length);
        double[] Wanted(string part, double time)
        {
            var old = Math.Clamp(tuning.ToOld(time), 0, Length);
            var values = before[part].At(old);
            var strength = tuning.StrengthAt(part, old);
            if (strength == 1) return values;
            var (start, end) = (before[part].At(0), before[part].At(Length));
            return values.Select((v, i) => start[i] + (end[i] - start[i]) * old / Length is var still ? still + (v - still) * strength : v).ToArray();
        }

        var source = tuning.Strength == 1 ? Poses : WithoutLikes(Poses, anatomy);
        var poses = source.Select(p => p with
        {
            At = Moved(p.At),
            Parts = p.Parts?.ToDictionary(t => t.Key, t => tuning.StrengthAt(t.Key, p.At) == 1 ? t.Value : ToPose(Wanted(t.Key, tuning.ToNew(p.At)))),
        }).ToList();
        var tuned = this with
        {
            Length = length,
            Poses = poses,
            Stretches = Stretches?.Select(s => s with { From = Moved(s.From), To = Moved(s.To) }).ToList(),
            Planted = Planted?.Select(p => p with { From = Moved(p.From), To = Moved(p.To) }).ToList(),
            Reach = Reach?.Select(r => r.Moved(Moved)).ToList(),
            Turn = Turn?.Select(t => t with { From = Moved(t.From), To = Moved(t.To) }).ToList(),
            Flight = Flight?.Select(f => f.Moved(Moved, body.Gravity)).ToList(),
            Carried = Carried?.Select(c => c.Moved(Moved)).ToList(),
            Repeat = Repeat?.Select(r => r with { Later = Math.Round(r.Later / tuning.Speed, 4) }).ToList(),
            Objects = MovedObjects(Moved, (o, approach) => Math.Round(Moved(o.From) - Moved(o.From - approach), 4), body.Gravity),
        };
        foreach (var edge in tuning.Edges)
            tuned = tuned.WithKeys(Math.Clamp(Math.Round(edge, 4), 0, length), before.Where(t => t.Value.Moves).Select(t => t.Key), Wanted, anatomy);
        return tuned.FollowClosely(Wanted, anatomy);
    }

    private Animation FollowClosely(Func<string, double, double[]> wanted, Anatomy anatomy)
    {
        var animation = this;
        var frames = (int)Math.Ceiling(Length * GoalsPerSecond);
        var goals = animation.Tracks(anatomy).Where(t => t.Value.Moves).ToDictionary(t => t.Key, t => Enumerable.Range(0, frames + 1)
            .Select(i => Math.Round(Math.Min(i / GoalsPerSecond, Length), 4)).Select(at => (At: at, Values: wanted(t.Key, at))).ToList());
        var tracks = animation.Tracks(anatomy);
        var off = goals.ToDictionary(g => g.Key, g => g.Value.Select(goal => Distance(tracks[g.Key].At(goal.At), goal.Values)).ToArray());
        for (var added = 0; added < MostAdded; added++)
        {
            var (worst, when) = (CloseDegrees, -1);
            foreach (var (part, distances) in off)
                for (var i = 0; i < distances.Length; i++)
                    if (distances[i] > worst && !tracks[part].HasKeyNear(goals[part][i].At, SamePose)) (worst, when) = (distances[i], i);
            if (when < 0) break;
            var time = goals.First().Value[when].At;
            var parts = off.Where(o => o.Value[when] > CloseDegrees / 2).Select(o => o.Key).ToList();
            animation = animation.WithKeys(time, parts, wanted, anatomy);
            tracks = animation.Tracks(anatomy);
            foreach (var part in parts)
            {
                var (from, to) = tracks[part].Around(time);
                for (var i = 0; i < off[part].Length; i++)
                    if (goals[part][i].At >= from && goals[part][i].At <= to) off[part][i] = Distance(tracks[part].At(goals[part][i].At), goals[part][i].Values);
            }
        }
        return animation;
    }

    private Animation WithKeys(double time, IEnumerable<string> parts, Func<string, double, double[]> wanted, Anatomy anatomy)
    {
        var poses = Poses.ToList();
        var index = poses.FindIndex(p => Math.Abs(p.At - time) <= SamePose);
        if (index >= 0)
        {
            if (poses[index].Name is { } name && poses.Any(p => p.Like == name)) poses = WithoutLikes(poses, anatomy);
            var pose = poses[index];
            var tracks = Tracks(anatomy);
            var missing = parts.Where(p => !tracks.TryGetValue(p, out var track) || !track.HasKeyNear(pose.At, 1e-6)).ToList();
            if (missing.Count == 0) return this;
            var all = new Dictionary<string, PartPose>(pose.Parts ?? new Dictionary<string, PartPose>());
            foreach (var part in missing) all[part] = ToPose(wanted(part, pose.At));
            poses[index] = pose with { Parts = all };
            return this with { Poses = poses };
        }
        var next = poses.FindIndex(p => p.At > time);
        var fresh = new KeyPose(time, Ease: next < 0 ? Ease.Smooth : poses[next].Ease, Parts: parts.ToDictionary(p => p, p => ToPose(wanted(p, time))));
        if (fresh.Parts!.Count == 0) return this;
        poses.Insert(next < 0 ? poses.Count : next, fresh);
        return this with { Poses = poses };
    }

    private static List<KeyPose> WithoutLikes(IReadOnlyList<KeyPose> poses, Anatomy anatomy) =>
        poses.Zip(FullPoses(poses, anatomy), (pose, parts) => pose with { Like = null, Mirror = false, Parts = parts }).ToList();

    private static double Distance(double[] a, double[] b)
    {
        var most = 0.0;
        for (var i = 0; i < a.Length; i++) most = Math.Max(most, Math.Abs(a[i] - b[i]) * (i < 3 ? 1 : DegreesPerStud));
        return most;
    }
}
