using System.Numerics;

namespace Questi.Core;

public readonly record struct Xf(Vector3 Position, Quaternion Rotation)
{
    public static readonly Xf Identity = new(Vector3.Zero, Quaternion.Identity);

    public static Xf operator *(Xf parent, Xf child) => new(
        parent.Position + Vector3.Transform(child.Position, parent.Rotation),
        Quaternion.Normalize(parent.Rotation * child.Rotation));

    public Vector3 Apply(Vector3 point) => Position + Vector3.Transform(point, Rotation);

    public Vector3 Turn(Vector3 direction) => Vector3.Transform(direction, Rotation);

    public Xf Inverse()
    {
        var back = Quaternion.Conjugate(Rotation);
        return new Xf(Vector3.Transform(-Position, back), back);
    }

    public static Xf Blend(Xf from, Xf to, float amount) => new(
        Vector3.Lerp(from.Position, to.Position, amount),
        Quaternion.Normalize(Quaternion.Slerp(from.Rotation, to.Rotation, amount)));

    public double DegreesTo(Xf other)
    {
        var turn = Quaternion.Conjugate(Rotation) * other.Rotation;
        var axis = Math.Sqrt((double)turn.X * turn.X + (double)turn.Y * turn.Y + (double)turn.Z * turn.Z);
        return 2 * Math.Atan2(axis, Math.Abs((double)turn.W)) * 180 / Math.PI;
    }

    public static Xf FromRotationVector(Vector3 degrees, Vector3 position = default)
    {
        var angle = degrees.Length();
        return angle < 1e-6f
            ? new Xf(position, Quaternion.Identity)
            : new Xf(position, Quaternion.CreateFromAxisAngle(degrees / angle, Radians(angle)));
    }

    public static Xf FromYawPitchRoll(float yaw, float pitch, float roll)
    {
        var y = Quaternion.CreateFromAxisAngle(Vector3.UnitY, Radians(yaw));
        var x = Quaternion.CreateFromAxisAngle(Vector3.UnitX, Radians(pitch));
        var z = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, Radians(roll));
        return new Xf(Vector3.Zero, Quaternion.Normalize(y * x * z));
    }

    public static Xf FromCFrame(IReadOnlyList<float> n)
    {
        if (n.Count != 12) throw new InvalidDataException($"A CFrame needs 12 numbers, found {n.Count}.");
        var transposed = new Matrix4x4(
            n[3], n[6], n[9], 0,
            n[4], n[7], n[10], 0,
            n[5], n[8], n[11], 0,
            0, 0, 0, 1);
        return new Xf(
            new Vector3(n[0], n[1], n[2]),
            Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(transposed)));
    }

    private static float Radians(float degrees) => degrees * MathF.PI / 180f;
}
