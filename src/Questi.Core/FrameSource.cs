using System.Runtime.InteropServices;
using SkiaSharp;

namespace Questi.Core;

public abstract class FrameSource
{
    public const int MostHeight = 720;

    private const int SmallWidth = 96;
    private const int MostLooks = 900;

    private static readonly string[] Videos = [".mp4", ".mov", ".webm", ".mkv", ".avi", ".m4v", ".wmv"];
    private static readonly string[] Stills = [".png", ".jpg", ".jpeg", ".webp", ".bmp"];

    public static IReadOnlyList<string> KnownEndings { get; } = [.. Videos, ".gif", .. Stills];

    public abstract double Length { get; }
    public abstract double Rate { get; }
    public abstract int Width { get; }
    public abstract int Height { get; }

    public static ReferenceKind KindOf(IReadOnlyList<string> files)
    {
        if (files.Count == 0) throw new ProjectProblem("No file was chosen.");
        var endings = files.Select(f => Path.GetExtension(f).ToLowerInvariant()).ToList();
        if (endings.FirstOrDefault(e => !KnownEndings.Contains(e)) is { } unknown)
            throw new ProjectProblem($"Files ending in {(unknown.Length > 0 ? unknown : "nothing")} cannot be used. These can: {string.Join(" ", KnownEndings)}");
        if (endings.All(Stills.Contains)) return ReferenceKind.Pictures;
        if (files.Count > 1) throw new ProjectProblem("Add videos and GIFs one at a time. Only pictures can be added as a group.");
        return endings[0] == ".gif" ? ReferenceKind.Animated : ReferenceKind.Video;
    }

    public static FrameSource Open(IReadOnlyList<string> files) => KindOf(files) switch
    {
        ReferenceKind.Video => new VideoSource(files[0]),
        ReferenceKind.Animated => new GifSource(files[0]),
        _ => new PictureSource(files),
    };

    public abstract Picture Read(double time);

    public IReadOnlyList<Picture> Read(IReadOnlyList<double> times)
    {
        var pictures = new Picture[times.Count];
        try
        {
            Parallel.For(0, times.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => pictures[i] = Read(times[i]));
        }
        catch (AggregateException problems)
        {
            throw problems.Flatten().InnerExceptions[0];
        }
        return pictures;
    }

    public virtual double Snap(double time) => Math.Clamp(Math.Round(time * Rate) / Rate, 0, LastMoment);

    public virtual double LastMoment => Math.Max(0, Math.Floor(Length * Rate + 1e-6 - 1) / Rate);

    public virtual IReadOnlyList<double> PickFrames(double from, double to, Crop crop, int count, bool even)
    {
        (from, to) = (Snap(from), Snap(to));
        if (count < 2 || to <= from) return [from];
        var most = (int)Math.Round((to - from) * Rate) + 1;
        count = Math.Min(count, most);
        var steps = Math.Min(MostLooks, most - 1);
        var times = Enumerable.Range(0, steps + 1).Select(i => from + (to - from) * i / steps).ToList();
        var moved = new double[times.Count];
        if (!even)
        {
            var small = ReadSmall(from, to, steps / (to - from));
            for (var i = 1; i < times.Count; i++)
                moved[i] = moved[i - 1] + (i < small.Count ? Difference(small[i - 1], small[i], crop) : 0);
        }
        return Moments.Spread(times, moved, count).Select(Snap).Distinct().Order().ToList();
    }

    protected int SmallHeight => Math.Max(8, SmallWidth * Height / Math.Max(1, Width));

    protected static int SmallColumns => SmallWidth;

    protected abstract IReadOnlyList<byte[]> ReadSmall(double from, double to, double rate);

    protected static (int Width, int Height) Limited(int width, int height)
    {
        if (height <= MostHeight) return (width, height);
        return (Math.Max(2, (int)Math.Round((double)width * MostHeight / height)), MostHeight);
    }

    private double Difference(byte[] a, byte[] b, Crop crop)
    {
        var (left, right) = ((int)(crop.X * SmallWidth), Math.Min(SmallWidth, (int)Math.Ceiling((crop.X + crop.Width) * SmallWidth)));
        var (top, bottom) = ((int)(crop.Y * SmallHeight), Math.Min(SmallHeight, (int)Math.Ceiling((crop.Y + crop.Height) * SmallHeight)));
        var sum = 0;
        for (var y = top; y < bottom; y++)
            for (var x = left; x < right; x++)
            {
                var change = Math.Abs(a[y * SmallWidth + x] - b[y * SmallWidth + x]);
                if (change > 6) sum += change;
            }
        return sum;
    }
}

internal sealed class VideoSource(string file) : FrameSource
{
    private readonly VideoFacts _facts = Ffmpeg.Examine(file);

    public override double Length => _facts.Length;
    public override double Rate => Math.Min(_facts.Rate, 240);
    public override int Width => _facts.Width;
    public override int Height => _facts.Height;

    public override Picture Read(double time)
    {
        var (width, height) = Limited(Width, Height);
        time = Snap(time);
        for (var earlier = 0; earlier < 8; earlier++)
            if (Ffmpeg.ReadFrame(file, time - (earlier + 0.5) / Rate, width, height) is { } picture) return picture;
        throw new ProjectProblem(FormattableString.Invariant($"{Path.GetFileName(file)} has no readable frame at {time:0.000} s."));
    }

    protected override IReadOnlyList<byte[]> ReadSmall(double from, double to, double rate) =>
        Ffmpeg.ReadSmallGray(file, from, to + 1 / Rate, rate, SmallColumns, SmallHeight);
}

internal sealed class GifSource : FrameSource
{
    private const int MostFrames = 600;

    private readonly List<Picture> _frames = [];
    private readonly List<double> _starts = [];

    public GifSource(string file)
    {
        using var codec = SKCodec.Create(file) ?? throw new ProjectProblem($"{Path.GetFileName(file)} could not be read.");
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        (Width, Height) = Limited(info.Width, info.Height);
        var details = codec.FrameInfo;
        if (details.Length > MostFrames) throw new ProjectProblem($"The GIF has {details.Length} frames, {MostFrames} is the most.");
        using var bitmap = new SKBitmap(info);
        var time = 0.0;
        for (var i = 0; i < Math.Max(1, details.Length); i++)
        {
            var options = details.Length == 0 ? new SKCodecOptions() : new SKCodecOptions(i, i > 0 && details[i].RequiredFrame == i - 1 ? i - 1 : -1);
            var result = codec.GetPixels(info, bitmap.GetPixels(), options);
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) throw new ProjectProblem($"Frame {i + 1} of the GIF could not be read.");
            _starts.Add(time);
            _frames.Add(Picture.From(bitmap, Crop.Whole, Width, Height));
            time += details.Length == 0 ? 0.1 : (details[i].Duration > 10 ? details[i].Duration : 100) / 1000.0;
        }
        Length = time;
        Rate = Math.Clamp(_frames.Count / time, 1, 100);
    }

    public override double Length { get; }
    public override double Rate { get; }
    public override int Width { get; }
    public override int Height { get; }

    public override double LastMoment => _starts[^1];

    public override double Snap(double time) => _starts[IndexAt(time)];

    public override Picture Read(double time) => _frames[IndexAt(time)];

    protected override IReadOnlyList<byte[]> ReadSmall(double from, double to, double rate) =>
        Enumerable.Range(0, (int)Math.Round((to - from) * rate) + 1).Select(i => Read(from + i / rate).ToSmallGray(SmallColumns, SmallHeight)).ToList();

    private int IndexAt(double time) => Math.Max(0, _starts.FindLastIndex(s => s <= time + 1e-6));
}

internal sealed class PictureSource : FrameSource
{
    private readonly IReadOnlyList<string> _files;

    public PictureSource(IReadOnlyList<string> files)
    {
        _files = files;
        var first = Read(0);
        (Width, Height) = (first.Width, first.Height);
    }

    public override double Length => _files.Count;
    public override double Rate => 1;
    public override int Width { get; }
    public override int Height { get; }

    public override Picture Read(double time)
    {
        var file = _files[(int)Math.Clamp(Math.Round(time), 0, _files.Count - 1)];
        using var bitmap = SKBitmap.Decode(file) ?? throw new ProjectProblem($"{Path.GetFileName(file)} could not be read as a picture.");
        var (width, height) = Limited(bitmap.Width, bitmap.Height);
        return Picture.From(bitmap, Crop.Whole, width, height);
    }

    public override IReadOnlyList<double> PickFrames(double from, double to, Crop crop, int count, bool even) =>
        Enumerable.Range(0, _files.Count).Select(i => (double)i).Where(i => i >= from - 1e-6 && i <= to + 1e-6).ToList();

    protected override IReadOnlyList<byte[]> ReadSmall(double from, double to, double rate) => [];
}
