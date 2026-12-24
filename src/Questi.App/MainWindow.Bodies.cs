using System.Globalization;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private const int BodyCell = 270;

    private string? _bodyFile;
    private Rig? _bodyAsInFile;
    private Rig? _bodyToFit;
    private int _bodyTurn;
    private double _bodyScale = 1;

    private void PrepareBodies()
    {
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
            if (ReadHeight() is not { } height || !IsHeight(height) || Math.Abs(height - ShownHeight) < 0.005) return;
            _bodyScale = BodyFit.ScaleFor(_bodyAsInFile, height);
            ShowBodyPreview();
        };
        BodyCancel.Click += (_, _) => CloseBodyDialog();
        BodySave.Click += (_, _) => SaveBody();
    }

    private static bool IsHeight(double height) => height is >= BodyFit.LeastHeight and <= BodyFit.MostHeight;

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
        BodyHeight.Text = ShownHeight.ToString("0.##", CultureInfo.InvariantCulture);
        Tell(BodyProblem, null);
        Cover.IsVisible = BodyDialog.IsVisible = true;
        ShowBodyPreview();
        BodyHeight.Focus();
        BodyHeight.SelectAll();
    }

    private void ShowBodyPreview()
    {
        var body = BodyFit.Fitted(_bodyAsInFile!, _bodyTurn, _bodyScale);
        var beside = _bodyFile is not null && _newBody is not null ? _newBody : _library.Bodies.FirstOrDefault(b => b.Name != _bodyToFit?.Name);
        BodyPreview.Source = Bitmaps.From(BodyPicture.Draw(body, beside, BodyCell));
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
                (_library, var added) = _library.ImportBody(file, BodyName.Text ?? "", Math.Abs(height - BodyFit.HeightOf(_bodyAsInFile!)) < 0.005 ? null : height, _bodyTurn);
                CloseBodyDialog();
                ShowBodies(added.Name);
                Tell(NewProblem, null);
                return;
            }
            (_library, _) = _library.FitBody(_bodyToFit!, Math.Abs(height - BodyFit.HeightOf(_bodyToFit!)) < 0.005 ? null : height, _bodyTurn);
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
