using System.Numerics;
using System.Text.Json;

namespace Questi.Core;

public sealed record GameScene(string Name, IReadOnlyDictionary<string, Xf> Base, Clip Legs, bool OnGround);

public sealed class GameMove
{
    private const double FadeIn = 0.04;
    private const double FadeOut = 0.12;

    private readonly Clip _clip;
    private readonly SmoothCurve _hips;

    public string Name { get; }
    public double Length { get; }
    public double HitStart { get; }
    public double HitEnd { get; }
    public IReadOnlyList<GameScene> Scenes { get; }

    private GameMove(string name, Clip clip, SmoothCurve hips, double hitStart, double hitEnd, IReadOnlyList<GameScene> scenes)
    {
        Name = name;
        _clip = clip;
        _hips = hips;
        HitStart = hitStart;
        HitEnd = hitEnd;
        Scenes = scenes;
        Length = Math.Max(clip.Length, scenes.Max(s => s.Legs.Length));
    }

    public static GameMove Load(string path, string clipFolder)
    {
        using var file = JsonDocument.Parse(File.ReadAllText(path));
        var json = file.RootElement;
        Clip Named(string name) => Clip.Load(Path.Combine(clipFolder, name + ".json"));
        var scenes = json.GetProperty("scenes").EnumerateObject().Select(s =>
        {
            var pose = new Dictionary<string, Xf>();
            foreach (var layer in s.Value.GetProperty("base").EnumerateArray())
                foreach (var (part, turn) in Named(layer.GetString()!).Keys[0].Joints)
                    pose[part] = turn;
            var onGround = s.Value.TryGetProperty("ground", out var ground) && ground.GetBoolean();
            return new GameScene(s.Name, pose, Named(s.Value.GetProperty("legs").GetString()!), onGround);
        }).ToList();
        var hit = json.GetProperty("hit_window");
        var hips = json.GetProperty("hips").EnumerateArray()
            .Select(k => k.EnumerateArray().Select(n => n.GetDouble()).ToArray()).ToList();
        return new GameMove(
            json.GetProperty("name").GetString()!,
            Named(json.GetProperty("clip").GetString()!),
            new SmoothCurve(hips),
            hit[0].GetDouble(),
            hit[1].GetDouble(),
            scenes);
    }

    public Take Play(GameScene scene, Rig body) => new(
        $"{Name}, while {scene.Name.ToLowerInvariant()}",
        body,
        Length,
        scene.OnGround ? body.LowestPoint(body.Solve(scene.Base)) : null,
        [new Stretch("hit", HitStart, HitEnd)],
        time => Sample(scene, time));

    public Dictionary<string, Xf> Sample(GameScene scene, double time)
    {
        var pose = new Dictionary<string, Xf>(scene.Base);
        Layer(pose, scene.Legs, time);
        Layer(pose, _clip, time);
        TwistHips(pose, time);
        return pose;
    }

    private static void Layer(Dictionary<string, Xf> pose, Clip clip, double time)
    {
        var weight = (float)Smooth(Math.Min(time / FadeIn, (clip.Length - time) / FadeOut));
        if (weight <= 0) return;
        foreach (var (part, turn) in clip.Sample(time))
            pose[part] = Xf.Blend(pose.GetValueOrDefault(part, Xf.Identity), turn, weight);
    }

    private void TwistHips(Dictionary<string, Xf> pose, double time)
    {
        var twist = _hips.At(time);
        var pitch = twist[1];
        var hips = Xf.FromYawPitchRoll((float)twist[0], (float)pitch, (float)twist[2])
            * pose.GetValueOrDefault("LowerTorso", Xf.Identity);
        pose["LowerTorso"] = hips;

        var up = hips.Turn(Vector3.UnitY);
        var lean = Math.Atan2(up.Z, up.Y) * 180 / Math.PI;
        var amount = Math.Clamp(time / 0.05, 0, 1) * Math.Clamp((_clip.Length - time) / 0.11, 0, 1);
        var level = Xf.FromYawPitchRoll(0, (float)(-Math.Clamp(lean - pitch / 2, -32, 62) * Smooth(amount)), 0);
        pose["UpperTorso"] = level * pose.GetValueOrDefault("UpperTorso", Xf.Identity);
    }

    private static double Smooth(double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return amount * amount * (3 - 2 * amount);
    }
}
