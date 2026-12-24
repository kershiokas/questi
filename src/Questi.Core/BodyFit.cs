using System.Numerics;

namespace Questi.Core;

public static class BodyFit
{
    public const double LeastHeight = 0.05;
    public const double MostHeight = 500;

    public static Quaternion TurnOf(int degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180);

    public static int Whole(int degrees)
    {
        if (degrees % 90 != 0) throw new ProjectProblem("A body turns in steps of 90 degrees.");
        return (degrees % 360 + 360) % 360;
    }

    public static float HeightOf(Rig body)
    {
        if (body.Parts.Count == 0) return 0;
        var heights = body.Outline(body.RestOnItsOwn(), false).Select(p => p.Y).ToList();
        return heights.Max() - heights.Min();
    }

    public static double ScaleFor(Rig asInFile, double height)
    {
        if (!(height >= LeastHeight && height <= MostHeight)) throw new ProjectProblem($"The height must be between {LeastHeight.ToString(System.Globalization.CultureInfo.InvariantCulture)} and {MostHeight}.");
        var now = HeightOf(asInFile);
        return now > 0 ? Math.Round(height / now, 6) : throw new ProjectProblem($"{asInFile.Name} has no height.");
    }

    public static Rig Fitted(Rig body, int degrees, double scale)
    {
        if (degrees == 0 && scale == 1) return body;
        var (turn, size) = (TurnOf(degrees), (float)scale);
        var swaps = degrees % 180 != 0;
        Vector3 Place(Vector3 point) => Vector3.Transform(point, turn) * size;
        return body with
        {
            Joints = body.Joints.Select(j => j with { C0 = Fit(j.C0, turn, size), InverseC1 = Fit(j.InverseC1, turn, size), Frame = Quaternion.Normalize(turn * j.Frame) }).ToList(),
            Parts = body.Parts.ToDictionary(p => p.Key, p => (swaps ? new Vector3(p.Value.Z, p.Value.Y, p.Value.X) : p.Value) * size),
            Meshes = body.Meshes.ToDictionary(p => p.Key, p => (IReadOnlyList<Mesh>)p.Value.Select(m => m with
            {
                Points = m.Points.Select(Place).ToArray(), Normals = m.Normals.Select(n => Vector3.Transform(n, turn)).ToArray(),
            }).ToList()),
            Skins = body.Skins.Select(s => s.Turned(turn, size)).ToList(),
        };
    }

    public static Xf Fit(Xf place, Quaternion turn, float scale) =>
        new(Vector3.Transform(place.Position, turn) * scale, Quaternion.Normalize(turn * place.Rotation * Quaternion.Conjugate(turn)));
}
