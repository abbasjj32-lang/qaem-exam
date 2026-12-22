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
