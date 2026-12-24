using System.Collections.Concurrent;
using System.Numerics;
using System.Text.Json;

namespace Questi.Core;

public enum TipEnd
{
    Auto,
    Far,
    Near,
    None,
}

public sealed record ObjectSettings(TipEnd Tip = TipEnd.Auto);

public static class ObjectModel
{
    public const string Ending = ".glb";

    public const string SettingsEnding = ".settings";
    private const int MostTriangles = 100_000;
    private const float SmallestSide = 1.5f;
    private const float BiggestSide = 8;
    private const float UsualSide = 3;
    private const float LongShape = 2;
    private const float BladeStart = 0.3f;
    private const float EndShare = 0.03f;

    private static readonly ConcurrentDictionary<string, (DateTime Changed, IReadOnlyList<Mesh> Meshes)> Known = new(StringComparer.OrdinalIgnoreCase);

    public static HeldObject Load(string path)
    {
        var changed = File.GetLastWriteTimeUtc(path);
        if (!Known.TryGetValue(path, out var known) || known.Changed != changed) Known[path] = known = (changed, GlbFile.LoadMeshes(path));
        return Build(Path.GetFileNameWithoutExtension(path), known.Meshes, ReadSettings(path).Tip) with { File = path };
    }

    public static ObjectSettings ReadSettings(string path)
    {
        var settings = Path.ChangeExtension(path, SettingsEnding);
        return File.Exists(settings) ? ProjectFiles.Read<ObjectSettings>(settings) : new ObjectSettings();
    }

    public static void WriteSettings(string path, ObjectSettings settings) => ProjectFiles.Write(Path.ChangeExtension(path, SettingsEnding), settings);

    public static HeldObject Build(string name, IReadOnlyList<Mesh> meshes, TipEnd wanted)
    {
        var triangles = meshes.Sum(m => m.Corners.Length / 3);
        if (triangles == 0) throw new InvalidDataException("The file has nothing to show in it.");
        if (triangles > MostTriangles)
            throw new InvalidDataException(FormattableString.Invariant($"The object has {triangles:N0} triangles, {MostTriangles:N0} is the most. In Blender, the Decimate modifier makes it simpler."));
        var points = meshes.SelectMany(m => m.Points).ToList();
        var (low, high) = (points.Aggregate(Vector3.Min), points.Aggregate(Vector3.Max));
        var size = high - low;
        var longest = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
        if (!(longest > 0) || !float.IsFinite(longest)) throw new InvalidDataException("The object has no size.");
        var near = new Vector3(longest * 0.1f);
        var grip = Vector3.Clamp(Vector3.Zero, low - near, high + near) == Vector3.Zero ? Vector3.Zero : (low + high) / 2;
        var scale = longest is >= SmallestSide and <= BiggestSide ? 1 : UsualSide / longest;
        Vector3 Fit(Vector3 point) => (point - grip) * scale;

        var center = Fit((low + high) / 2);
        var whole = new Prop(name, "", size * scale, new Xf(center, Quaternion.Identity), null, null,
            meshes.Select(m => m with { Points = m.Points.Select(p => Fit(p) - center).ToArray() }).ToList());

        var axis = longest == size.X ? 0 : longest == size.Y ? 1 : 2;
        var second = Enumerable.Range(0, 3).Where(i => i != axis).Max(i => size[i]);
        var tip = wanted != TipEnd.Auto ? wanted : longest > second * LongShape ? TipEnd.Far : TipEnd.None;
        if (tip == TipEnd.None) return new HeldObject(name, [whole]) { Tip = tip };
        var farIsHigh = high[axis] - grip[axis] >= grip[axis] - low[axis];
        var up = farIsHigh == (tip == TipEnd.Far);
        var (from, to) = (grip[axis] + ((up ? high : low)[axis] - grip[axis]) * BladeStart, (up ? high : low)[axis]);
        var blade = Slice(meshes, axis, from, to);
        var (bladeLow, bladeHigh) = (blade.Aggregate(Vector3.Min), blade.Aggregate(Vector3.Max));
        var middle = Fit((bladeLow + bladeHigh) / 2);
        var atEnd = blade.Where(p => MathF.Abs(p[axis] - to) <= longest * EndShare).ToList();
        var end = Fit((atEnd.Aggregate(Vector3.Min) + atEnd.Aggregate(Vector3.Max)) / 2);
        var start = end;
        start[axis] = Fit(new Vector3(from))[axis];
        var edge = new Prop("Blade", "", (bladeHigh - bladeLow) * scale, new Xf(middle, Quaternion.Identity), start - middle, end - middle, []);
        return new HeldObject(name, [whole, edge]) { Tip = tip, InHand = new Xf(Vector3.Zero, Xf.Between(Vector3.Normalize(end), -Vector3.UnitZ)) };
    }

    private static List<Vector3> Slice(IReadOnlyList<Mesh> meshes, int axis, float from, float to)
    {
        var (low, high) = (MathF.Min(from, to), MathF.Max(from, to));
        var inside = new List<Vector3>();
        foreach (var mesh in meshes)
            for (var i = 0; i + 2 < mesh.Corners.Length; i += 3)
                for (var side = 0; side < 3; side++)
                {
                    var (a, b) = (mesh.Points[mesh.Corners[i + side]], mesh.Points[mesh.Corners[i + (side + 1) % 3]]);
                    if (a[axis] >= low && a[axis] <= high) inside.Add(a);
                    if ((a[axis] - from) * (b[axis] - from) < 0) inside.Add(Vector3.Lerp(a, b, (from - a[axis]) / (b[axis] - a[axis])));
                }
        return inside;
    }
}
