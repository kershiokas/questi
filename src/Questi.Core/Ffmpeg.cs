using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Questi.Core;

public sealed record VideoFacts(double Length, double Rate, int Width, int Height);

internal static class Ffmpeg
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(2);

    private static readonly Lazy<string?> Place = new(() =>
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var own = Path.Combine(folder.FullName, "external", "ffmpeg");
            if (File.Exists(Path.Combine(own, "ffmpeg.exe"))) return own;
        }
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .FirstOrDefault(p => p.Length > 0 && File.Exists(Path.Combine(p, "ffmpeg.exe")) && File.Exists(Path.Combine(p, "ffprobe.exe")));
    });

    public static bool IsThere => Place.Value is not null;

    public static VideoFacts Examine(string file)
    {
        var bytes = Run("ffprobe.exe", ["-v", "error", "-protocol_whitelist", "file,pipe", "-select_streams", "v:0",
            "-show_entries", "stream=width,height,avg_frame_rate,r_frame_rate,duration,sample_aspect_ratio:stream_side_data=rotation:format=duration",
            "-of", "json", "-i", file]);
        using var json = JsonDocument.Parse(bytes);
        if (!json.RootElement.TryGetProperty("streams", out var streams) || streams.GetArrayLength() == 0)
            throw new ProjectProblem($"{Path.GetFileName(file)} has no video in it.");
        var stream = streams[0];
        var length = Number(stream, "duration") ?? (json.RootElement.TryGetProperty("format", out var format) ? Number(format, "duration") : null)
            ?? throw new ProjectProblem($"The length of {Path.GetFileName(file)} is not known.");
        var rate = Ratio(stream, "avg_frame_rate") ?? Ratio(stream, "r_frame_rate") ?? 30;
        var width = (int)Math.Round(stream.GetProperty("width").GetInt32() * (Ratio(stream, "sample_aspect_ratio") ?? 1));
        var height = stream.GetProperty("height").GetInt32();
        var turned = stream.TryGetProperty("side_data_list", out var extras)
            && extras.EnumerateArray().Any(e => e.TryGetProperty("rotation", out var r) && Math.Abs(r.GetDouble()) % 180 == 90);
        return turned ? new VideoFacts(length, rate, height, width) : new VideoFacts(length, rate, width, height);
    }

    public static Picture? ReadFrame(string file, double time, int width, int height)
    {
        var bytes = Run("ffmpeg.exe", ["-v", "error", "-nostdin", "-protocol_whitelist", "file,pipe", "-ss", Seconds(time), "-i", file,
            "-map", "0:v:0", "-frames:v", "1", "-vf", $"scale={width}:{height}", "-f", "rawvideo", "-pix_fmt", "bgra", "pipe:1"]);
        if (bytes.Length < width * height * 4) return null;
        var picture = new Picture(width, height);
        MemoryMarshal.Cast<byte, uint>(bytes.AsSpan(0, width * height * 4)).CopyTo(picture.Pixels);
        return picture;
    }

    public static IReadOnlyList<byte[]> ReadSmallGray(string file, double from, double to, double rate, int width, int height)
    {
        var bytes = Run("ffmpeg.exe", ["-v", "error", "-nostdin", "-protocol_whitelist", "file,pipe", "-ss", Seconds(from), "-t", Seconds(to - from), "-i", file,
            "-map", "0:v:0", "-vf", $"fps={rate.ToString(CultureInfo.InvariantCulture)},scale={width}:{height}", "-f", "rawvideo", "-pix_fmt", "gray", "pipe:1"]);
        var size = width * height;
        return Enumerable.Range(0, bytes.Length / size).Select(i => bytes.AsSpan(i * size, size).ToArray()).ToList();
    }

    private static byte[] Run(string program, string[] arguments)
    {
        if (Place.Value is not { } folder)
            throw new ProjectProblem("Reading videos needs ffmpeg. Put ffmpeg.exe and ffprobe.exe in the folder external\\ffmpeg of Questi.");
        var start = new ProcessStartInfo(Path.Combine(folder, program))
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new ProjectProblem($"{program} did not start.");
        process.StandardInput.Close();
        var complaint = process.StandardError.ReadToEndAsync();
        using var output = new MemoryStream();
        var reading = process.StandardOutput.BaseStream.CopyToAsync(output);
        if (!process.WaitForExit(LongestWait))
        {
            process.Kill(true);
            throw new ProjectProblem($"{program} took longer than {LongestWait.TotalMinutes:0} minutes and was stopped.");
        }
        reading.Wait();
        if (process.ExitCode != 0)
            throw new ProjectProblem($"The video could not be read. {complaint.Result.Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim()}");
        return output.ToArray();
    }

    private static string Seconds(double time) => Math.Max(0, time).ToString("0.######", CultureInfo.InvariantCulture);

    private static double? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static double? Ratio(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.GetString()?.Split('/', ':') is not [var top, var bottom]) return null;
        return double.TryParse(top, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
            && double.TryParse(bottom, NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && a > 0 && b > 0 ? a / b : null;
    }
}
