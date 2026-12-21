using QaemExam.Domain.Models;
namespace QaemExam.Domain.Services;
public static class MarkCalculator
{
    public static decimal SumAssignedMarks(ExamDocument exam) => exam.Sections.SelectMany(s => s.Questions).Sum(q => q.Marks);
    public static decimal RemainingMarks(ExamDocument exam) => exam.TotalMarks - SumAssignedMarks(exam);
    public static bool IsBalanced(ExamDocument exam) => RemainingMarks(exam) == 0m;
}
