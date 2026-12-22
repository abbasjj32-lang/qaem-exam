using QaemExam.Domain.Models;
using QaemExam.Infrastructure.Storage;
using Xunit;

namespace QaemExam.Domain.Tests;

public sealed class ExamLibraryServiceTests
{
    [Fact]
    public async Task FindLatestAutosave_ReturnsMostRecentlyChangedExam()
    {
        var root = Path.Combine(Path.GetTempPath(), $"qaem-library-latest-{Guid.NewGuid():N}");
        try
        {
            var service = new ExamLibraryService(root);
            var first = new ExamDocument
            {
                Letterhead = new LetterheadSettings
                {
                    SubjectName = "ریاضی",
                    GradeAndTerm = "پایه دهم",
                    ExamTitle = "آزمون اول"
                },
                Sections = [new QuestionSection { Title = "اول" }]
            };
            var firstPath = await service.SaveAutosaveAsync(first);
            File.SetLastWriteTimeUtc(firstPath, DateTime.UtcNow.AddMinutes(-10));

            var second = new ExamDocument
            {
                Letterhead = new LetterheadSettings
                {
                    SubjectName = "علوم",
                    GradeAndTerm = "پایه نهم",
                    ExamTitle = "آزمون دوم"
                },
                Sections = [new QuestionSection { Title = "دوم" }]
            };
            var secondPath = await service.SaveAutosaveAsync(second);

            var latest = await service.FindLatestAutosavePathAsync();

            Assert.Equal(Path.GetFullPath(secondPath), latest);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SearchQuestions_ImportsLegacyJsonIndexIntoSqliteOnce()
    {
        var root = Path.Combine(Path.GetTempPath(), $"qaem-library-migration-{Guid.NewGuid():N}");
        try
        {
            var legacyDirectory = Path.Combine(root, "علوم", "پایه نهم");
            Directory.CreateDirectory(legacyDirectory);
            var legacyRecords = new[]
            {
                new QuestionBankRecord
                {
                    ExamId = "legacy-exam",
                    ExamTitle = "آزمون علوم",
                    Subject = "علوم",
                    Grade = "پایه نهم",
                    SectionTitle = "فیزیک",
                    QuestionNumber = 3,
                    Kind = QuestionKind.ShortAnswer,
                    Prompt = "چرا اجسام سقوط می‌کنند؟",
                    Answer = "به دلیل گرانش",
                    Marks = 1.5m,
                    Parts = ["الف"],
                    Options = ["گزینه یک"],
                    ImageOptions = [new QuestionImageOption { Label = "الف", ImageBase64 = "AA==" }]
                }
            };
            var jsonPath = Path.Combine(legacyDirectory, "question-bank.json");
            var legacyJsonOptions = new System.Text.Json.JsonSerializerOptions
            {
                PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
                Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
            };
            await File.WriteAllTextAsync(jsonPath,
                System.Text.Json.JsonSerializer.Serialize(legacyRecords, legacyJsonOptions));

            var service = new ExamLibraryService(root);
            var firstSearch = await service.SearchQuestionsAsync("علوم", "پایه نهم", "سقوط");
            var secondSearch = await service.SearchQuestionsAsync("علوم", "پایه نهم", "گرانش");

            Assert.True(File.Exists(service.DatabasePath));
            Assert.Single(firstSearch);
            Assert.Single(secondSearch);
            Assert.Equal("به دلیل گرانش", secondSearch[0].Answer);
            Assert.Equal("AA==", secondSearch[0].ImageOptions[0].ImageBase64);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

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
                                Kind = QuestionKind.FourImageChoice,
                                Prompt = "دامنه تابع را تعیین کنید.",
                                Marks = 2m,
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
            Assert.True(File.Exists(service.DatabasePath));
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
