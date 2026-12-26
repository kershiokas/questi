using Avalonia.Controls;
using Avalonia.Media;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private const int PoseTileSize = 68;

    private readonly Dictionary<(string Body, string Name), (BodyPose Pose, Avalonia.Media.Imaging.Bitmap Picture)> _posePictures = [];
    private bool _posing;

    private Member? MemberToPose => _take is not { } take ? null : take.Body.MemberOf(View.Highlight.Count > 0 ? View.Highlight[0] : take.Body.Joints[0].Part);

    private void PreparePosing()
    {
        PosesButton.Click += (_, _) => SetPosing(!_posing);
        PoseSave.Click += (_, _) => SavePose();
        PoseName.TextChanged += (_, _) => Tell(PoseProblem, null);
    }

    private void SetPosing(bool posing)
    {
        if (posing == _posing) return;
        if (posing)
        {
            if (!MayLeaveSetup() || !MayLeaveTuning()) return;
            StopSetup();
            StopTuning();
            SetDrawing(false);
            SetPlacing(false);
            SetLayering(false);
            SetCasting(false);
            if (_playback.Playing) TogglePlay();
        }
        _posing = posing;
        PosesButton.Classes.Set("chosen", posing);
        PoseBar.IsVisible = posing;
        PoseName.Text = "";
        Tell(PoseProblem, null);
        ShowPoseTiles();
        ShowPoseParts();
        ShowHint();
    }

    private void ShowPoseParts()
    {
        if (!_posing || _take is null) return;
        PoseSave.IsEnabled = false;
        PoseParts.Text = "Click a part";
        if (View.Highlight.Count == 0) return;
        try
        {
            var made = PoseNow();
            PoseParts.Text = made.Parts.Count == 1 ? made.Parts.Keys.First() : $"{made.On}, {made.Parts.Count} parts";
            PoseSave.IsEnabled = true;
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            PoseParts.Text = problem.Message;
        }
    }

    private BodyPose PoseNow()
    {
        var member = MemberToPose!;
        if (View.Highlight.Any(p => !_take!.Body.Joints.Any(j => j.Part == p) || _take.Body.MemberOf(p).Name != member.Name)) throw new ProjectProblem("Choose parts of one body.");
        var pose = _take!.Pose(_playback.Time);
        return BodyPose.From(member.Body, View.Highlight.Select(member.Own).ToList(), member.Body.Joints.ToDictionary(j => j.Part, j => pose.GetValueOrDefault(member.Prefix + j.Part, Xf.Identity)));
    }

    private void SavePose()
    {
        try
        {
            _library = _library.SavePose(MemberToPose!.Body, PoseName.Text ?? "", PoseNow());
            PoseName.Text = "";
            Tell(PoseProblem, null);
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Tell(PoseProblem, problem.Message);
            return;
        }
        ShowPoseTiles();
    }

    private void ShowPoseTiles()
    {
        if (!_posing || MemberToPose is not { } member) return;
        var body = _library.BodyCalled(member.Body.Name);
        var own = body.Source is { } file ? ReadyPoses.ReadOwn(file) : new Dictionary<string, BodyPose>();
        var missing = body.Poses.Where(p => !_posePictures.TryGetValue((body.Name, p.Key), out var known) || !known.Pose.IsLike(p.Value)).Select(p => p.Key).ToList();
        foreach (var (name, picture) in missing.Zip(BodyPicture.EachPose(body, missing, PoseTileSize * 2))) _posePictures[(body.Name, name)] = (body.Poses[name], Bitmaps.From(picture));
        PoseTiles.Children.Clear();
        PosesEmpty.IsVisible = body.Poses.Count == 0;
        foreach (var name in body.Poses.Keys)
        {
            var inside = new StackPanel { Width = PoseTileSize };
            inside.Children.Add(new Image { Source = _posePictures[(body.Name, name)].Picture, Width = PoseTileSize, Height = PoseTileSize });
            inside.Children.Add(new TextBlock { Text = name, FontSize = 11, Margin = new Avalonia.Thickness(4, 3), TextTrimming = TextTrimming.CharacterEllipsis });
            var tile = new Panel { Tag = name, Background = (IBrush)this.FindResource("Raised")! };
            tile.Children.Add(inside);
            if (own.Keys.Contains(name)) tile.Children.Add(StartPage.DeleteButton(tile, "X", () => AskToDelete(body, name)));
            PoseTiles.Children.Add(tile);
        }
    }

    private void AskToDelete(Rig body, string name) => TryPreset(() => Ask($"Delete the pose \"{name}\" of {body.Name}? Saved versions keep it.", () =>
    {
        _library = _library.DeletePose(body, name);
        ShowPoseTiles();
    }));
}
