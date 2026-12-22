using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using QaemExam.Domain.Models;
using QaemExam.Domain.Services;

namespace QaemExam.Infrastructure.Storage;

/// <summary>
/// Read-only Qaim Question Bank (.qbank) importer.
/// The format is a ZIP package with a manifest and a UTF-8 bank.json.
/// Nothing from a bank package is executed.
/// </summary>
public sealed class QBankFileReader
{
    private const int SupportedMajorVersion = 1;
    private const long MaximumManifestBytes = 1 * 1024 * 1024;
    private const long MaximumBankBytes = 64 * 1024 * 1024;
    private const long MaximumAssetBytes = 25 * 1024 * 1024;
    private const long MaximumPackageBytes = 128 * 1024 * 1024;
    private const int MaximumEntries = 3000;
    private static readonly HashSet<string> AllowedImageTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/png", "image/jpeg", "image/gif", "image/bmp", "image/webp", "image/tiff", "image/svg+xml"
    };

    public Task<QBankBank> OpenAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        return Task.Run(() => Open(fullPath, cancellationToken), cancellationToken);
    }

    public QBankBank Open(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var file = new FileStream(Path.GetFullPath(path), FileMode.Open, FileAccess.Read, FileShare.Read);
        using var archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: false);

        if (archive.Entries.Count is < 2 or > MaximumEntries)
            throw new InvalidDataException("تعداد فایل‌های بسته بانک سؤال معتبر نیست.");

        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        long totalUncompressed = 0;
        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(entry.Name))
                continue; // Directory entry.
            var normalized = ValidatePackagePath(entry.FullName);
            if (!entries.TryAdd(normalized, entry))
                throw new InvalidDataException($"مسیر تکراری در بانک سؤال: {normalized}");
            totalUncompressed = checked(totalUncompressed + entry.Length);
            if (totalUncompressed > MaximumPackageBytes)
                throw new InvalidDataException("حجم بازشده بانک سؤال از حد مجاز بیشتر است.");
        }

        if (!entries.TryGetValue("manifest.json", out var manifestEntry))
            throw new InvalidDataException("فایل manifest.json در بسته بانک وجود ندارد.");

        var manifestBytes = ReadEntry(manifestEntry, MaximumManifestBytes, cancellationToken);
        using var manifestDoc = JsonDocument.Parse(manifestBytes, new JsonDocumentOptions { MaxDepth = 32 });
        var manifest = manifestDoc.RootElement;

        if (RequiredString(manifest, "formatId") != "qaim.qbank")
            throw new InvalidDataException("این فایل، بانک سؤال با فرمت Qaim QBank نیست.");

        var formatVersion = RequiredString(manifest, "formatVersion");
        var majorVersion = ParseMajorVersion(formatVersion);
        if (majorVersion != SupportedMajorVersion)
            throw new NotSupportedException($"نسخه اصلی فرمت QBank پشتیبانی نمی‌شود: {formatVersion}");

        var bankId = RequiredGuid(manifest, "bankId");
        var bankName = RequiredString(manifest, "name");
        var metadata = TryProperty(manifest, "metadata", out var manifestMetadata)
            ? manifestMetadata
            : default;
        var manifestSubject = OptionalString(metadata, "subject");
        var manifestGrade = OptionalString(metadata, "grade");
        var manifestTerm = OptionalString(metadata, "term");

        if (!TryProperty(manifest, "files", out var filesElement) || filesElement.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("فهرست فایل‌های بانک در manifest معتبر نیست.");

        var inventory = new Dictionary<string, AssetPayload>(StringComparer.Ordinal);
        byte[]? bankBytes = null;
        var declaredPaths = new HashSet<string>(StringComparer.Ordinal) { "manifest.json" };
        foreach (var item in filesElement.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relativePath = ValidatePackagePath(RequiredString(item, "path"));
            if (relativePath == "manifest.json" || !declaredPaths.Add(relativePath))
                throw new InvalidDataException($"مسیر تکراری یا غیرمجاز در manifest: {relativePath}");

            var kind = RequiredString(item, "kind");
            var mediaType = RequiredString(item, "mediaType");
            var declaredSize = RequiredInt64(item, "size");
            var expectedHash = RequiredString(item, "sha256");
            if (declaredSize < 0 || !IsSha256(expectedHash))
                throw new InvalidDataException($"فراداده فایل نامعتبر است: {relativePath}");
            if (!entries.TryGetValue(relativePath, out var entry))
                throw new InvalidDataException($"فایل فهرست‌شده در بسته وجود ندارد: {relativePath}");

            var maxSize = relativePath == "bank.json" ? MaximumBankBytes : MaximumAssetBytes;
            if (declaredSize > maxSize || entry.Length != declaredSize)
                throw new InvalidDataException($"اندازه فایل با manifest مطابقت ندارد: {relativePath}");

            var bytes = ReadEntry(entry, maxSize, cancellationToken);
            if (bytes.LongLength != declaredSize)
                throw new InvalidDataException($"اندازه واقعی فایل نامعتبر است: {relativePath}");

            var actualHash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(actualHash),
                    Encoding.ASCII.GetBytes(expectedHash)))
                throw new InvalidDataException($"هش SHA-256 فایل با manifest مطابقت ندارد: {relativePath}");

            if (relativePath == "bank.json")
            {
                if (kind != "data" || !string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("نوع فایل bank.json در manifest نادرست است.");
                if (bankBytes is not null)
                    throw new InvalidDataException("بسته بیش از یک bank.json دارد.");
                bankBytes = bytes;
                continue;
            }

            if (relativePath.StartsWith("assets/", StringComparison.Ordinal))
            {
                if (kind != "asset" || !AllowedImageTypes.Contains(mediaType))
                    throw new InvalidDataException($"نوع دارایی پشتیبانی یا مجاز نیست: {relativePath}");
                var assetId = RequiredGuid(item, "assetId");
                if (!inventory.TryAdd(assetId, new AssetPayload(relativePath, mediaType, bytes)))
                    throw new InvalidDataException($"شناسه دارایی تکراری است: {assetId}");
                continue;
            }

            if (relativePath.StartsWith("preview/", StringComparison.Ordinal))
            {
                if (kind != "preview")
                    throw new InvalidDataException($"نوع فایل پیش‌نمایش نامعتبر است: {relativePath}");
                continue;
            }

            throw new InvalidDataException($"مسیر فایل در بسته QBank مجاز نیست: {relativePath}");
        }

        if (bankBytes is null)
            throw new InvalidDataException("فایل bank.json در فهرست بسته تعریف نشده است.");

        if (entries.Keys.Any(path => !declaredPaths.Contains(path)))
            throw new InvalidDataException("بسته شامل فایل‌هایی است که در manifest تعریف نشده‌اند.");

        using var bankDoc = JsonDocument.Parse(bankBytes, new JsonDocumentOptions { MaxDepth = 64 });
        var bankRoot = bankDoc.RootElement;
        var schemaVersion = RequiredString(bankRoot, "schemaVersion");
        if (ParseMajorVersion(schemaVersion) != SupportedMajorVersion)
            throw new NotSupportedException($"نسخه اصلی ساختار داده بانک پشتیبانی نمی‌شود: {schemaVersion}");
        var dataBankId = RequiredGuid(bankRoot, "bankId");
        if (dataBankId != bankId)
            throw new InvalidDataException("شناسه bankId در manifest و bank.json یکسان نیست.");

        var bankMetadata = TryProperty(bankRoot, "metadata", out var bankMeta) ? bankMeta : default;
        var subject = FirstNonEmpty(OptionalString(bankMetadata, "subject"), manifestSubject) ?? string.Empty;
        var grade = FirstNonEmpty(OptionalString(bankMetadata, "grade"), manifestGrade) ?? string.Empty;
        var term = FirstNonEmpty(OptionalString(bankMetadata, "term"), manifestTerm) ?? string.Empty;

        var groups = ParseGroups(bankRoot);
        if (!TryProperty(bankRoot, "questions", out var questionArray) || questionArray.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("فهرست سؤال‌های بانک معتبر نیست.");

        var questions = new List<QBankQuestionRecord>();
        var seenQuestionIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var groupByQuestion = groups
            .SelectMany(group => group.QuestionIds.Select(id => (id, group.Title)))
            .GroupBy(item => item.id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Title, StringComparer.OrdinalIgnoreCase);

        foreach (var question in questionArray.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var questionId = RequiredGuid(question, "id");
            if (!seenQuestionIds.Add(questionId))
                throw new InvalidDataException($"شناسه سؤال تکراری است: {questionId}");
            if (TryProperty(question, "marks", out _))
                throw new InvalidDataException("در فایل بانک سؤال، ذخیره بارم مجاز نیست.");

            var type = RequiredString(question, "type");
            var language = OptionalString(question, "language") ?? OptionalString(bankMetadata, "defaultLanguage") ?? "fa-IR";
            var prompt = FlattenContent(TryProperty(question, "content", out var content) ? content : default);
            var options = ParseOptionContents(question);
            var leftItems = ParseItemContents(question, "leftItems");
            var rightItems = ParseItemContents(question, "rightItems");
            var answer = BuildAnswerSummary(question, type, options, leftItems, rightItems);
            var imageOptions = ParseImageOptions(question, inventory, language);
            var rawQuestionJson = question.GetRawText();
            var referencedAssetIds = CollectReferencedAssets(question)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var missingAssetIds = referencedAssetIds.Where(assetId => !inventory.ContainsKey(assetId)).ToList();
            if (missingAssetIds.Count > 0)
                throw new InvalidDataException("سؤال به دارایی ناموجود ارجاع می‌دهد: " + string.Join(", ", missingAssetIds));

            var referencedAssets = referencedAssetIds.ToDictionary(
                assetId => assetId,
                assetId => Convert.ToBase64String(inventory[assetId].Bytes),
                StringComparer.OrdinalIgnoreCase);

            questions.Add(new QBankQuestionRecord
            {
                Id = questionId,
                BankId = bankId,
                GroupTitle = groupByQuestion.GetValueOrDefault(questionId, string.Empty),
                Subject = subject,
                Grade = grade,
                Term = term,
                Language = language,
                Type = type,
                Kind = MapKind(type),
                Prompt = string.IsNullOrWhiteSpace(prompt) ? "(محتوای غنی سؤال)" : prompt,
                Parts = leftItems,
                Options = type == "matching" ? rightItems : options,
                Answer = answer,
                ImageOptions = imageOptions,
                RawQuestionJson = rawQuestionJson,
                AssetBase64ById = referencedAssets
            });
        }

        foreach (var group in groups)
            foreach (var questionId in group.QuestionIds)
                if (!seenQuestionIds.Contains(questionId))
                    throw new InvalidDataException($"گروه «{group.Title}» به شناسه سؤال ناموجود ارجاع می‌دهد.");

        return new QBankBank
        {
            BankId = bankId,
            Name = bankName,
            FormatVersion = formatVersion,
            Subject = subject,
            Grade = grade,
            Term = term,
            Questions = questions,
            Warnings = []
        };
    }

    private static string ValidatePackagePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 240 ||
            path.Contains('\0') || path.Contains('\\') || path.StartsWith("/", StringComparison.Ordinal) ||
            path.Contains(':'))
            throw new InvalidDataException("مسیر یکی از فایل‌های بسته نامعتبر است.");

        var segments = path.Split('/');
        if (segments.Any(segment => string.IsNullOrWhiteSpace(segment) || segment is "." or ".."))
            throw new InvalidDataException("مسیر بسته شامل بخش غیرمجاز است.");
        return path;
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry, long maxBytes, CancellationToken cancellationToken)
    {
        if (entry.Length > maxBytes)
            throw new InvalidDataException($"فایل بسته بیش از حد بزرگ است: {entry.FullName}");

        using var input = entry.Open();
        using var output = new MemoryStream((int)Math.Min(entry.Length, int.MaxValue));
        var buffer = new byte[81920];
        long total = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = input.Read(buffer, 0, buffer.Length);
            if (read == 0)
                break;
            total += read;
            if (total > maxBytes)
                throw new InvalidDataException($"حجم بازشده فایل از حد مجاز عبور کرد: {entry.FullName}");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private static List<QBankGroupRecord> ParseGroups(JsonElement bankRoot)
    {
        if (!TryProperty(bankRoot, "groups", out var groupsElement) || groupsElement.ValueKind != JsonValueKind.Array)
            return [];

        var results = new List<QBankGroupRecord>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groupsElement.EnumerateArray())
        {
            var id = RequiredGuid(group, "id");
            if (!ids.Add(id))
                throw new InvalidDataException($"شناسه گروه تکراری است: {id}");
            var questionIds = new List<string>();
            if (TryProperty(group, "questionIds", out var questionIdsElement) && questionIdsElement.ValueKind == JsonValueKind.Array)
                questionIds.AddRange(questionIdsElement.EnumerateArray().Select(item => item.GetString() ?? string.Empty));
            results.Add(new QBankGroupRecord
            {
                Id = id,
                Title = OptionalString(group, "title") ?? "بدون عنوان",
                Type = OptionalString(group, "questionType") ?? string.Empty,
                QuestionIds = questionIds
            });
        }
        return results;
    }

    private static List<string> ParseOptionContents(JsonElement question)
    {
        var result = new List<string>();
        if (TryProperty(question, "options", out var options) && options.ValueKind == JsonValueKind.Array)
            foreach (var option in options.EnumerateArray())
            {
                var text = FlattenContent(TryProperty(option, "content", out var content) ? content : default);
                var caption = OptionalString(option, "caption");
                if (!string.IsNullOrWhiteSpace(caption))
                    text = string.IsNullOrWhiteSpace(text) ? caption : $"{text} — {caption}";
                result.Add(text);
            }
        return result;
    }

    private static List<string> ParseItemContents(JsonElement question, string propertyName)
    {
        var result = new List<string>();
        if (TryProperty(question, propertyName, out var items) && items.ValueKind == JsonValueKind.Array)
            foreach (var item in items.EnumerateArray())
                result.Add(FlattenContent(TryProperty(item, "content", out var content) ? content : default));
        return result;
    }

    private static List<QuestionImageOption> ParseImageOptions(
        JsonElement question,
        IReadOnlyDictionary<string, AssetPayload> assets,
        string language)
    {
        var result = new List<QuestionImageOption>();
        if (!TryProperty(question, "options", out var options) || options.ValueKind != JsonValueKind.Array)
            return result;

        var index = 0;
        foreach (var option in options.EnumerateArray())
        {
            var fallbackLabel = OptionLabel(index++, language);
            var label = OptionalString(option, "caption");
            if (string.IsNullOrWhiteSpace(label))
                label = fallbackLabel;
            var imageBase64 = (string?)null;
            var assetId = OptionalString(option, "assetId");
            if (!string.IsNullOrWhiteSpace(assetId) && assets.TryGetValue(assetId, out var asset) &&
                asset.MediaType is "image/png" or "image/jpeg" or "image/gif" or "image/bmp" or "image/webp" or "image/tiff")
                imageBase64 = Convert.ToBase64String(asset.Bytes);

            result.Add(new QuestionImageOption { Label = label, ImageBase64 = imageBase64 });
        }
        return result;
    }

    private static string BuildAnswerSummary(
        JsonElement question, string type, IReadOnlyList<string> options,
        IReadOnlyList<string> leftItems, IReadOnlyList<string> rightItems)
    {
        if (!TryProperty(question, "answerKey", out var key) || key.ValueKind != JsonValueKind.Object)
            return string.Empty;

        switch (type)
        {
            case "true_false":
                if (!TryProperty(key, "value", out var value) || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    return string.Empty;
                var truthLanguage = OptionalString(question, "language") ?? "fa-IR";
                if (truthLanguage.StartsWith("ar", StringComparison.OrdinalIgnoreCase))
                    return value.GetBoolean() ? "صحيح" : "خطأ";
                if (truthLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase))
                    return value.GetBoolean() ? "True" : "False";
                return value.GetBoolean() ? "درست" : "نادرست";

            case "multiple_choice":
            case "image_choice":
                if (!TryProperty(key, "correctOptionIds", out var correct) || correct.ValueKind != JsonValueKind.Array ||
                    !TryProperty(question, "options", out var allOptions) || allOptions.ValueKind != JsonValueKind.Array)
                    return string.Empty;
                var ids = allOptions.EnumerateArray().Select((option, index) => (Id: OptionalString(option, "id"), Index: index + 1)).ToList();
                var correctIndexes = ids.Where(item => item.Id is not null && correct.EnumerateArray()
                    .Any(id => string.Equals(id.GetString(), item.Id, StringComparison.OrdinalIgnoreCase)))
                    .Select(item => item.Index)
                    .ToList();
                if (correctIndexes.Count == 0)
                    return string.Empty;
                var optionLanguage = OptionalString(question, "language") ?? "fa-IR";
                var optionPrefix = optionLanguage.StartsWith("ar", StringComparison.OrdinalIgnoreCase)
                    ? "الخيار "
                    : optionLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase)
                        ? "Option "
                        : "گزینه ";
                return optionPrefix + string.Join(optionLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? ", " : "، ",
                    correctIndexes.Select(number => LocalizedOptionNumber(number, optionLanguage)));

            case "fill_blank":
                if (!TryProperty(key, "blanks", out var blanks) || blanks.ValueKind != JsonValueKind.Array)
                    return string.Empty;
                var accepted = new List<string>();
                foreach (var blank in blanks.EnumerateArray())
                {
                    if (TryProperty(blank, "acceptedAnswers", out var values) && values.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var acceptedItem in values.EnumerateArray())
                        {
                            var acceptedValue = acceptedItem.GetString() ?? string.Empty;
                            if (!string.IsNullOrWhiteSpace(acceptedValue))
                                accepted.Add(acceptedValue);
                        }
                    }
                }
                return accepted.Count == 0 ? string.Empty : string.Join("؛ ", accepted);

            case "matching":
                if (!TryProperty(key, "pairs", out var pairs) || pairs.ValueKind != JsonValueKind.Array)
                    return string.Empty;
                if (!TryProperty(question, "leftItems", out var left) || left.ValueKind != JsonValueKind.Array ||
                    !TryProperty(question, "rightItems", out var right) || right.ValueKind != JsonValueKind.Array)
                    return string.Empty;
                var leftIds = left.EnumerateArray().Select((item, index) => (Id: OptionalString(item, "id"), Index: index)).ToList();
                var rightIds = right.EnumerateArray().Select((item, index) => (Id: OptionalString(item, "id"), Index: index)).ToList();
                var pairsList = pairs.EnumerateArray().ToList();
                if (pairsList.Count != leftIds.Count)
                    return string.Empty;

                var usedLeft = new HashSet<string>(StringComparer.Ordinal);
                var usedRight = new HashSet<string>(StringComparer.Ordinal);
                var matches = new List<string>();
                var matchingLanguage = OptionalString(question, "language") ?? "fa-IR";
                foreach (var pair in pairsList)
                {
                    var leftId = OptionalString(pair, "leftItemId");
                    var rightId = OptionalString(pair, "rightItemId");
                    if (string.IsNullOrWhiteSpace(leftId) || string.IsNullOrWhiteSpace(rightId) ||
                        !usedLeft.Add(leftId) || !usedRight.Add(rightId))
                        return string.Empty;

                    var leftMatch = leftIds.FirstOrDefault(item => string.Equals(item.Id, leftId, StringComparison.Ordinal));
                    var rightMatch = rightIds.FirstOrDefault(item => string.Equals(item.Id, rightId, StringComparison.Ordinal));
                    if (leftMatch.Id is null || rightMatch.Id is null)
                        return string.Empty;

                    matches.Add($"{OptionLabel(leftMatch.Index, matchingLanguage)} = {OptionLabel(rightMatch.Index, matchingLanguage)}");
                }
                return string.Join(matchingLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? ", " : "، ", matches);

            case "descriptive":
            case "short_answer":
                var body = TryProperty(key, "content", out var answerContent) ? FlattenContent(answerContent) : string.Empty;
                var explanation = TryProperty(key, "explanation", out var explanationContent) ? FlattenContent(explanationContent) : string.Empty;
                return string.Join(Environment.NewLine, new[] { body, explanation }.Where(text => !string.IsNullOrWhiteSpace(text)));

            default:
                return string.Empty;
        }
    }

    private static IEnumerable<string> CollectReferencedAssets(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.NameEquals("assetId") && property.Value.ValueKind == JsonValueKind.String)
                    yield return property.Value.GetString()!;
                else
                    foreach (var nested in CollectReferencedAssets(property.Value))
                        yield return nested;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                foreach (var nested in CollectReferencedAssets(item))
                    yield return nested;
        }
    }

    private static string FlattenContent(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Array)
            return string.Empty;
        var builder = new StringBuilder();
        foreach (var block in content.EnumerateArray())
        {
            var type = OptionalString(block, "type");
            switch (type)
            {
                case "paragraph":
                    if (TryProperty(block, "children", out var children))
                        AppendInline(builder, children);
                    builder.AppendLine();
                    break;
                case "mathBlock":
                    builder.Append(OptionalString(block, "latex") ?? OptionalString(block, "mathml") ?? string.Empty).AppendLine();
                    break;
                case "image":
                    builder.Append("[تصویر]").AppendLine();
                    break;
                case "table":
                    AppendTable(builder, block);
                    break;
                case "list":
                    if (TryProperty(block, "items", out var items) && items.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in items.EnumerateArray())
                            builder.Append("• ").Append(FlattenContent(item)).AppendLine();
                    }
                    break;
            }
        }
        return builder.ToString().Trim();
    }

    private static void AppendInline(StringBuilder builder, JsonElement nodes)
    {
        if (nodes.ValueKind != JsonValueKind.Array)
            return;
        foreach (var node in nodes.EnumerateArray())
        {
            switch (OptionalString(node, "type"))
            {
                case "text":
                    builder.Append(OptionalString(node, "text"));
                    break;
                case "math":
                    builder.Append(OptionalString(node, "latex") ?? OptionalString(node, "mathml") ?? string.Empty);
                    break;
                case "blank":
                    builder.Append(" __________ ");
                    break;
                case "lineBreak":
                    builder.AppendLine();
                    break;
            }
        }
    }

    private static void AppendTable(StringBuilder builder, JsonElement table)
    {
        if (!TryProperty(table, "rows", out var rows) || rows.ValueKind != JsonValueKind.Array)
            return;
        foreach (var row in rows.EnumerateArray())
        {
            if (!TryProperty(row, "cells", out var cells) || cells.ValueKind != JsonValueKind.Array)
                continue;
            var values = cells.EnumerateArray()
                .Select(cell => FlattenContent(TryProperty(cell, "content", out var cellContent) ? cellContent : default))
                .ToArray();
            builder.Append(string.Join(" | ", values)).AppendLine();
        }
    }

    private static QuestionKind MapKind(string type) => type switch
    {
        "true_false" => QuestionKind.TrueFalse,
        "multiple_choice" => QuestionKind.MultipleChoice,
        "fill_blank" => QuestionKind.FillInTheBlank,
        "matching" => QuestionKind.Matching,
        "descriptive" => QuestionKind.Essay,
        "short_answer" => QuestionKind.ShortAnswer,
        "image_choice" => QuestionKind.FourImageChoice,
        _ => QuestionKind.Mixed
    };

    private static string OptionLabel(int zeroBasedIndex, string language)
    {
        var index = zeroBasedIndex + 1;
        if (language.StartsWith("fa", StringComparison.OrdinalIgnoreCase))
        {
            string[] labels = ["الف", "ب", "پ", "ت", "ث", "ج", "چ", "ح", "خ", "د"];
            return index <= labels.Length ? labels[index - 1] : PersianDigits.ToPersian(index.ToString());
        }
        if (language.StartsWith("ar", StringComparison.OrdinalIgnoreCase))
        {
            string[] labels = ["أ", "ب", "ج", "د", "هـ", "و", "ز", "ح", "ط", "ي"];
            return index <= labels.Length ? labels[index - 1] : ToArabicDigits(index);
        }
        return ((char)('A' + Math.Min(index - 1, 25))).ToString();
    }

    private static string LocalizedOptionNumber(int value, string language)
    {
        if (language.StartsWith("fa", StringComparison.OrdinalIgnoreCase))
            return PersianDigits.ToPersian(value.ToString());
        if (language.StartsWith("ar", StringComparison.OrdinalIgnoreCase))
            return ToArabicDigits(value);
        return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string ToArabicDigits(int value) => string.Concat(value.ToString().Select(character =>
        character is >= '0' and <= '9' ? (char)('٠' + character - '0') : character));

    private static int ParseMajorVersion(string version)
    {
        var parts = version.Split('.');
        if (parts.Length != 3 || !int.TryParse(parts[0], out var major) ||
            !int.TryParse(parts[1], out _) || !int.TryParse(parts[2], out _))
            throw new InvalidDataException($"نسخه فرمت نامعتبر است: {version}");
        return major;
    }

    private static bool IsSha256(string hash) =>
        hash.Length == 64 && hash.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    private static bool TryProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value))
            return true;
        value = default;
        return false;
    }

    private static string RequiredString(JsonElement element, string name) =>
        TryProperty(element, name, out var value) && value.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!
            : throw new InvalidDataException($"فیلد {name} در بسته بانک نامعتبر یا غایب است.");

    private static string? OptionalString(JsonElement element, string name) =>
        TryProperty(element, name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string RequiredGuid(JsonElement element, string name)
    {
        var value = RequiredString(element, name);
        return Guid.TryParse(value, out var parsed) && parsed != Guid.Empty
            ? parsed.ToString("D")
            : throw new InvalidDataException($"شناسه UUID نامعتبر است: {name}");
    }

    private static long RequiredInt64(JsonElement element, string name) =>
        TryProperty(element, name, out var value) && value.TryGetInt64(out var number)
            ? number
            : throw new InvalidDataException($"عدد {name} در manifest نامعتبر است.");

    private sealed record AssetPayload(string Path, string MediaType, byte[] Bytes);
}

public sealed class QBankBank
{
    public string BankId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string FormatVersion { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Grade { get; init; } = string.Empty;
    public string Term { get; init; } = string.Empty;
    public IReadOnlyList<QBankQuestionRecord> Questions { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed class QBankQuestionRecord
{
    public string Id { get; init; } = string.Empty;
    public string BankId { get; init; } = string.Empty;
    public string GroupTitle { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Grade { get; init; } = string.Empty;
    public string Term { get; init; } = string.Empty;
    public string Language { get; init; } = "fa-IR";
    public string Type { get; init; } = string.Empty;
    public QuestionKind Kind { get; init; }
    public string Prompt { get; init; } = string.Empty;
    public List<string> Parts { get; init; } = [];
    public List<string> Options { get; init; } = [];
    public string Answer { get; init; } = string.Empty;
    public List<QuestionImageOption> ImageOptions { get; init; } = [];
    public string RawQuestionJson { get; init; } = string.Empty;
    public Dictionary<string, string> AssetBase64ById { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

internal sealed record QBankGroupRecord
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public List<string> QuestionIds { get; init; } = [];
}
