using System.Globalization;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private const int BodyCell = 270;

    private const int BodyTileSize = 96;
    private const int SmallBodyTileSize = 64;

    private readonly BodyPictures _bodyPictures = new();
    private string? _bodyFile;
    private Rig? _bodyAsInFile;
    private Rig? _bodyToFit;
    private int _bodyTurn;
    private double _bodyScale = 1;
    private SliderRange _bodySizes = SliderRange.Around(1, null);
    private bool _fillingBodySize;

    private void PrepareBodies()
    {
        Start.MainBodyAsked += OfferMainBody;
        MainBodyNone.Click += (_, _) => TakeMainBody(null);
        MainBodyCancel.Click += (_, _) => HideDialogs();
        BodyImport.Click += async (_, _) => await ChooseBodyFile();
        SetupFit.Click += (_, _) => StartFitting();
        BodyTurn.Click += (_, _) =>
        {
            _bodyTurn = BodyFit.Whole(_bodyTurn + 90);
            ShowBodyPreview();
        };
        BodyHeight.TextChanged += (_, _) =>
        {
            if (_bodyAsInFile is null || !BodyDialog.IsVisible) return;
            Tell(BodyProblem, null);
            if (ReadHeight() is not { } height || !IsHeight(height) || IsSameHeight(height, ShownHeight)) return;
            _bodyScale = BodyFit.ScaleFor(_bodyAsInFile, height);
            FillBodySize();
            ShowBodyPreview();
        };
        BodySize.ValueChanged += (_, _) =>
        {
            if (_fillingBodySize || _bodyAsInFile is null || !BodyDialog.IsVisible) return;
            BodyHeight.Text = InWords(_bodySizes.ValueAt(BodySize.Value));
        };
        BodyCancel.Click += (_, _) => CloseBodyDialog();
        BodySave.Click += (_, _) => SaveBody();
    }

    private void ShowMainBody()
    {
        var name = _project!.Description.Body;
        Start.ShowMainBody(name, _library.Bodies.FirstOrDefault(b => b.Name == name) is { } body ? _bodyPictures.Of(body) : null);
    }

    private void OfferMainBody()
    {
        _library = _library.WithFreshBodies();
        if (_library.Bodies.Count == 0)
        {
            Say("Import a body first.");
            return;
        }
        FillBodies(MainBodies, _library.Bodies, "", HeightInProject, BodyTileSize, b => TakeMainBody(b.Name));
        Mark(MainBodies, MainBodies.Children.ElementAtOrDefault(_library.Bodies.ToList().FindIndex(b => b.Name == _project!.Description.Body)));
        MainBodyNone.IsEnabled = _project!.Description.Body is not null;
        Cover.IsVisible = MainBodyDialog.IsVisible = true;
    }

    private void TakeMainBody(string? name)
    {
        HideDialogs();
        try
        {
            _project = _project!.WithBody(_library, name);
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Say(problem.Message);
        }
        ShowMainBody();
    }

    private Button BodyTile(Rig body, string action, string about, int size, Action choose)
    {
        var name = body.Name.Replace('_', ' ');
        var inside = new StackPanel { Width = size };
        inside.Children.Add(new Image { Source = _bodyPictures.Of(body), Width = size, Height = size });
        inside.Children.Add(new TextBlock { Text = name, FontSize = 11, Margin = new Avalonia.Thickness(4, 3, 4, 0), TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis });
        var small = new TextBlock { Text = about, FontSize = 10, Foreground = (Avalonia.Media.IBrush)this.FindResource("Quiet")!, Margin = new Avalonia.Thickness(4, 0, 4, 3), TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
        inside.Children.Add(small);
        var tile = new Button { Content = inside, Padding = default, Tag = $"{action} {name.ToUpperInvariant()}".Trim() };
        ToolTip.SetTip(tile, $"{name}, {BodyPictures.HeightOf(body)}");
        tile.Click += (_, _) => choose();
        return tile;
    }

    private void FillBodies(Panel panel, IEnumerable<Rig> bodies, string action, Func<Rig, string> about, int size, Action<Rig> choose)
    {
        panel.Children.Clear();
        foreach (var body in bodies)
        {
            Button? tile = null;
            tile = BodyTile(body, action, about(body), size, () =>
            {
                if (action.Length == 0) Mark(panel, tile);
                choose(body);
            });
            panel.Children.Add(tile);
        }
    }

    private static bool IsHeight(double height) => height is >= BodyFit.LeastHeight and <= BodyFit.MostHeight;

    private static string InWords(double height) => height.ToString(height >= 1 ? "0.##" : "0.####", CultureInfo.InvariantCulture);

    private static bool IsSameHeight(double height, double other) => Math.Abs(height - other) < (other >= 1 ? 0.005 : 0.0001);

    private void FillBodySize()
    {
        _fillingBodySize = true;
        BodySize.Value = _bodySizes.PlaceOf(ShownHeight);
        _fillingBodySize = false;
    }

    private double ShownHeight => BodyFit.HeightOf(_bodyAsInFile!) * _bodyScale;

    private double? ReadHeight() => double.TryParse((BodyHeight.Text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var height) ? height : null;

    private async Task ChooseBodyFile()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a body",
            FileTypeFilter = [new FilePickerFileType("Bodies") { Patterns = Library.BodyEndings.Select(e => "*" + e).ToList() }],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) OfferBody(path);
    }

    public void OfferBody(string path)
    {
        try
        {
            var body = Library.ReadBody(path);
            (_bodyFile, _bodyToFit) = (path, null);
            OpenBodyDialog("Import body", body, _library.FreeBodyName(Path.GetFileNameWithoutExtension(path)), 0, 1);
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Tell(NewProblem, problem.Message);
        }
    }

    private void StartFitting()
    {
        if (!MayLeaveSetup()) return;
        var body = _library.BodyCalled(_move!.Description.Body);
        (_bodyFile, _bodyToFit) = (null, body);
        OpenBodyDialog(body.Name, body.AsInFile ?? body, body.Name, body.Setup.Turn, body.Setup.Scale ?? 1);
    }

    private void OpenBodyDialog(string title, Rig asInFile, string name, int turn, double scale)
    {
        (_bodyAsInFile, _bodyTurn, _bodyScale) = (asInFile, turn, scale);
        NewDialog.IsVisible = false;
        BodyTitle.Text = title;
        BodyName.Text = name;
        BodyNameChoice.IsVisible = _bodyFile is not null;
        BodySave.Content = _bodyFile is null ? "SAVE" : "IMPORT";
        _bodySizes = SliderRange.Around(ShownHeight, BesideBody() is { } beside ? BodyFit.HeightOf(beside) : null);
        BodyHeight.Text = InWords(ShownHeight);
        FillBodySize();
        Tell(BodyProblem, null);
        Cover.IsVisible = BodyDialog.IsVisible = true;
        ShowBodyPreview();
        BodyHeight.Focus();
        BodyHeight.SelectAll();
    }

    private Rig? BesideBody() => _bodyFile is not null && _newBody is not null ? _newBody : _library.Bodies.FirstOrDefault(b => b.Name != _bodyToFit?.Name);

    private void ShowBodyPreview()
    {
        var body = BodyFit.Fitted(_bodyAsInFile!, _bodyTurn, _bodyScale);
        BodyPreview.Source = Bitmaps.From(BodyPicture.Draw(body, BesideBody(), BodyCell));
    }

    private void CloseBodyDialog()
    {
        HideDialogs();
        if (_bodyFile is not null) Cover.IsVisible = NewDialog.IsVisible = true;
    }

    private void SaveBody()
    {
        if (ReadHeight() is not { } height || !IsHeight(height))
        {
            Tell(BodyProblem, "Enter a height above 0.");
            return;
        }
        try
        {
            if (_bodyFile is { } file)
            {
                (_library, var added) = _library.ImportBody(file, BodyName.Text ?? "", IsSameHeight(height, BodyFit.HeightOf(_bodyAsInFile!)) ? null : height, _bodyTurn);
                CloseBodyDialog();
                ShowBodies(added.Name);
                Tell(NewProblem, null);
                return;
            }
            (_library, _) = _library.FitBody(_bodyToFit!, IsSameHeight(height, BodyFit.HeightOf(_bodyToFit!)) ? null : height, _bodyTurn);
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Tell(BodyProblem, problem.Message);
            return;
        }
        HideDialogs();
        StopSetup();
        ShowTake(_move!.Play(_library, _version));
    }
}
