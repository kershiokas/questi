using System.Numerics;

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
    public static Picture Draw(Take take, IReadOnlyList<double> times, IReadOnlyList<View> views, int cell, bool close = false, IReadOnlyList<string>? highlight = null, IReadOnlyList<Trail>? trails = null,
        IReadOnlyList<Zoom?>? zooms = null)
    {
        var worlds = times.Select(take.Place).ToList();
        var follow = Travel.PerRound(take) is var way && way == Vector3.Zero ? null : times.Select(t => way * (float)(t / take.Length)).ToList();
        var points = close || follow is not null
            ? worlds.SelectMany((w, i) => take.Body.Outline(w, !close).Select(p => p - (follow?[i] ?? Vector3.Zero))).ToList()
            : worlds.SelectMany(w => take.Body.Outline(w, true)).Concat((trails ?? []).SelectMany(t => t.Dots.Select(d => d.Place))).ToList();
        var sheet = new Picture(times.Count * (cell + Paint.Gap) - Paint.Gap, views.Count * (cell + Paint.LabelHeight + Paint.Gap) - Paint.Gap);
        Array.Fill(sheet.Pixels, Paint.GapColor);
        var renderer = new Renderer();
        var picture = new Picture(cell, cell);
        for (var row = 0; row < views.Count; row++)
        {
            var near = zooms?[row];
            var camera = near?.Fit(worlds, views[row].Yaw, views[row].Pitch) ?? Camera.Fit(points, views[row].Yaw, views[row].Pitch);
            for (var column = 0; column < times.Count; column++)
            {
                var soFar = trails?.Select(t => t with { Dots = t.Dots.Where(d => d.Time <= times[column] + 1e-6).ToList() }).ToList();
                var moved = near?.Middle(worlds[column]) ?? follow?[column] ?? Vector3.Zero;
                renderer.Draw(picture, camera with { Target = camera.Target + moved }, take.Body, worlds[column], take.Floor, near is not null && zooms!.Contains(null) ? null : soFar, near is null ? highlight : null, floorMiddle: moved);
                Paint.Copy(picture, 0, 0, sheet, column * (cell + Paint.Gap), row * (cell + Paint.LabelHeight + Paint.Gap) + Paint.LabelHeight, cell, cell);
            }
        }
        Label(sheet, take, times, views, cell, zooms);
        return sheet;
    }

    private static void Label(Picture sheet, Take take, IReadOnlyList<double> times, IReadOnlyList<View> views, int cell, IReadOnlyList<Zoom?>? zooms) => Paint.On(sheet, canvas =>
    {
        var several = zooms?.OfType<Zoom>().Distinct().Count() > 1;
        for (var row = 0; row < views.Count; row++)
            for (var column = 0; column < times.Count; column++)
            {
                var near = zooms?[row] is not { } zoom ? "" : several ? $" {zoom.Names[0]}" : " zoom";
                var inside = take.Stretches.FirstOrDefault(s => times[column] >= s.From - 1e-6 && times[column] <= s.To + 1e-6);
                Paint.Label(canvas, column * (cell + Paint.Gap), row * (cell + Paint.LabelHeight + Paint.Gap), cell,
                    $"{Paint.Seconds(times[column])}  {views[row].Name}{near}" + (inside is null ? "" : "  " + inside.Name), inside is not null);
            }
    });
}
