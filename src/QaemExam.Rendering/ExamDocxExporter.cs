using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using QaemExam.Domain.Models;
using QaemExam.Domain.Services;
using W = DocumentFormat.OpenXml.Wordprocessing;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace QaemExam.Rendering;

/// <summary>
/// Creates an editable Word document with native tables, text, images and page settings.
/// Question rich-content packages are projected into editable Word elements where supported.
/// </summary>
public sealed class ExamDocxExporter
{
    private const long EmusPerPixel = 9525;

    public void Export(
        ExamDocument exam,
        string path,
        bool includeAnswerKey = false,
        Action<Exception>? richContentFallbackLogger = null)
    {
        ArgumentNullException.ThrowIfNull(exam);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        using var document = WordprocessingDocument.Create(fullPath, WordprocessingDocumentType.Document);
        var mainPart = document.AddMainDocumentPart();
        var body = new W.Body();
        mainPart.Document = new W.Document(body);

        AddLetterhead(body, mainPart, exam);
        body.Append(CreateParagraph("برگه آزمون", exam.Page.PersianFontFamily, 10, true, W.JustificationValues.Center));

        var questionsTable = CreateTable([700, 8700, 900]);
        AddTableRow(questionsTable, ["ردیف", "سؤالات", "بارم"], exam.Page.PersianFontFamily, true, true);
        uint richDrawingId = 1000;
        uint richPictureId = 1000;
        foreach (var section in exam.Sections)
        {
            var sectionRow = new W.TableRow();
            var sectionCell = new W.TableCell();
            sectionCell.Append(new W.TableCellProperties(new W.GridSpan { Val = 3 }));
            sectionCell.Append(CreateParagraph(section.Title, exam.Page.PersianFontFamily, exam.Page.BodyFontSizePt, true, W.JustificationValues.Center));
            sectionRow.Append(sectionCell);
            questionsTable.Append(sectionRow);

            foreach (var question in section.Questions)
            {
                var row = new W.TableRow();
                row.Append(CreateTextCell(PersianDigits.ToPersian(question.Number.ToString()), exam.Page.PersianFontFamily,
                    exam.Page.BodyFontSizePt, false, W.JustificationValues.Center));

                var bodyCell = new W.TableCell();
                bodyCell.Append(new W.TableCellProperties(new W.TableCellWidth
                {
                    Width = "8700",
                    Type = W.TableWidthUnitValues.Dxa
                }));
                var richContentLoaded = QBankRichContentDocxWriter.TryAppend(
                    bodyCell,
                    mainPart,
                    question.RichContentPackageBase64,
                    exam.Page.PersianFontFamily,
                    exam.Page.QuestionFontSizePt,
                    ref richDrawingId,
                    ref richPictureId,
                    question.RichContentTableMetadataJson,
                    richContentFallbackLogger);
                if (!richContentLoaded)
                {
                    bodyCell.Append(CreateParagraph(question.Prompt, exam.Page.PersianFontFamily,
                        exam.Page.QuestionFontSizePt, false, W.JustificationValues.Right));
                }

                if (!question.RichContentIncludesStructuredContent)
                {
                    foreach (var part in question.Parts)
                        bodyCell.Append(CreateParagraph(part, exam.Page.PersianFontFamily,
                            exam.Page.QuestionFontSizePt, false, W.JustificationValues.Right));
                    if (question.Options.Count > 0)
                        bodyCell.Append(CreateParagraph(string.Join("     ", question.Options), exam.Page.PersianFontFamily,
                            exam.Page.QuestionFontSizePt, false, W.JustificationValues.Right));
                }
                if (question.ImageOptions.Any(option => !string.IsNullOrWhiteSpace(option.ImageBase64)))
                    AddImageOptionGrid(bodyCell, mainPart, question.ImageOptions,
                        exam.Page.PersianFontFamily, exam.Page.QuestionFontSizePt);
                row.Append(bodyCell);

                row.Append(CreateTextCell(PersianDigits.FormatMark(question.Marks), exam.Page.PersianFontFamily,
                    exam.Page.BodyFontSizePt, false, W.JustificationValues.Center));
                questionsTable.Append(row);
            }
        }

        AddTableRow(questionsTable, ["", "جمع نمرات", PersianDigits.FormatMark(MarkCalculator.SumAssignedMarks(exam))],
            exam.Page.PersianFontFamily, true, true);
        body.Append(questionsTable);

        var signatures = CreateTable([2550, 2550, 2550, 2550]);
        AddTableRow(signatures, ["نمره به عدد", "نمره به حروف", "تاریخ", "امضای مصحح"],
            exam.Page.PersianFontFamily, true, true);
        AddTableRow(signatures, [" ", " ", " ", " "], exam.Page.PersianFontFamily, false, false);
        body.Append(signatures);
        body.Append(CreateParagraph("موفق و سربلند باشید ....", exam.Page.PersianFontFamily, exam.Page.BodyFontSizePt, true, W.JustificationValues.Center));

        if (includeAnswerKey)
            AddAnswerKey(body, exam);

        body.Append(new W.SectionProperties(
            new W.PageSize
            {
                Width = (UInt32Value)MmToTwips(exam.Page.WidthMm),
                Height = (UInt32Value)MmToTwips(exam.Page.HeightMm)
            },
            new W.PageMargin
            {
                Left = (UInt32Value)MmToTwips(exam.Page.LeftMarginMm),
                Right = (UInt32Value)MmToTwips(exam.Page.RightMarginMm),
                Top = (Int32Value)(int)MmToTwips(exam.Page.TopMarginMm),
                Bottom = (Int32Value)(int)MmToTwips(exam.Page.BottomMarginMm),
                Header = 300U,
                Footer = 300U,
                Gutter = 0U
            },
            new W.BiDi()));

        mainPart.Document.Save();
    }

    private static void AddLetterhead(W.Body body, MainDocumentPart mainPart, ExamDocument exam)
    {
        var table = CreateTable([3400, 3400, 3400]);

        // Row 1: the Ministry crest alone, centered across the complete letterhead.
        var logoRow = new W.TableRow();
        var logoCell = new W.TableCell();
        logoCell.Append(new W.TableCellProperties(
            new W.TableCellWidth { Width = "10200", Type = W.TableWidthUnitValues.Dxa },
            new W.GridSpan { Val = 3 },
            new W.TableCellVerticalAlignment { Val = W.TableVerticalAlignmentValues.Center }));
        try
        {
            var bitmap = MinistryLogoImage.Get();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var png = new MemoryStream();
            encoder.Save(png);
            png.Position = 0;

            var imagePart = mainPart.AddImagePart(ImagePartType.Png);
            imagePart.FeedData(png);
            var relationshipId = mainPart.GetIdOfPart(imagePart);
            logoCell.Append(CreatePictureParagraph(relationshipId, 48, 38, 1U, 0U));
        }
        catch (Exception exception) when (exception is InvalidDataException or FormatException or IOException)
        {
            throw new InvalidOperationException("The Ministry crest could not be embedded in the Word document.", exception);
        }
        logoRow.Append(logoCell);
        table.Append(logoRow);

        // Row 2: all three information columns start beneath the logo row.
        var detailsRow = new W.TableRow();
        var studentLines = new List<string>
        {
            exam.Letterhead.StudentNameLabel,
            exam.Letterhead.ClassLabel,
            exam.Letterhead.TeacherLabel
        };
        if (!string.IsNullOrWhiteSpace(exam.Letterhead.StudentClassNumberLabel))
            studentLines.Add(exam.Letterhead.StudentClassNumberLabel);
        if (!string.IsNullOrWhiteSpace(exam.Letterhead.StudentSeatNumberLabel))
            studentLines.Add(exam.Letterhead.StudentSeatNumberLabel);
        if (!string.IsNullOrWhiteSpace(exam.Letterhead.StudentIdNumberLabel))
            studentLines.Add(exam.Letterhead.StudentIdNumberLabel);

        var studentCell = new W.TableCell();
        studentCell.Append(new W.TableCellProperties(new W.TableCellWidth
        {
            Width = "3400",
            Type = W.TableWidthUnitValues.Dxa
        }));
        foreach (var line in studentLines.Where(line => !string.IsNullOrWhiteSpace(line)))
            studentCell.Append(CreateParagraph(line, exam.Page.PersianFontFamily, exam.Page.BodyFontSizePt, false,
                ParseAlignment(exam.Letterhead.StudentColumnAlignment)));
        if (!studentCell.Elements<W.Paragraph>().Any())
            studentCell.Append(new W.Paragraph());
        detailsRow.Append(studentCell);

        var ministryTextCell = new W.TableCell();
        ministryTextCell.Append(new W.TableCellProperties(new W.TableCellWidth
        {
            Width = "3400",
            Type = W.TableWidthUnitValues.Dxa
        }));
        if (exam.Letterhead.ShowBismillah)
            ministryTextCell.Append(CreateParagraph("بسمه تعالی", exam.Page.PersianFontFamily, exam.Page.BodyFontSizePt, true, W.JustificationValues.Center));
        foreach (var line in new[] { exam.Letterhead.ProvinceOffice, exam.Letterhead.DistrictOffice, exam.Letterhead.SchoolName })
        {
            if (!string.IsNullOrWhiteSpace(line))
                ministryTextCell.Append(CreateParagraph(line, exam.Page.PersianFontFamily, exam.Page.BodyFontSizePt, true, W.JustificationValues.Center));
        }
        if (!ministryTextCell.Elements<W.Paragraph>().Any())
            ministryTextCell.Append(new W.Paragraph());
        detailsRow.Append(ministryTextCell);

        var examLines = new List<string>();
        if (!string.IsNullOrWhiteSpace(exam.Letterhead.ExamTitle))
            examLines.Add(exam.Letterhead.ExamTitle);
        if (!string.IsNullOrWhiteSpace(exam.Letterhead.SubjectName))
            examLines.Add($"درس: {exam.Letterhead.SubjectName}");
        if (!string.IsNullOrWhiteSpace(exam.Letterhead.GradeAndTerm))
            examLines.Add(exam.Letterhead.GradeAndTerm);
        if (!string.IsNullOrWhiteSpace(exam.Letterhead.Duration))
            examLines.Add($"مدت زمان آزمون: {exam.Letterhead.Duration}");
        var date = PersianExamDate.Format(exam.Letterhead);
        if (!string.IsNullOrWhiteSpace(date))
            examLines.Add($"تاریخ: {date}");

        var examCell = new W.TableCell();
        examCell.Append(new W.TableCellProperties(new W.TableCellWidth
        {
            Width = "3400",
            Type = W.TableWidthUnitValues.Dxa
        }));
        foreach (var line in examLines)
            examCell.Append(CreateParagraph(line, exam.Page.PersianFontFamily, exam.Page.BodyFontSizePt, false,
                ParseAlignment(exam.Letterhead.ExamColumnAlignment)));
        if (!examCell.Elements<W.Paragraph>().Any())
            examCell.Append(new W.Paragraph());
        detailsRow.Append(examCell);

        table.Append(detailsRow);
        body.Append(table);
    }

    private static void AddImageOptionGrid(
        W.TableCell parentCell,
        MainDocumentPart mainPart,
        IReadOnlyList<QuestionImageOption> options,
        string font,
        double fontSize)
    {
        var visibleOptions = options.Take(4).ToArray();
        var table = CreateTable([4350, 4350]);

        for (var rowIndex = 0; rowIndex < 2; rowIndex++)
        {
            var row = new W.TableRow();
            for (var columnIndex = 0; columnIndex < 2; columnIndex++)
            {
                var index = rowIndex * 2 + columnIndex;
                var cell = new W.TableCell();
                cell.Append(new W.TableCellProperties(
                    new W.TableCellVerticalAlignment { Val = W.TableVerticalAlignmentValues.Center }));

                if (index < visibleOptions.Length)
                {
                    var option = visibleOptions[index];
                    cell.Append(CreateParagraph(option.Label, font, fontSize, true,
                        W.JustificationValues.Center));

                    if (!string.IsNullOrWhiteSpace(option.ImageBase64))
                    {
                        try
                        {
                            var bytes = Convert.FromBase64String(option.ImageBase64);
                            using var imageStream = new MemoryStream(bytes);
                            var imagePart = mainPart.AddImagePart(ImagePartType.Png);
                            imagePart.FeedData(imageStream);
                            var relationshipId = mainPart.GetIdOfPart(imagePart);
                            cell.Append(CreatePictureParagraph(relationshipId, 120, 78,
                                (uint)(index + 2), (uint)(index + 1)));
                        }
                        catch (Exception exception) when (exception is FormatException or IOException)
                        {
                            cell.Append(CreateParagraph("تصویر گزینه قابل بازیابی نیست", font, fontSize - 1,
                                false, W.JustificationValues.Center));
                        }
                    }
                }
                else
                {
                    cell.Append(new W.Paragraph());
                }

                row.Append(cell);
            }
            table.Append(row);
        }

        parentCell.Append(table);
    }

    private static void AddAnswerKey(W.Body body, ExamDocument exam)
    {
        var answers = exam.AnswerKey
            .Where(item => !string.IsNullOrWhiteSpace(item.Answer))
            .OrderBy(item => item.QuestionNumber)
            .ToList();
        if (answers.Count == 0)
            return;

        body.Append(CreateParagraph("کلید پاسخ", exam.Page.PersianFontFamily, 14, true,
            W.JustificationValues.Center, pageBreakBefore: true));
        if (!string.IsNullOrWhiteSpace(exam.Title))
            body.Append(CreateParagraph("آزمون: " + exam.Title, exam.Page.PersianFontFamily, 8, false,
                W.JustificationValues.Center));

        var rows = (int)Math.Ceiling(answers.Count / 3d);
        var pageHeightPoints = (exam.Page.HeightMm - exam.Page.TopMarginMm - exam.Page.BottomMarginMm) * 72d / 25.4d;
        var availablePoints = Math.Max(120d, pageHeightPoints - 42d);
        var keyFontSize = Math.Clamp(availablePoints / Math.Max(1d, rows * 1.55d), 5.5d, 10d);

        var table = CreateTable([3000, 3000, 3000]);
        var tableWidth = table.GetFirstChild<W.TableProperties>()?.GetFirstChild<W.TableWidth>();
        if (tableWidth is not null)
        {
            tableWidth.Width = "10000";
            tableWidth.Type = W.TableWidthUnitValues.Pct;
        }

        for (var rowIndex = 0; rowIndex < rows; rowIndex++)
        {
            var row = new W.TableRow();
            for (var columnIndex = 0; columnIndex < 3; columnIndex++)
            {
                var index = rowIndex * 3 + columnIndex;
                var cellText = index < answers.Count
                    ? PersianDigits.ToPersian(answers[index].QuestionNumber.ToString()) + "- " + answers[index].Answer.Trim()
                    : string.Empty;
                var cell = CreateTextCell(cellText, exam.Page.PersianFontFamily, keyFontSize,
                    false, W.JustificationValues.Right);
                var cellProperties = cell.GetFirstChild<W.TableCellProperties>();
                cellProperties?.Append(new W.TableCellMargin(
                    new W.TopMargin { Width = "0", Type = W.TableWidthUnitValues.Dxa },
                    new W.BottomMargin { Width = "0", Type = W.TableWidthUnitValues.Dxa },
                    new W.LeftMargin { Width = "35", Type = W.TableWidthUnitValues.Dxa },
                    new W.RightMargin { Width = "35", Type = W.TableWidthUnitValues.Dxa }));
                row.Append(cell);
            }
            table.Append(row);
        }
        body.Append(table);
    }

    private static W.Table CreateTable(uint[] columnWidths)
    {
        var table = new W.Table();
        table.AppendChild(new W.TableProperties(
            new W.BiDiVisual(),
            new W.TableWidth { Width = "5000", Type = W.TableWidthUnitValues.Pct },
            new W.TableBorders(
                new W.TopBorder { Val = W.BorderValues.Single, Size = 4U },
                new W.LeftBorder { Val = W.BorderValues.Single, Size = 4U },
                new W.BottomBorder { Val = W.BorderValues.Single, Size = 4U },
                new W.RightBorder { Val = W.BorderValues.Single, Size = 4U },
                new W.InsideHorizontalBorder { Val = W.BorderValues.Single, Size = 4U },
                new W.InsideVerticalBorder { Val = W.BorderValues.Single, Size = 4U })));

        var grid = new W.TableGrid();
        foreach (var width in columnWidths)
            grid.Append(new W.GridColumn { Width = width.ToString(CultureInfo.InvariantCulture) });
        table.Append(grid);
        return table;
    }

    private static void AddTableRow(W.Table table, IReadOnlyList<string> values, string font,
        bool bold, bool header)
    {
        var row = new W.TableRow();
        foreach (var value in values)
            row.Append(CreateTextCell(value, font, 11, bold || header,
                W.JustificationValues.Center));
        table.Append(row);
    }

    private static W.TableCell CreateTextCell(string text, string font, double size, bool bold,
        W.JustificationValues alignment)
    {
        var cell = new W.TableCell();
        cell.Append(new W.TableCellProperties(new W.TableCellVerticalAlignment
        {
            Val = W.TableVerticalAlignmentValues.Center
        }));
        cell.Append(CreateParagraph(text, font, size, bold, alignment));
        return cell;
    }

    private static W.Paragraph CreateParagraph(string? text, string font, double size, bool bold,
        W.JustificationValues alignment, bool pageBreakBefore = false)
    {
        var runProperties = new W.RunProperties(
            new W.RunFonts
            {
                Ascii = font,
                HighAnsi = font,
                EastAsia = font,
                ComplexScript = font
            });
        if (bold)
            runProperties.Append(new W.Bold(), new W.BoldComplexScript());
        runProperties.Append(
            new W.FontSize { Val = HalfPoints(size) },
            new W.FontSizeComplexScript { Val = HalfPoints(size) },
            new W.RightToLeftText());

        var paragraphProperties = new W.ParagraphProperties(
            new W.BiDi(),
            new W.Justification { Val = alignment });
        if (pageBreakBefore)
            paragraphProperties.Append(new W.PageBreakBefore());

        var paragraph = new W.Paragraph(paragraphProperties);
        var lines = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var run = new W.Run(runProperties.CloneNode(true),
                new W.Text(lines[index]) { Space = SpaceProcessingModeValues.Preserve });
            paragraph.Append(run);
            if (index < lines.Length - 1)
                paragraph.Append(new W.Run(new W.Break()));
        }
        return paragraph;
    }

    private static W.Paragraph CreatePictureParagraph(
        string relationshipId, double width, double height, uint drawingId, uint pictureId)
    {
        var cx = (long)(width * EmusPerPixel);
        var cy = (long)(height * EmusPerPixel);
        var inline = new DW.Inline(
            new DW.Extent { Cx = cx, Cy = cy },
            new DW.EffectExtent { LeftEdge = 0L, TopEdge = 0L, RightEdge = 0L, BottomEdge = 0L },
            new DW.DocProperties { Id = drawingId, Name = "Document image" },
            new DW.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
            new A.Graphic(
                new A.GraphicData(
                    new PIC.Picture(
                        new PIC.NonVisualPictureProperties(
                            new PIC.NonVisualDrawingProperties { Id = pictureId, Name = "embedded-image.png" },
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

        return new W.Paragraph(
            new W.ParagraphProperties(new W.BiDi(), new W.Justification { Val = W.JustificationValues.Center }),
            new W.Run(new W.Drawing(inline)));
    }

    private static W.JustificationValues ParseAlignment(string? alignment) =>
        alignment?.ToLowerInvariant() switch
        {
            "left" => W.JustificationValues.Left,
            "center" => W.JustificationValues.Center,
            _ => W.JustificationValues.Right
        };

    private static string HalfPoints(double points) =>
        Math.Round(points * 2, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture);

    private static uint MmToTwips(double millimeters) =>
        checked((uint)Math.Round(millimeters * 1440d / 25.4d));
}
