using QaemExam.Domain.Models;

namespace QaemExam.Domain.Services;

public static class ExamNumbering
{
    /// <summary>
    /// Renumbers questions continuously in section order and moves their answer-key entries
    /// with them. Orphaned answer entries are discarded because they no longer refer to a question.
    /// </summary>
    public static void Renumber(ExamDocument exam)
    {
        ArgumentNullException.ThrowIfNull(exam);

        var answersByOldNumber = exam.AnswerKey
            .GroupBy(answer => answer.QuestionNumber)
            .ToDictionary(group => group.Key, group => group.First());

        var remappedAnswers = new List<AnswerKeyEntry>();
        var nextNumber = 1;

        foreach (var question in exam.Sections.SelectMany(section => section.Questions))
        {
            if (answersByOldNumber.Remove(question.Number, out var answer))
            {
                answer.QuestionNumber = nextNumber;
                remappedAnswers.Add(answer);
            }

            question.Number = nextNumber++;
        }

        exam.AnswerKey.Clear();
        exam.AnswerKey.AddRange(remappedAnswers);
    }
}
