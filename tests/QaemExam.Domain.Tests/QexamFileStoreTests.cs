using QaemExam.Domain.Models;
using QaemExam.Infrastructure.Storage;
using Xunit;

namespace QaemExam.Domain.Tests;

public sealed class QexamFileStoreTests
{
    [Fact]
    public async Task SaveAndLoad_RoundTripsExamContent()
    {
        var path = Path.Combine(Path.GetTempPath(), $"qaemexam-{Guid.NewGuid():N}.qexam");
        var exam = new ExamDocument
        {
            Title = "آزمون جغرافیا",
            TotalMarks = 20m,
            Letterhead = new LetterheadSettings { SchoolName = "هنرستان ساعی" }
        };
        exam.Sections.Add(new QuestionSection
        {
            Title = "بخش اول",
            Questions =
            [
                new QuestionItem
                {
                    Number = 1,
                    Kind = QuestionKind.MultipleChoice,
                    Prompt = "سؤال نمونه",
                    Marks = 2m,
                    Options = ["گزینه الف", "گزینه ب"]
                }
            ]
        });
        exam.AnswerKey.Add(new AnswerKeyEntry { QuestionNumber = 1, Answer = "گزینه الف", Marks = 2m });

        try
        {
            var store = new QexamFileStore();
            await store.SaveAsync(exam, path);
            var loaded = await store.LoadAsync(path);

            Assert.Equal(exam.Title, loaded.Title);
            Assert.Equal(exam.Letterhead.SchoolName, loaded.Letterhead.SchoolName);
            Assert.Equal(QuestionKind.MultipleChoice, loaded.Sections.Single().Questions.Single().Kind);
            Assert.Equal("گزینه الف", loaded.AnswerKey.Single().Answer);
            Assert.Equal(2m, loaded.Sections.Single().Questions.Single().Marks);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
