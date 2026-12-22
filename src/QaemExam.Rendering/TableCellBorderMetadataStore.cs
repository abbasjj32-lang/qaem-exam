using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace QaemExam.Rendering;

public sealed record TableCellBorderEdge(string Style, string Color, double Width);

public sealed record TableCellBorderMetadata(
    TableCellBorderEdge Top,
    TableCellBorderEdge Right,
    TableCellBorderEdge Bottom,
    TableCellBorderEdge Left);

/// <summary>
/// Per-edge table border settings are stored as a question-level sidecar.
/// WPF TextRange XamlPackage deliberately does not round-trip TableCell.Tag,
/// so metadata must not be stored only in Tag.
/// </summary>
public static class TableCellBorderMetadataStore
{
    public const string TagPrefix = "qaim-cell-borders:v1:";
    private const int PackageVersion = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private sealed record CellEntry(
        int TableIndex,
        int RowIndex,
        int CellIndex,
        TableCellBorderMetadata Borders);

    private sealed record PackageDocument(int Version, List<CellEntry> Cells);

    public static bool TryRead(object? tag, out TableCellBorderMetadata metadata)
    {
        metadata = null!;
        if (tag is not string value || !value.StartsWith(TagPrefix, StringComparison.Ordinal))
            return false;

        try
        {
            metadata = JsonSerializer.Deserialize<TableCellBorderMetadata>(value[TagPrefix.Length..], Options)!;
            return IsValid(metadata);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static string Write(TableCellBorderMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (!IsValid(metadata))
            throw new ArgumentException("Table cell border metadata is invalid.", nameof(metadata));

        return TagPrefix + JsonSerializer.Serialize(metadata, Options);
    }

    /// <summary>Capture all custom per-edge border settings from a question FlowDocument.</summary>
    public static string? Capture(FlowDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var cells = new List<CellEntry>();
        var tables = EnumerateTables(document.Blocks).ToList();

        for (var tableIndex = 0; tableIndex < tables.Count; tableIndex++)
        {
            var rows = tables[tableIndex].RowGroups.SelectMany(group => group.Rows).ToList();
            for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
            {
                for (var cellIndex = 0; cellIndex < rows[rowIndex].Cells.Count; cellIndex++)
                {
                    var cell = rows[rowIndex].Cells[cellIndex];
                    if (TryRead(cell.Tag, out var metadata))
                        cells.Add(new CellEntry(tableIndex, rowIndex, cellIndex, metadata));
                }
            }
        }

        return cells.Count == 0
            ? null
            : JsonSerializer.Serialize(new PackageDocument(PackageVersion, cells), Options);
    }

    /// <summary>
    /// Restore custom per-edge border settings after loading a XamlPackage.
    /// Invalid or stale entries are ignored so a damaged sidecar cannot prevent opening an exam.
    /// </summary>
    public static void Apply(FlowDocument document, string? serialized)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (string.IsNullOrWhiteSpace(serialized))
            return;

        PackageDocument? package;
        try
        {
            package = JsonSerializer.Deserialize<PackageDocument>(serialized, Options);
        }
        catch (JsonException)
        {
            return;
        }

        if (package is null || package.Version != PackageVersion || package.Cells is null)
            return;

        var tables = EnumerateTables(document.Blocks).ToList();
        foreach (var entry in package.Cells)
        {
            if (entry.TableIndex < 0 || entry.TableIndex >= tables.Count || !IsValid(entry.Borders))
                continue;

            var rows = tables[entry.TableIndex].RowGroups.SelectMany(group => group.Rows).ToList();
            if (entry.RowIndex < 0 || entry.RowIndex >= rows.Count ||
                entry.CellIndex < 0 || entry.CellIndex >= rows[entry.RowIndex].Cells.Count)
                continue;

            var cell = rows[entry.RowIndex].Cells[entry.CellIndex];
            cell.Tag = Write(entry.Borders);
            ApplyVisualApproximation(cell, entry.Borders);
        }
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

    private static bool IsValid(TableCellBorderMetadata? metadata) =>
        metadata is not null &&
        IsValid(metadata.Top) && IsValid(metadata.Right) &&
        IsValid(metadata.Bottom) && IsValid(metadata.Left);

    private static bool IsValid(TableCellBorderEdge? edge) =>
        edge is not null &&
        edge.Style is "none" or "single" or "double" or "triple" &&
        edge.Color.Length == 6 &&
        edge.Color.All(Uri.IsHexDigit) &&
        double.IsFinite(edge.Width) &&
        edge.Width is >= 0 and <= 12;

    private static void ApplyVisualApproximation(TableCell cell, TableCellBorderMetadata metadata)
    {
        var visible = new[] { metadata.Top, metadata.Right, metadata.Bottom, metadata.Left }
            .FirstOrDefault(edge => edge.Style != "none" && edge.Width > 0);
        if (visible is not null)
        {
            cell.BorderBrush = new SolidColorBrush(Color.FromRgb(
                Convert.ToByte(visible.Color.Substring(0, 2), 16),
                Convert.ToByte(visible.Color.Substring(2, 2), 16),
                Convert.ToByte(visible.Color.Substring(4, 2), 16)));
        }

        cell.BorderThickness = new Thickness(
            VisualThickness(metadata.Left),
            VisualThickness(metadata.Top),
            VisualThickness(metadata.Right),
            VisualThickness(metadata.Bottom));
    }

    private static double VisualThickness(TableCellBorderEdge edge) =>
        edge.Style == "none" ? 0 : Math.Max(0.1, edge.Width);

    private static IEnumerable<Table> EnumerateTables(BlockCollection blocks)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Table table:
                    yield return table;
                    foreach (var cell in table.RowGroups.SelectMany(group => group.Rows).SelectMany(row => row.Cells))
                        foreach (var nested in EnumerateTables(cell.Blocks))
                            yield return nested;
                    break;

                case Section section:
                    foreach (var nested in EnumerateTables(section.Blocks))
                        yield return nested;
                    break;

                case System.Windows.Documents.List list:
                    foreach (var item in list.ListItems)
                        foreach (var nested in EnumerateTables(item.Blocks))
                            yield return nested;
                    break;
            }
        }
    }
}
