using System.IO;
using System.Text.Json;
using QaemExam.Domain.Models;

namespace QaemExam.Desktop.Services;

public sealed class QuestionLibraryEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Category { get; set; } = "عمومی";
    public string Title { get; set; } = "سؤال بدون عنوان";
    public string KindLabel { get; set; } = "تشریحی";
    public DateTime SavedAtUtc { get; set; } = DateTime.UtcNow;
    public QuestionItem Question { get; set; } = new();
}

public sealed class QuestionLibraryStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _libraryPath;

    public QuestionLibraryStore(string? libraryPath = null)
    {
        _libraryPath = libraryPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "QaemSystem", "QaemExam", "Library", "questions.json");
    }

    public IReadOnlyList<QuestionLibraryEntry> Load()
    {
        if (!File.Exists(_libraryPath))
            return [];

        var json = File.ReadAllText(_libraryPath);
        return JsonSerializer.Deserialize<List<QuestionLibraryEntry>>(json, SerializerOptions) ?? [];
    }

    public void Save(IReadOnlyCollection<QuestionLibraryEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var directory = Path.GetDirectoryName(_libraryPath)
            ?? throw new InvalidOperationException("مسیر کتابخانه سؤال معتبر نیست.");
        Directory.CreateDirectory(directory);

        var temporaryPath = _libraryPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var json = JsonSerializer.Serialize(entries, SerializerOptions);
            using (var stream = new FileStream(
                       temporaryPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       81920,
                       FileOptions.WriteThrough))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, _libraryPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    public static QuestionItem CloneQuestion(QuestionItem source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var json = JsonSerializer.Serialize(source, SerializerOptions);
        var clone = JsonSerializer.Deserialize<QuestionItem>(json, SerializerOptions)
            ?? throw new InvalidDataException("سؤال قابل کپی‌برداری نیست.");
        clone.Id = Guid.NewGuid().ToString("N");
        clone.Number = 0;
        clone.SourceQBankId = null;
        clone.SourceQBankQuestionId = null;
        clone.SourceQBankQuestionJson = null;
        clone.SourceQBankAssetsBase64 = [];
        return clone;
    }

    public static string KindLabel(QuestionKind kind) => kind switch
    {
        QuestionKind.MultipleChoice => "چندگزینه‌ای",
        QuestionKind.TrueFalse => "درست / نادرست",
        QuestionKind.Matching => "وصل‌کردنی",
        QuestionKind.FillInTheBlank => "جای خالی",
        QuestionKind.ShortAnswer => "پاسخ کوتاه",
        QuestionKind.Essay => "تشریحی",
        QuestionKind.FourImageChoice => "چهارگزینه‌ای تصویری",
        QuestionKind.Mixed => "ترکیبی",
        _ => "سؤال"
    };
}
