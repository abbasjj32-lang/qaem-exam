using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using QaemExam.Domain.Models;

namespace QaemExam.Infrastructure.Storage;

/// <summary>
/// Stores local autosave copies for the exam editor.
/// Legacy SQLite index methods remain only for backward compatibility; current bank UI reads .qbank packages read-only.
/// </summary>
public sealed class ExamLibraryService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly QexamFileStore _fileStore = new();
    private readonly string _libraryRoot;
    private readonly SemaphoreSlim _databaseGate = new(1, 1);

    public ExamLibraryService(string? libraryRoot = null)
    {
        _libraryRoot = string.IsNullOrWhiteSpace(libraryRoot)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "QaemSystem", "QaemExam", "Library")
            : Path.GetFullPath(libraryRoot);
    }

    public string LibraryRoot => _libraryRoot;
    public string DatabasePath => Path.Combine(LibraryRoot, "question-bank.db");

    public async Task<string> SaveAutosaveAsync(ExamDocument exam, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exam);

        var subject = SafeSegment(exam.Letterhead.SubjectName, "بدون‌نام‌درس");
        var grade = SafeSegment(exam.Letterhead.GradeAndTerm, "بدون‌پایه");
        var title = SafeSegment(exam.Letterhead.ExamTitle, "آزمون");
        var directory = Path.Combine(LibraryRoot, subject, grade);
        Directory.CreateDirectory(directory);

        var examSuffix = exam.Id.Length >= 8 ? exam.Id[..8] : exam.Id;
        var fileName = $"{subject}_{grade}_{title}_{examSuffix}.qexam";
        var path = Path.Combine(directory, fileName);
        await _fileStore.SaveAsync(exam, path, cancellationToken);
        // Question-bank data is read from immutable .qbank packages; exam autosave must not mutate a bank.
        return path;
    }

    public IReadOnlyList<string> ListSavedExams()
    {
        if (!Directory.Exists(LibraryRoot))
            return [];

        return Directory.EnumerateFiles(LibraryRoot, "*.qexam", SearchOption.AllDirectories)
            .Where(file => !file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .DistinctBy(file => Path.GetFileNameWithoutExtension(file).Split('_').Last())
            .ToList();
    }

    public async Task<string?> FindLatestAutosavePathAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(LibraryRoot))
            return null;

        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Directory.EnumerateFiles(LibraryRoot, "*.qexam", SearchOption.AllDirectories)
                .Where(file => !file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                .Select(file => new FileInfo(file))
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .Select(file => file.FullName)
                .FirstOrDefault();
        }, cancellationToken);
    }

    public async Task<IReadOnlyList<QuestionBankRecord>> SearchQuestionsAsync(
        string? subject = null,
        string? grade = null,
        string? query = null,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(LibraryRoot))
            return [];

        var connection = await OpenDatabaseAsync(cancellationToken);
        await using (connection)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT ExamId, ExamTitle, Subject, Grade, SectionTitle, QuestionNumber,
                       Kind, Prompt, Answer, Marks, PartsJson, OptionsJson, ImageOptionsJson,
                       RichContentPackageBase64
                FROM Questions
                WHERE ($subject = '' OR Subject = $subject COLLATE NOCASE)
                  AND ($grade = '' OR Grade = $grade COLLATE NOCASE)
                  AND ($query = '' OR Prompt LIKE '%' || $query || '%' OR Answer LIKE '%' || $query || '%')
                ORDER BY Subject COLLATE NOCASE, Grade COLLATE NOCASE, ExamTitle COLLATE NOCASE, QuestionNumber;
                """;
            command.Parameters.AddWithValue("$subject", (subject ?? string.Empty).Trim());
            command.Parameters.AddWithValue("$grade", (grade ?? string.Empty).Trim());
            command.Parameters.AddWithValue("$query", (query ?? string.Empty).Trim());

            var results = new List<QuestionBankRecord>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                results.Add(new QuestionBankRecord
                {
                    ExamId = reader.GetString(0),
                    ExamTitle = reader.GetString(1),
                    Subject = reader.GetString(2),
                    Grade = reader.GetString(3),
                    SectionTitle = reader.GetString(4),
                    QuestionNumber = reader.GetInt32(5),
                    Kind = Enum.TryParse<QuestionKind>(reader.GetString(6), out var kind) ? kind : QuestionKind.Essay,
                    Prompt = reader.GetString(7),
                    Answer = reader.GetString(8),
                    Marks = Convert.ToDecimal(reader.GetValue(9), System.Globalization.CultureInfo.InvariantCulture),
                    Parts = DeserializeList<string>(reader.GetString(10)),
                    Options = DeserializeList<string>(reader.GetString(11)),
                    ImageOptions = DeserializeList<QuestionImageOption>(reader.GetString(12)),
                    RichContentPackageBase64 = reader.IsDBNull(13) ? null : reader.GetString(13)
                });
            }

            return results;
        }
    }

    private async Task IndexExamAsync(ExamDocument exam, CancellationToken cancellationToken)
    {
        var connection = await OpenDatabaseAsync(cancellationToken);
        await using (connection)
        await using (var transaction = await connection.BeginTransactionAsync(cancellationToken))
        {
            await using (var delete = connection.CreateCommand())
            {
                delete.Transaction = (SqliteTransaction)transaction;
                delete.CommandText = "DELETE FROM Questions WHERE ExamId = $examId;";
                delete.Parameters.AddWithValue("$examId", exam.Id);
                await delete.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var insert = connection.CreateCommand();
            insert.Transaction = (SqliteTransaction)transaction;
            insert.CommandText = """
                INSERT INTO Questions
                (ExamId, ExamTitle, Subject, Grade, SectionTitle, QuestionNumber, Kind, Prompt, Answer, Marks,
                 PartsJson, OptionsJson, ImageOptionsJson, RichContentPackageBase64)
                VALUES
                ($examId, $examTitle, $subject, $grade, $section, $number, $kind, $prompt, $answer, $marks,
                 $parts, $options, $imageOptions, $richContent);
                """;

            foreach (var section in exam.Sections)
            {
                foreach (var question in section.Questions)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var parameters = insert.Parameters;
                    parameters.Clear();
                    parameters.AddWithValue("$examId", exam.Id);
                    parameters.AddWithValue("$examTitle", exam.Letterhead.ExamTitle ?? string.Empty);
                    parameters.AddWithValue("$subject", exam.Letterhead.SubjectName ?? string.Empty);
                    parameters.AddWithValue("$grade", exam.Letterhead.GradeAndTerm ?? string.Empty);
                    parameters.AddWithValue("$section", section.Title ?? string.Empty);
                    parameters.AddWithValue("$number", question.Number);
                    parameters.AddWithValue("$kind", question.Kind.ToString());
                    parameters.AddWithValue("$prompt", question.Prompt ?? string.Empty);
                    parameters.AddWithValue("$answer", exam.AnswerKey.FirstOrDefault(answer =>
                        answer.QuestionNumber == question.Number)?.Answer ?? string.Empty);
                    parameters.AddWithValue("$marks", question.Marks);
                    parameters.AddWithValue("$parts", JsonSerializer.Serialize(question.Parts, JsonOptions));
                    parameters.AddWithValue("$options", JsonSerializer.Serialize(question.Options, JsonOptions));
                    parameters.AddWithValue("$imageOptions", JsonSerializer.Serialize(question.ImageOptions, JsonOptions));
                    parameters.AddWithValue("$richContent", (object?)question.RichContentPackageBase64 ?? DBNull.Value);
                    await insert.ExecuteNonQueryAsync(cancellationToken);
                }
            }

            await transaction.CommitAsync(cancellationToken);
        }
    }

    private async Task<SqliteConnection> OpenDatabaseAsync(CancellationToken cancellationToken)
    {
        await _databaseGate.WaitAsync(cancellationToken);
        SqliteConnection? connection = null;
        try
        {
            Directory.CreateDirectory(LibraryRoot);
            connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Shared,
                Pooling = false,
                DefaultTimeout = 30
            }.ToString());
            await connection.OpenAsync(cancellationToken);

            await using (var schema = connection.CreateCommand())
            {
                schema.CommandText = """
                    PRAGMA journal_mode = WAL;
                    CREATE TABLE IF NOT EXISTS Questions (
                        ExamId TEXT NOT NULL,
                        ExamTitle TEXT NOT NULL,
                        Subject TEXT NOT NULL,
                        Grade TEXT NOT NULL,
                        SectionTitle TEXT NOT NULL,
                        QuestionNumber INTEGER NOT NULL,
                        Kind TEXT NOT NULL,
                        Prompt TEXT NOT NULL,
                        Answer TEXT NOT NULL,
                        Marks TEXT NOT NULL,
                        PartsJson TEXT NOT NULL,
                        OptionsJson TEXT NOT NULL,
                        ImageOptionsJson TEXT NOT NULL,
                        RichContentPackageBase64 TEXT NULL,
                        PRIMARY KEY (ExamId, QuestionNumber)
                    );
                    CREATE INDEX IF NOT EXISTS IX_Questions_SubjectGrade
                    ON Questions (Subject COLLATE NOCASE, Grade COLLATE NOCASE);
                    CREATE TABLE IF NOT EXISTS LibraryMetadata (
                        [Key] TEXT PRIMARY KEY,
                        Value TEXT NOT NULL
                    );
                    """;
                await schema.ExecuteNonQueryAsync(cancellationToken);
            }

            await MigrateLegacyJsonAsync(connection, cancellationToken);
            return connection ?? throw new InvalidOperationException("SQLite connection was not initialized.");
        }
        catch
        {
            if (connection is not null)
                await connection.DisposeAsync();
            throw;
        }
        finally
        {
            _databaseGate.Release();
        }
    }

    private async Task MigrateLegacyJsonAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        const string migrationKey = "legacy-json-import-v1";
        await using (var check = connection.CreateCommand())
        {
            check.CommandText = "SELECT Value FROM LibraryMetadata WHERE [Key] = $key;";
            check.Parameters.AddWithValue("$key", migrationKey);
            if (await check.ExecuteScalarAsync(cancellationToken) is not null)
                return;
        }

        var legacyFiles = Directory.EnumerateFiles(LibraryRoot, "question-bank.json", SearchOption.AllDirectories).ToArray();
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        foreach (var path in legacyFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var stream = File.OpenRead(path);
            var records = await JsonSerializer.DeserializeAsync<List<QuestionBankRecord>>(
                stream, JsonOptions, cancellationToken) ?? [];
            foreach (var record in records)
                await InsertLegacyRecordAsync(connection, (SqliteTransaction)transaction, record, cancellationToken);
        }

        await using (var mark = connection.CreateCommand())
        {
            mark.Transaction = (SqliteTransaction)transaction;
            mark.CommandText = "INSERT OR REPLACE INTO LibraryMetadata ([Key], Value) VALUES ($key, $value);";
            mark.Parameters.AddWithValue("$key", migrationKey);
            mark.Parameters.AddWithValue("$value", DateTimeOffset.UtcNow.ToString("O"));
            await mark.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task InsertLegacyRecordAsync(
        SqliteConnection connection, SqliteTransaction transaction,
        QuestionBankRecord record, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT OR REPLACE INTO Questions
            (ExamId, ExamTitle, Subject, Grade, SectionTitle, QuestionNumber, Kind, Prompt, Answer, Marks,
             PartsJson, OptionsJson, ImageOptionsJson, RichContentPackageBase64)
            VALUES
            ($examId, $examTitle, $subject, $grade, $section, $number, $kind, $prompt, $answer, $marks,
             $parts, $options, $imageOptions, $richContent);
            """;
        command.Parameters.AddWithValue("$examId", record.ExamId);
        command.Parameters.AddWithValue("$examTitle", record.ExamTitle ?? string.Empty);
        command.Parameters.AddWithValue("$subject", record.Subject ?? string.Empty);
        command.Parameters.AddWithValue("$grade", record.Grade ?? string.Empty);
        command.Parameters.AddWithValue("$section", record.SectionTitle ?? string.Empty);
        command.Parameters.AddWithValue("$number", record.QuestionNumber);
        command.Parameters.AddWithValue("$kind", record.Kind.ToString());
        command.Parameters.AddWithValue("$prompt", record.Prompt ?? string.Empty);
        command.Parameters.AddWithValue("$answer", record.Answer ?? string.Empty);
        command.Parameters.AddWithValue("$marks", record.Marks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$parts", JsonSerializer.Serialize(record.Parts ?? [], JsonOptions));
        command.Parameters.AddWithValue("$options", JsonSerializer.Serialize(record.Options ?? [], JsonOptions));
        command.Parameters.AddWithValue("$imageOptions", JsonSerializer.Serialize(record.ImageOptions ?? [], JsonOptions));
        command.Parameters.AddWithValue("$richContent", (object?)record.RichContentPackageBase64 ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static List<T> DeserializeList<T>(string json) =>
        JsonSerializer.Deserialize<List<T>>(json, JsonOptions) ?? [];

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
