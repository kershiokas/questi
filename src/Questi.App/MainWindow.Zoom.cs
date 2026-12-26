using System.Numerics;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private IReadOnlyList<string> _zoomedOn = [];
    private (Rig? Of, bool InSetup, IReadOnlyList<string> Names, Zoom? Zoom) _zoom = (null, false, [], null);

    private Rig ShownBody => _settingUp ? SetupBody : _placing || _casting ? _take!.Body : Shown!.Body;

    private IReadOnlyDictionary<string, Xf> ShownWorld => _settingUp ? SetupBody.Solve(_limitPose) : Shown!.Place(_playback.Time);

    private IReadOnlyList<string> Zoomable => _placing && ChosenObject is { } chosen && _take!.Body.Objects.FirstOrDefault(o => o.Id == chosen.Id) is { } item ? [item.Name] : View.Highlight;

    private Zoom? CurrentZoom
    {
        get
        {
            if (_zoomedOn.Count == 0) return null;
            var body = _take!.Body;
            if (!ReferenceEquals(_zoom.Of, body) || _zoom.InSetup != _settingUp || !ReferenceEquals(_zoom.Names, _zoomedOn)) _zoom = (body, _settingUp, _zoomedOn, Zoom.OnKnown(ShownBody, _zoomedOn));
            return _zoom.Zoom;
        }
    }

    private void ToggleZoom()
    {
        if (_take is null) return;
        var wanted = Zoomable;
        if (wanted.Count == 0 || wanted.SequenceEqual(_zoomedOn))
        {
            ShowWholeBody();
            return;
        }
        var world = ShownWorld;
        _zoomedOn = [.. wanted];
        if (CurrentZoom is not { } zoom)
        {
            _zoomedOn = [];
            return;
        }
        var (yaw, pitch) = (View.Camera.Yaw, View.Camera.Pitch);
        FollowBody(world);
        View.Camera = zoom.FitClearly(world, yaw, pitch);
        if (View.Camera.Yaw != yaw || View.Camera.Pitch != pitch) Mark(ViewButtons, null);
        ZoomButton.Classes.Set("chosen", true);
        ShowPose();
    }

    private void ShowWholeBody()
    {
        var (yaw, pitch) = (View.Camera.Yaw, View.Camera.Pitch);
        FitCamera();
        View.Camera = View.Camera with { Yaw = yaw, Pitch = pitch };
        ShowPose();
    }

    private void LeaveZoom()
    {
        if (_zoomedOn.Count > 0) ShowWholeBody();
    }

    private void ForgetZoom()
    {
        _zoomedOn = [];
        ZoomButton.Classes.Set("chosen", false);
    }

    private void FollowBody(IReadOnlyDictionary<string, Xf> world)
    {
        if (_zoomedOn.Count > 0 && CurrentZoom is null) FitCamera();
        FollowTravel();
        if (CurrentZoom is { } zoom) View.Follow = zoom.Middle(world);
    }
}
