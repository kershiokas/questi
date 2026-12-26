namespace Questi.Core;

public readonly record struct SliderRange(double Least, double Most)
{
    private const double Room = 5;
    private const double Steps = 50;

    public static SliderRange Around(double height, double? other)
    {
        var (low, high) = other is { } there and > 0 ? (Math.Min(height, there), Math.Max(height, there)) : (height, height);
        return new SliderRange(Math.Clamp(low / Room, BodyFit.LeastHeight, BodyFit.MostHeight / Room), Math.Clamp(high * Room, BodyFit.LeastHeight * Room, BodyFit.MostHeight));
    }

    public double PlaceOf(double value) => Math.Clamp(Math.Log(Math.Max(value, Least) / Least) / Math.Log(Most / Least), 0, 1);

    public double ValueAt(double place)
    {
        var value = Least * Math.Pow(Most / Least, Math.Clamp(place, 0, 1));
        var step = Math.Pow(10, Math.Floor(Math.Log10(value))) / Steps;
        return Math.Clamp(Math.Round(Math.Round(value / step) * step, 6), Least, Most);
    }
}
