using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace QaemExam.Rendering;

/// <summary>
/// Converts the safe WPF FlowDocument package used by the editor into native editable
/// Word paragraphs, tables, runs and embedded raster images.
/// </summary>
internal static class QBankRichContentDocxWriter
{
    private const long EmusPerDip = 9525;
    private const int MaximumBlocks = 10000;
    private static readonly W.BorderValues BorderStyle = W.BorderValues.Single;

    public static bool TryAppend(
        W.TableCell target,
        MainDocumentPart mainPart,
        string? packageBase64,
        string fallbackFont,
        double fallbackFontSizePt,
        ref uint drawingId,
        ref uint pictureId,
        string? tableBorderMetadataJson = null,
        Action<Exception>? onFallback = null)
    {
        if (string.IsNullOrWhiteSpace(packageBase64))
            return false;

        try
        {
            var bytes = Convert.FromBase64String(packageBase64);
            using var stream = new MemoryStream(bytes);
            var flow = new FlowDocument
            {
                FlowDirection = FlowDirection.RightToLeft,
                Language = System.Windows.Markup.XmlLanguage.GetLanguage("fa-IR")
            };
            var range = new TextRange(flow.ContentStart, flow.ContentEnd);
            range.Load(stream, DataFormats.XamlPackage);
            TableCellBorderMetadataStore.Apply(flow, tableBorderMetadataJson);

            var converted = ConvertBlocks(flow.Blocks, mainPart, fallbackFont, fallbackFontSizePt,
                ref drawingId, ref pictureId, new ConversionBudget());
            if (converted.Count == 0)
                return false;

            foreach (var element in converted)
                target.Append(element);
            return true;
        }
        catch (Exception exception) when (exception is FormatException or InvalidDataException or
                                           ArgumentException or System.Windows.Markup.XamlParseException or
                                           IOException or NotSupportedException)
        {
            // A damaged/unsupported rich package falls back to the question's plain prompt.
            // Callers may record a precise diagnostic rather than silently losing rich content.
            onFallback?.Invoke(exception);
            return false;
        }
    }

    private static List<OpenXmlElement> ConvertBlocks(
        BlockCollection source,
        MainDocumentPart mainPart,
        string fallbackFont,
        double fallbackFontSizePt,
        ref uint drawingId,
        ref uint pictureId,
        ConversionBudget budget)
    {
        var result = new List<OpenXmlElement>();
        foreach (var block in source)
        {
            budget.Consume();
            switch (block)
            {
                case Paragraph paragraph:
                    result.Add(ConvertParagraph(paragraph, mainPart, fallbackFont, fallbackFontSizePt,
                        ref drawingId, ref pictureId, budget));
                    break;

                case System.Windows.Documents.Table table:
                    result.Add(ConvertTable(table, mainPart, fallbackFont, fallbackFontSizePt,
                        ref drawingId, ref pictureId, budget));
                    break;

                case System.Windows.Documents.List list:
                    result.AddRange(ConvertList(list, mainPart, fallbackFont, fallbackFontSizePt,
                        ref drawingId, ref pictureId, budget));
                    break;

                case Section section:
                    result.AddRange(ConvertBlocks(section.Blocks, mainPart, fallbackFont, fallbackFontSizePt,
                        ref drawingId, ref pictureId, budget));
                    break;

                case BlockUIContainer blockContainer when blockContainer.Child is Image image:
                    var imageRun = ConvertImage(image, mainPart, ref drawingId, ref pictureId);
                    if (imageRun is not null)
                        result.Add(new W.Paragraph(imageRun));
                    break;

                default:
                    // Unsupported block types are omitted from the editable Word projection.
                    // The original XAML package remains attached to the exam model.
                    break;
            }
        }
        return result;
    }

    private static W.Paragraph ConvertParagraph(
        Paragraph source,
        MainDocumentPart mainPart,
        string fallbackFont,
        double fallbackFontSizePt,
        ref uint drawingId,
        ref uint pictureId,
        ConversionBudget budget)
    {
        var paragraph = new W.Paragraph();
        var alignment = source.TextAlignment switch
        {
            TextAlignment.Center => W.JustificationValues.Center,
            TextAlignment.Left => W.JustificationValues.Left,
            TextAlignment.Justify => W.JustificationValues.Both,
            _ => W.JustificationValues.Right
        };
        var paragraphProperties = new W.ParagraphProperties(
            new W.Justification { Val = alignment });

        if (source.FlowDirection == FlowDirection.RightToLeft)
            paragraphProperties.Append(new W.BiDi());

        var before = ToTwips(source.Margin.Top);
        var after = ToTwips(source.Margin.Bottom);
        var spacing = new W.SpacingBetweenLines();
        if (before > 0)
            spacing.Before = before.ToString(CultureInfo.InvariantCulture);
        if (after > 0)
            spacing.After = after.ToString(CultureInfo.InvariantCulture);
        if (double.IsFinite(source.LineHeight) && source.LineHeight > 0)
        {
            var effectiveFontSize = double.IsFinite(source.FontSize) && source.FontSize > 0
                ? source.FontSize
                : fallbackFontSizePt * 96d / 72d;
            var ratio = Math.Clamp(source.LineHeight / Math.Max(1d, effectiveFontSize), 0.8d, 3d);
            spacing.Line = ((int)Math.Round(ratio * 240d)).ToString(CultureInfo.InvariantCulture);
            spacing.LineRule = W.LineSpacingRuleValues.Auto;
        }
        if (spacing.Before is not null || spacing.After is not null || spacing.Line is not null)
            paragraphProperties.Append(spacing);

        if (Math.Abs(source.TextIndent) > 0.1)
        {
            var indent = ToTwips(Math.Abs(source.TextIndent)).ToString(CultureInfo.InvariantCulture);
            paragraphProperties.Append(source.TextIndent > 0
                ? new W.Indentation { FirstLine = indent }
                : new W.Indentation { Hanging = indent });
        }

        if (source.KeepWithNext)
            paragraphProperties.Append(new W.KeepNext());
        if (source.KeepTogether)
            paragraphProperties.Append(new W.KeepLines());
        if (source.Background is SolidColorBrush paragraphBackground && paragraphBackground.Color.A > 0)
            paragraphProperties.Append(new W.Shading
            {
                Val = W.ShadingPatternValues.Clear,
                Color = "auto",
                Fill = ToHexColor(paragraphBackground.Color)
            });

        paragraph.Append(paragraphProperties);

        foreach (var inline in source.Inlines)
        {
            budget.Consume();
            AppendInline(paragraph, inline, mainPart, fallbackFont, fallbackFontSizePt,
                ref drawingId, ref pictureId, budget);
        }

        if (!paragraph.Elements<W.Run>().Any())
            paragraph.Append(new W.Run(new W.Text(string.Empty)));
        return paragraph;
    }

    private static void AppendInline(
        W.Paragraph target,
        Inline inline,
        MainDocumentPart mainPart,
        string fallbackFont,
        double fallbackFontSizePt,
        ref uint drawingId,
        ref uint pictureId,
        ConversionBudget budget)
    {
        switch (inline)
        {
            case Run run:
                AppendRun(target, run, fallbackFont, fallbackFontSizePt);
                break;

            case LineBreak:
                target.Append(new W.Run(new W.Break()));
                break;

            case Span span:
                foreach (var child in span.Inlines)
                {
                    budget.Consume();
                    AppendInline(target, child, mainPart, fallbackFont, fallbackFontSizePt,
                        ref drawingId, ref pictureId, budget);
                }
                break;

            case InlineUIContainer container when container.Child is Image image:
                var imageRun = ConvertImage(image, mainPart, ref drawingId, ref pictureId);
                if (imageRun is not null)
                    target.Append(imageRun);
                break;

            case InlineUIContainer container when container.Child is Border border:
                var blankWidth = double.IsFinite(border.Width) && border.Width > 0 ? border.Width : 36;
                var spaces = Math.Clamp((int)Math.Ceiling(blankWidth / 5d), 2, 70);
                target.Append(new W.Run(new W.Text(new string('\u00A0', spaces))
                {
                    Space = SpaceProcessingModeValues.Preserve
                }));
                break;

            default:
                // Preserve visible text for simple inline types not explicitly handled.
                try
                {
                    var text = new TextRange(inline.ContentStart, inline.ContentEnd).Text;
                    if (!string.IsNullOrEmpty(text))
                        target.Append(new W.Run(new W.Text(text) { Space = SpaceProcessingModeValues.Preserve }));
                }
                catch (InvalidOperationException)
                {
                    // Inline content without a text range is safely omitted.
                }
                break;
        }
    }

    private static void AppendRun(
        W.Paragraph target,
        Run source,
        string fallbackFont,
        double fallbackFontSizePt)
    {
        var font = string.IsNullOrWhiteSpace(source.FontFamily?.Source)
            ? fallbackFont
            : source.FontFamily.Source;
        var fontSizePt = double.IsFinite(source.FontSize) && source.FontSize > 0
            ? source.FontSize * 72d / 96d
            : fallbackFontSizePt;

        var properties = new W.RunProperties(
            new W.RunFonts
            {
                Ascii = font,
                HighAnsi = font,
                EastAsia = font,
                ComplexScript = font
            },
            new W.FontSize { Val = HalfPoints(fontSizePt) },
            new W.FontSizeComplexScript { Val = HalfPoints(fontSizePt) });

        if (source.FontWeight.ToOpenTypeWeight() >= 600)
            properties.Append(new W.Bold(), new W.BoldComplexScript());
        if (source.FontStyle == FontStyles.Italic || source.FontStyle == FontStyles.Oblique)
            properties.Append(new W.Italic(), new W.ItalicComplexScript());
        if (source.TextDecorations?.Any(decoration =>
                decoration.Location == TextDecorationLocation.Underline) == true)
            properties.Append(new W.Underline { Val = W.UnderlineValues.Single });
        if (source.BaselineAlignment == BaselineAlignment.Subscript)
            properties.Append(new W.VerticalTextAlignment { Val = W.VerticalPositionValues.Subscript });
        else if (source.BaselineAlignment == BaselineAlignment.Superscript)
            properties.Append(new W.VerticalTextAlignment { Val = W.VerticalPositionValues.Superscript });
        if (source.FlowDirection == FlowDirection.RightToLeft)
            properties.Append(new W.RightToLeftText());

        if (source.Foreground is SolidColorBrush foreground && foreground.Color.A > 0)
            properties.Append(new W.Color { Val = ToHexColor(foreground.Color) });
        if (source.Background is SolidColorBrush background && background.Color.A > 0)
            properties.Append(new W.Shading
            {
                Val = W.ShadingPatternValues.Clear,
                Color = "auto",
                Fill = ToHexColor(background.Color)
            });

        if (source.Language is not null)
        {
            var languageTag = source.Language.IetfLanguageTag;
            if (!string.IsNullOrWhiteSpace(languageTag))
                properties.Append(new W.Languages { Val = languageTag, Bidi = languageTag });
        }

        var text = source.Text ?? string.Empty;
        var run = new W.Run(properties);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            run.Append(new W.Text(lines[index]) { Space = SpaceProcessingModeValues.Preserve });
            if (index < lines.Length - 1)
                run.Append(new W.Break());
        }
        target.Append(run);
    }

    private static W.Table ConvertTable(
        System.Windows.Documents.Table source,
        MainDocumentPart mainPart,
        string fallbackFont,
        double fallbackFontSizePt,
        ref uint drawingId,
        ref uint pictureId,
        ConversionBudget budget)
    {
        var table = new W.Table();
        table.AppendChild(new W.TableProperties(
            new W.BiDiVisual(),
            new W.TableWidth { Width = "5000", Type = W.TableWidthUnitValues.Pct },
            new W.TableBorders(
                new W.TopBorder { Val = BorderStyle, Size = 4U },
                new W.LeftBorder { Val = BorderStyle, Size = 4U },
                new W.BottomBorder { Val = BorderStyle, Size = 4U },
                new W.RightBorder { Val = BorderStyle, Size = 4U },
                new W.InsideHorizontalBorder { Val = BorderStyle, Size = 4U },
                new W.InsideVerticalBorder { Val = BorderStyle, Size = 4U })));

        var rows = source.RowGroups.SelectMany(group => group.Rows.Cast<System.Windows.Documents.TableRow>()).ToList();
        var columnCount = Math.Max(1, source.Columns.Count);
        columnCount = Math.Max(columnCount, rows.Select(row => row.Cells.Count).DefaultIfEmpty(1).Max());
        var grid = new W.TableGrid();
        var columnWidth = (9000 / columnCount).ToString(System.Globalization.CultureInfo.InvariantCulture);
        for (var index = 0; index < columnCount; index++)
            grid.Append(new W.GridColumn { Width = columnWidth });
        table.Append(grid);

        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var sourceRow = rows[rowIndex];
            budget.Consume();
            var row = new W.TableRow(new W.TableRowProperties(new W.CantSplit()));
            for (var cellIndex = 0; cellIndex < sourceRow.Cells.Count; cellIndex++)
            {
                var sourceCell = sourceRow.Cells[cellIndex];
                budget.Consume();
                var cell = new W.TableCell();
                cell.Append(CreateTableCellProperties(sourceCell));

                var children = ConvertBlocks(sourceCell.Blocks, mainPart, fallbackFont, fallbackFontSizePt,
                    ref drawingId, ref pictureId, budget);
                if (children.Count == 0)
                {
                    cell.Append(new W.Paragraph(new W.Run(new W.Text(string.Empty))));
                }
                else
                {
                    var alignment = sourceCell.TextAlignment switch
                    {
                        TextAlignment.Center => W.JustificationValues.Center,
                        TextAlignment.Left => W.JustificationValues.Left,
                        TextAlignment.Justify => W.JustificationValues.Both,
                        _ => W.JustificationValues.Right
                    };
                    for (var childIndex = 0; childIndex < children.Count; childIndex++)
                    {
                        var child = children[childIndex];
                        if (child is W.Paragraph paragraph)
                        {
                            var paragraphProperties = paragraph.GetFirstChild<W.ParagraphProperties>();
                            if (paragraphProperties is null)
                            {
                                paragraphProperties = new W.ParagraphProperties();
                                paragraph.PrependChild(paragraphProperties);
                            }
                            paragraphProperties.Justification ??= new W.Justification { Val = alignment };
                            paragraphProperties.KeepLines ??= new W.KeepLines();

                            var isFinalCell = rowIndex == rows.Count - 1 && cellIndex == sourceRow.Cells.Count - 1;
                            var isFinalBlock = childIndex == children.Count - 1;
                            if (!(isFinalCell && isFinalBlock))
                                paragraphProperties.KeepNext ??= new W.KeepNext();
                        }
                        cell.Append(child);
                    }
                }
                row.Append(cell);
            }
            table.Append(row);
        }
        return table;
    }

    private static W.TableCellProperties CreateTableCellProperties(System.Windows.Documents.TableCell sourceCell)
    {
        var properties = new W.TableCellProperties();
        if (sourceCell.ColumnSpan > 1)
            properties.Append(new W.GridSpan { Val = sourceCell.ColumnSpan });

        var defaultBorderColor = sourceCell.BorderBrush is SolidColorBrush borderBrush
            ? ToHexColor(borderBrush.Color)
            : "9BAAB9";
        var borderMetadata = TableCellBorderMetadataStore.TryRead(sourceCell.Tag, out var savedBorders)
            ? savedBorders
            : new TableCellBorderMetadata(
                TableCellBorderMetadataStore.CreateDefault(sourceCell.BorderThickness.Top, defaultBorderColor),
                TableCellBorderMetadataStore.CreateDefault(sourceCell.BorderThickness.Right, defaultBorderColor),
                TableCellBorderMetadataStore.CreateDefault(sourceCell.BorderThickness.Bottom, defaultBorderColor),
                TableCellBorderMetadataStore.CreateDefault(sourceCell.BorderThickness.Left, defaultBorderColor));
        properties.Append(new W.TableCellBorders(
            CreateCellBorder<W.TopBorder>(borderMetadata.Top),
            CreateCellBorder<W.LeftBorder>(borderMetadata.Left),
            CreateCellBorder<W.BottomBorder>(borderMetadata.Bottom),
            CreateCellBorder<W.RightBorder>(borderMetadata.Right)));

        if (sourceCell.Background is SolidColorBrush background && background.Color.A > 0)
        {
            properties.Append(new W.Shading
            {
                Val = W.ShadingPatternValues.Clear,
                Color = "auto",
                Fill = ToHexColor(background.Color)
            });
        }

        properties.Append(new W.TableCellMargin(
            new W.TopMargin { Width = ToTwips(sourceCell.Padding.Top).ToString(CultureInfo.InvariantCulture), Type = W.TableWidthUnitValues.Dxa },
            new W.LeftMargin { Width = ToTwips(sourceCell.Padding.Left).ToString(CultureInfo.InvariantCulture), Type = W.TableWidthUnitValues.Dxa },
            new W.BottomMargin { Width = ToTwips(sourceCell.Padding.Bottom).ToString(CultureInfo.InvariantCulture), Type = W.TableWidthUnitValues.Dxa },
            new W.RightMargin { Width = ToTwips(sourceCell.Padding.Right).ToString(CultureInfo.InvariantCulture), Type = W.TableWidthUnitValues.Dxa }));
        properties.Append(new W.TableCellVerticalAlignment { Val = W.TableVerticalAlignmentValues.Center });

        return properties;
    }

    private static TBorder CreateCellBorder<TBorder>(TableCellBorderEdge edge)
        where TBorder : W.BorderType, new()
    {
        var visible = edge.Style != "none" && edge.Width > 0;
        var value = edge.Style switch
        {
            "double" => W.BorderValues.Double,
            "triple" => W.BorderValues.Triple,
            "none" => W.BorderValues.Nil,
            _ => W.BorderValues.Single
        };
        var size = visible ? (uint)Math.Clamp(Math.Round(edge.Width * 6d), 1d, 96d) : 0U;
        return new TBorder
        {
            Val = visible ? value : W.BorderValues.Nil,
            Size = size,
            Color = edge.Color
        };
    }

    private static int ToTwips(double deviceIndependentPixels) =>
        (int)Math.Clamp(Math.Round(Math.Max(0, deviceIndependentPixels) * 15d), 0d, 1440d);

    private static string ToHexColor(Color color) =>
        $"{color.R:X2}{color.G:X2}{color.B:X2}";

    private static List<OpenXmlElement> ConvertList(
        System.Windows.Documents.List source,
        MainDocumentPart mainPart,
        string fallbackFont,
        double fallbackFontSizePt,
        ref uint drawingId,
        ref uint pictureId,
        ConversionBudget budget)
    {
        var paragraphs = new List<OpenXmlElement>();
        foreach (var item in source.ListItems)
        {
            foreach (var block in item.Blocks)
            {
                budget.Consume();
                if (block is Paragraph paragraph)
                {
                    var converted = ConvertParagraph(paragraph, mainPart, fallbackFont, fallbackFontSizePt,
                        ref drawingId, ref pictureId, budget);
                    converted.InsertAt(new W.Run(new W.Text("• ") { Space = SpaceProcessingModeValues.Preserve }), 1);
                    paragraphs.Add(converted);
                }
                else
                {
                    paragraphs.AddRange(ConvertBlocks(item.Blocks, mainPart, fallbackFont, fallbackFontSizePt,
                        ref drawingId, ref pictureId, budget));
                    break;
                }
            }
        }
        return paragraphs;
    }

    private static W.Run? ConvertImage(
        Image image,
        MainDocumentPart mainPart,
        ref uint drawingId,
        ref uint pictureId)
    {
        if (image.Source is not BitmapSource bitmap)
            return null;

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var png = new MemoryStream();
        encoder.Save(png);
        png.Position = 0;

        var imagePart = mainPart.AddImagePart(ImagePartType.Png);
        imagePart.FeedData(png);
        var relationshipId = mainPart.GetIdOfPart(imagePart);

        var width = double.IsFinite(image.Width) && image.Width > 0
            ? image.Width
            : bitmap.PixelWidth;
        var height = double.IsFinite(image.Height) && image.Height > 0
            ? image.Height
            : bitmap.PixelHeight;
        var scale = Math.Min(1d, 440d / Math.Max(1d, width));
        width = Math.Max(1d, width * scale);
        height = Math.Max(1d, height * scale);
        var cx = checked((long)Math.Round(width * EmusPerDip));
        var cy = checked((long)Math.Round(height * EmusPerDip));
        drawingId++;
        pictureId++;

        var inline = new DW.Inline(
            new DW.Extent { Cx = cx, Cy = cy },
            new DW.EffectExtent { LeftEdge = 0L, TopEdge = 0L, RightEdge = 0L, BottomEdge = 0L },
            new DW.DocProperties { Id = drawingId, Name = "Question image" },
            new DW.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
            new A.Graphic(
                new A.GraphicData(
                    new PIC.Picture(
                        new PIC.NonVisualPictureProperties(
                            new PIC.NonVisualDrawingProperties { Id = pictureId, Name = "QBank image" },
                            new PIC.NonVisualPictureDrawingProperties()),
                        new PIC.BlipFill(
                            new A.Blip { Embed = relationshipId },
                            new A.Stretch(new A.FillRectangle())),
                        new PIC.ShapeProperties(
                            new A.Transform2D(
                                new A.Offset { X = 0L, Y = 0L },
                                new A.Extents { Cx = cx, Cy = cy }),
                            new A.PresetGeometry(new A.AdjustValueList())
                            {
                                Preset = A.ShapeTypeValues.Rectangle
                            })))
                {
                    Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture"
                }))
        {
            DistanceFromTop = 0U,
            DistanceFromBottom = 0U,
            DistanceFromLeft = 0U,
            DistanceFromRight = 0U
        };

        return new W.Run(new W.Drawing(inline));
    }

    private static string HalfPoints(double points) =>
        Math.Round(points * 2, MidpointRounding.AwayFromZero)
            .ToString(CultureInfo.InvariantCulture);

    private sealed class ConversionBudget
    {
        private int _remaining = MaximumBlocks;

        public void Consume()
        {
            if (--_remaining < 0)
                throw new InvalidDataException("ساختار محتوای غنی برای خروجی Word بیش از حد پیچیده است.");
        }
    }
}
