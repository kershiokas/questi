using Avalonia.Controls;
using Avalonia.Threading;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private static readonly TimeSpan LongestAlone = TimeSpan.FromMinutes(30);

    private readonly AiProgram _ai;
    private readonly string _settingsPath;
    private Settings _settings;
    private AiStatus? _aiStatus;
    private AiRun? _run;
    private bool _starting;
    private bool _mayClose;

    private bool Working => _starting || _run is not null;

    private bool UsesOwnChat => _settings.Ai == Settings.OwnChat || _settings.Ai is null && _aiStatus is { State: AiState.Missing };

    private AiModel? ChosenModel => _aiStatus?.Models.FirstOrDefault(m => m.Id == _settings.Model) ?? _aiStatus?.Models.FirstOrDefault();

    private string? ChosenEffort => ChosenModel?.Efforts.FirstOrDefault(e => e == _settings.Effort);

    private void PrepareAi()
    {
        foreach (var bar in new[] { Comments.Ai, Start.Ai })
        {
            bar.Switched += () => Remember(_settings with { Ai = UsesOwnChat ? _ai.Name : Settings.OwnChat });
            bar.CheckWanted += async () => await CheckAi();
            bar.ModelChosen += model => Remember(_settings with { Ai = _ai.Name, Model = model.Id });
            bar.EffortChosen += effort => Remember(_settings with { Effort = effort });
        }
        Work.Stopped += StopWork;
        CloseStay.Click += (_, _) => HideDialogs();
        CloseStop.Click += (_, _) =>
        {
            StopWork();
            LeaveForGood();
        };
        CloseLater.Click += async (_, _) => await FinishAlone();
        Closing += (_, e) =>
        {
            if (!Working || _mayClose) return;
            if (e.CloseReason == WindowCloseReason.OSShutdown)
            {
                StopWork();
                return;
            }
            e.Cancel = true;
            HideDialogs();
            Cover.IsVisible = CloseDialog.IsVisible = true;
        };
        Opened += async (_, _) => await CheckAi();
        ShowAi();
    }

    private async Task CheckAi()
    {
        _aiStatus = null;
        ShowAi();
        _aiStatus = await Task.Run(_ai.Examine);
        ShowAi();
    }

    private void ShowAi()
    {
        var name = _ai.Name;
        var ready = _aiStatus is { State: AiState.Ready };
        var how = _aiStatus switch
        {
            { State: AiState.Missing } => $"{name} is not installed. {_ai.HowToInstall}",
            { State: AiState.SignedOut } => $"{name} is not signed in. {_ai.HowToSignIn}",
            _ => null,
        };
        var choice = UsesOwnChat
            ? new AiChoice(false, "OFF (LOCAL CHAT)", "SEND copies a message for your chat." + (_settings.Ai is null && how is not null ? $" {how}" : ""),
                _settings.Ai is null && how is not null, [], null, null)
            : _aiStatus is null ? new AiChoice(false, $"CHECKING {name.ToUpperInvariant()}", null, false, [], null, null)
            : !ready ? new AiChoice(false, $"OFF ({name.ToUpperInvariant()} IS {(_aiStatus.State == AiState.Missing ? "NOT INSTALLED" : "NOT SIGNED IN")})", _aiStatus.State == AiState.Missing ? _ai.HowToInstall : _ai.HowToSignIn, true, [], null, null)
            : new AiChoice(true, "ON", ChosenModel!.Id.Contains("fable") ? "May use credits on top of your plan." : null,
                false, _aiStatus.Models, ChosenModel, ChosenEffort);
        Comments.Ai.Show(choice);
        Start.Ai.Show(choice);
        if (_project is not null) ShowSending();
    }

    private void Remember(Settings settings)
    {
        _settings = settings;
        try
        {
            settings.Write(_settingsPath);
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Say($"Settings not saved. {problem.Message}");
        }
        Dispatcher.UIThread.Post(ShowAi);
    }

    private bool AiIsReady()
    {
        if (UsesOwnChat || _aiStatus is { State: AiState.Ready }) return true;
        Say(_aiStatus is null
            ? $"Checking {_ai.Name}. Try again in a moment."
            : $"{(_aiStatus.State == AiState.Missing ? $"{_ai.Name} is not installed. {_ai.HowToInstall}" : $"{_ai.Name} is not signed in. {_ai.HowToSignIn}")}\n\nOr switch MCP off to use your own chat.");
        return false;
    }

    private async Task StartWork(Project project)
    {
        var model = ChosenModel!;
        var job = new AiJob(project.Folder, Path.Combine(AppContext.BaseDirectory, "questi.exe"), Cli.Guide.ForRuns, Cli.Guide.RunMessage, model, ChosenEffort);
        _starting = true;
        ShowSending();
        IReadOnlyDictionary<string, int> before;
        try
        {
            before = project.LatestVersions();
            _run = await Task.Run(() => AiRun.Start(_ai, job, news => Dispatcher.UIThread.Post(() => Work.Tell(news))));
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Say($"{problem.Message} Your comments stay open.");
            return;
        }
        finally
        {
            _starting = false;
            ShowAi();
        }
        var run = _run;
        Work.Begin(_ai.Signature(model), project.Description.Name, () => run.Took);
        var result = await run.Finished;
        _run = null;
        Work.End(result);
        NoteCosts(project, before, result, _ai.Signature(model));
        if (!IsVisible)
        {
            LeaveForGood();
            return;
        }
        if (CloseDialog.IsVisible) HideDialogs();
        ReadNotesIfChanged();
        ShowMovesIfChanged();
        ShowAi();
    }

    private void NoteCosts(Project project, IReadOnlyDictionary<string, int> before, AiResult result, string by)
    {
        if (result.Usage is not { } usage) return;
        try
        {
            project.AddCosts(before, by, usage, result.Took);
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            return;
        }
        if (_move is null) return;
        FollowVersions();
        ShowVersions();
    }

    private void StopWork()
    {
        Work.Stopping();
        _run?.Stop();
    }

    private async Task FinishAlone()
    {
        HideDialogs();
        if (_run is not { } run)
        {
            LeaveForGood();
            return;
        }
        Hide();
        if (await Task.WhenAny(run.Finished, Task.Delay(LongestAlone)) != run.Finished) run.Stop();
    }

    private void LeaveForGood()
    {
        _mayClose = true;
        Close();
    }
}
