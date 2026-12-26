namespace Questi.Core;

public sealed partial record Take
{
    public IReadOnlySet<string>? Used { get; init; }

    public Take Only(IReadOnlyList<string>? parts)
    {
        if (parts is null) return this;
        var used = parts.ToHashSet();
        var anatomy = new Anatomy(Body);
        var whole = Pose;
        bool Moves(string name) => anatomy.Find(name) is { } point && anatomy.UpFrom(point.Part).All(used.Contains);
        return this with
        {
            Used = used,
            Pose = time => whole(time).Where(p => used.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value),
            Planted = Planted.Where(p => Moves(p.Part)).ToList(),
            Reaches = Reaches.Where(r => Moves(r.Point) && (r.On is null || Moves(r.On))).ToList(),
            Turns = Turns.Where(t => Moves(t.Point) && (t.Other is null || Moves(t.Other))).ToList(),
            Flights = Flights.Where(f => anatomy.CarriersOf(f.Who).All(used.Contains)).ToList(),
            Carried = Carried.Where(c => anatomy.CarriersOf(c.Who ?? "").All(used.Contains)).ToList(),
            CarryStarts = CarryStarts.Where(s => anatomy.CarriersFor(s.Part).All(used.Contains)).ToList(),
            Targets = _ => [],
            TurnTargets = _ => [],
        };
    }

    public Member? Shown { get; init; }

    public Take Alone(Member member)
    {
        if (Body.Members.Count == 0) return this;
        var (whole, together) = (Pose, Body);
        return this with
        {
            Body = Body.Alone(member),
            Shown = member,
            Floor = Floor - member.Place.Position.Y,
            Used = Used?.Where(p => together.WhoOf(p) == member.Name).Select(member.Own).ToHashSet(),
            Pose = time => whole(time).Where(p => together.WhoOf(p.Key) == member.Name).ToDictionary(p => member.Own(p.Key), p => p.Value),
            Planted = [], Reaches = [], Turns = [], Flights = [], Carried = [], CarryStarts = [], ObjectTracks = [], ObjectHolds = [], WrittenMoments = null,
            Targets = _ => [], TurnTargets = _ => [],
        };
    }
}
