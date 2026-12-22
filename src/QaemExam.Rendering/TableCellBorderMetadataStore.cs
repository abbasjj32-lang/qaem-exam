using System.Text.Json;

namespace QaemExam.Rendering;

public sealed record TableCellBorderEdge(string Style, string Color, double Width);

public sealed record TableCellBorderMetadata(
    TableCellBorderEdge Top,
    TableCellBorderEdge Right,
    TableCellBorderEdge Bottom,
    TableCellBorderEdge Left);

/// <summary>
/// Serializable per-edge table border settings shared by the WPF editor and DOCX renderer.
/// Stored in TableCell.Tag as a plain string, so FlowDocument XamlPackage snapshots preserve it.
/// </summary>
public static class TableCellBorderMetadataStore
{
    public const string TagPrefix = "qaim-cell-borders:v1:";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static bool TryRead(object? tag, out TableCellBorderMetadata metadata)
    {
        metadata = null!;
        if (tag is not string value || !value.StartsWith(TagPrefix, StringComparison.Ordinal))
            return false;

        try
        {
            metadata = JsonSerializer.Deserialize<TableCellBorderMetadata>(value[TagPrefix.Length..], Options)!;
            return metadata is not null &&
                IsValid(metadata.Top) && IsValid(metadata.Right) &&
                IsValid(metadata.Bottom) && IsValid(metadata.Left);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static string Write(TableCellBorderMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (!IsValid(metadata.Top) || !IsValid(metadata.Right) ||
            !IsValid(metadata.Bottom) || !IsValid(metadata.Left))
            throw new ArgumentException("Table cell border metadata is invalid.", nameof(metadata));

        return TagPrefix + JsonSerializer.Serialize(metadata, Options);
    }

    public static TableCellBorderEdge CreateDefault(double width, string color) =>
        new(width <= 0 ? "none" : "single", NormalizeColor(color), Math.Clamp(width, 0, 12));

    public static string NormalizeColor(string color)
    {
        var normalized = color.Trim().TrimStart('#').ToUpperInvariant();
        if (normalized.Length != 6 || !normalized.All(Uri.IsHexDigit))
            throw new ArgumentException("Border color must be a six-digit RGB hex value.", nameof(color));
        return normalized;
    }

    private static bool IsValid(TableCellBorderEdge? edge) =>
        edge is not null &&
        edge.Style is "none" or "single" or "double" or "triple" &&
        edge.Color.Length == 6 &&
        edge.Color.All(Uri.IsHexDigit) &&
        double.IsFinite(edge.Width) &&
        edge.Width is >= 0 and <= 12;
}
