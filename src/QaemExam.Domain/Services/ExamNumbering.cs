using QaemExam.Domain.Models;

namespace QaemExam.Domain.Services;

public static class ExamNumbering
{
    /// <summary>
    /// Assigns stable question IDs, keeps answer entries attached to their questions,
    /// and renumbers all main questions continuously across sections.
    /// Legacy entries without QuestionId are migrated by their previous number and document order.
    /// </summary>
    public static void Renumber(ExamDocument exam)
    {
        ArgumentNullException.ThrowIfNull(exam);

        var answersByQuestionId = exam.AnswerKey
            .Where(answer => !string.IsNullOrWhiteSpace(answer.QuestionId))
            .GroupBy(answer => answer.QuestionId!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => new Queue<AnswerKeyEntry>(group), StringComparer.Ordinal);

        var legacyAnswersByNumber = exam.AnswerKey
            .Where(answer => string.IsNullOrWhiteSpace(answer.QuestionId))
            .GroupBy(answer => answer.QuestionNumber)
            .ToDictionary(group => group.Key, group => new Queue<AnswerKeyEntry>(group));

        var seenQuestionIds = new HashSet<string>(StringComparer.Ordinal);
        var remappedAnswers = new List<AnswerKeyEntry>();
        var nextNumber = 1;

        foreach (var question in exam.Sections.SelectMany(section => section.Questions))
        {
            var oldNumber = question.Number;
            if (string.IsNullOrWhiteSpace(question.Id) || !seenQuestionIds.Add(question.Id))
            {
                question.Id = Guid.NewGuid().ToString("N");
                seenQuestionIds.Add(question.Id);
            }

            AnswerKeyEntry? answer = null;
            if (answersByQuestionId.TryGetValue(question.Id, out var identifiedQueue) && identifiedQueue.Count > 0)
                answer = identifiedQueue.Dequeue();
            else if (legacyAnswersByNumber.TryGetValue(oldNumber, out var legacyQueue) && legacyQueue.Count > 0)
                answer = legacyQueue.Dequeue();

            if (answer is not null)
            {
                answer.QuestionId = question.Id;
                answer.QuestionNumber = nextNumber;
                remappedAnswers.Add(answer);
            }

            question.Number = nextNumber++;
        }

        exam.AnswerKey.Clear();
        exam.AnswerKey.AddRange(remappedAnswers);
    }
}
