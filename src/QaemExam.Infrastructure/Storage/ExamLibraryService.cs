using System.Text.Json;
using System.Text.Json.Serialization;
using QaemExam.Domain.Models;

namespace QaemExam.Infrastructure.Storage;

/// <summary>
/// Stores local autosave copies and a searchable JSON question-bank index
/// in the current Windows user's LocalApplicationData folder.
/// </summary>
public sealed class ExamLibraryService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly QexamFileStore _fileStore = new();
    private readonly string _libraryRoot;

    public ExamLibraryService(string? libraryRoot = null)
    {
        _libraryRoot = string.IsNullOrWhiteSpace(libraryRoot)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "QaemSystem", "QaemExam", "Library")
            : Path.GetFullPath(libraryRoot);
    }

    public string LibraryRoot => _libraryRoot;

    public async Task<string> SaveAutosaveAsync(ExamDocument exam, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exam);

        var subject = SafeSegment(exam.Letterhead.SubjectName, "بدون‌نام‌درس");
        var grade = SafeSegment(exam.Letterhead.GradeAndTerm, "بدون‌پایه");
        var title = SafeSegment(exam.Letterhead.ExamTitle, "آزمون");
        var directory = Path.Combine(LibraryRoot, subject, grade);
        Directory.CreateDirectory(directory);

        var fileName = $"{subject}_{grade}_{title}.qexam";
        var path = Path.Combine(directory, fileName);
        await _fileStore.SaveAsync(exam, path, cancellationToken);
        await UpdateQuestionBankAsync(exam, directory, cancellationToken);
        return path;
    }

    public async Task<IReadOnlyList<QuestionBankRecord>> SearchQuestionsAsync(
        string? subject = null,
        string? grade = null,
        string? query = null,
        CancellationToken cancellationToken = default)
    {
        var results = new List<QuestionBankRecord>();
        if (!Directory.Exists(LibraryRoot))
            return results;

        var files = Directory.EnumerateFiles(LibraryRoot, "question-bank.json", SearchOption.AllDirectories);
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var folder = new DirectoryInfo(Path.GetDirectoryName(file)!);
            if (!string.IsNullOrWhiteSpace(subject) &&
                !string.Equals(folder.Parent?.Name, SafeSegment(subject, ""), StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.IsNullOrWhiteSpace(grade) &&
                !string.Equals(folder.Name, SafeSegment(grade, ""), StringComparison.OrdinalIgnoreCase))
                continue;

            await using var stream = File.OpenRead(file);
            var records = await JsonSerializer.DeserializeAsync<List<QuestionBankRecord>>(
                stream, JsonOptions, cancellationToken) ?? [];
            results.AddRange(records.Where(record =>
                string.IsNullOrWhiteSpace(query) ||
                record.Prompt.Contains(query, StringComparison.CurrentCultureIgnoreCase)));
        }

        return results;
    }

    private static async Task UpdateQuestionBankAsync(
        ExamDocument exam, string directory, CancellationToken cancellationToken)
    {
        var path = Path.Combine(directory, "question-bank.json");
        var records = new List<QuestionBankRecord>();

        if (File.Exists(path))
        {
            await using var existing = File.OpenRead(path);
            records = await JsonSerializer.DeserializeAsync<List<QuestionBankRecord>>(
                existing, JsonOptions, cancellationToken) ?? [];
        }

        records.RemoveAll(record => string.Equals(record.ExamId, exam.Id, StringComparison.Ordinal));
        foreach (var section in exam.Sections)
        {
            foreach (var question in section.Questions)
            {
                records.Add(new QuestionBankRecord
                {
                    ExamId = exam.Id,
                    ExamTitle = exam.Letterhead.ExamTitle,
                    Subject = exam.Letterhead.SubjectName,
                    Grade = exam.Letterhead.GradeAndTerm,
                    SectionTitle = section.Title,
                    QuestionNumber = question.Number,
                    Kind = question.Kind,
                    Prompt = question.Prompt,
                    Answer = exam.AnswerKey.FirstOrDefault(answer => answer.QuestionNumber == question.Number)?.Answer ?? string.Empty,
                    Marks = question.Marks,
                    Parts = [.. question.Parts],
                    Options = [.. question.Options],
                    ImageOptions = question.ImageOptions.Select(option => new QuestionImageOption
                    {
                        Label = option.Label,
                        ImageBase64 = option.ImageBase64
                    }).ToList(),
                    RichContentPackageBase64 = question.RichContentPackageBase64
                });
            }
        }

        var temp = path + ".tmp";
        try
        {
            await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                await JsonSerializer.SerializeAsync(stream, records, JsonOptions, cancellationToken);
            File.Move(temp, path, true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    private static string SafeSegment(string? value, string fallback)
    {
        var result = new string((value ?? string.Empty)
            .Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character)
            .Where(character => !char.IsControl(character))
            .ToArray()).Trim().Trim('.', ' ');

        if (string.IsNullOrWhiteSpace(result))
            return fallback;

        return result.Length > 70 ? result[..70].Trim() : result;
    }
}

public sealed class QuestionBankRecord
{
    public string ExamId { get; set; } = "";
    public string ExamTitle { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Grade { get; set; } = "";
    public string SectionTitle { get; set; } = "";
    public int QuestionNumber { get; set; }
    public QuestionKind Kind { get; set; }
    public string Prompt { get; set; } = "";
    public string Answer { get; set; } = "";
    public decimal Marks { get; set; }
    public List<string> Parts { get; set; } = [];
    public List<string> Options { get; set; } = [];
    public List<QuestionImageOption> ImageOptions { get; set; } = [];
    public string? RichContentPackageBase64 { get; set; }
}
