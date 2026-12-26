using System.Diagnostics;
using Avalonia.Controls;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private readonly HashSet<string> _toExport = [];
    private string? _exported;
    private IReadOnlyList<Move> _mayExport = [];

    private void PrepareExport()
    {
        ExportMove.Click += (_, _) => ShowExport();
        ExportClose.Click += (_, _) => HideDialogs();
        ExportNow.Click += async (_, _) => await Export();
        ExportEvery.Click += (_, _) => ChooseExports(_ => true);
        ExportNone.Click += (_, _) => ChooseExports(_ => false);
        WithTravel.Click += (_, _) => Mark(TravelButtons, WithTravel);
        InPlace.Click += (_, _) => Mark(TravelButtons, InPlace);
        Mark(TravelButtons, WithTravel);
        OwnParts.Click += (_, _) => Mark(MergeButtons, OwnParts);
        MergeLayers.Click += (_, _) => Mark(MergeButtons, MergeLayers);
        ExportShow.Click += (_, _) =>
        {
            if (_exported is { } file) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = false })?.Dispose();
        };
    }

    private void ShowExport()
    {
        IReadOnlyList<Move> moves = [];
        if (_move is null)
        {
            try
            {
                moves = _project!.ReadMoves();
            }
            catch (Exception problem) when (IsExpected(problem))
            {
                Say(problem.Message);
                return;
            }
            if (moves.Count == 0)
            {
                Say("No moves to export.");
                return;
            }
        }
        HideDialogs();
        ExportTitle.Text = _move is null ? "Export moves" : $"Export {_move.Description.Name}, version {_version}";
        ExportText.Text = "Roblox animation, .rbxmx";
        ExportChoices.IsVisible = _move is null;
        ExportNow.IsVisible = TravelButtons.IsVisible = true;
        Mark(TravelButtons, _move is not null && Travels ? InPlace : WithTravel);
        Mark(MergeButtons, OwnParts);
        ExportShow.IsVisible = false;
        ExportButtons.Children.Clear();
        _mayExport = _move is null ? moves : [_move];
        foreach (var move in moves) ExportButtons.Children.Add(ExportButton(move));
        ChooseExports(folder => moves.Any(m => m.Folder == folder && !m.IsEmpty));
        Cover.IsVisible = ExportDialog.IsVisible = true;
    }

    private Button ExportButton(Move move)
    {
        var button = new Button { Content = move.Description.Name.Replace('_', ' ') + (move.IsEmpty ? ", empty pose" : ""), Tag = move.Folder };
        button.Click += (_, _) => ChooseExports(folder => _toExport.Contains(folder) != (folder == move.Folder));
        return button;
    }

    private void ChooseExports(Func<string, bool> wanted)
    {
        var buttons = ExportButtons.Children.OfType<Button>().ToList();
        var chosen = buttons.Where(b => wanted((string)b.Tag!)).ToList();
        _toExport.Clear();
        foreach (var button in chosen) _toExport.Add((string)button.Tag!);
        foreach (var button in buttons) button.Classes.Set("chosen", chosen.Contains(button));
        ExportNow.IsEnabled = _move is not null || chosen.Count > 0;
        var included = _mayExport.Where(m => _move is not null || _toExport.Contains(m.Folder)).ToList();
        MergeButtons.IsVisible = included.Any(m => m.CanMerge(_move is null ? null : _version));
        Tell(ExportWarning, WarningFor(included));
    }

    private string? WarningFor(IEnumerable<Move> moves)
    {
        try
        {
            var names = moves.SelectMany(m => m.ReadCharacters().Others.Select(c => c.Body).Prepend(m.Description.Body)).Distinct().ToList();
            return RobloxKind.WarningFor(names.Select(_library.BodyCalled));
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            return problem.Message;
        }
    }

    private async Task Export()
    {
        var (project, move, version, folders) = (_project!, _move, _version, _toExport.ToHashSet());
        var inPlace = InPlace.Classes.Contains("chosen");
        var merge = MergeButtons.IsVisible && MergeLayers.Classes.Contains("chosen");
        ExportNow.IsEnabled = false;
        IReadOnlyList<ExportedFile> files;
        bool withObjects;
        try
        {
            (files, withObjects) = await Task.Run(() =>
            {
                IReadOnlyList<Move> moves = move is not null ? [move] : project.ReadMoves().Where(m => folders.Contains(m.Folder)).ToList();
                var made = move is not null ? WithOthers(move.Export(_library, version, inPlace: inPlace, merge: merge)) : project.ExportToRoblox(_library, moves, inPlace: inPlace, merge: merge);
                return (made, moves.Any(m => m.ReadObjects().Objects.Count > 0));
            });
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            ExportText.Text = problem.Message;
            return;
        }
        finally
        {
            ExportNow.IsEnabled = true;
        }
        _exported = files[0].Path;
        ExportTitle.Text = "Exported";
        ExportText.Text = string.Join("\n\n", files.Select(f => move is null ? $"{f.Path}\n{f.Body.Replace('_', ' ')}: {string.Join(", ", f.Moves.Select(m => m.Description.Name.Replace('_', ' ')))}" : f.Path)
                .Concat(files.Select(f => f.Travel).OfType<string>().Select(t => $"{t}\nTravel, a ModuleScript.")))
            + (inPlace && files.All(f => f.Travel is null) ? "\n\nNothing here travels." : "") + $"\n\n{HowToOpen}" + (files.SelectMany(f => f.Joints).Distinct().ToList() is { Count: > 0 } joints ? $"\n\n{string.Join("\n", joints)}" : withObjects ? "\nObjects are not included." : "")
            + string.Concat(files.SelectMany(f => f.Speeds).Select(s => $"\n\n{s}"))
            + string.Concat(files.SelectMany(f => f.Jumps).Select(j => $"\n\n{j}"))
            + string.Concat(files.SelectMany(f => f.Places).Select(p => $"\n\n{p}"));
        ExportChoices.IsVisible = false;
        ExportNow.IsVisible = TravelButtons.IsVisible = MergeButtons.IsVisible = false;
        ExportShow.IsVisible = true;
    }

    private static IReadOnlyList<ExportedFile> WithOthers(ExportedFile file) => [file, .. file.Others];

    private const string HowToOpen = "In Studio, right click the rig and choose Insert from File. To edit it, insert it into the rig's folder in ServerStorage, RBX_ANIMSAVES.";
}
