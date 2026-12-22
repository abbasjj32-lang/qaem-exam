using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using QaemExam.Infrastructure.Storage;
using Xunit;

namespace QaemExam.Domain.Tests;

public sealed class QBankFileReaderTests
{
    [Fact]
    public void OpensValidReadOnlyQBankAndExtractsQuestionAndAnswer()
    {
        var path = CreatePackage();
        try
        {
            var bank = new QBankFileReader().Open(path);

            Assert.Equal("نمونه بانک", bank.Name);
            Assert.Equal("علوم", bank.Subject);
            Assert.Equal("هشتم", bank.Grade);
            var question = Assert.Single(bank.Questions);
            Assert.Equal("آب در ۱۰۰ درجه می‌جوشد.", question.Prompt);
            Assert.Equal("درست", question.Answer);
            Assert.Equal("fa-IR", question.Language);
            Assert.Equal("177609c2-8809-4d05-945e-28c362b120a8", question.Id);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void RejectsBankWhenManifestChecksumDoesNotMatch()
    {
        var path = CreatePackage(forceBadHash: true);
        try
        {
            Assert.Throws<InvalidDataException>(() => new QBankFileReader().Open(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void RejectsPathTraversalDeclaredInManifest()
    {
        var path = CreatePackage(manifestPath: "../bank.json");
        try
        {
            Assert.Throws<InvalidDataException>(() => new QBankFileReader().Open(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void BankIdMustMatchBetweenManifestAndBankData()
    {
        var path = CreatePackage(bankDataId: "9b476f4e-7523-4ad0-969c-f2f6a0a9ba12");
        try
        {
            Assert.Throws<InvalidDataException>(() => new QBankFileReader().Open(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void WriterCreatesPackageThatReadOnlyReaderCanOpen()
    {
        var path = Path.Combine(Path.GetTempPath(), "qbank-writer-" + Guid.NewGuid().ToString("N") + ".qbank");
        var bankId = Guid.NewGuid();
        var questionId = Guid.NewGuid();
        var bankJson = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = "1.0.0",
            bankId = bankId.ToString("D"),
            metadata = new { subject = "ریاضی", grade = "هفتم", term = "نوبت دوم", defaultLanguage = "fa-IR" },
            groups = Array.Empty<object>(),
            questions = new[]
            {
                new
                {
                    id = questionId.ToString("D"),
                    type = "descriptive",
                    language = "fa-IR",
                    content = new[]
                    {
                        new
                        {
                            type = "paragraph",
                            language = "fa-IR",
                            direction = "rtl",
                            children = new[] { new { type = "text", text = "حاصل جمع ۲ و ۳ چیست؟" } }
                        }
                    },
                    answerKey = new
                    {
                        type = "descriptive",
                        content = new[]
                        {
                            new
                            {
                                type = "paragraph",
                                children = new[] { new { type = "text", text = "۵" } }
                            }
                        }
                    }
                }
            }
        });

        try
        {
            new QBankFileWriter().Write(
                path, bankId, "بانک ریاضی هفتم", bankJson,
                new QBankProducer("Qaim Bank Author", "1.0.0"));

            var bank = new QBankFileReader().Open(path);
            Assert.Equal("بانک ریاضی هفتم", bank.Name);
            Assert.Equal("ریاضی", bank.Subject);
            Assert.Equal("هفتم", bank.Grade);
            var question = Assert.Single(bank.Questions);
            Assert.Equal(questionId.ToString("D"), question.Id);
            Assert.Contains("حاصل جمع ۲ و ۳ چیست؟", question.Prompt);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void WriterRejectsReferencedAssetThatWasNotProvided()
    {
        var path = Path.Combine(Path.GetTempPath(), "qbank-writer-missing-" + Guid.NewGuid().ToString("N") + ".qbank");
        var bankId = Guid.NewGuid();
        var questionId = Guid.NewGuid();
        var missingAssetId = Guid.NewGuid();
        var bankJson = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = "1.0.0",
            bankId = bankId.ToString("D"),
            questions = new[]
            {
                new
                {
                    id = questionId.ToString("D"),
                    type = "descriptive",
                    content = new[]
                    {
                        new { type = "image", assetId = missingAssetId.ToString("D") }
                    }
                }
            }
        });

        try
        {
            Assert.Throws<InvalidDataException>(() => new QBankFileWriter().Write(
                path, bankId, "بانک ناقص", bankJson, new QBankProducer("Test", "1.0.0")));
            Assert.False(File.Exists(path));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void WriterRejectsMarksBecauseBankMustNotStoreExamGrading()
    {
        var path = Path.Combine(Path.GetTempPath(), "qbank-writer-marks-" + Guid.NewGuid().ToString("N") + ".qbank");
        var bankId = Guid.NewGuid();
        var bankJson = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = "1.0.0",
            bankId = bankId.ToString("D"),
            questions = new[]
            {
                new
                {
                    id = Guid.NewGuid().ToString("D"),
                    type = "descriptive",
                    marks = 2,
                    content = new[] { new { type = "paragraph", children = new[] { new { type = "text", text = "سؤال" } } } }
                }
            }
        });

        try
        {
            Assert.Throws<InvalidDataException>(() => new QBankFileWriter().Write(
                path, bankId, "بانک دارای بارم", bankJson, new QBankProducer("Test", "1.0.0")));
            Assert.False(File.Exists(path));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    private static string CreatePackage(
        bool forceBadHash = false,
        string manifestPath = "bank.json",
        string bankDataId = "7c67e83f-239e-4ac7-87d6-ae113d633686")
    {
        const string manifestBankId = "7c67e83f-239e-4ac7-87d6-ae113d633686";
        const string questionId = "177609c2-8809-4d05-945e-28c362b120a8";

        var bankPayload = new
        {
            schemaVersion = "1.0.0",
            bankId = bankDataId,
            metadata = new { subject = "علوم", grade = "هشتم", term = "نوبت اول", defaultLanguage = "fa-IR" },
            groups = Array.Empty<object>(),
            questions = new[]
            {
                new
                {
                    id = questionId,
                    type = "true_false",
                    language = "fa-IR",
                    content = new[]
                    {
                        new
                        {
                            type = "paragraph",
                            language = "fa-IR",
                            direction = "rtl",
                            children = new[] { new { type = "text", text = "آب در ۱۰۰ درجه می‌جوشد." } }
                        }
                    },
                    answerKey = new { type = "true_false", value = true }
                }
            }
        };
        var bankBytes = JsonSerializer.SerializeToUtf8Bytes(bankPayload);
        var hash = Convert.ToHexString(SHA256.HashData(bankBytes)).ToLowerInvariant();
        if (forceBadHash)
            hash = new string('0', 64);

        var manifestPayload = new
        {
            formatId = "qaim.qbank",
            formatVersion = "1.0.0",
            bankId = manifestBankId,
            name = "نمونه بانک",
            createdAt = "2026-12-22T00:00:00Z",
            updatedAt = "2026-12-22T00:00:00Z",
            locale = "fa-IR",
            producer = new { name = "QBank Reader Test", version = "1.0.0" },
            metadata = new { subject = "علوم", grade = "هشتم", term = "نوبت اول" },
            files = new[]
            {
                new
                {
                    path = manifestPath,
                    kind = "data",
                    mediaType = "application/json",
                    size = bankBytes.Length,
                    sha256 = hash
                }
            }
        };
        var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifestPayload);
        var tempPath = Path.Combine(Path.GetTempPath(), "qbank-reader-" + Guid.NewGuid().ToString("N") + ".qbank");

        using (var file = new FileStream(tempPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        using (var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: false))
        {
            WriteEntry(archive, "manifest.json", manifestBytes);
            WriteEntry(archive, "bank.json", bankBytes);
        }

        return tempPath;
    }

    private static void WriteEntry(ZipArchive archive, string path, byte[] bytes)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(bytes, 0, bytes.Length);
    }
}
