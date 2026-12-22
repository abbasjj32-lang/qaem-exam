using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using QaemExam.Domain.Models;

namespace QaemExam.Infrastructure.Storage;

/// <summary>
/// Maintains non-destructive, persistent snapshots of an exam.
/// Snapshots are private application data and are never exposed as user export formats.
/// </summary>
public sealed class ExamVersionHistoryStore
{
    private const int DefaultRetention = 50;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _historyRoot;
    private readonly QexamFileStore _fileStore;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly int _retention;

    public ExamVersionHistoryStore(string? historyRoot = null, QexamFileStore? fileStore = null, int retention = DefaultRetention)
    {
        if (retention < 2)
            throw new ArgumentOutOfRangeException(nameof(retention));

        _historyRoot = string.IsNullOrWhiteSpace(historyRoot)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "QaemSystem", "QaemExam", "History")
            : Path.GetFullPath(historyRoot);
        _fileStore = fileStore ?? new QexamFileStore();
        _retention = retention;
    }

    public async Task<ExamVersionInfo?> CreateVersionAsync(
        ExamDocument exam,
        string reason,
        bool force = true,
        TimeSpan? minimumInterval = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exam);
        var examId = ValidateSegment(exam.Id, nameof(exam.Id));
        reason = string.IsNullOrWhiteSpace(reason) ? "ذخیره نسخه" : reason.Trim();
        if (reason.Length > 160)
            reason = reason[..160];

        var serialized = JsonSerializer.SerializeToUtf8Bytes(exam, JsonOptions);
        var contentHash = Convert.ToHexString(SHA256.HashData(serialized)).ToLowerInvariant();
        var now = DateTimeOffset.UtcNow;
        var examDirectory = Path.Combine(_historyRoot, examId);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(examDirectory);
            var versions = await ReadIndexAsync(examDirectory, cancellationToken);
            var latest = versions.OrderByDescending(item => item.CreatedUtc).FirstOrDefault();
            if (latest is not null && now <= latest.CreatedUtc)
                now = latest.CreatedUtc.AddTicks(1);

            // Do not create duplicates when repeated autosave/manual-save operations have no content change.
            if (latest?.ContentHash == contentHash)
                return null;

            if (!force && latest is not null &&
                now - latest.CreatedUtc < (minimumInterval ?? TimeSpan.FromMinutes(10)))
                return null;

            var versionId = now.ToString("yyyyMMdd'T'HHmmssfff'Z'", System.Globalization.CultureInfo.InvariantCulture)
                + "_" + Guid.NewGuid().ToString("N");
            var fileName = versionId + ".qexam";
            var filePath = Path.Combine(examDirectory, fileName);
            await _fileStore.SaveAsync(exam, filePath, cancellationToken);

            var version = new ExamVersionInfo(versionId, now, reason, fileName, contentHash);
            versions.Add(version);
            var ordered = versions.OrderByDescending(item => item.CreatedUtc).ToList();

            var removedVersions = ordered.Skip(_retention).ToList();
            var retained = ordered.Take(_retention).ToList();
            try
            {
                await WriteIndexAsync(examDirectory, retained, cancellationToken);
            }
            catch
            {
                if (File.Exists(filePath))
                    File.Delete(filePath);
                throw;
            }

            // Prune old files only after the new index has been atomically committed.
            foreach (var removed in removedVersions)
            {
                var oldPath = GetContainedPath(examDirectory, removed.FileName);
                if (File.Exists(oldPath))
                    File.Delete(oldPath);
            }

            return version;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<ExamVersionInfo>> ListVersionsAsync(
        string examId,
        CancellationToken cancellationToken = default)
    {
        examId = ValidateSegment(examId, nameof(examId));
        var examDirectory = Path.Combine(_historyRoot, examId);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!Directory.Exists(examDirectory))
                return [];
            var versions = await ReadIndexAsync(examDirectory, cancellationToken);
            return versions
                .Where(item => File.Exists(GetContainedPath(examDirectory, item.FileName)))
                .OrderByDescending(item => item.CreatedUtc)
                .ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ExamDocument> LoadVersionAsync(
        string examId,
        string versionId,
        CancellationToken cancellationToken = default)
    {
        examId = ValidateSegment(examId, nameof(examId));
        versionId = ValidateSegment(versionId, nameof(versionId));
        var examDirectory = Path.Combine(_historyRoot, examId);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var versions = await ReadIndexAsync(examDirectory, cancellationToken);
            var version = versions.FirstOrDefault(item =>
                string.Equals(item.VersionId, versionId, StringComparison.Ordinal));
            if (version is null)
                throw new FileNotFoundException("نسخه در تاریخچه آزمون پیدا نشد.");

            var path = GetContainedPath(examDirectory, version.FileName);
            if (!File.Exists(path))
                throw new FileNotFoundException("فایل نسخه انتخاب‌شده وجود ندارد.", path);

            var exam = await _fileStore.LoadAsync(path, cancellationToken);
            if (!string.Equals(exam.Id, examId, StringComparison.Ordinal))
                throw new InvalidDataException("شناسه آزمون در نسخه ذخیره‌شده با شناسه پوشه تاریخچه یکسان نیست.");

            var serialized = JsonSerializer.SerializeToUtf8Bytes(exam, JsonOptions);
            var actualHash = Convert.ToHexString(SHA256.HashData(serialized)).ToLowerInvariant();
            if (!string.Equals(actualHash, version.ContentHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("محتوای نسخه بازیابی‌شده با اثر انگشت ثبت‌شده مطابقت ندارد.");

            return exam;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static string ValidateSegment(string value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 100 ||
            value.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '-' or '_')))
            throw new ArgumentException("شناسه تاریخچه نامعتبر است.", parameterName);
        return value;
    }

    private static string GetContainedPath(string directory, string fileName)
    {
        var safeName = ValidateSegment(Path.GetFileNameWithoutExtension(fileName), nameof(fileName)) + ".qexam";
        var fullDirectory = Path.GetFullPath(directory) + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(Path.Combine(directory, safeName));
        if (!fullPath.StartsWith(fullDirectory, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("مسیر فایل نسخه از محدوده تاریخچه خارج است.");
        return fullPath;
    }

    private static async Task<List<ExamVersionInfo>> ReadIndexAsync(string directory, CancellationToken cancellationToken)
    {
        var path = Path.Combine(directory, "versions.json");
        if (!File.Exists(path))
            return [];

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return await JsonSerializer.DeserializeAsync<List<ExamVersionInfo>>(stream, JsonOptions, cancellationToken) ?? [];
    }

    private static async Task WriteIndexAsync(
        string directory,
        IReadOnlyList<ExamVersionInfo> versions,
        CancellationToken cancellationToken)
    {
        var path = Path.Combine(directory, "versions.json");
        var temp = path + ".tmp";
        try
        {
            await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(stream, versions, JsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }
}

public sealed record ExamVersionInfo(
    string VersionId,
    DateTimeOffset CreatedUtc,
    string Reason,
    string FileName,
    string ContentHash)
{
    public string DisplayText =>
        $"{CreatedUtc.ToLocalTime():yyyy/MM/dd  HH:mm:ss}  —  {Reason}";
}
