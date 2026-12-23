using System.Diagnostics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class VideoFactAttribute : FactAttribute
{
    public VideoFactAttribute()
    {
        if (!File.Exists(ReferenceTests.Ffmpeg)) Skip = "ffmpeg is not in external/ffmpeg on this computer.";
    }
}

public sealed class ReferenceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;

    public static string Ffmpeg => Path.Combine(Data.Folder, "external", "ffmpeg", "ffmpeg.exe");

    public void Dispose() => Directory.Delete(_folder, true);

    [VideoFact]
    public void VideoTimesGiveExactlyTheRightFrame()
    {
        var source = FrameSource.Open([MakeClip("steps.mp4", "geq=lum='16+N*3':cb=128:cr=128", 30, 2)]);
        Assert.Equal(2, source.Length, 2);
        Assert.Equal(30, source.Rate, 2);
        Assert.Equal((160, 90), (source.Width, source.Height));
        foreach (var frame in new[] { 0, 1, 7, 29, 30, 58, 59 })
            Assert.InRange(Brightness(source.Read(frame / 30.0)) - frame * 3 * 255 / 219.0, -2.5, 2.5);
        Assert.InRange(Brightness(source.Read(99)) - 59 * 3 * 255 / 219.0, -2.5, 2.5);
    }

    [VideoFact]
    public void FramesArePickedWhereSomethingHappens()
    {
        var source = FrameSource.Open([MakeClip("jump.mp4", "geq=lum='if(between(X,20+200*max(0,min(1,(T-1)/0.3))-15,20+200*max(0,min(1,(T-1)/0.3))+15),220,30)':cb=128:cr=128", 30, 3)]);
        var picked = source.PickFrames(0, 2.9, Crop.Whole, 9, false);
        var even = source.PickFrames(0, 2.9, Crop.Whole, 9, true);
        Assert.Equal(0, picked[0]);
        Assert.Equal(source.Snap(2.9), picked[^1], 6);
        Assert.True(picked.Count(t => t is >= 0.95 and <= 1.35) >= 4, string.Join(" ", picked));
        Assert.True(even.Count(t => t is >= 0.95 and <= 1.35) <= 2, string.Join(" ", even));
    }

    [VideoFact]
    public void GifFramesKeepTheirTimes()
    {
        var source = FrameSource.Open([MakeClip("steps.gif", "geq=lum='16+N*20':cb=128:cr=128", 10, 1)]);
        Assert.Equal(1, source.Length, 2);
        Assert.Equal(0.9, source.LastMoment, 2);
        Assert.True(Brightness(source.Read(0.75)) > Brightness(source.Read(0.25)) + 60);
        Assert.Equal(0.7, source.Snap(0.75), 2);
    }

    [VideoFact]
    public void ABrokenVideoIsExplained()
    {
        var path = Path.Combine(_folder, "broken.mp4");
        File.WriteAllText(path, "this is not a video");
        Assert.Contains("could not be read", Assert.Throws<ProjectProblem>(() => FrameSource.Open([path])).Message);
    }

    [Fact]
    public void OnlyKnownFilesAndSensibleGroupsAreAccepted()
    {
        Assert.Throws<ProjectProblem>(() => FrameSource.KindOf(["a.txt"]));
        Assert.Throws<ProjectProblem>(() => FrameSource.KindOf(["a.mp4", "b.mp4"]));
        Assert.Equal(ReferenceKind.Pictures, FrameSource.KindOf(["a.png", "b.JPG"]));
    }

    [Fact]
    public void PicturesBecomeAReferenceWithAWall()
    {
        var project = MakeProject();
        var reference = project.AddReference([MakePicture("b.png", 0xFF0000FF), MakePicture("a.png", 0xFFFF0000)], "Poses");
        Assert.Equal([0.0, 1.0], reference.Frames);
        Assert.False(reference.HasTime);
        Assert.Equal("picture 2", reference.FrameInWords(1));
        var source = project.OpenSource(reference);
        Assert.Equal(0xFFFF0000, source.Read(0).Pixels[5]);
        Assert.Equal(0xFF0000FF, source.Read(1).Pixels[5]);
        Assert.True(new FileInfo(project.WallOf(reference.Id)).Length > 500);
        Assert.Equal(2, project.AddReference([MakePicture("c.png", 0xFF00FF00)], "More").Id);
    }

    [Fact]
    public void AReferenceCanBeCopiedToAnotherProject()
    {
        var first = MakeProject();
        first.AddReference([MakePicture("a.png", 0xFFFF0000)], "Guard");
        first.ChangeReferences(b => b.Replace(b.Find(1) with { Note = "Hands high" }));
        var second = MakeProject("second");
        second.AddReference([MakePicture("b.png", 0xFF0000FF)], "Other");
        var copy = second.CopyReference(first, 1);
        Assert.Equal((2, "Guard", "Hands high"), (copy.Id, copy.Name, copy.Note));
        Directory.Delete(first.Folder, true);
        Assert.Equal(0xFFFF0000, second.OpenSource(copy).Read(0).Pixels[5]);
        Assert.True(File.Exists(second.WallOf(2)));
    }

    [Fact]
    public void CroppingCutsTheRightPart()
    {
        var picture = new Picture(100, 100);
        for (var i = 0; i < picture.Pixels.Length; i++) picture.Pixels[i] = i % 100 < 50 ? 0xFFFF0000 : 0xFF0000FF;
        Assert.All(picture.Cut(new Crop(0.6, 0, 0.3, 1), 30, 100).Pixels, p => Assert.Equal(0xFF0000FF, p));
        Assert.False(new Crop(0.9, 0, 0.3, 1).IsUsable);
        Assert.Equal(new Crop(0.2, 0.1, 0.6, 0.5), Crop.Between(0.8, 0.6, 0.2, 0.1));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(24)]
    public void WallsStayReadable(int count)
    {
        foreach (var (width, height) in new[] { (1280, 720), (405, 720), (60, 700) })
        {
            var wall = Wall.Draw(Enumerable.Repeat(new Picture(width, height), count).ToList(), Enumerable.Repeat("x", count).ToList(), Crop.Whole);
            Assert.InRange(wall.Width, 1, 1562);
            Assert.InRange(wall.Height, 1, 1562);
        }
    }

    [Fact]
    public void OurFramesFollowTheTimingOfTheReference()
    {
        var reference = new Reference(1, "R", "", ReferenceKind.Video, ["x.mp4"], 5, 30, 100, 100, 0, 4, Crop.Whole, []);
        Assert.Equal([0.1, 0.15, 0.3], Comparison.MatchingTimes(reference, [1, 1.5, 3], 0.1, 0.3).Select(t => Math.Round(t, 6)));
        Assert.Equal([0.2], Comparison.MatchingTimes(reference, [1, 2], 0.2, 0.2));
    }

    [Fact]
    public void ACommentCanPointToAReference()
    {
        var project = MakeProject();
        var reference = project.AddReference([MakePicture("a.png", 0xFFFF0000)], "Guard");
        project.ChangeReferences(b => b.Replace(b.Find(1) with { Note = "Hands high" }));
        var likeness = new Likeness(1, "Guard", [0], Crop.Whole, [CopyWhat.Pose], Angle.From(Camera.Default));
        var move = project.AddMove(new MoveDescription("M", "", null, null, "R15 blocks", "Sword"));
        move.ChangeNotes(n => n.Add(new Target("RightHand", 0.5, 0.5), "", 1, null, likeness));
        var comment = move.ReadNotes().Comments.Single();
        var take = new Take("Rest", Data.R15, 1, null, [], _ => new Dictionary<string, Xf>());
        Assert.Equal(["Copy the pose of reference 1 \"Guard\" at picture 1.", "About the reference: Hands high"], move.LikenessInWords(comment, take));
        Assert.True(new FileInfo(move.ComparisonOf(comment, take)).Length > 1000);
        Assert.Equal(reference.Crop, comment.Likeness!.Crop);
    }

    private Project MakeProject(string name = "project") => Project.Create(Path.Combine(_folder, name), new ProjectDescription("P", ""));

    private string MakePicture(string name, uint color)
    {
        var picture = new Picture(40, 60);
        Array.Fill(picture.Pixels, color);
        var path = Path.Combine(_folder, name);
        picture.SavePng(path);
        return path;
    }

    private string MakeClip(string name, string filter, int rate, int seconds)
    {
        var path = Path.Combine(_folder, name);
        string[] coding = name.EndsWith(".gif") ? [] : ["-c:v", "mpeg4", "-q:v", "2", "-pix_fmt", "yuv420p"];
        var start = new ProcessStartInfo(Ffmpeg, ["-v", "error", "-nostdin", "-f", "lavfi", "-i", $"color=black:s=160x90:r={rate}:d={seconds},{filter}", .. coding, path]) { CreateNoWindow = true };
        using var process = Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return path;
    }

    private static double Brightness(Picture picture) => picture.Pixels.Average(p => (double)(p >> 8 & 255));
}
