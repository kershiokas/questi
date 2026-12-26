using Avalonia.Controls;
using Avalonia.Media;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private int _version = Move.FirstVersion;
    private int _latest = Move.FirstVersion;

    private void PrepareVersions() => UseVersion.Click += (_, _) =>
    {
        if (!MayLeaveTuning() || !MayLeaveSetup()) return;
        try
        {
            _move!.GoBackTo(_library, _version);
            FollowVersions(true);
            ShowMovesIfChanged();
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Say(problem.Message);
        }
    };

    private void FollowVersions(bool always = false)
    {
        if (_move is null) return;
        var latest = _move.LatestVersion;
        if (latest == _latest) return;
        var watching = _version == _latest;
        _latest = latest;
        if (always || watching && _sketches.Count == 0 && !_drawing && !HasUnsavedTuning && !_settingUp && !Comments.HasWords) SwitchVersion(latest);
        else ShowVersions();
    }

    private void SwitchVersion(int version)
    {
        if (_sketches.Count > 0)
        {
            Say("Add or clear your drawing first.");
            return;
        }
        if (!MayLeaveTuning() || !MayLeaveSetup()) return;
        StopTuning();
        StopSetup();
        try
        {
            var take = _move!.Play(_library, version);
            var (time, playing) = (_playback.Time, _playback.Playing);
            _version = version;
            _take = take;
            _chosen = null;
            _parts = PartChoice.None;
            View.Highlight = [];
            ReadLayers();
            _playback.Restart(Shown!);
            _playback.Seek(Math.Min(time, take.Length));
            if (playing) _playback.Play();
            Bar.SetTake(take);
            Comments.SetMark(null);
            Comments.SetParts(_parts, new Anatomy(take.Body));
            ShowVersions();
            ShowNotes();
            ShowPose();
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Say(problem.Message);
        }
    }

    private void ShowVersions()
    {
        VersionList.Children.Clear();
        var costs = _move!.ReadCosts();
        foreach (var number in _move!.FindVersions().Reverse())
        {
            var (by, changes) = About(number);
            var inside = new StackPanel();
            inside.Children.Add(new TextBlock { Text = $"{number}   " + (number == _latest && number != _version ? "NEW   " : "") + by, TextTrimming = TextTrimming.CharacterEllipsis });
            inside.Children.Add(new TextBlock { Text = changes + LayersThen(number), FontSize = 12, Foreground = (IBrush)this.FindResource("Quiet")!, TextWrapping = TextWrapping.Wrap });
            if (costs.TryGetValue(number, out var cost))
                inside.Children.Add(new TextBlock { Text = $"Tokens: {cost.InWords}", FontSize = 11, Foreground = (IBrush)this.FindResource("Quiet")!, TextWrapping = TextWrapping.Wrap });
            var button = new Button { Content = inside, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
            button.Classes.Set("chosen", number == _version);
            button.Click += (_, _) =>
            {
                if (number != _version) SwitchVersion(number);
            };
            VersionList.Children.Add(button);
        }
        UseVersion.IsVisible = _version != _latest;
        UseVersion.Content = $"GO BACK TO VERSION {_version}";
    }

    private string LayersThen(int number) => _move!.LayeringOf(number) is var then && (number == Move.FirstVersion && _move.Description.From is null || then.MeansTheSameAs(_move.NewestLayers)) ? ""
        : then.Additive ? $"\nAdded to {_move.BaseOf(then)?.Description.Name ?? then.Over}" : "\nNot additive";

    private (string By, string Changes) About(int number)
    {
        if (number == Move.FirstVersion) return ("Start", _move!.Description.From is { } from ? $"Imported from {from}" : "Empty pose");
        try
        {
            var animation = _move!.ReadVersion(number);
            return (animation?.By ?? "", animation?.Changes ?? "");
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            return ("Cannot be read", problem.Message);
        }
    }
}
