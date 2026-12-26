using System.Globalization;
using System.Numerics;

namespace Questi.Core;

public static class BodyPicture
{
    private const string Other = "other";
    private const float Apart = 0.15f;
    private const int MostColumns = 6;
    private const int MostRanges = 42;
    private const double LeastShown = 3;

    private static readonly string[] Views = ["front", "right"];
    private static readonly string[] Around = ["right", "front", "back", "left"];
    private const float LeastSeen = 0.5f;
    private const float AboutTheSame = 0.2f;
    private const int ProbeSize = 96;

    public static Picture Draw(Rig body, Rig? beside, int cell)
    {
        var picture = new Picture(Views.Length * (cell + Paint.Gap) - Paint.Gap, cell + Paint.LabelHeight);
        Array.Fill(picture.Pixels, Paint.GapColor);
        var one = new Picture(cell, cell);
        var renderer = new Renderer();
        for (var i = 0; i < Views.Length; i++)
        {
            var view = View.All.First(v => v.Name == Views[i]);
            var both = beside is null ? body : Rig.Together(body, [new Member(Other, beside, Beside(body, beside, i == 0 ? 0 : 2))]);
            var world = both.Solve(new Dictionary<string, Xf>());
            renderer.Draw(one, Camera.Fit(both.Outline(world, false).ToList(), view.Yaw, view.Pitch), both, world, both.LowestPoint(world));
            Paint.Copy(one, 0, 0, picture, i * (cell + Paint.Gap), Paint.LabelHeight, cell, cell);
        }
        Paint.On(picture, canvas =>
        {
            for (var i = 0; i < Views.Length; i++) Paint.Label(canvas, i * (cell + Paint.Gap), 0, cell, i == 0 ? $"front  {InWords(body, beside)}" : Views[i], false);
        });
        return picture;
    }

    public static Picture Overview(IReadOnlyList<Rig> bodies, int cell) => Grid(bodies.Count, cell, (renderer, one, i) =>
    {
        var world = bodies[i].RestOnItsOwn();
        renderer.Draw(one, Camera.Fit(bodies[i].Outline(world, false).ToList(), Camera.Default.Yaw, Camera.Default.Pitch), bodies[i], world, null);
    }, i => bodies[i].Name);

    private static Picture Grid(int count, int cell, Action<Renderer, Picture, int> draw, Func<int, string> label)
    {
        var columns = Math.Min(count, MostColumns);
        var rows = (count + columns - 1) / columns;
        var picture = new Picture(columns * (cell + Paint.Gap) - Paint.Gap, rows * (cell + Paint.LabelHeight + Paint.Gap) - Paint.Gap);
        Array.Fill(picture.Pixels, Paint.GapColor);
        var one = new Picture(cell, cell);
        var renderer = new Renderer();
        (int Left, int Top) At(int i) => (i % columns * (cell + Paint.Gap), i / columns * (cell + Paint.LabelHeight + Paint.Gap));
        for (var i = 0; i < count; i++)
        {
            draw(renderer, one, i);
            Paint.Copy(one, 0, 0, picture, At(i).Left, At(i).Top + Paint.LabelHeight, cell, cell);
        }
        Paint.On(picture, canvas =>
        {
            for (var i = 0; i < count; i++) Paint.Label(canvas, At(i).Left, At(i).Top, cell, label(i), false);
        });
        return picture;
    }

    public static (Picture? Picture, bool OnlyBends) Ranges(Rig body, IReadOnlyCollection<string> parts, int cell)
    {
        var angles = new BodyAngles(body);
        var all = body.Limits.PerPair(body).Where(l => parts.Contains(l.Part) || angles.Anatomy.TwinOf(l.Part) is { } twin && parts.Contains(twin)).ToList();
        IEnumerable<(string Part, string Label, PartAngles Angles)> EndsOf(string part, JointLimit limit, bool withSides)
        {
            var shown = angles.Anatomy.IsLeft(part) ? angles.Anatomy.TwinOf(part)! : part;
            foreach (var bend in new[] { limit.Bend.Low, limit.Bend.High })
                if (!limit.Bend.IsFree && Math.Abs(bend) >= LeastShown) yield return (shown, FormattableString.Invariant($"bend {bend:0}  {shown}"), new PartAngles(bend, 0, 0));
            foreach (var side in new[] { limit.Side.Low, limit.Side.High })
                if (withSides && !limit.Side.IsFree && Math.Abs(side) >= LeastShown) yield return (shown, FormattableString.Invariant($"side {side:0}  {shown}"), new PartAngles(0, side, 0));
        }
        var ends = all.SelectMany(l => EndsOf(l.Part, l.Limit, true)).ToList();
        var onlyBends = ends.Count > MostRanges;
        if (onlyBends) ends = all.SelectMany(l => EndsOf(l.Part, l.Limit, false)).ToList();
        if (ends.Count == 0) return (null, false);
        var rest = body.RestOnItsOwn();
        var (low, high) = Bounds(body);
        var middle = (low + high) / 2;
        return (Grid(ends.Count, cell, (renderer, one, i) =>
        {
            var (part, _, turned) = ends[i];
            var world = body.Solve(new Dictionary<string, Xf> { [part] = new(Vector3.Zero, angles.Turn(part, turned)) }, true);
            var near = angles.Anatomy.PartsFrom([part]).Append(body.Joints.First(j => j.Part == part).Parent).Where(body.Parts.ContainsKey).ToHashSet();
            var around = body with { Parts = body.Parts.Where(p => near.Contains(p.Key)).ToDictionary() };
            if (around.Parts.Count == 0) around = body;
            var turn = world[part].Rotation * Quaternion.Conjugate(rest[part].Rotation);
            var axis = Vector3.Normalize(new Vector3(turn.X, turn.Y, turn.Z));
            var view = ViewAlong(axis, (rest[part].Position - middle) / (high - low).Length());
            var points = around.Outline(world, false).Concat(around.Outline(rest, false)).ToList();
            renderer.Draw(one, Camera.Fit(points, view.Yaw, view.Pitch), body, world, null, highlight: [part]);
        }, i => ends[i].Label), onlyBends);
    }

    public static Picture Poses(Rig body, IReadOnlyList<string> names, int cell)
    {
        var draw = DrawingPoses(body, names);
        return Grid(names.Count * 2, cell, (renderer, one, i) => draw(renderer, one, i / 2, s => i % 2 == 0 ? s.Along : s.Inner), i => i % 2 == 0 ? names[i / 2] : "");
    }

    public static IReadOnlyList<Picture> EachPose(Rig body, IReadOnlyList<string> names, int cell)
    {
        var (draw, renderer) = (DrawingPoses(body, names), new Renderer());
        return names.Select((_, i) =>
        {
            var one = new Picture(cell, cell);
            draw(renderer, one, i, s => s.Along + s.Inner);
            return one;
        }).ToList();
    }

    private static Action<Renderer, Picture, int, Func<(Vector3 Along, Vector3 Inner), Vector3>> DrawingPoses(Rig body, IReadOnlyList<string> names)
    {
        var anatomy = new Anatomy(body);
        var angles = new BodyAngles(body with { HasUprightAngles = false });
        var rest = body.RestOnItsOwn();
        var poses = names.Select(n => body.Poses[n]).ToList();
        var worlds = poses.Select(p => body.Solve(p.Parts.ToDictionary(t => t.Key, t => new Xf(Vector3.Zero, angles.Turn(t.Key, new PartAngles(t.Value.Bend, t.Value.Side, t.Value.Twist)))), true)).ToList();
        var sides = poses.Zip(worlds).GroupBy(p => p.First.On).ToDictionary(g => g.Key, g => SidesOf(body, g.ToList(), rest, anatomy));
        return (renderer, picture, i, side) =>
        {
            var shown = anatomy.PartsFrom([poses[i].On]).Concat(poses[i].Parts.Keys).Where(body.Parts.ContainsKey).ToHashSet();
            if (shown.Count == 0) shown = body.Parts.Keys.ToHashSet();
            var camera = CameraAlong(Vector3.Normalize(side(sides[poses[i].On])), (body with { Parts = body.Parts.Where(p => shown.Contains(p.Key)).ToDictionary() }).Outline(worlds[i], false).ToList());
            renderer.Draw(picture, camera, body, worlds[i], null, only: shown);
        };
    }

    private static Camera CameraAlong(Vector3 way, IReadOnlyList<Vector3> points) =>
        Camera.Fit(points, MathF.Atan2(-way.X, -way.Z) * 180 / MathF.PI, Math.Clamp(MathF.Asin(Math.Clamp(-way.Y, -1, 1)) * 180 / MathF.PI, -89, 89));

    private static (Vector3 Along, Vector3 Inner) SidesOf(Rig body, IReadOnlyList<(BodyPose Pose, Dictionary<string, Xf> World)> poses, Dictionary<string, Xf> rest, Anatomy anatomy)
    {
        var (axis, moved) = (Vector3.Zero, Vector3.Zero);
        foreach (var (pose, world) in poses)
            foreach (var part in pose.Parts.Keys)
            {
                var turn = world[part].Rotation * Quaternion.Conjugate(rest[part].Rotation);
                if (turn.W < 0) turn = Quaternion.Negate(turn);
                var way = new Vector3(turn.X, turn.Y, turn.Z);
                axis += Vector3.Dot(axis, way) < 0 ? -way : way;
                moved += world[part].Position - rest[part].Position;
            }
        axis = axis.Length() < 1e-4f ? Vector3.UnitX : Vector3.Normalize(axis);
        moved -= axis * Vector3.Dot(moved, axis);
        var limb = poses[0].Pose.Parts.Keys.Aggregate(Vector3.Zero, (sum, p) => sum + rest[p].Position - anatomy.PivotOf(poses[0].Pose.On));
        limb -= axis * Vector3.Dot(limb, axis);
        if (limb.Length() > 1e-4f && Vector3.Normalize(limb) is var down && moved - down * Vector3.Dot(moved, down) is var across && across.Length() > 1e-4f) moved = across;
        if (moved.Length() < 1e-4f) moved = Vector3.Cross(axis, MathF.Abs(axis.Y) > 0.9f ? Vector3.UnitZ : Vector3.UnitY);
        return (PartsSeen(-axis) > PartsSeen(axis) ? -axis : axis, -Vector3.Normalize(moved));

        int PartsSeen(Vector3 way)
        {
            var (renderer, small) = (new Renderer(), new Picture(ProbeSize, ProbeSize));
            return poses.Sum(p =>
            {
                var shown = p.Pose.Parts.Keys.Append(p.Pose.On).Where(body.Parts.ContainsKey).ToHashSet();
                if (shown.Count == 0) return 0;
                renderer.Draw(small, CameraAlong(way, (body with { Parts = body.Parts.Where(b => shown.Contains(b.Key)).ToDictionary() }).Outline(p.World, false).ToList()), body, p.World, null, only: shown);
                return shown.Count(s => renderer.CountOf(new HashSet<string> { s }) > 0);
            });
        }
    }

    private static View ViewAlong(Vector3 axis, Vector3 from)
    {
        static Vector3 Forward(View view) => new Camera(view.Yaw, view.Pitch, 1, Vector3.Zero).Forward;
        float Seen(View view) => MathF.Abs(Vector3.Dot(axis, Forward(view)));
        var views = Around.Select(n => View.All.First(v => v.Name == n)).ToList();
        var best = views.Max(Seen);
        return best < LeastSeen ? View.All.First(v => v.Name == "top")
            : views.Where(v => Seen(v) >= best - AboutTheSame).MaxBy(v => MathF.Round(-Vector3.Dot(from, Forward(v)), 1))!;
    }

    public static string InWords(Rig body, Rig? beside) => $"{Height(body)} high{(beside is null ? "" : $", {beside.Name} {Height(beside)}")}";

    private static string Height(Rig body) => BodyFit.HeightOf(body).ToString("0.0#", CultureInfo.InvariantCulture);

    private static Xf Beside(Rig body, Rig other, int axis)
    {
        var (low, high) = Bounds(body);
        var (otherLow, otherHigh) = Bounds(other);
        var place = new Vector3(0, low.Y - otherLow.Y, 0);
        place[axis] = high[axis] - otherLow[axis] + (high - low + otherHigh - otherLow).Length() / 2 * Apart;
        return new Xf(place, Quaternion.Identity);
    }

    private static (Vector3 Low, Vector3 High) Bounds(Rig body)
    {
        var points = body.Outline(body.RestOnItsOwn(), false).ToList();
        return (points.Aggregate(Vector3.Min), points.Aggregate(Vector3.Max));
    }
}
