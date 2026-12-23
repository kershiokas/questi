namespace Questi.Core;

public sealed record View(string Name, float Yaw, float Pitch)
{
    public static IReadOnlyList<View> All { get; } =
    [
        new("front", 180, 5), new("back", 0, 5), new("left", 270, 5), new("right", 90, 5), new("top", 0, 89), new("corner", 150, 15),
    ];
}

public static class Sheet
{
    public static Picture Draw(Take take, IReadOnlyList<double> times, IReadOnlyList<View> views, int cell, bool close = false, string? highlight = null)
    {
        var worlds = times.Select(take.Place).ToList();
        var paths = take.Body.Blades.Select(b => take.Times(240)
            .Where(t => t >= times[0] - 1e-6 && t <= times[^1] + 1e-6)
            .Select(t => (Time: t, Point: b.TipIn(take.Place(t)))).ToList()).ToList();
        var points = close
            ? worlds.SelectMany(w => take.Body.Outline(w, false)).ToList()
            : worlds.SelectMany(w => take.Body.Outline(w, true)).Concat(paths.SelectMany(p => p.Select(s => s.Point))).ToList();
        var sheet = new Picture(times.Count * (cell + Paint.Gap) - Paint.Gap, views.Count * (cell + Paint.LabelHeight + Paint.Gap) - Paint.Gap);
        Array.Fill(sheet.Pixels, Paint.GapColor);
        var renderer = new Renderer();
        var picture = new Picture(cell, cell);
        for (var row = 0; row < views.Count; row++)
        {
            var camera = Camera.Fit(points, views[row].Yaw, views[row].Pitch);
            for (var column = 0; column < times.Count; column++)
            {
                var soFar = paths.Select(p => p.Where(s => s.Time <= times[column] + 1e-6).Select(s => s.Point).ToList()).ToList();
                renderer.Draw(picture, camera, take.Body, worlds[column], take.Floor, soFar, highlight);
                Paint.Copy(picture, 0, 0, sheet, column * (cell + Paint.Gap), row * (cell + Paint.LabelHeight + Paint.Gap) + Paint.LabelHeight, cell, cell);
            }
        }
        Label(sheet, take, times, views, cell);
        return sheet;
    }

    private static void Label(Picture sheet, Take take, IReadOnlyList<double> times, IReadOnlyList<View> views, int cell) => Paint.On(sheet, canvas =>
    {
        for (var row = 0; row < views.Count; row++)
            for (var column = 0; column < times.Count; column++)
            {
                var inside = take.Stretches.FirstOrDefault(s => times[column] >= s.From - 1e-6 && times[column] <= s.To + 1e-6);
                Paint.Label(canvas, column * (cell + Paint.Gap), row * (cell + Paint.LabelHeight + Paint.Gap), cell,
                    $"{Paint.Seconds(times[column])}  {views[row].Name}" + (inside is null ? "" : "  " + inside.Name), inside is not null);
            }
    });
}
