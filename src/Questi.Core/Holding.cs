using System.Numerics;

namespace Questi.Core;

public enum Touch
{
    Own,
    Spot,
    Surface,
    Beside,
}

public sealed record Holding(RigObject Item, string Lead, Touch LeadBy, IReadOnlyList<(string Limb, Touch By)> Others, IReadOnlyList<Xf> Spots)
{
    public bool IsFound => LeadBy != Touch.Own;

    public static string InnerSide(string limb) => $"inner side of {limb}";

    public static string SideName(RigObject item, string limb) => $"{item.Name} at {limb}";

    public static Holding? Of(RigObject item, Limbs? on, Rig body, Anatomy anatomy)
    {
        if (on is not { Others.Count: > 0 }) return null;
        var spots = item.Grips.ToList();
        var own = item.GripIn(on.Lead, anatomy);
        var leadBy = own is not null && (item.Tip is not null || spots.Count > 0 && spots.Count <= on.Others.Count) ? Touch.Own : spots.Count > on.Others.Count ? Touch.Spot : Touch.Surface;
        if (leadBy == Touch.Own && own is { } grip)
        {
            var hand = grip.Inverse().Position;
            spots.RemoveAll(s => Vector3.Distance(s.Position, hand) < body.Parts[on.Lead].Length() / 2);
        }
        var free = leadBy == Touch.Surface ? 0 : leadBy == Touch.Spot ? spots.Count - 1 : spots.Count;
        return new Holding(item, on.Lead, leadBy, on.Others.Select((limb, i) => (limb, i < free ? Touch.Spot
            : leadBy == Touch.Own && item.Beside(limb, on.Lead, body, anatomy) is not null ? Touch.Beside : Touch.Surface)).ToList(), spots);
    }

    public IEnumerable<BodyPoint> Points(Rig body, Anatomy anatomy)
    {
        foreach (var (limb, by) in Others.Prepend((Lead, LeadBy)))
        {
            if (by == Touch.Own) continue;
            if (by == Touch.Beside)
            {
                yield return Item.GripPoint(limb, anatomy)!;
                yield return Item.BesidePoint(limb, Lead, body, anatomy)!;
                continue;
            }
            yield return new BodyPoint(InnerSide(limb), limb, anatomy.InnerSideOf(limb));
            yield return new BodyPoint(SideName(Item, limb), Item.Limb, Item.Offset) { Object = Item.Id, Holder = limb };
        }
    }
}
