using Avalonia.Controls;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private const string UsualCharacter = "Partner";

    private static readonly IReadOnlyList<Handle> GroundHandles = [new(HandleKind.Move, 0), new(HandleKind.Move, 2), new(HandleKind.Turn, 1)];

    private Characters _characters = Characters.None;
    private bool _casting;
    private int? _character;

    private Character? ChosenCharacter => _casting ? _characters.Others.FirstOrDefault(c => c.Id == _character) : null;

    private Rig SetupBody => _take!.Body.Alone(_take.Body.Everyone[0]);

    private Rig FirstBody => _library.BodyCalled(_move!.Description.Body);

    private void PrepareCharacters()
    {
        CharactersButton.Click += (_, _) => SetCasting(!_casting);
        CharacterName.TextChanged += (_, _) => Tell(CharacterProblem, null);
        CharacterReset.Click += (_, _) =>
        {
            if (ChosenCharacter is { } chosen) ChangeCharacters(c => c.Change(c.ToStart(chosen, FirstBody, _library.BodyCalled(chosen.Body))));
        };
        CharacterRemove.Click += (_, _) =>
        {
            if (ChosenCharacter is { } chosen) ChangeCharacters(c => c.Remove(chosen.Id));
        };
        View.HandleDragged += place =>
        {
            if (ChosenCharacter is not { } chosen) return;
            _characters = _characters.Change(chosen.At(place));
            _take = _take! with { Body = _objects.On(_characters.With(FirstBody, _library.BodyCalled), _library.ObjectCalled) };
            ShowPose();
        };
        View.HandleReleased += () =>
        {
            if (ChosenCharacter is { } chosen) ChangeCharacters(c => c.Change(chosen));
        };
    }

    private void ReadCharacters()
    {
        _characters = _move!.ReadCharacters();
        ShowPlays();
    }

    private void SetCasting(bool casting)
    {
        if (casting == _casting) return;
        if (casting)
        {
            if (_sketches.Count > 0)
            {
                Say("Add or clear your drawing first.");
                return;
            }
            if (!MayLeaveSetup() || !MayLeaveTuning()) return;
            StopSetup();
            StopTuning();
            SetDrawing(false);
            SetPlacing(false);
            SetLayering(false);
            SetPosing(false);
            if (_playback.Playing) TogglePlay();
            _character = _characters.Others.FirstOrDefault()?.Id;
            OfferName();
        }
        _casting = casting;
        CharactersButton.Classes.Set("chosen", casting);
        CharacterBar.IsVisible = casting;
        View.HandleChoice = casting ? GroundHandles : Handles.All;
        Tell(CharacterProblem, null);
        FillCharacters();
        ShowHint();
        ShowHandles();
    }

    private void FillCharacters()
    {
        if (!_casting) return;
        var chosen = ChosenCharacter;
        Fill(CharacterList, _characters.Others, c => c.InWords, c =>
        {
            _character = c.Id;
            FillCharacters();
            ShowHandles();
        }, false);
        Mark(CharacterList, chosen is null ? null : CharacterList.Children[_characters.Others.ToList().IndexOf(chosen)]);
        CharacterTools.IsVisible = chosen is not null;
        FillBodies(CharacterBodies, _library.Bodies, "ADD", HeightInProject, SmallBodyTileSize, AddCharacter);
    }

    private void OfferName() => CharacterName.Text = Enumerable.Range(1, _characters.Others.Count + 1).Select(n => n == 1 ? UsualCharacter : $"{UsualCharacter}{n}")
        .First(n => _characters.Others.All(c => !c.Name.Equals(n, StringComparison.OrdinalIgnoreCase)));

    private void AddCharacter(Rig body)
    {
        var name = CharacterName.Text ?? "";
        var before = _characters.Others.Count;
        ChangeCharacters(c => c.Add(name, FirstBody, body));
        if (_characters.Others.Count == before) return;
        _character = _characters.Others[^1].Id;
        OfferName();
        FitCamera();
        FillCharacters();
        ShowHint();
        ShowHandles();
    }

    private void ChangeCharacters(Func<Characters, Characters> change)
    {
        string? trouble = null;
        try
        {
            _characters = _move!.ChangeCharacters(_library, change);
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            trouble = problem.Message;
            _characters = _move!.ReadCharacters();
        }
        try
        {
            _take = _move!.Play(_library, _version);
            Bar.SetTake(_take);
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            trouble ??= problem.Message;
        }
        if (_characters.Others.All(c => c.Id != _character)) _character = _characters.Others.FirstOrDefault()?.Id;
        View.Highlight = View.Highlight.Where(_take!.Body.Parts.ContainsKey).ToList();
        FillCharacters();
        ShowPlays();
        ShowHint();
        ShowPose();
        Tell(CharacterProblem, trouble);
    }

    private bool TakeCharacterClick(string? part)
    {
        if (!_casting) return false;
        if (part is null || part.StartsWith("object on ") || _characters.Others.FirstOrDefault(c => c.Name == _take!.Body.WhoOf(part)) is not { } clicked) return true;
        _character = clicked.Id;
        FillCharacters();
        ShowHandles();
        return true;
    }

    private void ShowPlays()
    {
        var about = _move!.Description;
        Plays.Text = (about.From is null ? "" : $"{about.From}\n")
            + about.Body.Replace('_', ' ')
            + string.Concat(_characters.Others.Select(c => $"\n{c.InWords.Replace('_', ' ')}"))
            + (about.AutoLength is { } auto ? auto ? "\nLength AUTO" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"\nLength {about.Length:0.###} s") : "");
    }

    private void FitCamera()
    {
        if (_take is not { } take) return;
        ForgetZoom();
        View.Follow = System.Numerics.Vector3.Zero;
        View.Camera = Camera.StartFor(take.Body, take.Place(Travels ? 0 : _playback.Time));
        FollowTravel();
    }

    private Xf? CharacterPlace => ChosenCharacter is { } chosen ? _take!.Body.Members.FirstOrDefault(m => m.Name == chosen.Name)?.Place : null;
}
