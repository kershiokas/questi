using System.Globalization;
using System.Text.Json.Serialization;

namespace Questi.Core;

public enum ReferenceKind
{
    Video,
    Animated,
    Pictures,
}

public enum CopyWhat
{
    Pose,
    Timing,
    Feel,
}

public sealed record Crop(double X, double Y, double Width, double Height)
{
    public static Crop Whole { get; } = new(0, 0, 1, 1);

    public static Crop Between(double x1, double y1, double x2, double y2)
    {
        var (left, right) = (Math.Clamp(Math.Min(x1, x2), 0, 1), Math.Clamp(Math.Max(x1, x2), 0, 1));
        var (top, bottom) = (Math.Clamp(Math.Min(y1, y2), 0, 1), Math.Clamp(Math.Max(y1, y2), 0, 1));
        return new Crop(Math.Round(left, 4), Math.Round(top, 4), Math.Round(right - left, 4), Math.Round(bottom - top, 4));
    }

    [JsonIgnore]
    public bool IsUsable => X >= 0 && Y >= 0 && Width >= 0.02 && Height >= 0.02 && X + Width <= 1.0001 && Y + Height <= 1.0001;
}

public sealed record Reference(
    int Id, string Name, string Note, ReferenceKind Kind, IReadOnlyList<string> Files,
    double Length, double Rate, int Width, int Height,
    double From, double To, Crop Crop, IReadOnlyList<double> Frames)
{
    [JsonIgnore]
    public bool HasTime => Kind != ReferenceKind.Pictures;

    public string MomentInWords(double time) => HasTime
        ? string.Create(CultureInfo.InvariantCulture, $"{time:0.000} s")
        : string.Create(CultureInfo.InvariantCulture, $"picture {time + 1:0}");

    public string FrameInWords(double time)
    {
        var index = Frames.Select((t, i) => (Time: t, Index: i)).Where(f => Math.Abs(f.Time - time) < 1e-6).Select(f => f.Index + 1).FirstOrDefault();
        return index > 0 && HasTime ? $"{index}  {MomentInWords(time)}" : MomentInWords(time);
    }
}

public sealed record ReferenceBook(int NextId, IReadOnlyList<Reference> References)
{
    public static ReferenceBook Empty { get; } = new(1, []);

    public Reference Find(int id) => References.FirstOrDefault(r => r.Id == id)
        ?? throw new ProjectProblem(References.Count == 0
            ? "The project has no references yet."
            : $"There is no reference {id}. There are: {string.Join(", ", References.Select(r => $"{r.Id} {r.Name}"))}.");

    public ReferenceBook Replace(Reference changed)
    {
        Find(changed.Id);
        return this with { References = References.Select(r => r.Id == changed.Id ? changed : r).ToList() };
    }
}

public sealed record Likeness(int Reference, string Name, IReadOnlyList<double> Times, Crop Crop, IReadOnlyList<CopyWhat> Copy, Angle Angle);
