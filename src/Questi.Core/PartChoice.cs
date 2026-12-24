namespace Questi.Core;

public sealed record PartChoice(IReadOnlyList<string> Clicked, bool WholeLimbs)
{
    public static PartChoice None { get; } = new([], false);

    public static PartChoice Only(string? part) => part is null ? None : new([part], false);

    public PartChoice Toggled(string part, Anatomy anatomy)
    {
        var same = Clicked.Where(c => c == part || WholeLimbs && anatomy.LimbOf(c).Contains(part)).ToList();
        var clicked = same.Count > 0 ? Clicked.Except(same).ToList() : [.. Clicked, part];
        return clicked.Count == 0 ? None : this with { Clicked = clicked };
    }

    public IReadOnlyList<string> Parts(Anatomy anatomy) => WholeLimbs ? Clicked.SelectMany(anatomy.LimbOf).Distinct().ToList() : Clicked;

    public bool HasMore(Anatomy anatomy) => Clicked.SelectMany(anatomy.LimbOf).Distinct().Count() > Clicked.Count;

    public string? Name(Anatomy anatomy)
    {
        if (Clicked.Count == 0) return null;
        if (!WholeLimbs) return Clicked.Count == 1 ? null : Listed(Clicked);
        var limbs = Clicked.DistinctBy(c => anatomy.LimbOf(c)[0]).ToList();
        return limbs.Count == 1 ? anatomy.NameOf(limbs[0]) : Listed(limbs.Select(anatomy.TitleOf).ToList());
    }

    public Target On(Target moment, Anatomy anatomy) => Clicked.Count == 0 ? moment
        : Clicked.Count == 1 && !WholeLimbs ? moment with { Part = Clicked[0] }
        : moment with { Part = Clicked[0], Parts = Parts(anatomy), Limb = Name(anatomy) };

    private static string Listed(IReadOnlyList<string> names) => names.Count == 1 ? names[0] : $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}";
}
