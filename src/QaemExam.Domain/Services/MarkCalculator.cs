using QaemExam.Domain.Models;

namespace QaemExam.Domain.Services;

public static class MarkCalculator
{
    public static bool IsValidQuestionMark(decimal mark) =>
        mark >= 0m && mark % 0.25m == 0m;

    public static bool IsValidExamTotal(decimal total) =>
        total > 0m && total % 0.25m == 0m;

    public static decimal SumAssignedMarks(ExamDocument exam) =>
        exam.Sections.SelectMany(section => section.Questions).Sum(question => question.Marks);

    public static decimal RemainingMarks(ExamDocument exam) =>
        exam.TotalMarks - SumAssignedMarks(exam);

    public static bool IsBalanced(ExamDocument exam) =>
        RemainingMarks(exam) == 0m;
}
