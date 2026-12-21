using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using QaemExam.Domain.Models;
namespace QaemExam.Infrastructure.Storage;
public sealed class QexamFileStore
{
    public const int CurrentSchemaVersion = 1;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter() } };
    public async Task SaveAsync(ExamDocument exam, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exam);
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp = full + ".tmp";
        try
        {
            await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            {
                await Write(zip, "manifest.json", JsonSerializer.Serialize(new Manifest(), Options), cancellationToken);
                await Write(zip, "exam.json", JsonSerializer.Serialize(exam, Options), cancellationToken);
            }
            File.Move(temp, full, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public async Task<ExamDocument> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = File.OpenRead(path);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var manifest = await Read<Manifest>(zip, "manifest.json", cancellationToken);
        if (manifest.Format != "QaemExam") throw new InvalidDataException("Not a QaemExam project.");
        if (manifest.SchemaVersion > CurrentSchemaVersion) throw new NotSupportedException("Project schema is newer than this application.");
        return await Read<ExamDocument>(zip, "exam.json", cancellationToken);
    }
    private static async Task Write(ZipArchive zip, string name, string content, CancellationToken ct)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        await using var s = entry.Open();
        await using var w = new StreamWriter(s);
        await w.WriteAsync(content.AsMemory(), ct);
    }
    private static async Task<T> Read<T>(ZipArchive zip, string name, CancellationToken ct)
    {
        var entry = zip.GetEntry(name) ?? throw new InvalidDataException($"Missing {name}");
        await using var s = entry.Open();
        return await JsonSerializer.DeserializeAsync<T>(s, Options, ct) ?? throw new InvalidDataException($"Invalid {name}");
    }
    private sealed class Manifest { public string Format { get; set; } = "QaemExam"; public int SchemaVersion { get; set; } = CurrentSchemaVersion; public DateTimeOffset SavedUtc { get; set; } = DateTimeOffset.UtcNow; }
}
