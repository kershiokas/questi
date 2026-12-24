using Questi.Core;

namespace Questi.App;

public sealed class Playback
{
    private const double RestBetweenLoops = 0.35;
    private const double Frame = 1 / Take.FrameRate;

    private double _rest;

    public double Length { get; private set; } = 1;
    public double From { get; private set; }
    public double To { get; private set; } = 1;
    public double Time { get; private set; }
    public double Speed { get; set; } = 1;
    public bool Loop { get; set; } = true;
    public bool Playing { get; private set; }
    public bool Seamless { get; private set; }
    public int Rounds { get; private set; }

    public void Restart(Take take)
    {
        (Length, Seamless) = (take.Length, take.Loops);
        Only(0, Length);
    }

    public void Only(double from, double to)
    {
        From = from;
        To = to;
        Time = from;
        Rounds = 0;
        _rest = 0;
    }

    public void Everything()
    {
        From = 0;
        To = Length;
    }

    public void Play()
    {
        Playing = true;
        _rest = 0;
        if (Time >= To || Time < From) Time = From;
    }

    public void Toggle()
    {
        if (Playing) Playing = false;
        else Play();
    }

    public void Seek(double time)
    {
        Playing = false;
        Rounds = 0;
        Time = Math.Clamp(time, 0, Length);
    }

    public void Step(int frames)
    {
        var at = Time / Frame;
        var next = frames > 0 ? Math.Floor(at + 1e-6) + frames : Math.Ceiling(at - 1e-6) + frames;
        Seek(next * Frame);
    }

    public void Advance(double seconds)
    {
        if (!Playing) return;
        if (Seamless && Loop && From <= 0 && To >= Length)
        {
            var next = Time + seconds * Speed;
            Rounds += (int)(next / Length);
            Time = next % Length;
            return;
        }
        if (Time < To)
        {
            Time = Math.Min(To, Time + seconds * Speed);
            return;
        }
        if (!Loop)
        {
            Playing = false;
            return;
        }
        _rest += seconds;
        if (_rest < RestBetweenLoops) return;
        _rest = 0;
        Time = From;
    }
}
