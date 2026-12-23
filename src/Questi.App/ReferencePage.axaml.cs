using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Questi.Core;

namespace Questi.App;

public partial class ReferencePage : UserControl
{
    private const int ThumbnailHeight = 120;

    private static readonly int[] FrameCounts = [6, 8, 12, 16, 24];

    private readonly HashSet<double> _picked = [];
    private Project? _project;
    private Reference? _shown;
    private FrameSource? _source;
    private double _time;
    private double _from;
    private double _to;
    private int _count = 8;
    private bool _busy;
    private bool _inMove;
    private IReadOnlyList<string> _others = [];
    private bool _reading;
    private double? _wantedTime;

    public ReferencePage()
    {
        InitializeComponent();
        foreach (var count in FrameCounts)
        {
            var button = new Button { Content = count.ToString() };
            button.Click += (_, _) =>
            {
                _count = count;
                ShowCount();
            };
            Counts.Children.Add(button);
        }
        ShowCount();
        AddFile.Click += async (_, _) => await ChooseFiles();
        Paste.Click += async (_, _) => await PastePicture();
        CopyFrom.Click += (_, _) => OfferOthers();
        CutFrames.Click += async (_, _) => await Cut();
        WholePicture.Click += (_, _) => Preview.Crop = Crop.Whole;
        AddFrame.Click += async (_, _) => await ChangeFrames(_shown!.Frames.Append(_time).Distinct().Order().ToList(), "Adding the frame");
        RemoveFrames.Click += async (_, _) => await ChangeFrames(_shown!.Frames.Where(t => !_picked.Contains(t)).ToList(), "Removing");
        Use.Click += (_, _) =>
        {
            SaveWords();
            Used?.Invoke(_shown!, _picked.Order().ToList());
        };
        ItemName.LostFocus += (_, _) => SaveWords();
        Note.LostFocus += (_, _) => SaveWords();
        Bar.Scrubbed += time =>
        {
            _time = _source?.Snap(time) ?? time;
            ShowBar();
            _ = ReadPreview();
        };
        Bar.Marked += (from, to) => (_from, _to) = (from, to);
        ShowDetails();
    }

    public event Action<Reference, IReadOnlyList<double>>? Used;

    public async Task Open(Project project, IReadOnlyList<string> projects, bool inMove)
    {
        _inMove = inMove;
        _project = project;
        _others = projects.Where(p => Path.GetFullPath(p) != project.Folder).ToList();
        (_shown, _source) = (null, null);
        Tell(null);
        var book = project.ReadReferences();
        ShowItems(book);
        if (book.References.Count > 0) await Choose(book.References[^1]);
        else ShowDetails();
    }

    public void SaveWords()
    {
        if (_project is null || _shown is null) return;
        var name = string.IsNullOrWhiteSpace(ItemName.Text) ? _shown.Name : ItemName.Text.Trim();
        var note = Note.Text?.Trim() ?? "";
        if (name == _shown.Name && note == _shown.Note) return;
        try
        {
            Keep(_shown with { Name = name, Note = note });
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Tell(problem.Message);
        }
    }

    public async Task Add(IReadOnlyList<string> files, string name)
    {
        SaveWords();
        Reference? added = null;
        if (!await Work("Reading and cutting into frames", () => added = _project!.AddReference(files, name))) return;
        ShowItems(_project!.ReadReferences());
        await Choose(added!);
    }

    private void OfferOthers()
    {
        var menu = new MenuFlyout();
        foreach (var folder in _others)
            try
            {
                var other = Project.Open(folder);
                foreach (var reference in other.ReadReferences().References)
                {
                    var item = new MenuItem { Header = $"{other.Description.Name}: {reference.Name}".Replace('_', ' ') };
                    item.Click += async (_, _) => await CopyIn(other, reference.Id);
                    menu.Items.Add(item);
                }
            }
            catch (Exception problem) when (IsExpected(problem))
            {
                Tell(problem.Message);
            }
        if (menu.Items.Count == 0) Tell("The other projects in the projects folder have no references.");
        else menu.ShowAt(CopyFrom);
    }

    public async Task CopyIn(Project other, int id)
    {
        SaveWords();
        Reference? copy = null;
        if (!await Work("Copying", () => copy = _project!.CopyReference(other, id))) return;
        ShowItems(_project!.ReadReferences());
        await Choose(copy!);
    }

    private async Task Choose(Reference reference)
    {
        SaveWords();
        FrameSource? source = null;
        if (!await Work("Opening", () => source = _project!.OpenSource(reference))) return;
        (_shown, _source, _from, _to, _time) = (reference, source, reference.From, reference.To, reference.Frames.FirstOrDefault());
        _picked.Clear();
        Preview.Crop = reference.Crop;
        ItemName.Text = reference.Name;
        Note.Text = reference.Note;
        ShowItems(_project!.ReadReferences());
        ShowDetails();
        ShowBar();
        await ReadPreview();
        await ShowFrames();
    }

    private async Task Cut()
    {
        if (_shown is null) return;
        var (source, crop, from, to, count) = (_source!, Preview.Crop, _from, _to, _count);
        IReadOnlyList<double> frames = [];
        if (!await Work("Looking for the frames where something happens", () => frames = source.PickFrames(from, to, crop, count, false))) return;
        await Apply(_shown with { From = from, To = to, Crop = crop, Frames = frames }, "Making the picture");
    }

    private async Task ChangeFrames(IReadOnlyList<double> frames, string doing)
    {
        if (_shown is null) return;
        if (frames.Count == 0) Tell("At least one frame has to stay.");
        else if (frames.Count > 24) Tell("24 frames is the most. Remove some first.");
        else await Apply(_shown with { Frames = frames }, doing);
    }

    private async Task Apply(Reference changed, string doing)
    {
        var (project, source) = (_project!, _source!);
        if (!await Work(doing, () =>
        {
            project.DrawWall(changed, source);
            project.ChangeReferences(b => b.Replace(changed));
        })) return;
        _shown = changed;
        _picked.IntersectWith(changed.Frames);
        ShowBar();
        await ShowFrames();
    }

    private void Keep(Reference changed)
    {
        _project!.ChangeReferences(b => b.Replace(changed));
        _shown = changed;
        ShowItems(_project.ReadReferences());
    }

    private async Task ShowFrames()
    {
        if (_shown is not { } shown || _source is not { } source) return;
        IReadOnlyList<Picture> pictures = [];
        var shape = shown.Crop.Width * source.Width / (shown.Crop.Height * source.Height);
        var width = Math.Clamp((int)(ThumbnailHeight * shape), 24, 320);
        if (!await Work("Reading frames", () => pictures = source.Read(shown.Frames).Select(p => p.Cut(shown.Crop, width, ThumbnailHeight)).ToList())) return;
        if (_shown != shown) return;
        Frames.Children.Clear();
        for (var i = 0; i < pictures.Count; i++) Frames.Children.Add(Thumbnail(shown, shown.Frames[i], pictures[i]));
        ShowPicked();
    }

    private Border Thumbnail(Reference reference, double time, Picture picture)
    {
        var inside = new StackPanel { Spacing = 4 };
        inside.Children.Add(new TextBlock { Text = reference.FrameInWords(time), FontSize = 12 });
        inside.Children.Add(new Image { Source = Bitmaps.From(picture), Width = picture.Width, Height = picture.Height });
        var card = new Border { Child = inside, Tag = time, Padding = new Thickness(6), Cursor = new Cursor(StandardCursorType.Hand), BorderThickness = new Thickness(2) };
        card.PointerPressed += (_, _) =>
        {
            if (!_picked.Remove(time)) _picked.Add(time);
            _time = time;
            ShowPicked();
            ShowBar();
            _ = ReadPreview();
        };
        return card;
    }

    private void ShowPicked()
    {
        foreach (var card in Frames.Children.OfType<Border>())
        {
            var picked = _picked.Contains((double)card.Tag!);
            card.BorderBrush = picked ? (IBrush)this.FindResource("Accent")! : Brushes.Transparent;
            card.Background = (IBrush)this.FindResource(picked ? "Hovered" : "Raised")!;
        }
        Chosen.Text = _picked.Count switch
        {
            0 => "Click the frames below that show what you mean.",
            1 => "1 frame chosen.",
            > Comparison.MostFrames => $"{_picked.Count} frames chosen, {Comparison.MostFrames} is the most.",
            _ => $"{_picked.Count} frames chosen.",
        };
        if (!_inMove) Chosen.Text = "Open a move first to use frames in a comment.";
        Use.IsEnabled = _inMove && _picked.Count is > 0 and <= Comparison.MostFrames && !_busy;
        RemoveFrames.IsEnabled = _picked.Count > 0 && !_busy;
    }

    private void ShowItems(ReferenceBook book)
    {
        Empty.IsVisible = book.References.Count == 0;
        Items.Children.Clear();
        foreach (var reference in book.References)
        {
            var button = new Button { Content = reference.Name.Replace('_', ' '), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
            button.Classes.Set("chosen", reference.Id == _shown?.Id);
            button.Click += async (_, _) => await Choose(_project!.ReadReferences().Find(reference.Id));
            Items.Children.Add(button);
        }
    }

    private void ShowDetails()
    {
        var open = _shown is not null;
        Details.IsVisible = Controls.IsVisible = open;
        Bar.IsVisible = Counts.IsVisible = AddFrame.IsVisible = open && _shown!.HasTime;
        if (!open)
        {
            Preview.Show(null);
            Frames.Children.Clear();
        }
        ShowPicked();
    }

    private void ShowBar()
    {
        if (_shown is not null && _source is not null) Bar.Show(_source.Length, _time, _from, _to, _shown.Frames);
    }

    private void ShowCount()
    {
        for (var i = 0; i < FrameCounts.Length; i++) Counts.Children[i].Classes.Set("chosen", FrameCounts[i] == _count);
    }

    private async Task ReadPreview()
    {
        _wantedTime = _time;
        if (_reading) return;
        _reading = true;
        try
        {
            while (_wantedTime is { } time && _source is { } source)
            {
                _wantedTime = null;
                var picture = await Task.Run(() => source.Read(time));
                if (source == _source) Preview.Show(picture);
            }
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Tell(problem.Message);
        }
        finally
        {
            _reading = false;
        }
    }

    private async Task<bool> Work(string doing, Action work)
    {
        if (_busy) return false;
        SetBusy(true);
        Tell(doing);
        try
        {
            await Task.Run(work);
            Tell(null);
            return true;
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Tell(problem.Message);
            return false;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        AddFile.IsEnabled = CopyFrom.IsEnabled = Paste.IsEnabled = CutFrames.IsEnabled = AddFrame.IsEnabled = Items.IsEnabled = !busy;
        ShowPicked();
    }

    private async Task ChooseFiles()
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a video, a GIF or pictures",
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Videos, GIFs and pictures") { Patterns = FrameSource.KnownEndings.Select(e => "*" + e).ToList() }],
        });
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0) await Add(paths, Path.GetFileNameWithoutExtension(paths[0]));
    }

    private async Task PastePicture()
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        using var bitmap = await clipboard.TryGetBitmapAsync();
        if (bitmap is null)
        {
            Tell("There is no picture to paste. Copy one first, for example with Windows + Shift + S.");
            return;
        }
        var path = Path.Combine(Path.GetTempPath(), $"questi_{Guid.NewGuid():N}.png");
        try
        {
            bitmap.Save(path, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            await Add([path], "Pasted picture");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private void Tell(string? text)
    {
        StatusText.Text = text;
        Status.IsVisible = text is not null;
    }

    private static bool IsExpected(Exception problem) => problem is ProjectProblem or IOException or UnauthorizedAccessException;
}
