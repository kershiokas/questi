using System.Numerics;

namespace Questi.Core;

public sealed record Mesh(
    Vector3[] Points,
    Vector3[] Normals,
    Vector2[] TexturePoints,
    int[] Corners,
    Vector3 Color,
    Picture? Texture,
    bool TwoSided);
