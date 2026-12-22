using QaemExam.Domain.Models;
using QaemExam.Infrastructure.Storage;
using Xunit;

namespace QaemExam.Domain.Tests;

public sealed class ExamLibraryServiceTests
{
    [Fact]
    public async Task SaveAutosave_CreatesExamFileAndSearchableQuestionBank()
    {
        var root = Path.Combine(Path.GetTempPath(), $"qaem-library-{Guid.NewGuid():N}");
        try
        {
            var service = new ExamLibraryService(root);
            var exam = new ExamDocument
            {
                Title = "آزمون ریاضی",
                Letterhead = new LetterheadSettings
                {
                    SubjectName = "ریاضی",
                    GradeAndTerm = "پایه دهم",
                    ExamTitle = "نوبت اول"
                },
                Sections =
                [
                    new QuestionSection
                    {
                        Title = "تابع",
                        Questions =
                        [
                            new QuestionItem
                            {
                                Number = 1,
                                Kind = QuestionKind.Essay,
                                Prompt = "دامنه تابع را تعیین کنید.",
                                Marks = 2m,
                                Kind = QuestionKind.FourImageChoice,
                                ImageOptions =
                                [
                                    new QuestionImageOption { Label = "الف", ImageBase64 = "iVBORw0KGgo=" },
                                    new QuestionImageOption { Label = "ب", ImageBase64 = "AQID" }
                                ]
                            }
                        ]
                    }
                ]
            };

            exam.AnswerKey.Add(new AnswerKeyEntry
            {
                QuestionNumber = 1,
                Answer = "مجموعه اعداد حقیقی",
                Marks = 2m
            });

            var savedPath = await service.SaveAutosaveAsync(exam);
            var results = await service.SearchQuestionsAsync("ریاضی", "پایه دهم", "دامنه تابع");

            Assert.True(File.Exists(savedPath));
            Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(savedPath)!, "question-bank.json")));
            Assert.Single(results);
            Assert.Equal(exam.Id, results[0].ExamId);
            Assert.Equal("دامنه تابع را تعیین کنید.", results[0].Prompt);
            Assert.Equal("مجموعه اعداد حقیقی", results[0].Answer);
            Assert.Equal(QuestionKind.FourImageChoice, results[0].Kind);
            Assert.Equal(2, results[0].ImageOptions.Count);
            Assert.Equal("AQID", results[0].ImageOptions[1].ImageBase64);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
}
