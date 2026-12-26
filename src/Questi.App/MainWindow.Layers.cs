using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private const uint UsedColor = 0xFF4FC3F7;
    private const string Nothing = "NOTHING";
    private const string OnlyNewest = "Only the newest version can be changed.";

    private bool _layering;
    private bool _fillingLayers;
    private DateTime _layersSeen;
    private Layering _layers = Layering.None;
    private Layering _layersShown = Layering.None;
    private IReadOnlyList<Move> _below = [];
    private (Take Of, Take Shown)? _shown;

    private Take? Shown
    {
        get
        {
            if (_take is not { } take || _move is not { } move) return _take;
            if (_shown is { } known && ReferenceEquals(known.Of, take)) return known.Shown;
            Take shown;
            try
            {
                shown = move.Layered(_library, take, () => _playback.Rounds * take.Length);
            }
            catch (Exception problem) when (IsExpected(problem))
            {
                shown = take;
            }
            _shown = (take, shown);
            return shown;
        }
    }

    private void PrepareLayers()
    {
        LayersButton.Click += (_, _) => SetLayering(!_layering);
        LayerWhole.Click += (_, _) => ChangeLayers(WithWholeBody);
        LayerOverride.Click += (_, _) => ChangeLayers(l => l with { Additive = false });
        LayerAdditive.Click += (_, _) => ChangeLayers(l => l with { Additive = true });
        LayerMerge.Click += (_, _) => MergeTheLayers();
        LayerByAi.Click += (_, _) =>
        {
            _move!.LetTheAiChooseLayers();
            ReadLayers();
        };
        (LayerNumber.Minimum, LayerNumber.Maximum) = (Layering.Lowest, Layering.Highest);
        LayerNumber.ValueChanged += (_, _) =>
        {
            if (!_fillingLayers && (int)LayerNumber.Value != _layers.Layer) ChangeLayers(l => l with { Layer = (int)LayerNumber.Value });
        };
        LayerOver.SelectionChanged += (_, _) =>
        {
            if (_fillingLayers || LayerOver.SelectedIndex < 0) return;
            var over = LayerOver.SelectedIndex == 0 ? null : Path.GetFileName(_below[LayerOver.SelectedIndex - 1].Folder);
            if (over != _layers.Over) ChangeLayers(l => l with { Over = over, Additive = over is not null && (l.Additive || l.Parts is null) });
        };
    }

    private void SetLayering(bool layering)
    {
        if (layering == _layering) return;
        if (layering)
        {
            if (!MayLeaveSetup() || !MayLeaveTuning()) return;
            StopSetup();
            StopTuning();
            SetDrawing(false);
            SetPlacing(false);
            SetCasting(false);
            SetPosing(false);
            ChoosePart(null);
        }
        _layering = layering;
        LayersButton.Classes.Set("chosen", layering);
        LayerBar.IsVisible = layering;
        if (_move is not null) ReadLayers();
        ShowHint();
    }

    private bool TakeLayerClick(string? part)
    {
        if (!_layering) return false;
        if (part is not null && !part.StartsWith("object on "))
            ChangeLayers(l => l.With(part, View.Adding, _take!.Body, new Anatomy(_take.Body)) is var changed && changed.Parts is null ? WithWholeBody(changed) : changed);
        return true;
    }

    private static Layering WithWholeBody(Layering layers) => layers with { Parts = null, Over = layers.Additive ? layers.Over : null };

    private void ChangeLayers(Func<Layering, Layering> change)
    {
        if (_version != _latest)
        {
            Tell(LayerProblem, OnlyNewest);
            return;
        }
        try
        {
            _move!.ChangeLayering(_library, change, false);
            Tell(LayerProblem, null);
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Tell(LayerProblem, problem.Message);
        }
        ReadLayers();
        ShowMovesIfChanged();
    }

    private void ReadLayers()
    {
        _shown = null;
        _layersSeen = _move!.LayeringChanged;
        try
        {
            _layersShown = _move.LayeringOf(_version);
            _layers = _version == _latest ? _move.ReadLayering() : _layersShown;
            _below = _layering ? _move.MovesBelow(_library) : [];
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            _layers = _layersShown = Layering.None;
            Tell(LayerProblem, problem.Message);
        }
        if (_take is not null)
        {
            _take = _take with { Layers = _layersShown };
            var (time, playing) = (_playback.Time, _playback.Playing);
            _playback.Restart(Shown!);
            _playback.Seek(time);
            if (playing) _playback.Play();
        }
        FillLayers();
        if (_take is not null) ShowPose();
    }

    private void FillLayers()
    {
        var isNext = !_layers.MeansTheSameAs(_layersShown);
        InLayer.Text = InWords(_layersShown) + (isNext ? $"\nNext version: {(_layers.Additive ? $"added to {_layers.Over!.Replace('_', ' ')}" : "not additive")}" : "");
        View.Tints = _layering ? (_layers.Parts ?? _take?.Body.Joints.Select(j => j.Part) ?? []).ToDictionary(p => p, _ => UsedColor) : _settingUp ? View.Tints : null;
        if (!_layering) return;
        _fillingLayers = true;
        LayerParts.Text = _layers.Parts is { } parts ? string.Join(", ", parts) : "Whole body";
        LayerWhole.IsVisible = _layers.Parts is not null;
        LayerNumber.Value = _layers.Layer;
        LayerText.Text = $"LAYER: {_layers.Layer} OF {Layering.Highest}";
        LayerOver.ItemsSource = _below.Select(m => m.Description.Name).Prepend(Nothing).ToList();
        LayerOver.SelectedIndex = 1 + _below.ToList().FindIndex(m => Path.GetFileName(m.Folder) == _layers.Over);
        LayerModes.IsVisible = _layers.Over is not null;
        LayerOverride.Classes.Set("chosen", !_layers.Additive);
        LayerAdditive.Classes.Set("chosen", _layers.Additive);
        LayerNext.IsVisible = isNext;
        LayerMerge.IsVisible = _version == _latest && _layersShown.Over is not null;
        LayerNumber.IsEnabled = LayerOver.IsEnabled = LayerWhole.IsEnabled = LayerModes.IsEnabled = _version == _latest;
        LayerSetBy.Text = _version != _latest ? $"Version {_version} of {_latest}" : _layers.ByAi ? "The AI may change this" : "Set by you, the AI keeps it";
        LayerByAi.IsVisible = !_layers.ByAi && _version == _latest;
        _fillingLayers = false;
    }

    private static string InWords(Layering layers) => layers.IsUsual ? "Whole body"
        : $"{(layers.Parts is { } used ? string.Join(", ", used) : "Whole body")}\nLayer {layers.Layer}{(layers.Over is { } over ? $", {(layers.Additive ? "added to" : "over")} {over.Replace('_', ' ')}" : "")}";

    private async void MergeTheLayers()
    {
        var (move, library) = (_move!, _library);
        LayerMerge.IsEnabled = false;
        try
        {
            await Task.Run(() => move.MergeLayers(library));
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Tell(LayerProblem, problem.Message);
            return;
        }
        finally
        {
            LayerMerge.IsEnabled = true;
        }
        if (_move?.Folder != move.Folder) return;
        Tell(LayerProblem, null);
        ReadObjects();
        FollowVersions(true);
        ShowMovesIfChanged();
    }

    private void FollowLayers()
    {
        if (_move is not null && _move.LayeringChanged != _layersSeen) ReadLayers();
        else _shown = null;
    }
}
