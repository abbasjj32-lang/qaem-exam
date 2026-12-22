using QaemExam.Domain.Models;
using QaemExam.Infrastructure.Storage;
using Xunit;

namespace QaemExam.Domain.Tests;

public sealed class ExamVersionHistoryStoreTests
{
    [Fact]
    public async Task CreatesListsAndRestoresVersionsWithoutOverwritingCurrentState()
    {
        var root = Path.Combine(Path.GetTempPath(), "qaim-history-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ExamVersionHistoryStore(root);
            var exam = CreateExam("نسخه اول");
            var first = await store.CreateVersionAsync(exam, "نسخه اولیه");
            Assert.NotNull(first);

            exam.Title = "نسخه دوم";
            var second = await store.CreateVersionAsync(exam, "پس از ویرایش");
            Assert.NotNull(second);
            Assert.NotEqual(first.VersionId, second.VersionId);

            var versions = await store.ListVersionsAsync(exam.Id);
            Assert.Equal(2, versions.Count);
            Assert.Equal(second.VersionId, versions[0].VersionId);

            var restored = await store.LoadVersionAsync(exam.Id, first.VersionId);
            Assert.Equal("نسخه اول", restored.Title);

            var latest = await store.LoadVersionAsync(exam.Id, second.VersionId);
            Assert.Equal("نسخه دوم", latest.Title);
            Assert.Equal("نسخه دوم", exam.Title);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task IdenticalSnapshotsAreNotDuplicated()
    {
        var root = Path.Combine(Path.GetTempPath(), "qaim-history-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ExamVersionHistoryStore(root);
            var exam = CreateExam("یکسان");
            var first = await store.CreateVersionAsync(exam, "اول");
            var duplicate = await store.CreateVersionAsync(exam, "ذخیره تکراری", force: true);

            Assert.NotNull(first);
            Assert.Null(duplicate);
            Assert.Single(await store.ListVersionsAsync(exam.Id));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RetentionRemovesOldestFilesButKeepsNewestVersions()
    {
        var root = Path.Combine(Path.GetTempPath(), "qaim-history-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ExamVersionHistoryStore(root, retention: 2);
            var exam = CreateExam("نسخه ۱");
            var first = await store.CreateVersionAsync(exam, "۱");

            exam.Title = "نسخه ۲";
            var second = await store.CreateVersionAsync(exam, "۲");

            exam.Title = "نسخه ۳";
            var third = await store.CreateVersionAsync(exam, "۳");

            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.NotNull(third);
            var versions = await store.ListVersionsAsync(exam.Id);
            Assert.Equal(2, versions.Count);
            Assert.DoesNotContain(versions, item => item.VersionId == first.VersionId);
            Assert.Contains(versions, item => item.VersionId == second.VersionId);
            Assert.Contains(versions, item => item.VersionId == third.VersionId);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static ExamDocument CreateExam(string title)
    {
        var exam = new ExamDocument { Title = title };
        exam.Sections.Add(new QuestionSection { Title = "بخش اول" });
        return exam;
    }
}
