using System.Globalization;

namespace Questi.Core;

public static class Comparison
{
    public const int MostFrames = 12;

    private const int Widest = 1560;
    private const int LargestCell = 380;

    public static IReadOnlyList<double> MatchingTimes(Reference reference, IReadOnlyList<double> theirs, double from, double to)
    {
        if (theirs.Count == 1 || to - from < 1e-6) return [from];
        var (first, last) = (theirs[0], theirs[^1]);
        return theirs.Select((t, i) => from + (to - from) * (reference.HasTime ? (t - first) / (last - first) : (double)i / (theirs.Count - 1))).ToList();
    }

    public static Picture Draw(Take take, Reference reference, IReadOnlyList<Picture> theirs, Likeness likeness, IReadOnlyList<double> ours, IReadOnlyList<string> parts)
    {
        var alone = ours.Count == 1;
        var angles = alone
            ? Angles(likeness.Angle).Take(Math.Max(3, theirs.Count)).ToList()
            : [("your view", likeness.Angle.Yaw, likeness.Angle.Pitch)];
        var cells = alone ? angles.Count : ours.Count;
        var columns = Math.Max(cells, theirs.Count);
        var width = Math.Min(LargestCell, (Widest + Paint.Gap) / columns - Paint.Gap);
        var shape = likeness.Crop.Width * theirs[0].Width / (likeness.Crop.Height * theirs[0].Height);
        var theirHeight = Math.Clamp((int)(width / shape), 40, width * 2);
        var theirWidth = (int)Math.Min(width, theirHeight * shape);
        var top = theirHeight + Paint.LabelHeight + Paint.Gap;
        var picture = new Picture(columns * (width + Paint.Gap) - Paint.Gap, top + Paint.LabelHeight + width);
        Array.Fill(picture.Pixels, Paint.GapColor);
        for (var i = 0; i < theirs.Count; i++)
            Paint.Copy(theirs[i].Cut(likeness.Crop, theirWidth, theirHeight), 0, 0, picture, i * (width + Paint.Gap), Paint.LabelHeight, theirWidth, theirHeight);

        var worlds = ours.Select(take.Place).ToList();
        var points = worlds.SelectMany(w => take.Body.Outline(w, false)).ToList();
        var renderer = new Renderer();
        var cell = new Picture(width, width);
        for (var i = 0; i < cells; i++)
        {
            var (_, yaw, pitch) = angles[alone ? i : 0];
            renderer.Draw(cell, Camera.Fit(points, yaw, pitch), take.Body, worlds[alone ? 0 : i], take.Floor, highlight: parts);
            Paint.Copy(cell, 0, 0, picture, i * (width + Paint.Gap), top + Paint.LabelHeight, width, width);
        }
        Paint.On(picture, canvas =>
        {
            for (var i = 0; i < theirs.Count; i++)
                Paint.Label(canvas, i * (width + Paint.Gap), 0, width, "reference  " + reference.MomentInWords(likeness.Times[i]), true);
            for (var i = 0; i < cells; i++)
                Paint.Label(canvas, i * (width + Paint.Gap), top, width, $"ours  {Paint.Seconds(ours[alone ? 0 : i])}" + (alone ? $"  {angles[i].Item1}" : ""), false);
        });
        return picture;
    }

    public static IReadOnlyList<string> InWords(Reference reference, Likeness likeness, IReadOnlyList<double> ours)
    {
        var what = likeness.Copy.Count == 0 ? "look" : string.Join(" and ", likeness.Copy.Select(c => c.ToString().ToLowerInvariant()));
        var words = new List<string>
        {
            $"Copy the {what} of reference {reference.Id} \"{reference.Name}\" at {string.Join(", ", likeness.Times.Select(reference.MomentInWords))}.",
        };
        if (reference.Note.Length > 0) words.Add($"About the reference: {reference.Note}");
        if (ours.Count > 1 && reference.HasTime)
            words.Add(string.Create(CultureInfo.InvariantCulture,
                $"The reference takes {likeness.Times[^1] - likeness.Times[0]:0.000} s for this, ours takes {ours[^1] - ours[0]:0.000} s. Frames under each other are at the same share of the way."));
        return words;
    }

    private static IEnumerable<(string Name, float Yaw, float Pitch)> Angles(Angle chosen)
    {
        yield return ("your view", chosen.Yaw, chosen.Pitch);
        foreach (var turn in new[] { 90, 180, 270, 45, 135, 225, 315, 22, 67, 112, 157 })
            yield return ($"turned {turn}", (chosen.Yaw + turn) % 360, chosen.Pitch);
    }
}
