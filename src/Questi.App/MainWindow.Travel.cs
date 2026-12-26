using System.Numerics;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private bool _still;
    private (Take Of, Vector3 Way) _round;

    private bool Travels => WayOfRound != Vector3.Zero;

    private Vector3 WayOfRound
    {
        get
        {
            if (Shown is not { } take) return Vector3.Zero;
            if (!ReferenceEquals(_round.Of, take)) _round = (take, Travel.PerRound(take));
            return _round.Way;
        }
    }

    private void FollowTravel()
    {
        var way = _settingUp ? Vector3.Zero : WayOfRound;
        StillButton.IsVisible = way != Vector3.Zero;
        var follow = way == Vector3.Zero ? Vector3.Zero : way * (float)(_playback.Time / Shown!.Length);
        View.FloorShift = _still ? follow : way * -_playback.Rounds;
        View.Follow = follow;
    }

    private void ToggleStill()
    {
        _still = !_still;
        StillButton.Classes.Set("chosen", _still);
        ShowPose();
    }
}
