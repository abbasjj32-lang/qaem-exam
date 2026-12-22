using QaemExam.Domain.Models;
using QaemExam.Domain.Services;
using Xunit;

namespace QaemExam.Domain.Tests;

public sealed class ExamRulesTests
{
    [Theory]
    [InlineData("۰/۲۵", true)]
    [InlineData("۱٫۷۵", true)]
    [InlineData("۰/۳۵", false)]
    [InlineData("-1", false)]
    public void MarksUseQuarterSteps(string text, bool valid) =>
        Assert.Equal(valid, PersianDigits.TryParseMark(text, out _));

    [Fact]
    public void RenumberingMigratesDuplicateLegacyQuestionNumbersByDocumentOrder()
    {
        var exam = new ExamDocument();
        var firstQuestion = new QuestionItem { Number = 1 };
        var secondQuestion = new QuestionItem { Number = 1 };
        exam.Sections.Add(new QuestionSection { Questions = [firstQuestion] });
        exam.Sections.Add(new QuestionSection { Questions = [secondQuestion] });
        exam.AnswerKey.Add(new AnswerKeyEntry { QuestionNumber = 1, Answer = "پاسخ اول" });
        exam.AnswerKey.Add(new AnswerKeyEntry { QuestionNumber = 1, Answer = "پاسخ دوم" });

        ExamNumbering.Renumber(exam);

        Assert.Equal(1, firstQuestion.Number);
        Assert.Equal(2, secondQuestion.Number);
        Assert.NotEqual(firstQuestion.Id, secondQuestion.Id);
        Assert.Equal(firstQuestion.Id, exam.AnswerKey[0].QuestionId);
        Assert.Equal(secondQuestion.Id, exam.AnswerKey[1].QuestionId);
        Assert.Equal("پاسخ اول", exam.AnswerKey[0].Answer);
        Assert.Equal("پاسخ دوم", exam.AnswerKey[1].Answer);
    }

    [Fact]
    public void StableQuestionIdsKeepAnswersAttachedAfterReordering()
    {
        var exam = new ExamDocument();
        var first = new QuestionItem { Number = 1 };
        var second = new QuestionItem { Number = 2 };
        exam.Sections.Add(new QuestionSection { Questions = [first, second] });
        exam.AnswerKey.Add(new AnswerKeyEntry
        {
            QuestionId = first.Id,
            QuestionNumber = 1,
            Answer = "پاسخ اول"
        });
        exam.AnswerKey.Add(new AnswerKeyEntry
        {
            QuestionId = second.Id,
            QuestionNumber = 2,
            Answer = "پاسخ دوم"
        });

        // Reorder the actual questions but leave their old display numbers in place.
        exam.Sections[0].Questions.Reverse();
        ExamNumbering.Renumber(exam);

        Assert.Equal(1, second.Number);
        Assert.Equal(2, first.Number);
        Assert.Equal(second.Id, exam.AnswerKey[0].QuestionId);
        Assert.Equal("پاسخ دوم", exam.AnswerKey[0].Answer);
        Assert.Equal(first.Id, exam.AnswerKey[1].QuestionId);
        Assert.Equal("پاسخ اول", exam.AnswerKey[1].Answer);
    }

    [Fact]
    public void RenumberingKeepsAnswersWithTheirQuestions()
    {
        var exam = new ExamDocument();
        exam.Sections.Add(new QuestionSection
        {
            Questions = [new() { Number = 2 }, new() { Number = 5 }]
        });
        exam.AnswerKey.Add(new AnswerKeyEntry { QuestionNumber = 5, Answer = "B" });
        exam.AnswerKey.Add(new AnswerKeyEntry { QuestionNumber = 1, Answer = "orphan" });

        ExamNumbering.Renumber(exam);

        Assert.Equal(new[] { 1, 2 }, exam.Sections[0].Questions.Select(question => question.Number));
        var answer = Assert.Single(exam.AnswerKey);
        Assert.Equal(2, answer.QuestionNumber);
        Assert.Equal("B", answer.Answer);
    }
}
