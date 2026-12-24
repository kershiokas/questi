using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private const uint UsedColor = 0xFF4FC3F7;
    private const string Nothing = "NOTHING";

    private bool _layering;
    private bool _fillingLayers;
    private DateTime _layersSeen;
    private Layering _layers = Layering.None;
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
        LayerWhole.Click += (_, _) => ChangeLayers(l => l with { Parts = null, Over = null });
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
            if (over != _layers.Over) ChangeLayers(l => l with { Over = over });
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
            ChangeLayers(l => l.With(part, View.Adding, _take!.Body, new Anatomy(_take.Body)) is var changed && changed.Parts is null ? changed with { Over = null } : changed);
        return true;
    }

    private void ChangeLayers(Func<Layering, Layering> change)
    {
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
    }

    private void ReadLayers()
    {
        _shown = null;
        _layersSeen = _move!.LayeringChanged;
        try
        {
            _layers = _move.ReadLayering();
            _below = _layering ? _move.MovesBelow(_library) : [];
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            _layers = Layering.None;
            Tell(LayerProblem, problem.Message);
        }
        if (_take is not null)
        {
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
        InLayer.Text = _layers.IsUsual ? "Whole body" : $"{(_layers.Parts is { } used ? string.Join(", ", used) : "Whole body")}\nLayer {_layers.Layer}{(_layers.Over is { } over ? $", over {over.Replace('_', ' ')}" : "")}";
        View.Tints = _layering ? (_layers.Parts ?? _take?.Body.Joints.Select(j => j.Part) ?? []).ToDictionary(p => p, _ => UsedColor) : _settingUp ? View.Tints : null;
        if (!_layering) return;
        _fillingLayers = true;
        LayerParts.Text = _layers.Parts is { } parts ? string.Join(", ", parts) : "Whole body";
        LayerWhole.IsVisible = _layers.Parts is not null;
        LayerNumber.Value = _layers.Layer;
        LayerText.Text = $"LAYER: {_layers.Layer} OF {Layering.Highest}";
        LayerOver.ItemsSource = _below.Select(m => m.Description.Name).Prepend(Nothing).ToList();
        LayerOver.SelectedIndex = 1 + _below.ToList().FindIndex(m => Path.GetFileName(m.Folder) == _layers.Over);
        LayerOver.IsEnabled = _layers.Parts is not null;
        LayerSetBy.Text = _layers.ByAi ? "The AI may change this" : "Set by you, the AI keeps it";
        LayerByAi.IsVisible = !_layers.ByAi;
        _fillingLayers = false;
    }

    private void FollowLayers()
    {
        if (_move is not null && _move.LayeringChanged != _layersSeen) ReadLayers();
        else _shown = null;
    }
}
