using QaemExam.Domain.Models;
using QaemExam.Domain.Services;
using Xunit;

namespace QaemExam.Domain.Tests;

public sealed class ExamDocumentHistoryTests
{
    [Fact]
    public void UndoAndRedoRestoreDeepDocumentSnapshots()
    {
        var history = new ExamDocumentHistory();
        var original = CreateExam("original");
        history.Reset(original);

        var edited = CreateExam("edited");
        history.Capture(edited, DateTimeOffset.UnixEpoch.AddSeconds(2));

        var undone = history.Undo(edited);
        Assert.NotNull(undone);
        Assert.Equal("original", undone.Title);
        Assert.True(history.CanRedo);

        var redone = history.Redo(undone);
        Assert.NotNull(redone);
        Assert.Equal("edited", redone.Title);
        Assert.True(history.CanUndo);
    }

    [Fact]
    public void CaptureCoalescesRapidEditsIntoOneUndoStep()
    {
        var history = new ExamDocumentHistory(coalesceWindow: TimeSpan.FromSeconds(1));
        var baseline = CreateExam("baseline");
        history.Reset(baseline);

        history.Capture(CreateExam("first"), DateTimeOffset.UnixEpoch);
        history.Capture(CreateExam("second"), DateTimeOffset.UnixEpoch.AddMilliseconds(500));

        Assert.Equal(1, history.UndoCount);
        var undone = history.Undo(CreateExam("second"));
        Assert.NotNull(undone);
        Assert.Equal("baseline", undone.Title);
    }

    [Fact]
    public void NewEditAfterUndoClearsRedoBranch()
    {
        var history = new ExamDocumentHistory();
        var original = CreateExam("original");
        history.Reset(original);
        var edited = CreateExam("edited");
        history.Capture(edited, DateTimeOffset.UnixEpoch.AddSeconds(2));

        _ = history.Undo(edited);
        var branch = CreateExam("new branch");
        history.Capture(branch, DateTimeOffset.UnixEpoch.AddSeconds(4));

        Assert.False(history.CanRedo);
        Assert.True(history.CanUndo);
    }

    [Fact]
    public void HistoryIsBounded()
    {
        var history = new ExamDocumentHistory(capacity: 2, coalesceWindow: TimeSpan.Zero);
        history.Reset(CreateExam("0"));
        for (var i = 1; i <= 4; i++)
            history.Capture(CreateExam(i.ToString()), DateTimeOffset.UnixEpoch.AddSeconds(i));

        Assert.Equal(2, history.UndoCount);
        Assert.NotNull(history.Undo(CreateExam("4")));
        Assert.NotNull(history.Undo(CreateExam("3")));
        Assert.Null(history.Undo(CreateExam("2")));
    }

    private static ExamDocument CreateExam(string title)
    {
        var exam = new ExamDocument { Title = title };
        exam.Sections.Add(new QuestionSection { Title = "بخش اول" });
        return exam;
    }
}
