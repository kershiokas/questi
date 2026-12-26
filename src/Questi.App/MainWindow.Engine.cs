using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private Rig? MainBodyOfProject => _library.Bodies.FirstOrDefault(b => b.Name == _project?.Description.Body);

    private void PrepareEngine()
    {
        Start.EngineAsked += OfferEngine;
        NewEngine.Changed += () => Tell(NewProblem, null);
        ProjectEngine.Changed += () => Tell(EngineProblem, null);
        EngineCancel.Click += (_, _) => HideDialogs();
        EngineSave.Click += (_, _) => TakeEngine();
    }

    private void OfferEngine() => WithEngines(engines =>
    {
        ProjectEngine.Show(engines, _project!.Units ?? UnitsOfBefore(engines), MainBodyOfProject ?? _project.UsualBody(_library));
        EngineNote.IsVisible = _project.FindMoves().Count > 0;
        Tell(EngineProblem, null);
        Cover.IsVisible = EngineDialog.IsVisible = true;
    });

    private Units? UnitsOfBefore(IReadOnlyList<Engine> engines) =>
        engines.FirstOrDefault(e => Math.Abs(e.Gravity - _project!.Gravity) < 1e-6) is { } engine ? new Units(null, engine.Meters, _project!.Gravity) : null;

    private void TakeEngine()
    {
        try
        {
            _project = _project!.WithUnits(ProjectEngine.Read());
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Tell(EngineProblem, problem.Message);
            return;
        }
        HideDialogs();
        ShowMovesPage();
    }

    private void WithEngines(Action<IReadOnlyList<Engine>> work)
    {
        try
        {
            work(_library.Engines);
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Say(problem.Message);
        }
    }

    private string HeightInProject(Rig body) => _project?.Units is { } units ? $"{units.HeightOf(body)} high" : BodyPictures.HeightOf(body);
}
