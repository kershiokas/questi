using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private const int MostFindingsShown = 4;

    private IReadOnlyDictionary<string, AfterChange> _afterChanges = new Dictionary<string, AfterChange>();
    private string _basesSeen = "";

    private void PrepareBases() => BaseSeen.Click += (_, _) =>
    {
        try
        {
            _move!.AcceptBases();
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Say(problem.Message);
            return;
        }
        _afterChanges = _afterChanges.Where(a => a.Key != _move.Folder).ToDictionary();
        _layersSeen = _move.LayeringChanged;
        ShowMoveList();
    };

    private int ToCheckIn(Move move) => _afterChanges.TryGetValue(move.Folder, out var after) ? after.Findings.Count : 0;

    private string BasesNow() => string.Join("|", _project!.FindMoves().Select(f => $"{f} {Directory.GetLastWriteTimeUtc(Path.Combine(f, "versions")).Ticks} {File.GetLastWriteTimeUtc(Path.Combine(f, "layers.json")).Ticks}"));

    private void ShowBaseChange()
    {
        var after = _move is not null && _afterChanges.TryGetValue(_move.Folder, out var found) ? found : null;
        BaseChanged.IsVisible = after is not null;
        if (after is null) return;
        var lines = after.Findings.Take(MostFindingsShown).Select(f => FormattableString.Invariant($"{f.From:0.00} s: {f.Text}")).ToList();
        if (after.Findings.Count > lines.Count) lines.Add($"and {after.Findings.Count - lines.Count} more");
        BaseChanges.Text = string.Join("\n", after.Changes.Select(c => c.InWords));
        BaseFindings.Text = string.Join("\n", lines);
    }

    private async void CheckMovesOnBases()
    {
        ShowBaseChange();
        if (BasesNow() is var now && now == _basesSeen) return;
        _basesSeen = now;
        var (project, library) = (_project!, _library);
        var after = await Task.Run(() => project.ReadMoves().AsParallel().WithDegreeOfParallelism(2).Select(m => AfterChangeOf(m, library)).OfType<AfterChange>().Where(a => a.Findings.Count > 0).ToDictionary(a => a.Move.Folder));
        if (_basesSeen != now || _project?.Folder != project.Folder) return;
        _afterChanges = after;
        if (_move is not null) ShowMoveList();
    }

    private static AfterChange? AfterChangeOf(Move move, Library library)
    {
        try
        {
            return move.SinceBasesChanged(library);
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            return null;
        }
    }
}
