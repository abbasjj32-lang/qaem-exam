using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using QaemExam.Domain.Models;
using QaemExam.Domain.Services;

namespace QaemExam.Rendering;

public sealed class ExamDocumentBuilder
{
    private static readonly Brush Border = new SolidColorBrush(Color.FromRgb(50, 50, 50));
    private static readonly Brush Grey = new SolidColorBrush(Color.FromRgb(225, 225, 225));

    public FlowDocument BuildExamDocument(ExamDocument exam)
    {
        ArgumentNullException.ThrowIfNull(exam);
        var document = CreateDocument(exam);

        // One calm, frameless inner composition inside a single configurable outer frame.
        var preset = exam.Letterhead.LayoutPreset ?? "Balanced";
        var isCompact = string.Equals(preset, "Compact", StringComparison.OrdinalIgnoreCase);
        var isMinimal = string.Equals(preset, "Minimal", StringComparison.OrdinalIgnoreCase);
        var pageContentWidth = (exam.Page.WidthMm - exam.Page.LeftMarginMm - exam.Page.RightMarginMm)
            * 96d / 25.4d;
        var logoScale = isCompact ? 0.72 : isMinimal ? 0.58 : 1.0;
        var frameWidth = isMinimal ? 0 : PreviewBorderWidth(exam.Appearance) * 0.8;
        var frame = new Table
        {
            FlowDirection = FlowDirection.RightToLeft,
            CellSpacing = 0,
            Margin = new Thickness(0, 0, 0, isCompact ? 3 : 7)
        };
        frame.Columns.Add(new TableColumn { Width = new GridLength(pageContentWidth) });
        var frameGroup = new TableRowGroup();
        var frameRow = new TableRow();
        var frameCell = new TableCell
        {
            FlowDirection = FlowDirection.RightToLeft,
            BorderBrush = ThemeBrush(exam.Appearance.TableBorderColor),
            BorderThickness = new Thickness(frameWidth),
            Padding = new Thickness(isCompact ? 6 : isMinimal ? 2 : 10),
            Background = isMinimal ? Brushes.Transparent : ThemeBrush(exam.Appearance.LetterheadFillColor)
        };

        TableCell CreateLetterheadInfoCell(
            IEnumerable<string> lines,
            TextAlignment alignment,
            bool bold = false,
            double? fontSize = null)
        {
            var cell = new TableCell
            {
                FlowDirection = FlowDirection.RightToLeft,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(isCompact ? 3 : 6),
                Background = Brushes.Transparent,
                TextAlignment = alignment
            };
            foreach (var line in lines.Where(value => !string.IsNullOrWhiteSpace(value)))
            {
                cell.Blocks.Add(new Paragraph(new Run(line.Trim()))
                {
                    FlowDirection = FlowDirection.RightToLeft,
                    TextAlignment = alignment,
                    FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                    FontSize = fontSize ?? exam.Page.BodyFontSizePt * 96d / 72d,
                    Margin = new Thickness(0, isCompact ? 1 : 2, 0, isCompact ? 1 : 2)
                });
            }
            if (cell.Blocks.Count == 0)
                cell.Blocks.Add(new Paragraph());
            return cell;
        }

        var studentLines = new List<string>
        {
            exam.Letterhead.StudentNameLabel,
            exam.Letterhead.ClassLabel,
            exam.Letterhead.TeacherLabel,
            exam.Letterhead.StudentClassNumberLabel,
            exam.Letterhead.StudentSeatNumberLabel,
            exam.Letterhead.StudentIdNumberLabel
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
        var formattedDate = PersianExamDate.Format(exam.Letterhead);
        if (!string.IsNullOrWhiteSpace(formattedDate))
            examLines.Add($"تاریخ: {formattedDate}");

        var inner = new Table
        {
            FlowDirection = FlowDirection.RightToLeft,
            CellSpacing = 0,
            Margin = new Thickness(0)
        };
        inner.Columns.Add(new TableColumn { Width = new GridLength(pageContentWidth * 0.36) });
        inner.Columns.Add(new TableColumn { Width = new GridLength(pageContentWidth * 0.28) });
        inner.Columns.Add(new TableColumn { Width = new GridLength(pageContentWidth * 0.36) });

        var innerRow = new TableRow();
        innerRow.Cells.Add(CreateLetterheadInfoCell(
            studentLines, ParseAlignment(exam.Letterhead.StudentColumnAlignment)));
        var centerLines = new[]
        {
            exam.Letterhead.ShowBismillah ? "بسمه تعالی" : null,
            exam.Letterhead.ProvinceOffice,
            exam.Letterhead.DistrictOffice,
            exam.Letterhead.SchoolName
        };
        var centerCell = CreateLetterheadInfoCell(
            centerLines, TextAlignment.Center, bold: true,
            fontSize: exam.Page.BodyFontSizePt * 96d / 72d);
        var logo = new Image
        {
            Source = MinistryLogoImage.Get(),
            Width = Math.Clamp(exam.Appearance.MinistryLogoWidth * logoScale, 44, 220),
            Height = Math.Clamp(exam.Appearance.MinistryLogoHeight * logoScale, 36, 180),
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        centerCell.Blocks.InsertBefore(centerCell.Blocks.FirstBlock,
            new BlockUIContainer(logo)
            {
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, isCompact ? 1 : 3)
            });
        innerRow.Cells.Add(centerCell);
        innerRow.Cells.Add(CreateLetterheadInfoCell(
            examLines, ParseAlignment(exam.Letterhead.ExamColumnAlignment)));
        inner.RowGroups.Add(new TableRowGroup());
        inner.RowGroups[0].Rows.Add(innerRow);
        frameCell.Blocks.Add(inner);
        frameRow.Cells.Add(frameCell);
        frameGroup.Rows.Add(frameRow);
        frame.RowGroups.Add(frameGroup);
        document.Blocks.Add(frame);

        document.Blocks.Add(new Paragraph(new Run("برگه آزمون"))
        {
            TextAlignment = TextAlignment.Center,
            FlowDirection = FlowDirection.RightToLeft,
            FontSize = 10,
            Margin = new Thickness(0, 2, 0, 4)
        });

        var questionsTable = CreateTable([11, 160, 9], exam.Appearance);
        AddRow(questionsTable, "ردیف", "سؤالات", "بارم",
            ThemeBrush(exam.Appearance.HeaderFillColor), true, exam.Appearance,
            ThemeBrush(exam.Appearance.HeaderTextColor));

        var questionOrdinal = 0;
        foreach (var section in exam.Sections)
        {
            var sectionRow = new TableRow();
            var sectionCell = CreateCell(section.Title, TextAlignment.Center,
                ThemeBrush(exam.Appearance.SectionFillColor), true, exam.Appearance,
                ThemeBrush(exam.Appearance.SectionTextColor));
            sectionCell.ColumnSpan = 3;
            sectionRow.Cells.Add(sectionCell);
            questionsTable.RowGroups[0].Rows.Add(sectionRow);

            foreach (var question in section.Questions)
            {
                var row = new TableRow();
                var questionFill = ThemeBrush(questionOrdinal++ % 2 == 0
                    ? exam.Appearance.QuestionFillColor
                    : exam.Appearance.AlternateQuestionFillColor);
                row.Cells.Add(CreateCell(PersianDigits.ToPersian(question.Number.ToString()),
                    TextAlignment.Center, questionFill, appearance: exam.Appearance));

                var body = CreateCell(string.Empty, TextAlignment.Right, questionFill, appearance: exam.Appearance);
                AddQuestionContent(body, question, exam.Page.QuestionFontSizePt, exam.Appearance);
                row.Cells.Add(body);
                row.Cells.Add(CreateCell(PersianDigits.FormatMark(question.Marks),
                    TextAlignment.Center, questionFill, appearance: exam.Appearance));
                questionsTable.RowGroups[0].Rows.Add(row);
            }
        }

        var totalRow = new TableRow();
        var totalLabel = CreateCell("جمع نمرات", TextAlignment.Center,
            ThemeBrush(exam.Appearance.HeaderFillColor), true, exam.Appearance,
            ThemeBrush(exam.Appearance.HeaderTextColor));
        totalLabel.ColumnSpan = 2;
        totalRow.Cells.Add(totalLabel);
        totalRow.Cells.Add(CreateCell(PersianDigits.FormatMark(MarkCalculator.SumAssignedMarks(exam)),
            TextAlignment.Center, ThemeBrush(exam.Appearance.HeaderFillColor), true, exam.Appearance,
            ThemeBrush(exam.Appearance.HeaderTextColor)));
        questionsTable.RowGroups[0].Rows.Add(totalRow);
        document.Blocks.Add(questionsTable);

        var signatureTable = CreateTable([45, 45, 45, 45], exam.Appearance);
        var signatureHeader = new TableRow();
        foreach (var label in new[] { "نمره به عدد", "نمره به حروف", "تاریخ", "امضای مصحح" })
            signatureHeader.Cells.Add(CreateCell(label, TextAlignment.Center,
                ThemeBrush(exam.Appearance.HeaderFillColor), true, exam.Appearance,
                ThemeBrush(exam.Appearance.HeaderTextColor)));
        signatureTable.RowGroups[0].Rows.Add(signatureHeader);

        var signatureBlank = new TableRow();
        for (var index = 0; index < 4; index++)
            signatureBlank.Cells.Add(CreateCell(" ", TextAlignment.Center, appearance: exam.Appearance));
        signatureTable.RowGroups[0].Rows.Add(signatureBlank);
        document.Blocks.Add(signatureTable);

        document.Blocks.Add(new Paragraph(new Run("موفق و سربلند باشید ...."))
        {
            TextAlignment = TextAlignment.Center,
            FlowDirection = FlowDirection.RightToLeft,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 4, 0, 0)
        });

        return document;
    }

    public FlowDocument BuildAnswerKeyDocument(ExamDocument exam)
    {
        ArgumentNullException.ThrowIfNull(exam);
        var document = CreateDocument(exam);
        var answers = exam.AnswerKey
            .Where(item => !string.IsNullOrWhiteSpace(item.Answer))
            .OrderBy(item => item.QuestionNumber)
            .ToList();

        if (answers.Count == 0)
            return document;

        document.Blocks.Add(new Paragraph(new Run("کلید پاسخ"))
        {
            TextAlignment = TextAlignment.Center,
            FlowDirection = FlowDirection.RightToLeft,
            FontWeight = FontWeights.Bold,
            FontSize = 14,
            Margin = new Thickness(0, 0, 0, 2)
        });
        if (!string.IsNullOrWhiteSpace(exam.Title))
        {
            document.Blocks.Add(new Paragraph(new Run($"آزمون: {exam.Title}"))
            {
                TextAlignment = TextAlignment.Center,
                FlowDirection = FlowDirection.RightToLeft,
                FontSize = 8,
                Margin = new Thickness(0, 0, 0, 5)
            });
        }

        var rows = (int)Math.Ceiling(answers.Count / 3d);
        var pageHeightPoints = (exam.Page.HeightMm - exam.Page.TopMarginMm - exam.Page.BottomMarginMm) * 72d / 25.4d;
        var availablePoints = Math.Max(120d, pageHeightPoints - 42d);
        var keyFontPt = Math.Clamp(availablePoints / Math.Max(1d, rows * 1.55d), 5.5d, 10d);
        var contentWidthMm = exam.Page.WidthMm - exam.Page.LeftMarginMm - exam.Page.RightMarginMm;
        var columnWidthMm = contentWidthMm / 3d;
        var table = CreateTable([columnWidthMm, columnWidthMm, columnWidthMm], exam.Appearance);

        for (var rowIndex = 0; rowIndex < rows; rowIndex++)
        {
            var row = new TableRow();
            for (var columnIndex = 0; columnIndex < 3; columnIndex++)
            {
                var index = rowIndex * 3 + columnIndex;
                var cell = new TableCell
                {
                    FlowDirection = FlowDirection.RightToLeft,
                    BorderBrush = ThemeBrush(exam.Appearance.TableBorderColor),
                    BorderThickness = new Thickness(PreviewBorderWidth(exam.Appearance)),
                    Padding = new Thickness(1, 0, 1, 0),
                    Background = Brushes.White,
                    TextAlignment = TextAlignment.Right
                };

                var text = index < answers.Count
                    ? $"{PersianDigits.ToPersian(answers[index].QuestionNumber.ToString())}- {answers[index].Answer.Trim()}"
                    : string.Empty;
                var paragraph = new Paragraph(new Run(text))
                {
                    FlowDirection = FlowDirection.RightToLeft,
                    TextAlignment = TextAlignment.Right,
                    FontSize = keyFontPt * 96d / 72d,
                    Margin = new Thickness(0),
                    LineHeight = keyFontPt * 96d / 72d * 1.08d
                };
                cell.Blocks.Add(paragraph);
                row.Cells.Add(cell);
            }
            table.RowGroups[0].Rows.Add(row);
        }

        document.Blocks.Add(table);
        return document;
    }

    public FlowDocument BuildExamWithAnswerKeyDocument(ExamDocument exam)
    {
        ArgumentNullException.ThrowIfNull(exam);
        var document = BuildExamDocument(exam);
        var answerKey = BuildAnswerKeyDocument(exam);

        var firstBlock = true;
        foreach (var block in answerKey.Blocks.ToList())
        {
            answerKey.Blocks.Remove(block);
            if (firstBlock && block is Paragraph heading)
                heading.BreakPageBefore = true;
            document.Blocks.Add(block);
            firstBlock = false;
        }

        return document;
    }

    private static void AddQuestionContent(
        TableCell cell,
        QuestionItem question,
        double fontSizePt,
        ExamAppearanceSettings appearance)
    {
        var richContentLoaded = false;
        if (!string.IsNullOrWhiteSpace(question.RichContentPackageBase64))
        {
            try
            {
                var bytes = Convert.FromBase64String(question.RichContentPackageBase64);
                using var stream = new MemoryStream(bytes);
                var richDocument = new FlowDocument
                {
                    FlowDirection = FlowDirection.RightToLeft,
                    Language = XmlLanguage.GetLanguage("fa-IR")
                };
                var range = new TextRange(richDocument.ContentStart, richDocument.ContentEnd);
                range.Load(stream, DataFormats.XamlPackage);
                TableCellBorderMetadataStore.Apply(richDocument, question.RichContentTableMetadataJson);

                var blocks = richDocument.Blocks.ToList();
                foreach (var block in blocks)
                {
                    richDocument.Blocks.Remove(block);
                    // Preserve authored per-paragraph direction (RTL/LTR) from the rich editor.
                    cell.Blocks.Add(block);
                }

                richContentLoaded = blocks.Any(block => block is not Paragraph paragraph ||
                    !string.IsNullOrWhiteSpace(new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text));
            }
            catch (Exception exception) when (exception is FormatException or InvalidDataException or ArgumentException or System.Windows.Markup.XamlParseException)
            {
                // A damaged or incompatible rich-text package falls back to the plain prompt.
            }
        }

        if (!richContentLoaded)
        {
            cell.Blocks.Add(new Paragraph(new Run(question.Prompt ?? string.Empty))
            {
                FlowDirection = FlowDirection.RightToLeft,
                TextAlignment = TextAlignment.Right,
                FontSize = fontSizePt * 96d / 72d,
                Margin = new Thickness(1, 2, 1, 2)
            });
        }

        // Legacy documents store parts/options outside the rich-text package.
        // The in-page editor migrates a question to one complete rich package on
        // its first edit; do not append those legacy fields a second time.
        if (!question.RichContentIncludesStructuredContent)
        {
            foreach (var part in question.Parts)
            {
                cell.Blocks.Add(new Paragraph(new Run(part))
                {
                    FlowDirection = FlowDirection.RightToLeft,
                    TextAlignment = TextAlignment.Right,
                    Margin = new Thickness(1, 2, 1, 2)
                });
            }

            if (question.Options.Count > 0)
            {
                cell.Blocks.Add(new Paragraph(new Run(string.Join("     ", question.Options)))
                {
                    FlowDirection = FlowDirection.RightToLeft,
                    TextAlignment = TextAlignment.Right,
                    Margin = new Thickness(1, 2, 1, 2)
                });
            }
        }

        // Subquestion prompts and options live in the rich document after the first
        // in-page edit. Only migrate/render the legacy structured model for old files.
        if (!question.RichContentIncludesStructuredContent)
            AddStructuredSubQuestions(cell, question, fontSizePt, appearance);

        // Legacy image choices remain separate metadata until users migrate them into
        // the document body; keep them visible for backward compatibility.
        AddImageOptions(cell, question.ImageOptions, appearance);
    }

    private static void AddStructuredSubQuestions(
        TableCell parent,
        QuestionItem question,
        double fontSizePt,
        ExamAppearanceSettings appearance)
    {
        if (question.SubQuestions is null || question.SubQuestions.Count == 0)
            return;

        var labelColor = ThemeBrush(appearance.AccentColor);
        var optionBackground = ThemeBrush(appearance.AlternateQuestionFillColor);
        var fontSize = fontSizePt * 96d / 72d;
        var optionLabels = new[] { "۱", "۲", "۳", "۴" };

        if (question.Kind == QuestionKind.MultipleChoice)
        {
            foreach (var sub in question.SubQuestions)
            {
                var prompt = new Paragraph
                {
                    FlowDirection = FlowDirection.RightToLeft,
                    TextAlignment = TextAlignment.Right,
                    FontSize = fontSize,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(2, 5, 2, 2)
                };
                prompt.Inlines.Add(new Run(sub.Label + ") ")
                {
                    Foreground = labelColor,
                    FontWeight = FontWeights.Bold
                });
                prompt.Inlines.Add(new Run(sub.Prompt ?? string.Empty));
                parent.Blocks.Add(prompt);

                var optionCount = Math.Min(4, sub.Options?.Count ?? 0);
                var columns = question.MultipleChoiceLayout switch
                {
                    "OnePerLine" => 1,
                    "FourInRow" => 4,
                    _ => 2
                };
                for (var start = 0; start < optionCount; start += columns)
                {
                    var paragraphOptions = new Paragraph
                    {
                        FlowDirection = FlowDirection.RightToLeft,
                        TextAlignment = TextAlignment.Right,
                        FontSize = fontSize,
                        Margin = new Thickness(2, 1, 2, 2)
                    };
                    var end = Math.Min(optionCount, start + columns);
                    for (var index = start; index < end; index++)
                    {
                        if (index > start)
                            paragraphOptions.Inlines.Add(new Run("        "));
                        paragraphOptions.Inlines.Add(new Run(
                            (question.AllowMultipleAnswers ? "☐ " : "◯ ") +
                            optionLabels[index] + ". " + sub.Options[index]));
                    }
                    parent.Blocks.Add(paragraphOptions);
                }
            }
            return;
        }

        if (question.Kind == QuestionKind.TrueFalse)
        {
            foreach (var sub in question.SubQuestions)
            {
                var paragraph = new Paragraph
                {
                    FlowDirection = FlowDirection.RightToLeft,
                    TextAlignment = TextAlignment.Right,
                    FontSize = fontSize,
                    Margin = new Thickness(2, 3, 2, 3)
                };
                paragraph.Inlines.Add(new Run(sub.Label + ") ")
                {
                    Foreground = labelColor,
                    FontWeight = FontWeights.Bold
                });
                paragraph.Inlines.Add(new Run(sub.Prompt ?? string.Empty));
                paragraph.Inlines.Add(new Run("     □ درست     □ نادرست")
                {
                    FontWeight = FontWeights.SemiBold
                });
                parent.Blocks.Add(paragraph);
            }
            return;
        }

        if (question.Kind == QuestionKind.Matching)
        {
            var rows = Math.Max(question.SubQuestions.Count, question.MatchingRightItems?.Count ?? 0);
            var matchingTable = new Table
            {
                CellSpacing = 0,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Thickness(0, 4, 0, 4)
            };
            matchingTable.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
            matchingTable.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
            var group = new TableRowGroup();
            var header = new TableRow();
            header.Cells.Add(CreateCell("ستون اول — عبارت‌ها", TextAlignment.Center,
                ThemeBrush(appearance.HeaderFillColor), true, appearance,
                ThemeBrush(appearance.HeaderTextColor)));
            header.Cells.Add(CreateCell("ستون دوم — گزینه‌ها", TextAlignment.Center,
                ThemeBrush(appearance.HeaderFillColor), true, appearance,
                ThemeBrush(appearance.HeaderTextColor)));
            group.Rows.Add(header);

            for (var index = 0; index < rows; index++)
            {
                var left = index < question.SubQuestions.Count ? question.SubQuestions[index] : null;
                var right = index < question.MatchingRightItems.Count ? question.MatchingRightItems[index] : string.Empty;
                var answerBlank = question.MatchingAnswerMode == "letter"
                    ? "   (........)"
                    : "   ─────────────────";
                var leftText = left is null ? string.Empty : left.Label + ") " + left.Prompt + answerBlank;
                var rightText = PersianDigits.ToPersian((index + 1).ToString()) + ". " + right;
                var row = new TableRow();
                row.Cells.Add(CreateCell(leftText, TextAlignment.Right, optionBackground, appearance: appearance));
                row.Cells.Add(CreateCell(rightText, TextAlignment.Right, Brushes.White, appearance: appearance));
                group.Rows.Add(row);
            }
            matchingTable.RowGroups.Add(group);
            parent.Blocks.Add(matchingTable);
        }
    }

    private static void AddImageOptions(
        TableCell parent,
        IReadOnlyList<QuestionImageOption>? options,
        ExamAppearanceSettings? appearance = null)
    {
        if (options is null || options.All(option => string.IsNullOrWhiteSpace(option.ImageBase64)))
            return;

        var table = CreateTable([80, 80], appearance);
        for (var startIndex = 0; startIndex < 4; startIndex += 2)
        {
            var row = new TableRow();
            for (var column = 0; column < 2; column++)
            {
                var index = startIndex + column;
                var option = index < options.Count
                    ? options[index]
                    : new QuestionImageOption { Label = index switch { 0 => "الف", 1 => "ب", 2 => "ج", _ => "د" } };

                var optionCell = new TableCell
                {
                    FlowDirection = FlowDirection.RightToLeft,
                    TextAlignment = TextAlignment.Center,
                    BorderBrush = ThemeBrush(appearance?.TableBorderColor ?? "#CBD5E1"),
                    BorderThickness = new Thickness(PreviewBorderWidth(appearance)),
                    Padding = new Thickness(3),
                    Background = Brushes.White
                };

                if (!string.IsNullOrWhiteSpace(option.ImageBase64))
                {
                    try
                    {
                        var imageBytes = Convert.FromBase64String(option.ImageBase64);
                        using var imageStream = new MemoryStream(imageBytes);
                        var bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.StreamSource = imageStream;
                        bitmap.EndInit();
                        bitmap.Freeze();

                        var image = new Image
                        {
                            Source = bitmap,
                            MaxWidth = 250,
                            MaxHeight = 115,
                            Stretch = Stretch.Uniform,
                            HorizontalAlignment = HorizontalAlignment.Center
                        };
                        optionCell.Blocks.Add(new BlockUIContainer(image)
                        {
                            TextAlignment = TextAlignment.Center,
                            Margin = new Thickness(1, 2, 1, 2)
                        });
                    }
                    catch (Exception exception) when (exception is FormatException or InvalidDataException or ArgumentException or NotSupportedException)
                    {
                        optionCell.Blocks.Add(new Paragraph(new Run("تصویر قابل نمایش نیست"))
                        {
                            FlowDirection = FlowDirection.RightToLeft,
                            TextAlignment = TextAlignment.Center,
                            Foreground = Brushes.DarkRed
                        });
                    }
                }

                optionCell.Blocks.Add(new Paragraph(new Run($"گزینه {option.Label}"))
                {
                    FlowDirection = FlowDirection.RightToLeft,
                    TextAlignment = TextAlignment.Center,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(1, 1, 1, 2)
                });
                row.Cells.Add(optionCell);
            }
            table.RowGroups[0].Rows.Add(row);
        }

        parent.Blocks.Add(table);
    }

    private static FlowDocument CreateDocument(ExamDocument exam) => new()
    {
        FlowDirection = FlowDirection.RightToLeft,
        Language = XmlLanguage.GetLanguage("fa-IR"),
        FontFamily = new FontFamily(exam.Page.PersianFontFamily),
        FontSize = exam.Page.BodyFontSizePt * 96d / 72d,
        PageWidth = exam.Page.WidthMm * 96d / 25.4d,
        PageHeight = exam.Page.HeightMm * 96d / 25.4d,
        PagePadding = new Thickness(
            exam.Page.LeftMarginMm * 96d / 25.4d,
            exam.Page.TopMarginMm * 96d / 25.4d,
            exam.Page.RightMarginMm * 96d / 25.4d,
            exam.Page.BottomMarginMm * 96d / 25.4d),
        ColumnWidth = (exam.Page.WidthMm - exam.Page.LeftMarginMm - exam.Page.RightMarginMm) * 96d / 25.4d,
        IsColumnWidthFlexible = false
    };

    private static Table CreateTable(double[] widths, ExamAppearanceSettings? appearance = null)
    {
        var table = new Table
        {
            FlowDirection = FlowDirection.RightToLeft,
            CellSpacing = 0,
            Margin = new Thickness(0, 0, 0, 5)
        };
        foreach (var width in widths)
            table.Columns.Add(new TableColumn { Width = new GridLength(width * 96d / 25.4d) });
        table.RowGroups.Add(new TableRowGroup());
        return table;
    }

    private static Brush ThemeBrush(string? color)
    {
        try
        {
            var value = (color ?? "#CBD5E1").Trim();
            if (!value.StartsWith("#", StringComparison.Ordinal))
                value = "#" + value;
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        }
        catch (Exception exception) when (exception is FormatException or NotSupportedException)
        {
            return new SolidColorBrush(Color.FromRgb(203, 213, 225));
        }
    }

    private static double PreviewBorderWidth(ExamAppearanceSettings? appearance)
    {
        var thickness = appearance?.TableBorderThickness ?? 0.8;
        var style = appearance?.TableBorderStyle ?? "single";
        var multiplier = style.ToLowerInvariant() switch
        {
            "double" => 1.65,
            "triple" => 2.35,
            "none" => 0,
            _ => 1
        };
        return Math.Clamp(thickness * multiplier, 0, 6);
    }

    private static TableCell CreateSpacerCell(ExamAppearanceSettings appearance) => new()
    {
        FlowDirection = FlowDirection.RightToLeft,
        BorderBrush = ThemeBrush(appearance.TableBorderColor),
        BorderThickness = new Thickness(PreviewBorderWidth(appearance)),
        Background = ThemeBrush(appearance.LetterheadFillColor),
        Padding = new Thickness(4)
    };

    private static TableCell CreateMinistryLogoCell(ExamAppearanceSettings appearance)
    {
        var cell = new TableCell
        {
            FlowDirection = FlowDirection.RightToLeft,
            BorderBrush = ThemeBrush(appearance.TableBorderColor),
            BorderThickness = new Thickness(PreviewBorderWidth(appearance)),
            Padding = new Thickness(6),
            Background = ThemeBrush(appearance.LetterheadFillColor),
            TextAlignment = TextAlignment.Center
        };
        var logo = new Image
        {
            Source = MinistryLogoImage.Get(),
            Width = Math.Clamp(appearance.MinistryLogoWidth, 56, 220),
            Height = Math.Clamp(appearance.MinistryLogoHeight, 48, 180),
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        cell.Blocks.Add(new BlockUIContainer(logo)
        {
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0)
        });
        return cell;
    }

    private static TextAlignment ParseAlignment(string? alignment) =>
        alignment?.ToLowerInvariant() switch
        {
            "left" => TextAlignment.Left,
            "center" => TextAlignment.Center,
            _ => TextAlignment.Right
        };

    private static TableCell CreateMinistryTextCell(
        string text,
        bool showBismillah,
        ExamAppearanceSettings appearance)
    {
        var cell = new TableCell
        {
            FlowDirection = FlowDirection.RightToLeft,
            BorderBrush = ThemeBrush(appearance.TableBorderColor),
            BorderThickness = new Thickness(PreviewBorderWidth(appearance)),
            Padding = new Thickness(3),
            Background = ThemeBrush(appearance.LetterheadFillColor),
            TextAlignment = TextAlignment.Center
        };
        {
            cell.Blocks.Add(new Paragraph(new Run("بسمه تعالی"))
            {
                FlowDirection = FlowDirection.RightToLeft,
                TextAlignment = TextAlignment.Center,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(1, 1, 1, 3)
            });
        }

        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            cell.Blocks.Add(new Paragraph(new Run(line))
            {
                FlowDirection = FlowDirection.RightToLeft,
                TextAlignment = TextAlignment.Center,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(1, 2, 1, 2)
            });
        }

        if (cell.Blocks.Count == 0)
            cell.Blocks.Add(new Paragraph());

        return cell;
    }

    private static TableCell CreateCell(
        string text,
        TextAlignment alignment,
        Brush? background = null,
        bool bold = false,
        ExamAppearanceSettings? appearance = null,
        Brush? foreground = null)
    {
        var cell = new TableCell
        {
            FlowDirection = FlowDirection.RightToLeft,
            BorderBrush = ThemeBrush(appearance?.TableBorderColor ?? "#CBD5E1"),
            BorderThickness = new Thickness(PreviewBorderWidth(appearance)),
            Padding = new Thickness(3),
            Background = background ?? Brushes.White,
            TextAlignment = alignment
        };

        foreach (var line in text.Split('\n'))
        {
            cell.Blocks.Add(new Paragraph(new Run(line))
            {
                FlowDirection = FlowDirection.RightToLeft,
                TextAlignment = alignment,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
                Foreground = foreground ?? Brushes.Black,
                Margin = new Thickness(1, 2, 1, 2)
            });
        }
        return cell;
    }

    private static void AddRow(
        Table table,
        string first,
        string second,
        string third,
        Brush? background = null,
        bool bold = false,
        ExamAppearanceSettings? appearance = null,
        Brush? foreground = null)
    {
        var row = new TableRow();
        row.Cells.Add(CreateCell(first, TextAlignment.Center, background, bold, appearance, foreground));
        row.Cells.Add(CreateCell(second, TextAlignment.Center, background, bold, appearance, foreground));
        row.Cells.Add(CreateCell(third, TextAlignment.Center, background, bold, appearance, foreground));
        table.RowGroups[0].Rows.Add(row);
    }
}
