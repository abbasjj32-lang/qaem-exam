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

public sealed class QuestionLibraryPackage
{
    public int SchemaVersion { get; set; } = 1;
    public DateTime ExportedAtUtc { get; set; } = DateTime.UtcNow;
    public List<QuestionLibraryEntry> Entries { get; set; } = [];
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

    public void ExportPortable(string path, IReadOnlyCollection<QuestionLibraryEntry> entries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count > 2000)
            throw new InvalidDataException("کتابخانه نمی‌تواند بیش از ۲۰۰۰ سؤال داشته باشد.");

        var package = new QuestionLibraryPackage
        {
            SchemaVersion = 1,
            ExportedAtUtc = DateTime.UtcNow,
            Entries = entries.ToList()
        };

        var json = JsonSerializer.Serialize(package, SerializerOptions);
        if (System.Text.Encoding.UTF8.GetByteCount(json) > 25 * 1024 * 1024)
            throw new InvalidDataException("حجم کتابخانه از حد مجاز ۲۵ مگابایت بیشتر است.");

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException("مسیر ذخیره کتابخانه معتبر نیست.");
        Directory.CreateDirectory(directory);
        var temporaryPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporaryPath, json, new System.Text.UTF8Encoding(false));
            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    public IReadOnlyList<QuestionLibraryEntry> ReadPortable(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var info = new FileInfo(path);
        if (!info.Exists)
            throw new FileNotFoundException("فایل کتابخانه پیدا نشد.", path);
        if (info.Length > 25L * 1024 * 1024)
            throw new InvalidDataException("حجم فایل کتابخانه بیش از حد مجاز است.");

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var package = JsonSerializer.Deserialize<QuestionLibraryPackage>(stream, SerializerOptions)
            ?? throw new InvalidDataException("ساختار فایل کتابخانه معتبر نیست.");
        if (package.SchemaVersion != 1)
            throw new InvalidDataException("نسخه ساختار کتابخانه پشتیبانی نمی‌شود.");
        if (package.Entries.Count > 2000)
            throw new InvalidDataException("تعداد سؤال‌های فایل کتابخانه بیش از حد مجاز است.");

        foreach (var entry in package.Entries)
        {
            if (entry.Question is null)
                throw new InvalidDataException("یکی از ورودی‌های کتابخانه فاقد محتوای سؤال است.");
            entry.Id = Guid.NewGuid().ToString("N");
            entry.Category = string.IsNullOrWhiteSpace(entry.Category)
                ? "عمومی"
                : entry.Category.Trim()[..Math.Min(entry.Category.Trim().Length, 80)];
            entry.Title = string.IsNullOrWhiteSpace(entry.Title)
                ? KindLabel(entry.Question.Kind)
                : entry.Title.Trim()[..Math.Min(entry.Title.Trim().Length, 180)];
            entry.KindLabel = KindLabel(entry.Question.Kind);
            // Portable files are untrusted input. Never pass an arbitrary serialized
            // WPF XamlPackage from an imported library into TextRange.Load.
            // Rebuild rich content only from the safe structured QBank JSON model;
            // otherwise retain the readable prompt/parts/options and drop the package.
            if (!string.IsNullOrWhiteSpace(entry.Question.SourceQBankQuestionJson))
            {
                entry.Question.RichContentPackageBase64 = QBankRichContentRenderer.CreatePackage(
                    entry.Question.SourceQBankQuestionJson,
                    entry.Question.SourceQBankAssetsBase64 ?? [],
                    "Tahoma",
                    13);
                entry.Question.RichContentIncludesStructuredContent = true;
            }
            else
            {
                entry.Question.RichContentPackageBase64 = null;
                entry.Question.RichContentTableMetadataJson = null;
                entry.Question.RichContentIncludesStructuredContent = false;
            }

            entry.Question = CloneQuestion(entry.Question);
            entry.SavedAtUtc = DateTime.UtcNow;
        }

        return package.Entries;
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
