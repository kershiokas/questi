using Questi.Core;

namespace Questi.Core.Tests;

public sealed class ProjectTests : IDisposable
{
    private static readonly ProjectDescription About = new("Žalgirio ataka", "Fast and heavy");
    private static readonly MoveDescription Slash = new("Slash", "", null, "R15 blocks");
    private static readonly Target Elbow = new("RightLowerArm", 0.08, 0.28);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "questi_test_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public void OpensWhatWasCreated()
    {
        Project.Create(_folder, About).AddMove(Slash);
        var project = Project.Open(_folder);
        Assert.Equal(About, project.Description);
        var move = Assert.Single(project.ReadMoves());
        Assert.Equal(Slash, move.Description);
        Assert.Empty(move.ReadNotes().Comments);
    }

    [Fact]
    public void NeverOverwritesAFolderThatIsInUse()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "mine.txt"), "keep");
        Assert.Throws<ProjectProblem>(() => Project.Create(_folder, About));
        Assert.Equal(["mine.txt"], Directory.GetFiles(_folder).Select(Path.GetFileName));
    }

    [Fact]
    public void ACommentGoesFromDraftToClosedAndBack()
    {
        var project = Project.Create(_folder, About).AddMove(Slash);
        project.ChangeNotes(n => n.Add(Elbow, "Per kietas alkūnės judesys", 1));
        Assert.Equal(CommentState.Draft, Only(project).State);
        Assert.Contains("not sent", Assert.Throws<ProjectProblem>(() => project.ChangeNotes(n => n.AnswerByAi(1, "Too early"))).Message);
        project.ChangeNotes(n => n.Send(1));
        Assert.Equal((CommentState.Open, 1), (Only(project).State, Only(project).Round));
        project.ChangeNotes(n => n.AnswerByAi(1, "Softened it"));
        Assert.Equal(CommentState.Answered, Only(project).State);
        project.ChangeNotes(n => n.SetClosed(1, true));
        Assert.Throws<ProjectProblem>(() => project.ChangeNotes(n => n.AnswerByAi(1, "Again")));
        project.ChangeNotes(n => n.SetClosed(1, false));
        Assert.Equal(CommentState.Answered, Only(project).State);
        project.ChangeNotes(n => n.AnswerByUser(1, "Still stiff"));
        Assert.Equal(CommentState.Draft, Only(project).State);
        project.ChangeNotes(n => n.Send(2));
        var comment = Only(project);
        Assert.Equal((CommentState.Open, 2), (comment.State, comment.Round));
        Assert.Equal(["Softened it", "Still stiff"], comment.Replies.Select(r => r.Text));
        Assert.Equal((Elbow, "Per kietas alkūnės judesys"), (comment.Target, comment.Text));
        Assert.Throws<ProjectProblem>(() => project.ChangeNotes(n => n.Send(3)));
    }

    [Fact]
    public void OnlyDraftsCanBeChangedOrDeleted()
    {
        var notes = Notes.Empty.Add(Elbow, "One", 1).Add(Target.Everything, "Two", 1);
        notes = notes.EditDraft(1, "One, better").DeleteDraft(2);
        Assert.Equal("One, better", Assert.Single(notes.Comments).Text);
        notes = notes.Send(1);
        Assert.Throws<ProjectProblem>(() => notes.EditDraft(1, "x"));
        Assert.Throws<ProjectProblem>(() => notes.DeleteDraft(1));
        var answered = notes.AnswerByAi(1, "Done").AnswerByUser(1, "No").EditDraft(1, "Not yet");
        Assert.Equal("Not yet", answered.Comments[0].Replies[^1].Text);
        var takenBack = answered.DeleteDraft(1).Comments[0];
        Assert.Equal((CommentState.Answered, 1), (takenBack.State, takenBack.Replies.Count));
        Assert.Equal(3, notes.Add(Elbow, "Three", 1).Comments[^1].Id);
    }

    [PersonFact]
    public void ANewMoveIsAnEmptyPoseOnTheFloor()
    {
        var library = Library.Load();
        var project = Project.Create(_folder, About);
        var empty = new MoveDescription("New", "", null, "R15 blocks", 0.7);
        var move = project.AddMove(empty);
        move.ChangeObjects(library, o => o.Add("Sword", "RightHand", Xf.Identity));
        var take = move.Play(library);
        Assert.Equal((0.7, "New"), (take.Length, take.Title));
        Assert.NotNull(take.Floor);
        Assert.Empty(take.Pose(0.3));
        var finding = Assert.Single(new MotionCheck(take, library.Limits).Run());
        Assert.StartsWith("The blade in RightHand goes", finding.Text);
        Assert.Empty(new MotionCheck(take with { Body = Data.R15 }, library.Limits).Run());
        Assert.Throws<ProjectProblem>(() => project.AddMove(empty with { Name = "Bad", Length = 0 }));
        Assert.Throws<ProjectProblem>(() => project.AddMove(empty));
        Assert.Single(project.FindMoves());
        Assert.Equal("New 2", project.FreeMoveName("New"));
    }

    [Fact]
    public void SendingTakesTheDraftsOfAllMoves()
    {
        var project = Project.Create(_folder, About);
        var (slash, kick) = (project.AddMove(Slash), project.AddMove(Slash with { Name = "Kick" }));
        project.AddMove(Slash with { Name = "Jump" });
        slash.ChangeNotes(n => n.Add(Elbow, "One", 1).Add(Elbow, "Two", 1));
        Assert.Equal((2, 1), project.SendDrafts());
        slash.ChangeNotes(n => n.Add(Elbow, "Three", 1));
        kick.ChangeNotes(n => n.Add(Elbow, "Four", 1));
        Assert.Equal((2, 2), project.SendDrafts());
        Assert.Equal([1, 1, 2], slash.ReadNotes().Comments.Select(c => c.Round));
        Assert.Equal([2], kick.ReadNotes().Comments.Select(c => c.Round));
        Assert.Throws<ProjectProblem>(() => project.SendDrafts());
    }

    [Fact]
    public void SendingGoalsTakesOnlyEmptyMovesThatNobodyCommentedOn()
    {
        var project = Project.Create(_folder, About);
        var door = project.AddMove(Slash with { Name = "Door", Goal = "A heavy door swings open" });
        var spider = project.AddMove(Slash with { Name = "Spider", Goal = "A spider turns around" });
        var wordless = project.AddMove(Slash with { Name = "Ball", Goal = "" });
        var imported = project.AddMove(Slash with { Name = "Wave", Goal = "A friendly wave", From = "wave.rbxmx" });
        var discussed = project.AddMove(Slash with { Name = "Jump", Goal = "A small jump" });
        discussed.ChangeNotes(n => n.Add(Elbow, "One", 1));
        Assert.Equal(2, project.SendGoals());
        Assert.All([door, spider], move => Assert.Equal((CommentState.Open, 1, 1), move.ReadNotes().Comments.Select(c => (c.State, c.Round, c.Version)).Single()));
        Assert.Equal("Make this move. A heavy door swings open", door.ReadNotes().Comments.Single().Text);
        Assert.Empty(wordless.ReadNotes().Comments);
        Assert.Empty(imported.ReadNotes().Comments);
        Assert.Equal(1, discussed.ReadNotes().Drafts);
        Assert.Throws<ProjectProblem>(() => project.SendGoals());
        Assert.Equal((1, 1), project.SendDrafts());
        Assert.Equal(2, discussed.ReadNotes().Comments.Single().Round);
    }

    [Fact]
    public void ProjectsOutsideTheFolderAreRemembered()
    {
        var library = Library.Load() with { Folder = _folder };
        var inside = Project.Create(Path.Combine(_folder, "projects", "a"), About);
        var outside = Project.Create(Path.Combine(_folder, "other", "b"), About);
        library.Remember(inside);
        library.Remember(outside);
        library.Remember(outside);
        Assert.Equal([outside.Folder, inside.Folder], library.FindProjects());
        Assert.Equal("A 2", library.FreeName(library.ProjectsFolder, "A"));
        Directory.Delete(outside.Folder, true);
        Assert.Equal([inside.Folder], library.FindProjects());
    }

    [Fact]
    public void TargetsReadLikeWords()
    {
        Assert.Equal("RightLowerArm, 0.080 to 0.280 s", Elbow.InWords);
        Assert.Equal("at 0.100 s", new Target(null, 0.1, 0.1).InWords);
        Assert.Equal("whole move", Target.Everything.InWords);
    }

    [Fact]
    public void ManyWritersAtOnceLoseNothing()
    {
        var project = Project.Create(_folder, About).AddMove(Slash);
        Parallel.For(0, 60, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            Project.Open(_folder).ReadMoves()[0].ChangeNotes(n => n.Add(Target.Everything, $"Comment {i}", 1)));
        var comments = project.ReadNotes().Comments;
        Assert.Equal(60, comments.Select(c => c.Text).Distinct().Count());
        Assert.Equal(Enumerable.Range(1, 60), comments.Select(c => c.Id));
        Assert.DoesNotContain(Directory.GetFiles(_folder, "*", SearchOption.AllDirectories), f => f.EndsWith(".new"));
    }

    [Fact]
    public void ADamagedFileIsReportedAndKept()
    {
        var project = Project.Create(_folder, About).AddMove(Slash);
        var path = Path.Combine(project.Folder, "comments.json");
        File.WriteAllText(path, "{ half");
        Assert.Throws<ProjectProblem>(() => project.ChangeNotes(n => n.Add(Elbow, "New", 1)));
        Assert.Equal("{ half", File.ReadAllText(path));
    }

    [Fact]
    public void FolderNamesAreSafe()
    {
        Assert.Equal("sword_slash", Project.FolderNameFor(" Sword slash "));
        Assert.Equal("a_b_c", Project.FolderNameFor("a/b:c"));
        Assert.Equal("", Project.FolderNameFor(".."));
    }

    private static Comment Only(Move project) => Assert.Single(project.ReadNotes().Comments);
}
