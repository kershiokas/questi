using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public class DrawingTests
{
    private static readonly Take Resting = new("Rest", Data.R15, 1, -3, [], _ => new Dictionary<string, Xf>());
    private static readonly Camera Front = new(180, 0, 13, Vector3.Zero);
    private static readonly Camera Right = new(90, 0, 13, Vector3.Zero);
    private static readonly Vector3 Hand = Resting.Place(0)["RightHand"].Position;

    [PersonFact]
    public void ClickedPointsAreFoundInSpace()
    {
        var picture = new Picture(400, 400);
        var renderer = new Renderer();
        renderer.Draw(picture, Front, Data.R15, Resting.Place(0), null);
        var place = DrawingReader.Project(Front, Hand)!.Value;
        var hit = renderer.HitAt((int)(200 + place.X * 200), (int)(200 - place.Y * 200))!.Value;
        Assert.Equal("RightHand", hit.Part);
        Assert.True((hit.Point - (Hand - Vector3.UnitZ * 0.5f)).Length() < 0.1f, hit.Point.ToString());
    }

    [PersonFact]
    public void AnArrowBecomesWordsInTheBodysOwnDirections()
    {
        var drawing = Read(Sketch(Front, Arrow(Front, Hand, Hand + new Vector3(0, 1, 0))));
        Assert.StartsWith("Arrow from RightHand", drawing.Words[0]);
        Assert.Contains("up 1.0", drawing.Words[0]);
        Assert.Contains("How far forward or back cannot be told", drawing.Words[0]);
        Assert.Equal("Seen from the front.", drawing.Words[1]);
        Assert.Equal("RightHand", drawing.Spots[0].Part);
        Assert.Null(drawing.Goal);

        var outward = Read(Sketch(Front, Arrow(Front, Hand, Hand + new Vector3(0.8f, 0, 0))));
        Assert.Contains("to its own right 0.8", outward.Words[0]);
    }

    [PersonFact]
    public void TwoAnglesTogetherGiveDepth()
    {
        var wanted = Hand + new Vector3(0.3f, 0.9f, -0.8f);
        var drawing = Read(Sketch(Front, Arrow(Front, Hand, wanted)), Sketch(Right, Arrow(Right, Hand, wanted)));
        Assert.NotNull(drawing.Goal);
        Assert.True((drawing.Goal.ToVector() - wanted).Length() < 0.05f, drawing.Goal.ToString());
        Assert.StartsWith("Both arrows together", drawing.Words[^1]);
    }

    [PersonFact]
    public void ArrowsStartingOnNeighbouringPartsAreStillOneArrow()
    {
        var arm = Hand + new Vector3(0, 0.6f, 0);
        var wanted = Hand + new Vector3(0, 0.9f, -1);
        var drawing = Read(Sketch(Front, Arrow(Front, Hand, wanted)), Sketch(Right, Arrow(Right, arm, wanted)));
        Assert.Equal(["RightHand", "RightLowerArm"], drawing.Spots.Select(s => s.Part));
        Assert.True((drawing.Goal!.ToVector() - wanted).Length() < 0.05f);
        Assert.Contains("RightHand and RightLowerArm", drawing.Words[^1]);
    }

    [PersonFact]
    public void ArrowsThatContradictEachOtherAreNotCombined()
    {
        var drawing = Read(
            Sketch(Front, Arrow(Front, Hand, Hand + new Vector3(0, 2, 0))),
            Sketch(Right, Arrow(Right, Hand, Hand - new Vector3(0, 1.5f, 0))));
        Assert.Null(drawing.Goal);
        Assert.Contains("do not meet", drawing.Words[^1]);
    }

    [PersonFact]
    public void ACircleNamesWhatIsInside()
    {
        var head = DrawingReader.Project(Front, Resting.Place(0)["Head"].Position)!.Value;
        var circle = new Stroke(StrokeKind.Circle, [Dot.From(head - new Vector2(0.2f)), Dot.From(head + new Vector2(0.2f))]);
        Assert.Equal("Circle around Head.", Read(Sketch(Front, circle)).Words[0]);
        var nothing = new Stroke(StrokeKind.Circle, [new Dot(0.8, 0.8), new Dot(0.9, 0.9)]);
        Assert.Contains("empty space", Read(Sketch(Front, nothing)).Words[0]);
    }

    [PersonFact]
    public void AClosedFreeLineCountsAsACircle()
    {
        var head = DrawingReader.Project(Front, Resting.Place(0)["Head"].Position)!.Value;
        var loop = new Stroke(StrokeKind.Line, Enumerable.Range(0, 30).Select(i =>
            Dot.From(head + 0.2f * new Vector2(MathF.Cos(i * 0.21f), MathF.Sin(i * 0.21f)))).ToList());
        Assert.Equal("Circle around Head.", Read(Sketch(Front, loop)).Words[0]);
    }

    [PersonFact]
    public void ExtraAnglesDifferFromTheDrawnOneAndShowThePart()
    {
        var (picture, angles) = DrawingSheet.Draw(Resting, Read(Sketch(Front, Arrow(Front, Hand, Hand + Vector3.UnitY))));
        Assert.Equal(["drawing 1", "right", "front right", "back right"], angles);
        Assert.Equal(1204, picture.Width);
    }

    [PersonFact]
    public void ExtraAnglesAvoidTheSideThatHidesThePart()
    {
        var left = Resting.Place(0)["LeftHand"].Position;
        var (_, angles) = DrawingSheet.Draw(Resting, Read(Sketch(Front, Arrow(Front, left, left + Vector3.UnitY))));
        Assert.Contains("left", angles);
        Assert.DoesNotContain("right", angles);
        var head = Resting.Place(0)["Head"].Position;
        Assert.Contains("top", DrawingSheet.Draw(Resting, Read(Sketch(Front, Arrow(Front, head, head + Vector3.UnitY)))).Angles);
    }

    [PersonFact]
    public void AFarOffDrawingStillFitsThePicture()
    {
        var stroke = new Stroke(StrokeKind.Line, [new Dot(-1.9, 0.9), new Dot(1.9, -0.95)]);
        DrawingSheet.Draw(Resting, Read(Sketch(Front with { Distance = 4 }, stroke)));
        DrawingSheet.Draw(Resting, Read(Sketch(Front with { Distance = 40 }, new Stroke(StrokeKind.Line, [new Dot(0, 0), new Dot(0.02, 0.02)]))));
    }

    [PersonFact]
    public void ADrawingSurvivesSavingAndNeedsNoText()
    {
        var folder = Path.Combine(Path.GetTempPath(), "questi_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = Project.Create(folder, new ProjectDescription("D", "")).AddMove(new MoveDescription("M", "", null, "R15 blocks"));
            var drawing = Read(Sketch(Front, Arrow(Front, Hand, Hand + Vector3.UnitY)));
            project.ChangeNotes(n => n.Add(new Target("RightHand", 0, 0), "", 1, drawing));
            var comment = Project.Open(folder).ReadMoves()[0].ReadNotes().Comments.Single();
            Assert.Equal(drawing.Words, comment.Drawing!.Words);
            Assert.Equal(Front, comment.Drawing.Sketches[0].Angle.ToCamera());
            Assert.True(new FileInfo(project.PictureOf(comment, Resting)).Length > 1000);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void NotesFromBeforeDrawingsStillOpen()
    {
        var folder = Path.Combine(Path.GetTempPath(), "questi_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = Project.Create(folder, new ProjectDescription("D", "")).AddMove(new MoveDescription("M", "", null, "R15 blocks"));
            File.WriteAllText(Path.Combine(project.Folder, "comments.json"), """
                {"nextId":2,"comments":[{"id":1,"version":1,"target":{"part":null,"from":null,"to":null},"text":"Old","state":"open","replies":[],"at":"2026-12-23T00:00:00Z"}],"good":[]}
                """);
            Assert.Null(project.ReadNotes().Comments.Single().Drawing);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [PersonFact]
    public void ADrawingMadeCloseUpGetsCloseAngles()
    {
        int Marked(Camera camera) => DrawingSheet.Draw(Resting, Read(Sketch(camera, Arrow(camera, Hand, Hand + Vector3.UnitY * 0.1f)))).Picture is var sheet
            ? Enumerable.Range(0, sheet.Pixels.Length).Count(i => i % sheet.Width > 402 && (sheet.Pixels[i] & 0xFFFFFF) == 0xFF3B3F) : 0;
        Assert.True(Marked(Front with { Distance = 4, Target = Hand }) > 2 * Marked(Front));
    }

    private static Drawing Read(params Sketch[] sketches) => DrawingReader.Read(Resting, 0, sketches);

    private static Sketch Sketch(Camera camera, params Stroke[] strokes) => new(Angle.From(camera), strokes);

    private static Stroke Arrow(Camera camera, Vector3 from, Vector3 to) =>
        new(StrokeKind.Arrow, [Dot.From(DrawingReader.Project(camera, from)!.Value), Dot.From(DrawingReader.Project(camera, to)!.Value)]);
}
