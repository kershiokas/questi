using System.Globalization;
using System.Numerics;

namespace Questi.Core;

public static class BodyPicture
{
    private const string Other = "other";
    private const float Apart = 0.15f;

    private static readonly string[] Views = ["front", "right"];

    public static Picture Draw(Rig body, Rig? beside, int cell)
    {
        var picture = new Picture(Views.Length * (cell + Paint.Gap) - Paint.Gap, cell + Paint.LabelHeight);
        Array.Fill(picture.Pixels, Paint.GapColor);
        var one = new Picture(cell, cell);
        var renderer = new Renderer();
        for (var i = 0; i < Views.Length; i++)
        {
            var view = View.All.First(v => v.Name == Views[i]);
            var both = beside is null ? body : Rig.Together(body, [new Member(Other, beside, Beside(body, beside, i == 0 ? 0 : 2))]);
            var world = both.Solve(new Dictionary<string, Xf>());
            renderer.Draw(one, Camera.Fit(both.Outline(world, false).ToList(), view.Yaw, view.Pitch), both, world, both.LowestPoint(world));
            Paint.Copy(one, 0, 0, picture, i * (cell + Paint.Gap), Paint.LabelHeight, cell, cell);
        }
        Paint.On(picture, canvas =>
        {
            for (var i = 0; i < Views.Length; i++) Paint.Label(canvas, i * (cell + Paint.Gap), 0, cell, i == 0 ? $"front  {InWords(body, beside)}" : Views[i], false);
        });
        return picture;
    }

    public static string InWords(Rig body, Rig? beside) => $"{Height(body)} high{(beside is null ? "" : $", {beside.Name} {Height(beside)}")}";

    private static string Height(Rig body) => BodyFit.HeightOf(body).ToString("0.0#", CultureInfo.InvariantCulture);

    private static Xf Beside(Rig body, Rig other, int axis)
    {
        var (low, high) = Bounds(body);
        var (otherLow, otherHigh) = Bounds(other);
        var place = new Vector3(0, low.Y - otherLow.Y, 0);
        place[axis] = high[axis] - otherLow[axis] + (high - low + otherHigh - otherLow).Length() / 2 * Apart;
        return new Xf(place, Quaternion.Identity);
    }

    private static (Vector3 Low, Vector3 High) Bounds(Rig body)
    {
        var points = body.Outline(body.RestOnItsOwn(), false).ToList();
        return (points.Aggregate(Vector3.Min), points.Aggregate(Vector3.Max));
    }
}
