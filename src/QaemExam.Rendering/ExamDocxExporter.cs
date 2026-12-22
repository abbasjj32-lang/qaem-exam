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
/// Creates a real editable Word document. Text, tables and page settings are native Word elements.
/// The WPF rich-content XAML is intentionally flattened to readable plain text in this first exporter.
/// </summary>
public sealed class ExamDocxExporter
{
    private const string PersianFontFallback = "Tahoma";
    private const long EmusPerPixel = 9525;

    public void Export(ExamDocument exam, string path, bool includeAnswerKey = false)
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
                bodyCell.Append(CreateParagraph(question.Prompt, exam.Page.PersianFontFamily,
                    exam.Page.QuestionFontSizePt, false, W.JustificationValues.Right));

                foreach (var part in question.Parts)
                    bodyCell.Append(CreateParagraph(part, exam.Page.PersianFontFamily,
                        exam.Page.QuestionFontSizePt, false, W.JustificationValues.Right));
                if (question.Options.Count > 0)
                    bodyCell.Append(CreateParagraph(string.Join("     ", question.Options), exam.Page.PersianFontFamily,
                        exam.Page.QuestionFontSizePt, false, W.JustificationValues.Right));
                if (question.ImageOptions.Count > 0)
                    bodyCell.Append(CreateParagraph(
                        string.Join("     ", question.ImageOptions.Select(option => option.Label)),
                        exam.Page.PersianFontFamily, exam.Page.QuestionFontSizePt, false, W.JustificationValues.Center));
                row.Append(bodyCell);

                row.Append(CreateTextCell(PersianDigits.FormatMark(question.Marks), exam.Page.PersianFontFamily,
                    exam.Page.BodyFontSizePt, false, W.JustificationValues.Center));
                questionsTable.Append(row);
            }
        }

        AddTableRow(questionsTable, ["", "جمع نمرات", PersianDigits.FormatMark(exam.TotalMarks)],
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
            new W.BiDi(),
            new W.PageSize
            {
                Width = (UInt32Value)MmToTwips(exam.Page.WidthMm),
                Height = (UInt32Value)MmToTwips(exam.Page.HeightMm)
            },
            new W.PageMargin
            {
                Left = (UInt32Value)MmToTwips(exam.Page.LeftMarginMm),
                Right = (UInt32Value)MmToTwips(exam.Page.RightMarginMm),
                Top = (UInt32Value)MmToTwips(exam.Page.TopMarginMm),
                Bottom = (UInt32Value)MmToTwips(exam.Page.BottomMarginMm),
                Header = 300U,
                Footer = 300U,
                Gutter = 0U
            }));

        mainPart.Document.Save();
    }

    private static void AddLetterhead(W.Body body, MainDocumentPart mainPart, ExamDocument exam)
    {
        var table = CreateTable([3400, 3400, 3400]);
        var row = new W.TableRow();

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
        row.Append(studentCell);

        var ministryCell = new W.TableCell();
        ministryCell.Append(new W.TableCellProperties(new W.TableCellWidth
        {
            Width = "3400",
            Type = W.TableWidthUnitValues.Dxa
        }));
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
            ministryCell.Append(CreatePictureParagraph(relationshipId, 48, 38));
        }
        catch (Exception exception) when (exception is InvalidDataException or FormatException or IOException)
        {
            // The Word export remains usable if an image codec is unavailable.
        }

        if (exam.Letterhead.ShowBismillah)
            ministryCell.Append(CreateParagraph("بسمه تعالی", exam.Page.PersianFontFamily, exam.Page.BodyFontSizePt, true, W.JustificationValues.Center));
        foreach (var line in new[] { exam.Letterhead.ProvinceOffice, exam.Letterhead.DistrictOffice, exam.Letterhead.SchoolName })
        {
            if (!string.IsNullOrWhiteSpace(line))
                ministryCell.Append(CreateParagraph(line, exam.Page.PersianFontFamily, exam.Page.BodyFontSizePt, true, W.JustificationValues.Center));
        }
        if (!ministryCell.Elements<W.Paragraph>().Any())
            ministryCell.Append(new W.Paragraph());
        row.Append(ministryCell);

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
        row.Append(examCell);

        table.Append(row);
        body.Append(table);
    }

    private static void AddAnswerKey(W.Body body, ExamDocument exam)
    {
        body.Append(CreateParagraph("پاسخ‌نامه آزمون", exam.Page.PersianFontFamily, 16, true,
            W.JustificationValues.Center, pageBreakBefore: true));

        var table = CreateTable([700, 8700, 900]);
        AddTableRow(table, ["ردیف", "پاسخ صحیح", "بارم"], exam.Page.PersianFontFamily, true, true);
        foreach (var answer in exam.AnswerKey.OrderBy(item => item.QuestionNumber))
        {
            AddTableRow(table,
                [
                    PersianDigits.ToPersian(answer.QuestionNumber.ToString()),
                    answer.Answer,
                    PersianDigits.FormatMark(answer.Marks)
                ],
                exam.Page.PersianFontFamily, false, false);
        }
        AddTableRow(table, ["", "جمع نمرات", PersianDigits.FormatMark(exam.TotalMarks)],
            exam.Page.PersianFontFamily, true, true);
        body.Append(table);
    }

    private static W.Table CreateTable(uint[] columnWidths)
    {
        var table = new W.Table();
        table.AppendChild(new W.TableProperties(
            new W.TableWidth { Width = "5000", Type = W.TableWidthUnitValues.Pct },
            new W.BiDiVisual(),
            new W.TableBorders(
                new W.TopBorder { Val = W.BorderValues.Single, Size = 4U },
                new W.BottomBorder { Val = W.BorderValues.Single, Size = 4U },
                new W.LeftBorder { Val = W.BorderValues.Single, Size = 4U },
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
            },
            new W.RightToLeftText(),
            new W.FontSize { Val = HalfPoints(size) },
            new W.FontSizeComplexScript { Val = HalfPoints(size) });
        if (bold)
            runProperties.Append(new W.Bold(), new W.BoldComplexScript());

        var paragraphProperties = new W.ParagraphProperties(
            new W.BiDi(),
            new W.Justification { Val = alignment });
        if (pageBreakBefore)
            paragraphProperties.Append(new W.PageBreakBefore());

        var paragraph = new W.Paragraph(paragraphProperties);
        var lines = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (var line in lines)
        {
            var run = new W.Run(runProperties.CloneNode(true),
                new W.Text(line) { Space = SpaceProcessingModeValues.Preserve });
            paragraph.Append(run);
            if (!ReferenceEquals(line, lines[^1]))
                paragraph.Append(new W.Run(new W.Break()));
        }
        if (lines.Length == 0)
            paragraph.Append(new W.Run(new W.Text(string.Empty)));
        return paragraph;
    }

    private static W.Paragraph CreatePictureParagraph(string relationshipId, double width, double height)
    {
        var cx = (long)(width * EmusPerPixel);
        var cy = (long)(height * EmusPerPixel);
        var inline = new DW.Inline(
            new DW.Extent { Cx = cx, Cy = cy },
            new DW.EffectExtent { LeftEdge = 0L, TopEdge = 0L, RightEdge = 0L, BottomEdge = 0L },
            new DW.DocProperties { Id = 1U, Name = "Ministry crest" },
            new DW.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
            new A.Graphic(
                new A.GraphicData(
                    new PIC.Picture(
                        new PIC.NonVisualPictureProperties(
                            new PIC.NonVisualDrawingProperties { Id = 0U, Name = "ministry-crest.png" },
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
