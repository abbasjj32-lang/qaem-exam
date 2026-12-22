using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace QaemExam.Infrastructure.Storage;

public sealed record QBankAsset(Guid AssetId, string MediaType, byte[] Content);

public sealed record QBankProducer(string Name, string Version);

/// <summary>
/// Creates standards-compliant, integrity-checked Qaim Question Bank ZIP packages.
/// The writer is data-only: no scripts or executable payloads are accepted.
/// </summary>
public sealed class QBankFileWriter
{
    private const string FormatId = "qaim.qbank";
    private const string FormatVersion = "1.0.0";
    private const long MaximumManifestBytes = 1 * 1024 * 1024;
    private const long MaximumBankBytes = 64 * 1024 * 1024;
    private const long MaximumAssetBytes = 25 * 1024 * 1024;
    private const long MaximumPackageBytes = 128 * 1024 * 1024;
    private const int MaximumEntries = 3000;

    private static readonly HashSet<string> AllowedImageTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/png", "image/jpeg", "image/gif", "image/bmp",
        "image/webp", "image/tiff", "image/svg+xml"
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public void Write(
        string path,
        Guid bankId,
        string name,
        ReadOnlyMemory<byte> bankJson,
        QBankProducer producer,
        IReadOnlyCollection<QBankAsset>? assets = null,
        string locale = "fa-IR",
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (bankId == Guid.Empty)
            throw new ArgumentException("Bank id cannot be empty.", nameof(bankId));
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(producer);
        ArgumentException.ThrowIfNullOrWhiteSpace(producer.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(producer.Version);
        ArgumentException.ThrowIfNullOrWhiteSpace(locale);
        if (bankJson.IsEmpty || bankJson.Length > MaximumBankBytes)
            throw new InvalidDataException("حجم bank.json خالی یا بیش از حد مجاز است.");

        cancellationToken.ThrowIfCancellationRequested();
        using var bankDocument = JsonDocument.Parse(bankJson);
        var suppliedAssets = assets ?? Array.Empty<QBankAsset>();
        ValidateBank(bankDocument.RootElement, bankId, suppliedAssets);

        var assetEntries = PrepareAssets(suppliedAssets);
        var totalSize = bankJson.Length + assetEntries.Sum(asset => (long)asset.Content.Length);
        if (totalSize > MaximumPackageBytes || assetEntries.Count + 2 > MaximumEntries)
            throw new InvalidDataException("اندازه یا تعداد فایل‌های بسته بانک از حد مجاز بیشتر است.");

        var now = DateTimeOffset.UtcNow;
        var files = new List<FileInventory>
        {
            new("bank.json", "data", "application/json", bankJson.Length, Hash(bankJson.Span), null)
        };
        files.AddRange(assetEntries.Select(asset => new FileInventory(
            asset.Path, "asset", asset.MediaType, asset.Content.Length,
            Hash(asset.Content), asset.AssetId.ToString("D"))));

        var root = bankDocument.RootElement;
        var bankMetadata = TryGet(root, "metadata", out var metadata) && metadata.ValueKind == JsonValueKind.Object
            ? metadata
            : default;

        var manifest = new ManifestDocument(
            FormatId,
            FormatVersion,
            bankId.ToString("D"),
            name.Trim(),
            now,
            now,
            locale.Trim(),
            producer,
            new ManifestMetadata(
                OptionalString(bankMetadata, "subject"),
                OptionalString(bankMetadata, "grade"),
                OptionalString(bankMetadata, "term")),
            files);

        var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, JsonOptions);
        if (manifestBytes.Length > MaximumManifestBytes)
            throw new InvalidDataException("manifest.json از حد مجاز بزرگ‌تر است.");

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException("بانک سؤال مسیر مقصد معتبری ندارد.");
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".{Guid.NewGuid():N}.qbank.tmp");

        try
        {
            using (var stream = new FileStream(
                       temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false, Encoding.UTF8))
            {
                WriteEntry(archive, "manifest.json", manifestBytes);
                WriteEntry(archive, "bank.json", bankJson.Span);
                foreach (var asset in assetEntries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    WriteEntry(archive, asset.Path, asset.Content);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
            throw;
        }
    }

    private static void ValidateBank(JsonElement root, Guid expectedBankId, IReadOnlyCollection<QBankAsset> assets)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("ریشه bank.json باید یک شیء JSON باشد.");

        var schemaVersion = RequiredString(root, "schemaVersion");
        if (ParseMajorVersion(schemaVersion) != 1)
            throw new NotSupportedException($"نسخه ساختار QBank پشتیبانی نمی‌شود: {schemaVersion}");

        if (!Guid.TryParse(RequiredString(root, "bankId"), out var bankId) || bankId != expectedBankId)
            throw new InvalidDataException("شناسه bankId در درخواست و bank.json یکسان نیست.");

        if (!TryGet(root, "questions", out var questions) || questions.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("فهرست questions در bank.json معتبر نیست.");

        var questionIds = new HashSet<Guid>();
        var referencedAssets = new HashSet<Guid>();
        foreach (var question in questions.EnumerateArray())
        {
            if (!Guid.TryParse(RequiredString(question, "id"), out var questionId) ||
                questionId == Guid.Empty || !questionIds.Add(questionId))
                throw new InvalidDataException("شناسه سؤال خالی یا تکراری است.");

            if (TryGet(question, "marks", out _))
                throw new InvalidDataException("بانک سؤال نباید بارم ذخیره کند.");

            _ = RequiredString(question, "type");
            CollectAssetReferences(question, referencedAssets);
        }

        foreach (var group in EnumerateArray(root, "groups"))
        {
            if (!TryGet(group, "questionIds", out var ids) || ids.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var id in ids.EnumerateArray())
            {
                if (id.ValueKind != JsonValueKind.String ||
                    !Guid.TryParse(id.GetString(), out var questionId) ||
                    !questionIds.Contains(questionId))
                    throw new InvalidDataException("گروه به شناسه سؤال ناموجود یا نامعتبر ارجاع می‌دهد.");
            }
        }

        var suppliedAssets = assets.Select(asset => asset.AssetId).ToHashSet();
        if (suppliedAssets.Count != assets.Count || suppliedAssets.Contains(Guid.Empty))
            throw new InvalidDataException("شناسه دارایی خالی یا تکراری است.");

        var missing = referencedAssets.Where(id => !suppliedAssets.Contains(id)).ToList();
        if (missing.Count > 0)
            throw new InvalidDataException("سؤال به دارایی ناموجود ارجاع می‌دهد: " + string.Join(", ", missing));
    }

    private static List<PreparedAsset> PrepareAssets(IReadOnlyCollection<QBankAsset> assets)
    {
        var results = new List<PreparedAsset>(assets.Count);
        var ids = new HashSet<Guid>();
        foreach (var asset in assets)
        {
            if (asset.AssetId == Guid.Empty || !ids.Add(asset.AssetId))
                throw new InvalidDataException("شناسه دارایی خالی یا تکراری است.");
            if (!AllowedImageTypes.Contains(asset.MediaType))
                throw new InvalidDataException($"نوع رسانه پشتیبانی نمی‌شود: {asset.MediaType}");
            if (asset.Content is null || asset.Content.Length == 0 || asset.Content.LongLength > MaximumAssetBytes)
                throw new InvalidDataException($"اندازه دارایی {asset.AssetId} معتبر نیست.");

            var extension = asset.MediaType.ToLowerInvariant() switch
            {
                "image/png" => ".png",
                "image/jpeg" => ".jpg",
                "image/gif" => ".gif",
                "image/bmp" => ".bmp",
                "image/webp" => ".webp",
                "image/tiff" => ".tif",
                "image/svg+xml" => ".svg",
                _ => throw new InvalidDataException($"نوع رسانه پشتیبانی نمی‌شود: {asset.MediaType}")
            };

            results.Add(new PreparedAsset(
                asset.AssetId, asset.MediaType,
                $"assets/{asset.AssetId:N}{extension}", asset.Content));
        }

        return results;
    }

    private static void CollectAssetReferences(JsonElement element, ISet<Guid> output)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.NameEquals("assetId"))
                {
                    if (property.Value.ValueKind != JsonValueKind.String ||
                        !Guid.TryParse(property.Value.GetString(), out var id) || id == Guid.Empty)
                        throw new InvalidDataException("assetId در محتوای سؤال معتبر نیست.");
                    output.Add(id);
                }
                else
                {
                    CollectAssetReferences(property.Value, output);
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                CollectAssetReferences(item, output);
        }
    }

    private static IEnumerable<JsonElement> EnumerateArray(JsonElement element, string property)
    {
        if (TryGet(element, property, out var value) && value.ValueKind == JsonValueKind.Array)
            return value.EnumerateArray().ToArray();
        return [];
    }

    private static bool TryGet(JsonElement element, string property, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out value))
            return true;
        value = default;
        return false;
    }

    private static string RequiredString(JsonElement element, string property)
    {
        if (!TryGet(element, property, out var value) ||
            value.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(value.GetString()))
            throw new InvalidDataException($"فیلد {property} در bank.json الزامی است.");
        return value.GetString()!;
    }

    private static string? OptionalString(JsonElement element, string property) =>
        TryGet(element, property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int ParseMajorVersion(string version)
    {
        var firstPart = version.Split('.', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (!int.TryParse(firstPart, out var major))
            throw new InvalidDataException("شماره نسخه QBank معتبر نیست.");
        return major;
    }

    private static string Hash(ReadOnlySpan<byte> content) =>
        Convert.ToHexStringLower(SHA256.HashData(content));

    private static void WriteEntry(ZipArchive archive, string path, ReadOnlySpan<byte> content)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using var output = entry.Open();
        output.Write(content);
    }

    private sealed record ManifestDocument(
        string FormatId, string FormatVersion, string BankId, string Name,
        DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Locale,
        QBankProducer Producer, ManifestMetadata Metadata, List<FileInventory> Files);

    private sealed record ManifestMetadata(string? Subject, string? Grade, string? Term);
    private sealed record FileInventory(string Path, string Kind, string MediaType, long Size, string Sha256, string? AssetId);
    private sealed record PreparedAsset(Guid AssetId, string MediaType, string Path, byte[] Content);
}
