using System.Globalization;
using Avalonia.Threading;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private const string LoopOn = "loop on";
    private const string LoopOff = "loop off";

    private readonly List<string> _tunedBefore = [];
    private Animation? _tuneFrom;
    private Animation? _tuned;
    private Tuning _tuning = new(0, 1);
    private Tuning? _shownTuning;
    private bool _fillingSliders;
    private bool _tuneWaiting;

    private bool IsTuning => _tuneFrom is not null;

    private bool HasUnsavedTuning => IsTuning && (_tunedBefore.Count > 0 || !_tuning.ChangesNothing);

    private void PrepareTuning()
    {
        TuneButton.Click += (_, _) =>
        {
            if (!IsTuning) StartTuning();
            else if (MayLeaveTuning()) StopTuning();
        };
        (TuneSpeed.Minimum, TuneSpeed.Maximum) = (Tuning.Slowest, Tuning.Fastest);
        TuneHold.Maximum = Tuning.LongestHold;
        TuneStrength.Maximum = Tuning.Strongest;
        TuneSpeed.ValueChanged += (_, _) => MoveSlider(t => t with { Speed = Math.Round(TuneSpeed.Value, 2) });
        TuneStrength.ValueChanged += (_, _) => MoveSlider(t => t with { Strength = Math.Round(TuneStrength.Value, 2) });
        TuneHold.ValueChanged += (_, _) => MoveSlider(t => t with
        {
            Hold = Math.Round(TuneHold.Value, 2),
            HoldAt = t.Hold == 0 ? Math.Min(_tuneFrom!.Length, t.ToOld(_playback.Time)) : t.HoldAt,
        });
        TuneReset.Click += (_, _) =>
        {
            StopTuning();
            SwitchVersion(_version);
            StartTuning();
        };
        TuneSave.Click += (_, _) => SaveTuning();
        TuneLoop.Click += (_, _) => SwitchLoop();
    }

    private void StartTuning()
    {
        if (_sketches.Count > 0)
        {
            Say("Add or clear your drawing first.");
            return;
        }
        if (!MayLeaveSetup()) return;
        StopSetup();
        try
        {
            _tuneFrom = _tuned = _move!.ReadPrecisely(_library, _version);
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Say(problem.Message);
            return;
        }
        SetDrawing(false);
        SetPlacing(false);
        SetLayering(false);
        SetPosing(false);
        SetCasting(false);
        _tunedBefore.Clear();
        Retarget(Bar.Mark, View.Highlight, _chosen is null ? _parts.Name(new Anatomy(_take!.Body)) : _notes.Comments.FirstOrDefault(c => c.Id == _chosen)?.Target.Limb);
        TuneButton.Classes.Set("chosen", true);
        TuneBar.IsVisible = true;
    }

    private void StopTuning()
    {
        _tuneFrom = _tuned = null;
        _tuning = new Tuning(0, 1);
        _tuneWaiting = false;
        _tunedBefore.Clear();
        TuneButton.Classes.Set("chosen", false);
        TuneBar.IsVisible = false;
    }

    private bool MayLeaveTuning()
    {
        if (!HasUnsavedTuning) return true;
        Say("Save or reset your adjustment first.");
        return false;
    }

    private void Retarget((double From, double To)? mark, IReadOnlyList<string> chosen, string? limb = null)
    {
        if (!IsTuning) return;
        ShowTuning();
        var failed = _tuned is null;
        if (!_tuning.ChangesNothing && _tuned is { } tuned)
        {
            _tunedBefore.Add(_tuning.InWords(_tuneFrom!.Length));
            _tuneFrom = tuned;
        }
        var parts = chosen.Select(p => p.Replace("object on ", "")).Where(p => _take!.Body.Joints.Any(j => j.Part == p)).ToList();
        var length = _tuneFrom!.Length;
        _shownTuning = null;
        _tuning = new Tuning(Math.Min(mark?.From ?? 0, length), Math.Min(mark?.To ?? length, length), Parts: parts.Count == 0 ? null : parts, Limb: limb).SnapTo(_tuneFrom);
        FillSliders();
        if (!failed) return;
        _tuneWaiting = true;
        ShowTuning();
    }

    private void SwitchLoop()
    {
        if (!IsTuning) return;
        Retarget(Bar.Mark, _tuning.Parts ?? [], _tuning.Limb);
        if (_tuned is null) return;
        _tuneFrom = _tuneFrom! with { Loop = !_tuneFrom.Loop };
        var (now, before) = _tuneFrom.Loop ? (LoopOn, LoopOff) : (LoopOff, LoopOn);
        if (_tunedBefore.LastOrDefault() == before) _tunedBefore.RemoveAt(_tunedBefore.Count - 1);
        else _tunedBefore.Add(now);
        _tuneWaiting = true;
        ShowTuning();
        FillSliders();
    }

    private void MoveSlider(Func<Tuning, Tuning> change)
    {
        if (_fillingSliders || !IsTuning) return;
        var changed = change(_tuning);
        if (changed == _tuning) return;
        _tuning = changed.SnapTo(_tuneFrom!);
        FillSliders();
        if (_tuneWaiting) return;
        _tuneWaiting = true;
        Dispatcher.UIThread.Post(ShowTuning, DispatcherPriority.Background);
    }

    private void ShowTuning()
    {
        if (!_tuneWaiting) return;
        _tuneWaiting = false;
        if (!IsTuning) return;
        try
        {
            var tuned = _tuneFrom!.Tune(_tuning, _take!.Body);
            var take = tuned.Play(_take!.Title, _take.Body) with { Layers = _take.Layers };
            var (playing, moment) = (_playback.Playing, _shownTuning?.ToOld(_playback.Time) ?? _playback.Time);
            (_tuned, _take, _shownTuning) = (tuned, take, _tuning);
            _playback.Restart(Shown!);
            _playback.Seek(Math.Min(_tuning.ToNew(moment), take.Length));
            if (playing) _playback.Play();
            var marked = Bar.Mark is not null;
            Bar.SetTake(take);
            if (marked)
            {
                Bar.SetMark((_tuning.ToNew(_tuning.From), _tuning.ToNew(_tuning.To)));
                Comments.SetMark(Bar.Mark);
            }
            Tell(TuneProblem, null);
            ShowPose();
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            _tuned = null;
            Tell(TuneProblem, problem.Message);
        }
        TuneSave.IsEnabled = HasUnsavedTuning && _tuned is not null;
    }

    private void FillSliders()
    {
        _fillingSliders = true;
        (TuneSpeed.Value, TuneHold.Value, TuneStrength.Value) = (_tuning.Speed, _tuning.Hold, _tuning.Strength);
        _fillingSliders = false;
        static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
        TuneWhere.Text = _tuning.From <= 0 && _tuning.To >= _tuneFrom!.Length - 1e-6 ? "WHOLE MOVE" : Text($"{_tuning.From:0.00} TO {_tuning.To:0.00} S");
        TuneSpeedText.Text = Text($"SPEED: {_tuning.Speed * 100:0}%");
        TuneHoldText.Text = _tuning.Hold == 0 ? "HOLD: NONE" : Text($"HOLD: {_tuning.Hold:0.00} S AT {_tuning.HoldAt:0.00} S");
        TuneStrengthText.Text = Text($"STRENGTH: {_tuning.Strength * 100:0}%");
        TuneLoop.Content = _tuneFrom!.Loop ? "LOOP: ON" : "LOOP: OFF";
        TuneLoop.Classes.Set("chosen", _tuneFrom.Loop);
        TunePart.Text = _tuning.Parts is { } parts ? _tuning.Limb ?? Target.NameOf(parts) : "Whole body";
        TuneSave.IsEnabled = TuneReset.IsEnabled = HasUnsavedTuning;
    }

    private void SaveTuning()
    {
        ShowTuning();
        if (!HasUnsavedTuning || _tuned is not { } tuned) return;
        try
        {
            var changes = _tuning.ChangesNothing ? _tunedBefore : [.. _tunedBefore, _tuning.InWords(_tuneFrom!.Length)];
            _move!.SaveTuned(_library, tuned, _version, changes);
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Say(problem.Message);
            return;
        }
        StopTuning();
        FollowVersions(true);
    }
}
