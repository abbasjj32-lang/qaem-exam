using QaemExam.Domain.Models;
using QaemExam.Domain.Services;
using Xunit;
namespace QaemExam.Domain.Tests;
public class MarkCalculatorTests
{
    [Fact] public void SumAssignedMarks_ReturnsQuestionTotal() { var e=new ExamDocument(); e.Sections.Add(new QuestionSection { Questions=[new QuestionItem { Marks=2 },new QuestionItem { Marks=3.5m }] }); Assert.Equal(5.5m,MarkCalculator.SumAssignedMarks(e)); }
    [Fact] public void RemainingMarks_ReturnsDifference() { var e=new ExamDocument { TotalMarks=20 }; e.Sections.Add(new QuestionSection { Questions=[new QuestionItem { Marks=4 }] }); Assert.Equal(16m,MarkCalculator.RemainingMarks(e)); }
}
