using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private static readonly IReadOnlyDictionary<string, Xf> AtRest = new Dictionary<string, Xf>();

    private bool _limiting;
    private string? _limitPart;
    private LimitDraft? _limitDraft;
    private IReadOnlyDictionary<string, Xf> _limitPose = AtRest;

    private void PrepareLimits()
    {
        SetupPoints.Click += (_, _) => SetLimiting(false);
        SetupLimits.Click += (_, _) => SetLimiting(true);
        Limits.PartChosen += ChooseLimited;
        Limits.Previewed += (part, angle, degrees) =>
        {
            _limitPose = _limitDraft!.PoseAt(part, angle, degrees);
            ShowPose();
        };
        Limits.Changed += () =>
        {
            _setupChanged = SetupSave.IsEnabled = SetupReset.IsEnabled = _limitDraft!.IsChanged || _setups.Any(s => !ReferenceEquals(s.Value, SavedSetup(s.Key)));
            Tell(SetupProblem, null);
        };
    }

    private Setup SavedSetup(string name) => name.Length == 0 ? SetupBody.Setup : ModelOf(name)?.Setup ?? Setup.None;

    private void StartLimits(string? part)
    {
        _library = _library.WithFreshBodies();
        _limitDraft = new LimitDraft(_library.BodyCalled(_move!.Description.Body));
        _limitPose = AtRest;
        _limitPart = KnownJoint(part);
    }

    private void StopLimits() => (_limitDraft, _limitPart, _limitPose) = (null, null, AtRest);

    private void SetLimiting(bool limiting)
    {
        if (limiting == _limiting) return;
        LeaveEmptyBox();
        _limiting = limiting;
        AskForSpot(false);
        if (limiting && _limitPart is null) _limitPart = KnownJoint(_setupLimb);
        _limitPose = AtRest;
        FillSetup();
        ShowPose();
    }

    private string? KnownJoint(string? part) => part is not null && SetupBody.Joints.Any(j => j.Part == part) ? part : null;

    private void ChooseLimited(string? part)
    {
        _limitPart = KnownJoint(part);
        _limitPose = AtRest;
        FillSetup();
        ShowPose();
    }

    private void FillLimits()
    {
        SetupPoints.Classes.Set("chosen", !_limiting);
        SetupLimits.Classes.Set("chosen", _limiting);
        LimbPage.IsVisible = PointPage.IsVisible = !_limiting;
        Limits.IsVisible = _limiting;
        if (_limiting) Limits.Show(_limitDraft!, _limitPart is null ? [] : _shape!.LimbOf(_limitPart).Where(p => KnownJoint(p) is not null).ToList(), _limitPart);
        ShowHint();
    }

    private Library SaveBody(Rig body, Setup setup)
    {
        var library = _library.SaveSetup(body, setup with { Limits = body.Setup.Limits });
        return _limitDraft is { IsChanged: true } draft ? library.LimitJoints(library.BodyCalled(body.Name), draft.Changes).Library : library;
    }
}
