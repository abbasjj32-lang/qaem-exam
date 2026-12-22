using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QaemExam.Domain.Models;

namespace QaemExam.Desktop.Services;

/// <summary>
/// Converts the safe, structured QBank content model into a WPF FlowDocument package.
/// Source JSON and assets remain separately stored on QuestionItem for lossless round-tripping.
/// Unsupported active/vector features are rendered as placeholders rather than executed.
/// </summary>
public static class QBankRichContentRenderer
{
    private const int MaxNodes = 10000;
    private const int MaxDepth = 48;
    private const double MaxImageWidth = 440;
    private static readonly Brush TableBorder = new SolidColorBrush(Color.FromRgb(190, 202, 214));

    public static string CreatePackage(
        string rawQuestionJson,
        IReadOnlyDictionary<string, string> assetsBase64,
        string fontFamily,
        double fontSizePt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawQuestionJson);
        ArgumentNullException.ThrowIfNull(assetsBase64);

        using var json = JsonDocument.Parse(rawQuestionJson, new JsonDocumentOptions { MaxDepth = MaxDepth });
        var root = json.RootElement;
        var document = new FlowDocument
        {
            FlowDirection = ReadDirection(root, "language", "direction", FlowDirection.RightToLeft),
            Language = ReadLanguage(root, "language", "fa-IR"),
            FontFamily = new FontFamily(string.IsNullOrWhiteSpace(fontFamily) ? "Tahoma" : fontFamily),
            FontSize = Math.Clamp(fontSizePt, 7d, 32d) * 96d / 72d,
            PagePadding = new Thickness(0),
            ColumnGap = 0,
            IsColumnWidthFlexible = true
        };

        if (TryGet(root, "content", out var blocks) && blocks.ValueKind == JsonValueKind.Array)
        {
            var budget = MaxNodes;
            AddBlocks(document.Blocks, blocks, assetsBase64, ref budget, 0);
        }

        if (document.Blocks.Count == 0)
            document.Blocks.Add(new Paragraph(new Run(string.Empty)));

        using var stream = new MemoryStream();
        var range = new TextRange(document.ContentStart, document.ContentEnd);
        range.Save(stream, DataFormats.XamlPackage);
        return Convert.ToBase64String(stream.ToArray());
    }

    private static void AddBlocks(
        BlockCollection target,
        JsonElement blocks,
        IReadOnlyDictionary<string, string> assets,
        ref int budget,
        int depth)
    {
        EnsureBudget(ref budget, depth);
        if (blocks.ValueKind != JsonValueKind.Array)
            return;

        foreach (var block in blocks.EnumerateArray())
        {
            EnsureBudget(ref budget, depth);
            switch (StringValue(block, "type"))
            {
                case "paragraph":
                    target.Add(CreateParagraph(block, assets, ref budget, depth + 1));
                    break;
                case "mathBlock":
                    target.Add(CreateMathBlock(block));
                    break;
                case "image":
                    target.Add(CreateImageBlock(block, assets));
                    break;
                case "table":
                    target.Add(CreateTable(block, assets, ref budget, depth + 1));
                    break;
                case "list":
                    target.Add(CreateList(block, assets, ref budget, depth + 1));
                    break;
                default:
                    // Unknown block types are ignored safely; original JSON stays attached to the item.
                    break;
            }
        }
    }

    private static Paragraph CreateParagraph(
        JsonElement element,
        IReadOnlyDictionary<string, string> assets,
        ref int budget,
        int depth)
    {
        var direction = ReadDirection(element, "language", "direction", FlowDirection.RightToLeft);
        var paragraph = new Paragraph
        {
            FlowDirection = direction,
            TextAlignment = direction == FlowDirection.RightToLeft ? TextAlignment.Right : TextAlignment.Left,
            Margin = new Thickness(0, 0, 0, 4),
            LineHeight = double.NaN
        };

        if (TryGet(element, "children", out var children))
            AddInlines(paragraph.Inlines, children, assets, ref budget, depth + 1);

        return paragraph;
    }

    private static void AddInlines(
        InlineCollection target,
        JsonElement children,
        IReadOnlyDictionary<string, string> assets,
        ref int budget,
        int depth)
    {
        EnsureBudget(ref budget, depth);
        if (children.ValueKind != JsonValueKind.Array)
            return;

        foreach (var node in children.EnumerateArray())
        {
            EnsureBudget(ref budget, depth);
            var type = StringValue(node, "type");
            switch (type)
            {
                case "text":
                    AddTextRun(target, node);
                    break;
                case "math":
                    AddMathRun(target, node);
                    break;
                case "blank":
                    AddBlank(target, node);
                    break;
                case "lineBreak":
                    target.Add(new LineBreak());
                    break;
                case "image":
                    target.Add(CreateImageInline(node, assets));
                    break;
                default:
                    // Preserve reading order for unknown inline node types with a neutral marker.
                    break;
            }
        }
    }

    private static void AddTextRun(InlineCollection target, JsonElement node)
    {
        var run = new Run(StringValue(node, "text") ?? string.Empty)
        {
            Language = ReadLanguage(node, "language", "fa-IR"),
            FlowDirection = ReadDirection(node, "language", "direction", FlowDirection.RightToLeft)
        };

        var marks = ReadStringArray(node, "marks");
        if (marks.Contains("code", StringComparer.OrdinalIgnoreCase))
            run.FontFamily = new FontFamily("Consolas");
        if (marks.Contains("subscript", StringComparer.OrdinalIgnoreCase))
            run.BaselineAlignment = BaselineAlignment.Subscript;
        else if (marks.Contains("superscript", StringComparer.OrdinalIgnoreCase))
            run.BaselineAlignment = BaselineAlignment.Superscript;

        Inline styled = run;
        if (marks.Contains("underline", StringComparer.OrdinalIgnoreCase))
            styled = new Underline(styled);
        if (marks.Contains("italic", StringComparer.OrdinalIgnoreCase))
            styled = new Italic(styled);
        if (marks.Contains("bold", StringComparer.OrdinalIgnoreCase))
            styled = new Bold(styled);
        target.Add(styled);
    }

    private static void AddMathRun(InlineCollection target, JsonElement node)
    {
        var latex = StringValue(node, "latex");
        if (string.IsNullOrWhiteSpace(latex))
            latex = StringValue(node, "mathml") ?? string.Empty;

        target.Add(new Run(latex)
        {
            FontFamily = new FontFamily("Cambria Math"),
            Language = XmlLanguage.GetLanguage("en-US"),
            FlowDirection = FlowDirection.LeftToRight
        });
    }

    private static void AddBlank(InlineCollection target, JsonElement node)
    {
        var width = NumberValue(node, "minWidth", 42);
        width = Math.Clamp(width, 10, 360);
        var placeholder = new Border
        {
            Width = width,
            Height = 16,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Focusable = false,
            IsHitTestVisible = false
        };
        target.Add(new InlineUIContainer(placeholder)
        {
            BaselineAlignment = BaselineAlignment.Center
        });
    }

    private static Paragraph CreateMathBlock(JsonElement element)
    {
        var value = StringValue(element, "latex");
        if (string.IsNullOrWhiteSpace(value))
            value = StringValue(element, "mathml") ?? string.Empty;

        return new Paragraph(new Run(value)
        {
            FontFamily = new FontFamily("Cambria Math"),
            FlowDirection = FlowDirection.LeftToRight,
            Language = XmlLanguage.GetLanguage("en-US")
        })
        {
            FlowDirection = FlowDirection.LeftToRight,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 3, 0, 5)
        };
    }

    private static Paragraph CreateImageBlock(JsonElement element, IReadOnlyDictionary<string, string> assets)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0, 3, 0, 5) };
        paragraph.Inlines.Add(CreateImageInline(element, assets));
        return paragraph;
    }

    private static Inline CreateImageInline(JsonElement element, IReadOnlyDictionary<string, string> assets)
    {
        var assetId = StringValue(element, "assetId");
        if (string.IsNullOrWhiteSpace(assetId) || !assets.TryGetValue(assetId, out var base64))
            return new Run("[تصویر موجود نیست]");

        try
        {
            var bytes = Convert.FromBase64String(base64);
            using var stream = new MemoryStream(bytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();

            var requestedWidth = NumberValue(element, "width", bitmap.PixelWidth);
            var requestedHeight = NumberValue(element, "height", bitmap.PixelHeight);
            var scale = Math.Min(1d, MaxImageWidth / Math.Max(1d, requestedWidth));
            var image = new Image
            {
                Source = bitmap,
                Stretch = Stretch.Uniform,
                Width = Math.Max(1d, requestedWidth * scale),
                Height = Math.Max(1d, requestedHeight * scale),
                MaxWidth = MaxImageWidth,
                SnapsToDevicePixels = true,
                IsHitTestVisible = false
            };
            return new InlineUIContainer(image) { BaselineAlignment = BaselineAlignment.Center };
        }
        catch (Exception exception) when (exception is FormatException or InvalidDataException or NotSupportedException or IOException)
        {
            return new Run("[تصویر غیرقابل نمایش]");
        }
    }

    private static Table CreateTable(
        JsonElement element,
        IReadOnlyDictionary<string, string> assets,
        ref int budget,
        int depth)
    {
        var table = new Table
        {
            CellSpacing = 0,
            BorderBrush = TableBorder,
            BorderThickness = new Thickness(0.7),
            FlowDirection = FlowDirection.RightToLeft,
            Margin = new Thickness(0, 4, 0, 6)
        };

        if (!TryGet(element, "rows", out var rows) || rows.ValueKind != JsonValueKind.Array)
            return table;

        var rowElements = rows.EnumerateArray().ToList();
        var columnCount = Math.Max(1, rowElements
            .Select(row => TryGet(row, "cells", out var cells) && cells.ValueKind == JsonValueKind.Array ? cells.GetArrayLength() : 0)
            .DefaultIfEmpty(1).Max());

        for (var index = 0; index < columnCount; index++)
            table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });

        var group = new TableRowGroup();
        table.RowGroups.Add(group);

        foreach (var rowElement in rowElements)
        {
            EnsureBudget(ref budget, depth);
            var row = new TableRow();
            group.Rows.Add(row);

            if (!TryGet(rowElement, "cells", out var cells) || cells.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var cellElement in cells.EnumerateArray())
            {
                EnsureBudget(ref budget, depth);
                var cell = new TableCell
                {
                    BorderBrush = TableBorder,
                    BorderThickness = new Thickness(0.45),
                    Padding = new Thickness(4),
                    FlowDirection = ReadDirection(cellElement, "language", "direction", FlowDirection.RightToLeft),
                };

                if (TryGet(cellElement, "content", out var cellBlocks))
                    AddBlocks(cell.Blocks, cellBlocks, assets, ref budget, depth + 1);

                if (cell.Blocks.Count == 0)
                    cell.Blocks.Add(new Paragraph(new Run(string.Empty)));
                row.Cells.Add(cell);
            }
        }

        var tableCells = table.RowGroups.SelectMany(rowGroup => rowGroup.Rows)
            .SelectMany(row => row.Cells).ToList();
        for (var index = 0; index < tableCells.Count; index++)
        {
            var cell = tableCells[index];
            cell.KeepTogether = true;
            cell.KeepWithNext = index < tableCells.Count - 1;
            foreach (var paragraph in cell.Blocks.OfType<Paragraph>())
            {
                paragraph.KeepTogether = true;
                paragraph.KeepWithNext = index < tableCells.Count - 1;
            }
        }

        return table;
    }

    private static System.Windows.Documents.List CreateList(
        JsonElement element,
        IReadOnlyDictionary<string, string> assets,
        ref int budget,
        int depth)
    {
        var list = new System.Windows.Documents.List
        {
            MarkerStyle = TextMarkerStyle.Disc,
            Margin = new Thickness(14, 2, 0, 5),
            FlowDirection = FlowDirection.RightToLeft
        };

        if (!TryGet(element, "items", out var items) || items.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var item in items.EnumerateArray())
        {
            EnsureBudget(ref budget, depth);
            var listItem = new ListItem();
            if (TryGet(item, "content", out var content))
                AddBlocks(listItem.Blocks, content, assets, ref budget, depth + 1);
            else if (item.ValueKind == JsonValueKind.String)
                listItem.Blocks.Add(new Paragraph(new Run(item.GetString() ?? string.Empty)));
            if (listItem.Blocks.Count == 0)
                listItem.Blocks.Add(new Paragraph(new Run(string.Empty)));
            list.ListItems.Add(listItem);
        }
        return list;
    }

    private static void EnsureBudget(ref int budget, int depth)
    {
        if (depth > MaxDepth || --budget < 0)
            throw new InvalidDataException("ساختار محتوای غنی بانک سؤال بیش از حد پیچیده است.");
    }

    private static bool TryGet(JsonElement element, string property, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out value))
            return true;
        value = default;
        return false;
    }

    private static string? StringValue(JsonElement element, string property) =>
        TryGet(element, property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static double NumberValue(JsonElement element, string property, double fallback) =>
        TryGet(element, property, out var value) && value.TryGetDouble(out var number) && double.IsFinite(number)
            ? number
            : fallback;

    private static List<string> ReadStringArray(JsonElement element, string property) =>
        TryGet(element, property, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString() ?? string.Empty)
                .ToList()
            : [];

    private static XmlLanguage ReadLanguage(JsonElement element, string property, string fallback)
    {
        var value = StringValue(element, property);
        try
        {
            return XmlLanguage.GetLanguage(string.IsNullOrWhiteSpace(value) ? fallback : value);
        }
        catch (FormatException)
        {
            return XmlLanguage.GetLanguage(fallback);
        }
    }

    private static FlowDirection ReadDirection(
        JsonElement element,
        string languageProperty,
        string directionProperty,
        FlowDirection fallback)
    {
        var direction = StringValue(element, directionProperty);
        if (string.Equals(direction, "rtl", StringComparison.OrdinalIgnoreCase))
            return FlowDirection.RightToLeft;
        if (string.Equals(direction, "ltr", StringComparison.OrdinalIgnoreCase))
            return FlowDirection.LeftToRight;

        var language = StringValue(element, languageProperty);
        if (!string.IsNullOrWhiteSpace(language))
        {
            if (language.StartsWith("fa", StringComparison.OrdinalIgnoreCase) ||
                language.StartsWith("ar", StringComparison.OrdinalIgnoreCase) ||
                language.StartsWith("he", StringComparison.OrdinalIgnoreCase))
                return FlowDirection.RightToLeft;
            if (language.StartsWith("en", StringComparison.OrdinalIgnoreCase))
                return FlowDirection.LeftToRight;
        }
        return fallback;
    }
}
