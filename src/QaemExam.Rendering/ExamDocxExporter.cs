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

        var questionsTable = CreateTable([700, 8700, 900], exam.Appearance);
        AddTableRow(questionsTable, ["ردیف", "سؤالات", "بارم"], exam.Page.PersianFontFamily,
            true, true, exam.Appearance, ParseAppearanceHeaderTextColor(exam.Appearance));
        uint richDrawingId = 1000;
        uint richPictureId = 1000;
        var questionOrdinal = 0;
        foreach (var section in exam.Sections)
        {
            var sectionRow = new W.TableRow();
            var sectionCell = new W.TableCell();
            sectionCell.Append(new W.TableCellProperties(
                new W.GridSpan { Val = 3 },
                new W.Shading { Fill = ParseAppearanceSectionFillColor(exam.Appearance) }));
            sectionCell.Append(CreateParagraph(section.Title, exam.Page.PersianFontFamily,
                exam.Page.BodyFontSizePt, true, W.JustificationValues.Center,
                color: ParseAppearanceSectionTextColor(exam.Appearance)));
            sectionRow.Append(sectionCell);
            questionsTable.Append(sectionRow);

            foreach (var question in section.Questions)
            {
                var row = new W.TableRow();
                var questionFill = questionOrdinal++ % 2 == 0
                    ? ParseAppearanceQuestionFillColor(exam.Appearance)
                    : ParseAppearanceAlternateQuestionFillColor(exam.Appearance);
                var numberCell = CreateTextCell(PersianDigits.ToPersian(question.Number.ToString()),
                    exam.Page.PersianFontFamily, exam.Page.BodyFontSizePt, false, W.JustificationValues.Center);
                SetCellFill(numberCell, questionFill);
                row.Append(numberCell);

                var bodyCell = new W.TableCell();
                bodyCell.Append(new W.TableCellProperties(
                    new W.TableCellWidth
                    {
                        Width = "8700",
                        Type = W.TableWidthUnitValues.Dxa
                    },
                    new W.Shading { Fill = questionFill }));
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
                if (!question.RichContentIncludesStructuredContent)
                    AddStructuredSubQuestions(bodyCell, question, exam.Page.PersianFontFamily,
                        exam.Page.QuestionFontSizePt, exam.Appearance);
                if (question.ImageOptions.Any(option => !string.IsNullOrWhiteSpace(option.ImageBase64)))
                    AddImageOptionGrid(bodyCell, mainPart, question.ImageOptions,
                        exam.Page.PersianFontFamily, exam.Page.QuestionFontSizePt, exam.Appearance);
                row.Append(bodyCell);

                var markCell = CreateTextCell(PersianDigits.FormatMark(question.Marks),
                    exam.Page.PersianFontFamily, exam.Page.BodyFontSizePt, false, W.JustificationValues.Center);
                SetCellFill(markCell, questionFill);
                row.Append(markCell);
                questionsTable.Append(row);
            }
        }

        AddTableRow(questionsTable, ["", "جمع نمرات", PersianDigits.FormatMark(MarkCalculator.SumAssignedMarks(exam))],
            exam.Page.PersianFontFamily, true, true, exam.Appearance,
            ParseAppearanceHeaderTextColor(exam.Appearance));
        body.Append(questionsTable);

        var signatures = CreateTable([2550, 2550, 2550, 2550], exam.Appearance);
        AddTableRow(signatures, ["نمره به عدد", "نمره به حروف", "تاریخ", "امضای مصحح"],
            exam.Page.PersianFontFamily, true, true, exam.Appearance);
        AddTableRow(signatures, [" ", " ", " ", " "], exam.Page.PersianFontFamily, false, false, exam.Appearance);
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
        var preset = exam.Letterhead.LayoutPreset ?? "Balanced";
        var isCompact = string.Equals(preset, "Compact", StringComparison.OrdinalIgnoreCase);
        var isMinimal = string.Equals(preset, "Minimal", StringComparison.OrdinalIgnoreCase);
        var scale = isCompact ? 0.72 : isMinimal ? 0.58 : 1.0;
        var border = isMinimal ? W.BorderValues.Nil : ParseAppearanceBorderStyle(exam.Appearance);
        var borderSize = isMinimal ? 0U : ParseAppearanceBorderSize(exam.Appearance);
        var borderColor = ParseAppearanceBorderColor(exam.Appearance);
        var letterheadFill = ParseAppearanceLetterheadFillColor(exam.Appearance);

        W.TableCell CreateInfoCell(IEnumerable<string> lines, W.JustificationValues alignment, bool bold = false)
        {
            var cell = new W.TableCell();
            cell.Append(new W.TableCellProperties(
                new W.TableCellWidth { Width = "3600", Type = W.TableWidthUnitValues.Dxa },
                new W.TableCellBorders(
                    new W.TopBorder { Val = W.BorderValues.Nil },
                    new W.LeftBorder { Val = W.BorderValues.Nil },
                    new W.BottomBorder { Val = W.BorderValues.Nil },
                    new W.RightBorder { Val = W.BorderValues.Nil }),
                new W.TableCellMargin(
                    new W.TopMargin { Width = isCompact ? "50" : "90", Type = W.TableWidthUnitValues.Dxa },
                    new W.BottomMargin { Width = isCompact ? "50" : "90", Type = W.TableWidthUnitValues.Dxa },
                    new W.LeftMargin { Width = "90", Type = W.TableWidthUnitValues.Dxa },
                    new W.RightMargin { Width = "90", Type = W.TableWidthUnitValues.Dxa }),
                new W.TableCellVerticalAlignment { Val = W.TableVerticalAlignmentValues.Center }));
            foreach (var line in lines.Where(value => !string.IsNullOrWhiteSpace(value)))
                cell.Append(CreateParagraph(line.Trim(), exam.Page.PersianFontFamily,
                    exam.Page.BodyFontSizePt, bold, alignment));
            if (!cell.Elements<W.Paragraph>().Any())
                cell.Append(new W.Paragraph());
            return cell;
        }

        var studentLines = new[]
        {
            exam.Letterhead.StudentNameLabel,
            exam.Letterhead.ClassLabel,
            exam.Letterhead.TeacherLabel,
            exam.Letterhead.StudentClassNumberLabel,
            exam.Letterhead.StudentSeatNumberLabel,
            exam.Letterhead.StudentIdNumberLabel
        };
        var schoolLines = new[]
        {
            exam.Letterhead.ShowBismillah ? "بسمه تعالی" : null,
            exam.Letterhead.ProvinceOffice,
            exam.Letterhead.DistrictOffice,
            exam.Letterhead.SchoolName
        };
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

        // The only visible frame is the outside border. All three information
        // groups sit in a borderless inner table, avoiding the old cell-by-cell look.
        var outer = CreateTable([10000], exam.Appearance);
        var outerProperties = outer.GetFirstChild<W.TableProperties>();
        var outerBorders = outerProperties?.GetFirstChild<W.TableBorders>();
        if (outerBorders is not null)
        {
            outerBorders.TopBorder = new W.TopBorder { Val = border, Size = borderSize, Color = borderColor };
            outerBorders.LeftBorder = new W.LeftBorder { Val = border, Size = borderSize, Color = borderColor };
            outerBorders.BottomBorder = new W.BottomBorder { Val = border, Size = borderSize, Color = borderColor };
            outerBorders.RightBorder = new W.RightBorder { Val = border, Size = borderSize, Color = borderColor };
            outerBorders.InsideHorizontalBorder = new W.InsideHorizontalBorder { Val = W.BorderValues.Nil };
            outerBorders.InsideVerticalBorder = new W.InsideVerticalBorder { Val = W.BorderValues.Nil };
        }

        var frameCell = new W.TableCell();
        frameCell.Append(new W.TableCellProperties(
            new W.TableCellWidth { Width = "10000", Type = W.TableWidthUnitValues.Dxa },
            new W.TableCellBorders(
                new W.TopBorder { Val = border, Size = borderSize, Color = borderColor },
                new W.LeftBorder { Val = border, Size = borderSize, Color = borderColor },
                new W.BottomBorder { Val = border, Size = borderSize, Color = borderColor },
                new W.RightBorder { Val = border, Size = borderSize, Color = borderColor }),
            new W.Shading { Fill = letterheadFill },
            new W.TableCellMargin(
                new W.TopMargin { Width = isCompact ? "60" : isMinimal ? "20" : "110", Type = W.TableWidthUnitValues.Dxa },
                new W.BottomMargin { Width = isCompact ? "60" : isMinimal ? "20" : "110", Type = W.TableWidthUnitValues.Dxa },
                new W.LeftMargin { Width = isCompact ? "80" : "120", Type = W.TableWidthUnitValues.Dxa },
                new W.RightMargin { Width = isCompact ? "80" : "120", Type = W.TableWidthUnitValues.Dxa })));

        var inner = CreateTable([3600, 2800, 3600], exam.Appearance);
        var innerProperties = inner.GetFirstChild<W.TableProperties>();
        var innerBorders = innerProperties?.GetFirstChild<W.TableBorders>();
        if (innerBorders is not null)
        {
            innerBorders.TopBorder = new W.TopBorder { Val = W.BorderValues.Nil };
            innerBorders.LeftBorder = new W.LeftBorder { Val = W.BorderValues.Nil };
            innerBorders.BottomBorder = new W.BottomBorder { Val = W.BorderValues.Nil };
            innerBorders.RightBorder = new W.RightBorder { Val = W.BorderValues.Nil };
            innerBorders.InsideHorizontalBorder = new W.InsideHorizontalBorder { Val = W.BorderValues.Nil };
            innerBorders.InsideVerticalBorder = new W.InsideVerticalBorder { Val = W.BorderValues.Nil };
        }

        var row = new W.TableRow();
        row.Append(CreateInfoCell(studentLines,
            ParseAlignment(exam.Letterhead.StudentColumnAlignment)));

        var schoolCell = new W.TableCell();
        schoolCell.Append(new W.TableCellProperties(
            new W.TableCellWidth { Width = "2800", Type = W.TableWidthUnitValues.Dxa },
            new W.TableCellBorders(
                new W.TopBorder { Val = W.BorderValues.Nil },
                new W.LeftBorder { Val = W.BorderValues.Nil },
                new W.BottomBorder { Val = W.BorderValues.Nil },
                new W.RightBorder { Val = W.BorderValues.Nil }),
            new W.TableCellVerticalAlignment { Val = W.TableVerticalAlignmentValues.Center },
            new W.TableCellMargin(
                new W.TopMargin { Width = isCompact ? "30" : "60", Type = W.TableWidthUnitValues.Dxa },
                new W.BottomMargin { Width = isCompact ? "30" : "60", Type = W.TableWidthUnitValues.Dxa },
                new W.LeftMargin { Width = "30", Type = W.TableWidthUnitValues.Dxa },
                new W.RightMargin { Width = "30", Type = W.TableWidthUnitValues.Dxa })));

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
            var logoHeight = Math.Clamp(exam.Appearance.MinistryLogoHeight * scale, 36, 180);
            var logoWidth = Math.Clamp(exam.Appearance.MinistryLogoWidth * scale, 44, 220);
            var pictureParagraph = CreatePictureParagraph(relationshipId,
                (int)logoWidth, (int)logoHeight, 1U, 0U);
            var pictureProperties = pictureParagraph.GetFirstChild<W.ParagraphProperties>();
            if (pictureProperties is null)
            {
                pictureProperties = new W.ParagraphProperties();
                pictureParagraph.PrependChild(pictureProperties);
            }
            pictureProperties.Justification = new W.Justification { Val = W.JustificationValues.Center };
            schoolCell.Append(pictureParagraph);
        }
        catch (Exception exception) when (exception is InvalidDataException or FormatException or IOException)
        {
            throw new InvalidOperationException("The Ministry crest could not be embedded in the Word document.", exception);
        }

        foreach (var line in schoolLines.Where(value => !string.IsNullOrWhiteSpace(value)))
            schoolCell.Append(CreateParagraph(line!.Trim(), exam.Page.PersianFontFamily,
                exam.Page.BodyFontSizePt, true, W.JustificationValues.Center));
        if (!schoolCell.Elements<W.Paragraph>().Any())
            schoolCell.Append(new W.Paragraph());
        row.Append(schoolCell);

        row.Append(CreateInfoCell(examLines, ParseAlignment(exam.Letterhead.ExamColumnAlignment)));
        inner.Append(row);
        frameCell.Append(inner);
        outer.Append(new W.TableRow(frameCell));
        body.Append(outer);
    }

    private static void AddStructuredSubQuestions(
        W.TableCell parentCell,
        QuestionItem question,
        string font,
        double fontSize,
        ExamAppearanceSettings appearance)
    {
        if (question.SubQuestions is null || question.SubQuestions.Count == 0)
            return;

        if (question.Kind == QuestionKind.MultipleChoice)
        {
            var optionLabels = new[] { "۱", "۲", "۳", "۴" };
            foreach (var sub in question.SubQuestions)
            {
                parentCell.Append(CreateParagraph(sub.Label + ") " + sub.Prompt, font,
                    fontSize, true, W.JustificationValues.Right,
                    color: ParseAppearanceSectionTextColor(appearance)));
                var options = (sub.Options ?? []).Take(4)
                    .Select((text, index) => (text, index)).ToList();
                var columns = question.MultipleChoiceLayout switch
                {
                    "OnePerLine" => 1,
                    "FourInRow" => 4,
                    _ => 2
                };
                for (var start = 0; start < options.Count; start += columns)
                {
                    var rowOptions = options.Skip(start).Take(columns).Select(option =>
                    {
                        var marker = question.AllowMultipleAnswers ? "☐ " : "◯ ";
                        return marker + optionLabels[option.index] + ". " + option.text;
                    });
                    parentCell.Append(CreateParagraph(string.Join("        ", rowOptions),
                        font, fontSize, false, W.JustificationValues.Right));
                }
            }
            return;
        }

        if (question.Kind == QuestionKind.TrueFalse)
        {
            foreach (var sub in question.SubQuestions)
                parentCell.Append(CreateParagraph(
                    sub.Label + ") " + sub.Prompt + "     □ درست     □ نادرست",
                    font, fontSize, false, W.JustificationValues.Right));
            return;
        }

        if (question.Kind == QuestionKind.Matching)
        {
            var table = CreateTable([4350, 4350], appearance);
            AddTableRow(table, ["ستون اول — عبارت‌ها", "ستون دوم — گزینه‌ها"],
                font, true, true, appearance, ParseAppearanceHeaderTextColor(appearance));
            var rows = Math.Max(question.SubQuestions.Count, question.MatchingRightItems?.Count ?? 0);
            for (var index = 0; index < rows; index++)
            {
                var left = index < question.SubQuestions.Count ? question.SubQuestions[index] : null;
                var right = index < question.MatchingRightItems.Count ? question.MatchingRightItems[index] : string.Empty;
                var blank = question.MatchingAnswerMode == "letter"
                    ? "   (........)"
                    : "   ─────────────────";
                var leftCell = CreateTextCell(left is null ? string.Empty : left.Label + ") " + left.Prompt + blank,
                    font, fontSize, false, W.JustificationValues.Right);
                var rightCell = CreateTextCell(
                    PersianDigits.ToPersian((index + 1).ToString()) + ". " + right,
                    font, fontSize, false, W.JustificationValues.Right);
                SetCellFill(leftCell, ParseAppearanceAlternateQuestionFillColor(appearance));
                table.Append(new W.TableRow(leftCell, rightCell));
            }
            parentCell.Append(table);
        }
    }

    private static void SetCellFill(W.TableCell cell, string fill)
    {
        var properties = cell.GetFirstChild<W.TableCellProperties>();
        if (properties is null)
        {
            properties = new W.TableCellProperties();
            cell.PrependChild(properties);
        }
        properties.Append(new W.Shading { Fill = fill });
    }

    private static void AddImageOptionGrid(
        W.TableCell parentCell,
        MainDocumentPart mainPart,
        IReadOnlyList<QuestionImageOption> options,
        string font,
        double fontSize,
        ExamAppearanceSettings? appearance = null)
    {
        var visibleOptions = options.Take(4).ToArray();
        var table = CreateTable([4350, 4350], appearance);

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

        var table = CreateTable([3000, 3000, 3000], exam.Appearance);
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

    private static W.BorderValues ParseAppearanceBorderStyle(ExamAppearanceSettings? appearance) =>
        (appearance?.TableBorderStyle ?? "single").ToLowerInvariant() switch
        {
            "double" => W.BorderValues.Double,
            "triple" => W.BorderValues.Triple,
            "none" => W.BorderValues.Nil,
            _ => W.BorderValues.Single
        };

    private static uint ParseAppearanceBorderSize(ExamAppearanceSettings? appearance)
    {
        var value = Math.Clamp(appearance?.TableBorderThickness ?? 0.8, 0.25, 4.0);
        return (uint)Math.Clamp(Math.Round(value * 8d), 1d, 32d);
    }

    private static string ParseAppearanceBorderColor(ExamAppearanceSettings? appearance)
    {
        var value = (appearance?.TableBorderColor ?? "#CBD5E1").Trim().TrimStart('#');
        return value.Length == 6 && value.All(Uri.IsHexDigit) ? value.ToUpperInvariant() : "CBD5E1";
    }

    private static string NormalizeAppearanceColor(string? value, string fallback)
    {
        var color = (value ?? fallback).Trim().TrimStart('#');
        return color.Length == 6 && color.All(Uri.IsHexDigit) ? color.ToUpperInvariant() : fallback.TrimStart('#').ToUpperInvariant();
    }

    private static string ParseAppearanceHeaderTextColor(ExamAppearanceSettings? appearance) =>
        NormalizeAppearanceColor(appearance?.HeaderTextColor, "#263B50");

    private static string ParseAppearanceSectionTextColor(ExamAppearanceSettings? appearance) =>
        NormalizeAppearanceColor(appearance?.SectionTextColor, "#0F4C81");

    private static string ParseAppearanceLetterheadFillColor(ExamAppearanceSettings? appearance) =>
        NormalizeAppearanceColor(appearance?.LetterheadFillColor, "#FFFFFF");

    private static string ParseAppearanceQuestionFillColor(ExamAppearanceSettings? appearance) =>
        NormalizeAppearanceColor(appearance?.QuestionFillColor, "#FFFFFF");

    private static string ParseAppearanceAlternateQuestionFillColor(ExamAppearanceSettings? appearance) =>
        NormalizeAppearanceColor(appearance?.AlternateQuestionFillColor, "#FAFCFE");

    private static string ParseAppearanceFillColor(ExamAppearanceSettings? appearance)
    {
        var value = (appearance?.HeaderFillColor ?? "#EEF2F6").Trim().TrimStart('#');
        return value.Length == 6 && value.All(Uri.IsHexDigit) ? value.ToUpperInvariant() : "EEF2F6";
    }

    private static string ParseAppearanceSectionFillColor(ExamAppearanceSettings? appearance)
    {
        var value = (appearance?.SectionFillColor ?? "#F8FAFC").Trim().TrimStart('#');
        return value.Length == 6 && value.All(Uri.IsHexDigit) ? value.ToUpperInvariant() : "F8FAFC";
    }

    private static W.Table CreateTable(uint[] columnWidths, ExamAppearanceSettings? appearance = null)
    {
        var table = new W.Table();
        var border = ParseAppearanceBorderStyle(appearance);
        var size = ParseAppearanceBorderSize(appearance);
        var color = ParseAppearanceBorderColor(appearance);
        table.AppendChild(new W.TableProperties(
            new W.BiDiVisual(),
            new W.TableWidth { Width = "5000", Type = W.TableWidthUnitValues.Pct },
            new W.TableBorders(
                new W.TopBorder { Val = border, Size = size, Color = color },
                new W.LeftBorder { Val = border, Size = size, Color = color },
                new W.BottomBorder { Val = border, Size = size, Color = color },
                new W.RightBorder { Val = border, Size = size, Color = color },
                new W.InsideHorizontalBorder { Val = border, Size = size, Color = color },
                new W.InsideVerticalBorder { Val = border, Size = size, Color = color })));

        var grid = new W.TableGrid();
        foreach (var width in columnWidths)
            grid.Append(new W.GridColumn { Width = width.ToString(CultureInfo.InvariantCulture) });
        table.Append(grid);
        return table;
    }

    private static void AddTableRow(W.Table table, IReadOnlyList<string> values, string font,
        bool bold, bool header, ExamAppearanceSettings? appearance = null, string? textColor = null)
    {
        var row = new W.TableRow();
        foreach (var value in values)
        {
            var cell = CreateTextCell(value, font, 11, bold || header,
                W.JustificationValues.Center, header ? textColor : null);
            if (header)
                cell.GetFirstChild<W.TableCellProperties>()?.Append(new W.Shading
                {
                    Fill = ParseAppearanceFillColor(appearance)
                });
            row.Append(cell);
        }
        table.Append(row);
    }

    private static W.TableCell CreateTextCell(string text, string font, double size, bool bold,
        W.JustificationValues alignment, string? textColor = null)
    {
        var cell = new W.TableCell();
        cell.Append(new W.TableCellProperties(new W.TableCellVerticalAlignment
        {
            Val = W.TableVerticalAlignmentValues.Center
        }));
        cell.Append(CreateParagraph(text, font, size, bold, alignment, color: textColor));
        return cell;
    }

    private static W.Paragraph CreateParagraph(string? text, string font, double size, bool bold,
        W.JustificationValues alignment, bool pageBreakBefore = false, string? color = null)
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
        if (!string.IsNullOrWhiteSpace(color))
            runProperties.Append(new W.Color { Val = NormalizeAppearanceColor(color, "#000000") });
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
