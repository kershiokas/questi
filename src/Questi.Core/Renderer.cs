using System.Numerics;
using System.Runtime.InteropServices;

namespace Questi.Core;

public readonly record struct Hit(string Part, Vector3 Point);

public sealed class Renderer
{
    private const int Detail = 2;
    private const int BandHeight = 32;
    private const float NearLimit = 0.1f;
    private const uint Background = 0xFF14161A;
    private const uint HighlightEdge = 0xFFFF3B3F;
    private const int NoPart = -1;
    private const int NoSkin = -1;
    private const float SamePlaneStep = 2e-5f;

    private static readonly ParallelOptions FewCores = new() { MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) };

    private static readonly Vector3 LightDirection = Vector3.Normalize(new Vector3(0.45f, 0.8f, -0.4f));

    private static readonly (int A, int B, int C, int D, Vector3 Normal)[] Faces =
    [
        (0, 2, 6, 4, -Vector3.UnitX),
        (1, 3, 7, 5, Vector3.UnitX),
        (0, 1, 5, 4, -Vector3.UnitY),
        (2, 3, 7, 6, Vector3.UnitY),
        (0, 1, 3, 2, -Vector3.UnitZ),
        (4, 5, 7, 6, Vector3.UnitZ),
    ];

    private static readonly Vector3 PathColor = new(255, 214, 60);

    private readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C, uint Color, int Part, int Skin = NoSkin);

    private readonly record struct Skin(
        Picture? Texture, Vector3 Color, Vector2 UvA, Vector2 UvB, Vector2 UvC, float LightA, float LightB, float LightC);

    private readonly List<Triangle> _triangles = [];
    private readonly List<Skin> _skins = [];
    private readonly List<string> _names = [];
    private bool[] _highlighted = [];
    private int _width;
    private int _height;
    private uint[] _colors = [];
    private float[] _nearness = [];
    private int[] _parts = [];

    private Vector3 _eye;
    private Vector3 _forward;
    private Vector3 _right;
    private Vector3 _up;
    private float _scale;

    public void Draw(Picture picture, Camera camera, Rig rig, IReadOnlyDictionary<string, Xf> world, float? floor,
        IReadOnlyList<IReadOnlyList<Vector3>>? paths = null, string? highlight = null, float unitsHigh = 1)
    {
        Prepare(picture, camera, unitsHigh);
        _names.Clear();
        if (floor is { } height && _eye.Y > height) AddFloor(height);
        var part = 0;
        foreach (var (name, size) in rig.Parts)
        {
            if (!world.TryGetValue(name, out var place)) continue;
            if (rig.Meshes.TryGetValue(name, out var meshes))
                foreach (var mesh in meshes) AddMesh(place, mesh, part);
            else
                AddBox(place, size, BodyColor(name), part);
            _names.Add(name);
            part++;
        }
        foreach (var prop in rig.Props)
        {
            if (!world.TryGetValue(prop.Owner, out var place)) continue;
            AddBox(place * prop.Offset, prop.Size, PropColor(prop.Name), part++);
            _names.Add(prop.PlaceName);
        }
        _highlighted = _names.Select(n => n == highlight).ToArray();
        foreach (var path in paths ?? [])
            for (var i = 1; i < path.Count; i++) AddLine(path[i - 1], path[i], PathColor, 1);
        Parallel.For(0, (_height + BandHeight - 1) / BandHeight, FewCores, FillBand);
        Shrink(picture);
    }

    public string? PartAt(int x, int y) => HitAt(x, y)?.Part;

    public Hit? HitAt(int x, int y)
    {
        if (x < 0 || y < 0 || x * Detail >= _width || y * Detail >= _height) return null;
        var pixel = y * Detail * _width + x * Detail;
        if (_parts[pixel] == NoPart) return null;
        var depth = 1 / _nearness[pixel];
        var across = (x * Detail + 0.5f - _width / 2f) / _scale * depth;
        var along = (_height / 2f - y * Detail - 0.5f) / _scale * depth;
        return new Hit(_names[_parts[pixel]], _eye + _forward * depth + _right * across + _up * along);
    }

    private void Prepare(Picture picture, Camera camera, float unitsHigh)
    {
        _triangles.Clear();
        _skins.Clear();
        _width = picture.Width * Detail;
        _height = picture.Height * Detail;
        if (_colors.Length != _width * _height)
        {
            _colors = new uint[_width * _height];
            _nearness = new float[_width * _height];
            _parts = new int[_width * _height];
        }
        _eye = camera.Eye;
        _forward = camera.Forward;
        (_right, _up) = camera.Sides;
        _scale = _height / 2f / unitsHigh / Camera.Slope;
    }

    private static Vector3 BodyColor(string part) =>
        part.StartsWith("Left") ? new Vector3(118, 132, 150)
        : part.StartsWith("Right") ? new Vector3(196, 178, 158)
        : part == "Head" ? new Vector3(222, 222, 220)
        : new Vector3(168, 170, 174);

    private static Vector3 PropColor(string prop) =>
        prop == "BladeBody" ? new Vector3(238, 243, 250) : new Vector3(74, 78, 86);

    private void AddFloor(float height)
    {
        const int reach = 8;
        for (var line = -reach; line <= reach; line++)
            for (var step = -reach; step < reach; step++)
            {
                AddFloorLine(new Vector3(line, height, step), new Vector3(line, height, step + 1));
                AddFloorLine(new Vector3(step, height, line), new Vector3(step + 1, height, line));
            }
    }

    private void AddFloorLine(Vector3 from, Vector3 to)
    {
        var middle = (from + to) / 2;
        var fade = Math.Clamp(1 - new Vector2(middle.X, middle.Z).Length() / 8.5f, 0, 1);
        if (fade > 0) AddLine(from, to, Vector3.Lerp(new Vector3(20, 22, 26), new Vector3(66, 71, 82), fade), 0.5f);
    }

    private void AddLine(Vector3 from, Vector3 to, Vector3 color, float halfWidth)
    {
        if (!Project(from, out var a) || !Project(to, out var b)) return;
        var along = new Vector2(b.X - a.X, b.Y - a.Y);
        if (along.LengthSquared() < 0.01f) return;
        along = Vector2.Normalize(along);
        var side = new Vector3(-along.Y, along.X, 0) * (Detail * halfWidth);
        var packed = Pack(color);
        _triangles.Add(new Triangle(a - side, b - side, b + side, packed, NoPart));
        _triangles.Add(new Triangle(a - side, b + side, a + side, packed, NoPart));
    }

    private void AddBox(Xf place, Vector3 size, Vector3 color, int part)
    {
        Span<Vector3> corners = stackalloc Vector3[8];
        Span<Vector3> onScreen = stackalloc Vector3[8];
        for (var i = 0; i < 8; i++)
        {
            corners[i] = place.Apply(Box.Corner(size, i));
            if (!Project(corners[i], out onScreen[i])) return;
            onScreen[i].Z *= 1 + part * SamePlaneStep;
        }
        foreach (var face in Faces)
        {
            var normal = place.Turn(face.Normal);
            if (Vector3.Dot(normal, corners[face.A] - _eye) >= 0) continue;
            var shade = Pack(color * Light(normal));
            _triangles.Add(new Triangle(onScreen[face.A], onScreen[face.B], onScreen[face.C], shade, part));
            _triangles.Add(new Triangle(onScreen[face.A], onScreen[face.C], onScreen[face.D], shade, part));
        }
    }

    private void AddMesh(Xf place, Mesh mesh, int part)
    {
        var count = mesh.Points.Length;
        var points = new Vector3[count];
        var normals = new Vector3[count];
        var onScreen = new Vector3[count];
        for (var i = 0; i < count; i++)
        {
            points[i] = place.Apply(mesh.Points[i]);
            normals[i] = place.Turn(mesh.Normals[i]);
            if (!Project(points[i], out onScreen[i])) return;
            onScreen[i].Z *= 1 + part * SamePlaneStep;
        }
        for (var i = 0; i + 2 < mesh.Corners.Length; i += 3)
        {
            var (a, b, c) = (mesh.Corners[i], mesh.Corners[i + 1], mesh.Corners[i + 2]);
            var facesAway = Vector3.Dot(Vector3.Cross(points[b] - points[a], points[c] - points[a]), points[a] - _eye) >= 0;
            if (facesAway && !mesh.TwoSided) continue;
            var side = facesAway ? -1 : 1;
            _triangles.Add(new Triangle(onScreen[a], onScreen[b], onScreen[c], 0, part, _skins.Count));
            _skins.Add(new Skin(
                mesh.Texture,
                mesh.Color,
                mesh.TexturePoints[a] * onScreen[a].Z,
                mesh.TexturePoints[b] * onScreen[b].Z,
                mesh.TexturePoints[c] * onScreen[c].Z,
                Light(normals[a] * side),
                Light(normals[b] * side),
                Light(normals[c] * side)));
        }
    }

    private float Light(Vector3 normal) =>
        0.42f + 0.42f * MathF.Max(0, Vector3.Dot(normal, LightDirection)) + 0.2f * MathF.Max(0, Vector3.Dot(normal, -_forward));

    private bool Project(Vector3 point, out Vector3 onScreen)
    {
        var relative = point - _eye;
        var depth = Vector3.Dot(relative, _forward);
        if (depth < NearLimit)
        {
            onScreen = default;
            return false;
        }
        onScreen = new Vector3(
            _width / 2f + Vector3.Dot(relative, _right) * _scale / depth,
            _height / 2f - Vector3.Dot(relative, _up) * _scale / depth,
            1 / depth);
        return true;
    }

    private void FillBand(int band)
    {
        var top = band * BandHeight;
        var bottom = Math.Min(top + BandHeight, _height);
        var start = top * _width;
        var count = (bottom - top) * _width;
        Array.Fill(_colors, Background, start, count);
        Array.Fill(_nearness, 0, start, count);
        Array.Fill(_parts, NoPart, start, count);
        foreach (ref readonly var triangle in CollectionsMarshal.AsSpan(_triangles)) Fill(triangle, top, bottom);
    }

    private void Fill(in Triangle triangle, int top, int bottom)
    {
        var (a, b, c) = (triangle.A, triangle.B, triangle.C);
        var firstRow = Math.Max(top, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
        var lastRow = Math.Min(bottom - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
        if (firstRow > lastRow) return;
        var firstColumn = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))));
        var lastColumn = Math.Min(_width - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
        var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (MathF.Abs(area) < 1e-6f) return;
        var uAcross = (b.Y - c.Y) / area;
        var vAcross = (c.Y - a.Y) / area;
        var nearAcross = uAcross * (a.Z - c.Z) + vAcross * (b.Z - c.Z);
        for (var y = firstRow; y <= lastRow; y++)
        {
            var py = y + 0.5f;
            var px = firstColumn + 0.5f;
            var u = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) / area;
            var v = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) / area;
            var from = 0f;
            var to = (float)(lastColumn - firstColumn);
            if (!Narrow(u, uAcross, ref from, ref to)
                || !Narrow(v, vAcross, ref from, ref to)
                || !Narrow(1 - u - v, -uAcross - vAcross, ref from, ref to)) continue;
            var first = (int)MathF.Ceiling(from);
            var last = (int)MathF.Floor(to);
            var near = c.Z + u * (a.Z - c.Z) + v * (b.Z - c.Z);
            var pixel = y * _width + firstColumn;
            for (var x = first; x <= last; x++)
            {
                var here = near + x * nearAcross;
                if (here <= _nearness[pixel + x]) continue;
                _nearness[pixel + x] = here;
                _colors[pixel + x] = triangle.Skin == NoSkin
                    ? triangle.Color
                    : Paint(_skins[triangle.Skin], u + x * uAcross, v + x * vAcross, here);
                _parts[pixel + x] = triangle.Part;
            }
        }
    }

    private static uint Paint(in Skin skin, float u, float v, float near)
    {
        var w = 1 - u - v;
        var light = u * skin.LightA + v * skin.LightB + w * skin.LightC;
        if (skin.Texture is not { } texture) return Pack(skin.Color * light);
        var at = (u * skin.UvA + v * skin.UvB + w * skin.UvC) / near;
        var x = (int)((at.X - MathF.Floor(at.X)) * texture.Width);
        var y = (int)((at.Y - MathF.Floor(at.Y)) * texture.Height);
        var color = texture.Pixels[Math.Min(y, texture.Height - 1) * texture.Width + Math.Min(x, texture.Width - 1)];
        return Pack(new Vector3(color >> 16 & 255, color >> 8 & 255, color & 255) * light);
    }

    private static bool Narrow(float value, float across, ref float from, ref float to)
    {
        const float overlap = 0.002f;
        if (across > 0) from = MathF.Max(from, -value / across - overlap);
        else if (across < 0) to = MathF.Min(to, -value / across + overlap);
        else if (value < 0) return false;
        return from <= to;
    }

    private void Shrink(Picture picture) => Parallel.For(0, picture.Height, FewCores, y =>
    {
        for (var x = 0; x < picture.Width; x++)
        {
            var corner = y * Detail * _width + x * Detail;
            if (IsEmpty(corner))
            {
                picture.Pixels[y * picture.Width + x] = Background;
                continue;
            }
            uint red = 0, green = 0, blue = 0;
            for (var dy = 0; dy < Detail; dy++)
                for (var dx = 0; dx < Detail; dx++)
                {
                    var color = Outlined(x * Detail + dx, y * Detail + dy);
                    red += color >> 16 & 255;
                    green += color >> 8 & 255;
                    blue += color & 255;
                }
            const uint samples = Detail * Detail;
            picture.Pixels[y * picture.Width + x] = 0xFF000000 | red / samples << 16 | green / samples << 8 | blue / samples;
        }
    });

    private bool IsEmpty(int corner) =>
        _nearness[corner] == 0 && _nearness[corner + 1] == 0
        && _nearness[corner + _width] == 0 && _nearness[corner + _width + 1] == 0;

    private uint Outlined(int x, int y)
    {
        var pixel = y * _width + x;
        var part = _parts[pixel];
        if (part == NoPart) return _colors[pixel];
        if (_highlighted[part])
            return IsHighlightedInside(x, y) ? (_colors[pixel] >> 1 & 0x7F7F7F) + 0x7F7F7F | 0xFF000000 : HighlightEdge;
        var edge = x + 1 < _width && _parts[pixel + 1] != part
            || y + 1 < _height && _parts[pixel + _width] != part
            || x > 0 && _parts[pixel - 1] != part
            || y > 0 && _parts[pixel - _width] != part;
        return edge ? (_colors[pixel] >> 2 & 0x3F3F3F) * 2 | 0xFF000000 : _colors[pixel];
    }

    private bool IsHighlightedInside(int x, int y)
    {
        const int width = 2;
        for (var dy = -width; dy <= width; dy += width)
            for (var dx = -width; dx <= width; dx += width)
            {
                var (nearX, nearY) = (x + dx, y + dy);
                if (nearX < 0 || nearY < 0 || nearX >= _width || nearY >= _height) continue;
                var part = _parts[nearY * _width + nearX];
                if (part == NoPart || !_highlighted[part]) return false;
            }
        return true;
    }

    private static uint Pack(Vector3 color)
    {
        var c = Vector3.Clamp(color, Vector3.Zero, new Vector3(255));
        return 0xFF000000 | (uint)c.X << 16 | (uint)c.Y << 8 | (uint)c.Z;
    }
}
