using System.Numerics;

namespace Questi.Core;

public static class Sides
{
    private const string Left = "Left";
    private const string Right = "Right";

    public static (bool IsLeft, string Name)? Split(string part) =>
        part.StartsWith(Left) ? (true, part[Left.Length..])
        : part.StartsWith(Right) ? (false, part[Right.Length..])
        : null;

    public static string Other(string part) =>
        Split(part) is { } split ? (split.IsLeft ? Right : Left) + split.Name : part;
}

public readonly record struct PartAngles(double Bend, double Side, double Twist);

public sealed class BodyAngles(Rig body)
{
    private readonly HashSet<string> _standing = body.Joints.Where(j => j.InverseC1.Position.Y > -0.01f).Select(j => j.Part).ToHashSet();

    public Anatomy Anatomy { get; } = new(body);

    public PartAngles Read(string part, Quaternion turn)
    {
        var length = Math.Sqrt((double)turn.Y * turn.Y + (double)turn.W * turn.W);
        var twist = length < 1e-6 ? Quaternion.Identity : new Quaternion(0, (float)(turn.Y / length), 0, (float)(turn.W / length));
        if (twist.W < 0) twist = -twist;
        var swing = turn * Quaternion.Conjugate(twist);
        if (swing.W < 0) swing = -swing;
        var half = new Vector3(swing.X, swing.Y, swing.Z).Length();
        var scale = half < 1e-9 ? 0 : 2 * Math.Atan2(half, swing.W) * 180 / Math.PI / half;
        var (forward, outward) = Signs(part);
        return new PartAngles(forward * swing.X * scale, outward * swing.Z * scale, outward * 2 * Math.Atan2(twist.Y, twist.W) * 180 / Math.PI);
    }

    public Quaternion Turn(string part, PartAngles angles)
    {
        var (forward, outward) = Signs(part);
        var swing = Xf.FromRotationVector(new Vector3((float)(forward * angles.Bend), 0, (float)(outward * angles.Side))).Rotation;
        var twist = Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)(outward * angles.Twist * Math.PI / 180));
        return Quaternion.Normalize(swing * twist);
    }

    private (int Forward, int Outward) Signs(string part) =>
        (_standing.Contains(part) ? -1 : 1, Anatomy.IsLeft(part) ? -1 : 1);
}
