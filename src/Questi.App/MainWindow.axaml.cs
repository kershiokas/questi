using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow : Window
{
    private static readonly (string Name, double Speed)[] Speeds = [("1", 1), ("1/2", 0.5), ("1/4", 0.25), ("1/10", 0.1)];

    private readonly Playback _playback = new();
    private Library _library;
    private Take? _take;
    private TimeSpan? _lastTick;

    public MainWindow() : this(new ClaudeProgram(), Settings.UsualPath)
    {
    }

    public MainWindow(AiProgram ai, string settingsPath)
    {
        InitializeComponent();
        (_ai, _settingsPath, _settings) = (ai, settingsPath, Settings.Read(settingsPath));
        _library = Library.Load();

        Fill(ViewButtons, Core.View.All.Take(5), v => v.Name.ToUpperInvariant(), v => View.Camera = View.Camera with { Yaw = v.Yaw, Pitch = v.Pitch }, false);
        Fill(SpeedButtons, Speeds, s => s.Name, s => _playback.Speed = s.Speed);

        PlayButton.Click += (_, _) => TogglePlay();
        BackButton.Click += (_, _) => Step(-1);
        ForwardButton.Click += (_, _) => Step(1);
        LoopButton.Click += (_, _) => ToggleLoop();
        LoopButton.Classes.Set("chosen", _playback.Loop);
        ZoomButton.Click += (_, _) => ToggleZoom();
        StillButton.Click += (_, _) => ToggleStill();
        Bar.Scrubbed += time =>
        {
            _playback.Seek(time);
            ShowPose();
        };
        View.CameraTurned += () => Mark(ViewButtons, null);
        PrepareProjects();
        LeaveProject();
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        Opened += (_, _) => RequestAnimationFrame(OnTick);
    }

    private void ShowTake(Take take)
    {
        _take = take;
        _playback.Seek(0);
        _playback.Restart(Shown!);
        Bar.SetTake(take);
        FitCamera();
        Mark(ViewButtons, null);
        ShowPose();
    }

    private void OnTick(TimeSpan now)
    {
        var passed = _lastTick is { } last ? Math.Min((now - last).TotalSeconds, 0.1) : 0;
        _lastTick = now;
        if (_playback.Playing)
        {
            _playback.Advance(passed);
            ShowPose();
        }
        RequestAnimationFrame(OnTick);
    }

    private void ShowPose()
    {
        if (_take is not { } take) return;
        var world = ShownWorld;
        FollowBody(world);
        View.Show(ShownBody, world, take.Floor);
        View.Targets = _settingUp ? [] : Shown!.Targets(_playback.Time);
        View.Turns = _settingUp ? [] : Shown!.TurnTargets(_playback.Time);
        Bar.SetTime(_playback.Time);
        Comments.SetTime(Math.Min(take.Length, Math.Round(_playback.Time * Take.FrameRate) / Take.FrameRate));
        var frame = (int)Math.Floor(_playback.Time * Take.FrameRate + 1e-6);
        Clock.Text = string.Create(CultureInfo.InvariantCulture, $"{_playback.Time:0.000} s   frame {frame}");
        ShowStrokes();
        ShowHandles();
        PlayButton.Content = _playback.Playing ? "PAUSE" : "PLAY";
    }

    private void TogglePlay()
    {
        if (_settingUp) return;
        _playback.Toggle();
        ShowPose();
    }

    private void ToggleLoop()
    {
        _playback.Loop = !_playback.Loop;
        LoopButton.Classes.Set("chosen", _playback.Loop);
    }

    private void Step(int frames)
    {
        _playback.Step(frames);
        ShowPose();
    }

    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        if (Cover.IsVisible)
        {
            if (e.Key != Key.Escape) return;
            HideDialogs();
            e.Handled = true;
            return;
        }
        if (_casting && e.Key == Key.Escape)
        {
            SetCasting(false);
            e.Handled = true;
            return;
        }
        if (_posing && e.Key == Key.Escape)
        {
            SetPosing(false);
            e.Handled = true;
            return;
        }
        if (_layering && e.Key == Key.Escape)
        {
            SetLayering(false);
            e.Handled = true;
            return;
        }
        if (_placing && e.Key == Key.Escape)
        {
            if (_choosingLimb is not null) SelectObject(_placed);
            else if (_draft is null) SetPlacing(false);
            e.Handled = true;
            return;
        }
        if (_settingUp && e.Key == Key.Escape)
        {
            if (_addingPoint) AskForSpot(false);
            else if (!_setupChanged) StopSetup();
            e.Handled = true;
            return;
        }
        if (IsTuning && !HasUnsavedTuning && e.Key == Key.Escape)
        {
            StopTuning();
            e.Handled = true;
            return;
        }
        if (_move is null || References.IsVisible || FocusManager?.GetFocusedElement() is TextBox || e.Key is (Key.Left or Key.Right) && FocusManager?.GetFocusedElement() is RangeBar || e.KeyModifiers != KeyModifiers.None) return;
        switch (e.Key)
        {
            case Key.Space: TogglePlay(); break;
            case Key.Left: Step(-1); break;
            case Key.Right: Step(1); break;
            case Key.L: ToggleLoop(); break;
            case Key.F: ToggleZoom(); break;
            case Key.D: SetDrawing(!_drawing); break;
            default: return;
        }
        e.Handled = true;
    }

    private static void Fill<T>(Panel panel, IEnumerable<T> choices, Func<T, string> name, Action<T> choose, bool markFirst = true)
    {
        panel.Children.Clear();
        foreach (var choice in choices)
        {
            var button = new Button { Content = name(choice).Replace('_', ' '), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
            button.Click += (_, _) =>
            {
                Mark(panel, button);
                choose(choice);
            };
            panel.Children.Add(button);
        }
        if (markFirst && panel.Children.Count > 0) Mark(panel, panel.Children[0]);
    }

    private static void Mark(Panel panel, Control? chosen)
    {
        foreach (var child in panel.Children) child.Classes.Set("chosen", child == chosen);
    }
}
