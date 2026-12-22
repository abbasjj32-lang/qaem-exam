using QaemExam.Domain.Models;
using QaemExam.Domain.Services;
using Xunit;

namespace QaemExam.Domain.Tests;

public class MarkCalculatorTests
{
    [Fact]
    public void SumAssignedMarks_ReturnsQuestionTotal()
    {
        var exam = new ExamDocument();
        exam.Sections.Add(new QuestionSection
        {
            Questions = [new QuestionItem { Marks = 2m }, new QuestionItem { Marks = 3.5m }]
        });

        Assert.Equal(5.5m, MarkCalculator.SumAssignedMarks(exam));
    }

    [Fact]
    public void RemainingMarks_ReturnsDifference()
    {
        var exam = new ExamDocument { TotalMarks = 20m };
        exam.Sections.Add(new QuestionSection
        {
            Questions = [new QuestionItem { Marks = 4m }]
        });

        Assert.Equal(16m, MarkCalculator.RemainingMarks(exam));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.25)]
    [InlineData(0.5)]
    [InlineData(1)]
    [InlineData(1.75)]
    public void IsValidQuestionMark_AcceptsNonNegativeQuarterPointValues(decimal mark)
    {
        Assert.True(MarkCalculator.IsValidQuestionMark(mark));
    }

    [Theory]
    [InlineData(-0.25)]
    [InlineData(0.1)]
    [InlineData(0.3)]
    [InlineData(1.1)]
    public void IsValidQuestionMark_RejectsNegativeAndNonQuarterPointValues(decimal mark)
    {
        Assert.False(MarkCalculator.IsValidQuestionMark(mark));
    }

    [Theory]
    [InlineData(0.25)]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(20.5)]
    public void IsValidExamTotal_AcceptsPositiveQuarterPointValues(decimal total)
    {
        Assert.True(MarkCalculator.IsValidExamTotal(total));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(20.1)]
    public void IsValidExamTotal_RejectsInvalidValues(decimal total)
    {
        Assert.False(MarkCalculator.IsValidExamTotal(total));
    }
}
