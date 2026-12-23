namespace Questi.Core;

public static class Wall
{
    private const int Widest = 1560;
    private const int Tallest = 1100;
    private const int LargestCell = 480;

    public static Picture Draw(IReadOnlyList<Picture> frames, IReadOnlyList<string> labels, Crop crop)
    {
        var shape = crop.Width * frames[0].Width / (crop.Height * frames[0].Height);
        var (columns, width, height) = Enumerable.Range(1, frames.Count).Select(c =>
        {
            var rows = (frames.Count + c - 1) / c;
            var fromWidth = (Widest + Paint.Gap) / (double)c - Paint.Gap;
            var fromHeight = ((Tallest + Paint.Gap) / (double)rows - Paint.Gap - Paint.LabelHeight) * shape;
            var cell = Math.Min(LargestCell, Math.Min(fromWidth, fromHeight));
            return (Columns: c, Width: (int)cell, Height: Math.Max(1, (int)(cell / shape)));
        }).OrderByDescending(c => c.Width).ThenByDescending(c => c.Columns).First();
        var total = (frames.Count + columns - 1) / columns;
        var wall = new Picture(columns * (width + Paint.Gap) - Paint.Gap, total * (height + Paint.LabelHeight + Paint.Gap) - Paint.Gap);
        Array.Fill(wall.Pixels, Paint.GapColor);
        for (var i = 0; i < frames.Count; i++)
            Paint.Copy(frames[i].Cut(crop, width, height), 0, 0, wall,
                i % columns * (width + Paint.Gap), i / columns * (height + Paint.LabelHeight + Paint.Gap) + Paint.LabelHeight, width, height);
        Paint.On(wall, canvas =>
        {
            for (var i = 0; i < frames.Count; i++)
                Paint.Label(canvas, i % columns * (width + Paint.Gap), i / columns * (height + Paint.LabelHeight + Paint.Gap), width, labels[i], false);
        });
        return wall;
    }
}
