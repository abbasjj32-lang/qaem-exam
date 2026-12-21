using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QaemExam.Domain.Models;
using QaemExam.Domain.Services;

namespace QaemExam.Rendering;

public sealed class ExamDocumentBuilder
{
    private static readonly Brush Border = new SolidColorBrush(Color.FromRgb(50, 50, 50));
    private static readonly Brush Grey = new SolidColorBrush(Color.FromRgb(225, 225, 225));
    private static readonly Uri MinistryLogoUri = new("pack://application:,,,/QaemExam.Rendering;component/Assets/EducationMinistry.png", UriKind.Absolute);

    public FlowDocument BuildExamDocument(ExamDocument exam)
    {
        ArgumentNullException.ThrowIfNull(exam);
        var document = CreateDocument(exam);

        if (exam.Letterhead.ShowBismillah)
        {
            document.Blocks.Add(new Paragraph(new Run("بسمه تعالی"))
            {
                TextAlignment = TextAlignment.Center,
                FlowDirection = FlowDirection.RightToLeft,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 3)
            });
        }

        // RTL table order: student block on the right, Ministry/school in the centre,
        // and exam details on the left, matching the supplied school-paper reference.
        var letterhead = CreateTable([57, 66, 57]);
        var headerRow = new TableRow { FlowDirection = FlowDirection.RightToLeft };
        headerRow.Cells.Add(CreateCell(
            $"{exam.Letterhead.StudentNameLabel}\n{exam.Letterhead.ClassLabel}\n{exam.Letterhead.TeacherLabel}",
            TextAlignment.Right));
        headerRow.Cells.Add(CreateMinistryCell(
            $"{exam.Letterhead.ProvinceOffice}\n{exam.Letterhead.DistrictOffice}\n{exam.Letterhead.SchoolName}"));
        headerRow.Cells.Add(CreateCell(
            $"{exam.Letterhead.ExamTitle}\n{exam.Letterhead.GradeAndTerm}\nمدت زمان آزمون: {exam.Letterhead.Duration}\nتاریخ: {exam.Letterhead.ExamDate}",
            TextAlignment.Right));
        foreach (var cell in headerRow.Cells)
            cell.Padding = new Thickness(4);

        letterhead.RowGroups[0].Rows.Add(headerRow);
        document.Blocks.Add(letterhead);

        document.Blocks.Add(new Paragraph(new Run("برگه آزمون"))
        {
            TextAlignment = TextAlignment.Center,
            FlowDirection = FlowDirection.RightToLeft,
            FontSize = 10,
            Margin = new Thickness(0, 2, 0, 4)
        });

        var questionsTable = CreateTable([11, 160, 9]);
        AddRow(questionsTable, "ردیف", "سؤالات", "بارم", Grey, true);

        foreach (var section in exam.Sections)
        {
            var sectionRow = new TableRow { FlowDirection = FlowDirection.RightToLeft };
            var sectionCell = CreateCell(section.Title, TextAlignment.Center, Grey, true);
            sectionCell.ColumnSpan = 3;
            sectionRow.Cells.Add(sectionCell);
            questionsTable.RowGroups[0].Rows.Add(sectionRow);

            foreach (var question in section.Questions)
            {
                var row = new TableRow { FlowDirection = FlowDirection.RightToLeft };
                row.Cells.Add(CreateCell(PersianDigits.ToPersian(question.Number.ToString()), TextAlignment.Center));

                var body = CreateCell(string.Empty, TextAlignment.Right);
                AddQuestionContent(body, question, exam.Page.QuestionFontSizePt);
                row.Cells.Add(body);
                row.Cells.Add(CreateCell(PersianDigits.FormatMark(question.Marks), TextAlignment.Center));
                questionsTable.RowGroups[0].Rows.Add(row);
            }
        }

        var totalRow = new TableRow { FlowDirection = FlowDirection.RightToLeft };
        var totalLabel = CreateCell("جمع نمرات", TextAlignment.Center, Grey, true);
        totalLabel.ColumnSpan = 2;
        totalRow.Cells.Add(totalLabel);
        totalRow.Cells.Add(CreateCell(PersianDigits.FormatMark(exam.TotalMarks), TextAlignment.Center, Grey, true));
        questionsTable.RowGroups[0].Rows.Add(totalRow);
        document.Blocks.Add(questionsTable);

        var signatureTable = CreateTable([45, 45, 45, 45]);
        var signatureHeader = new TableRow { FlowDirection = FlowDirection.RightToLeft };
        foreach (var label in new[] { "نمره به عدد", "نمره به حروف", "تاریخ", "امضای مصحح" })
            signatureHeader.Cells.Add(CreateCell(label, TextAlignment.Center, Grey, true));
        signatureTable.RowGroups[0].Rows.Add(signatureHeader);

        var signatureBlank = new TableRow { FlowDirection = FlowDirection.RightToLeft };
        for (var index = 0; index < 4; index++)
            signatureBlank.Cells.Add(CreateCell(" ", TextAlignment.Center));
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
        document.Blocks.Add(new Paragraph(new Run($"پاسخ‌نامه آزمون {exam.Title}"))
        {
            TextAlignment = TextAlignment.Center,
            FlowDirection = FlowDirection.RightToLeft,
            FontWeight = FontWeights.Bold,
            FontSize = 16,
            Margin = new Thickness(0, 0, 0, 8)
        });

        var table = CreateTable([11, 160, 9]);
        AddRow(table, "ردیف", "پاسخ صحیح", "بارم", Grey, true);
        foreach (var answer in exam.AnswerKey.OrderBy(item => item.QuestionNumber))
        {
            AddRow(table,
                PersianDigits.ToPersian(answer.QuestionNumber.ToString()),
                answer.Answer,
                PersianDigits.FormatMark(answer.Marks));
        }

        AddRow(table, "جمع نمرات", "", PersianDigits.FormatMark(exam.TotalMarks), Grey, true);
        document.Blocks.Add(table);
        return document;
    }

    private static void AddQuestionContent(TableCell cell, QuestionItem question, double fontSizePt)
    {
        if (!string.IsNullOrWhiteSpace(question.RichContentPackageBase64))
        {
            try
            {
                var bytes = Convert.FromBase64String(question.RichContentPackageBase64);
                using var stream = new MemoryStream(bytes);
                var richDocument = new FlowDocument { FlowDirection = FlowDirection.RightToLeft };
                var range = new TextRange(richDocument.ContentStart, richDocument.ContentEnd);
                range.Load(stream, DataFormats.XamlPackage);

                var blocks = richDocument.Blocks.ToList();
                foreach (var block in blocks)
                {
                    richDocument.Blocks.Remove(block);
                    block.FlowDirection = FlowDirection.RightToLeft;
                    cell.Blocks.Add(block);
                }

                if (blocks.Count > 0)
                    return;
            }
            catch (Exception ex) when (ex is FormatException or InvalidDataException or ArgumentException or System.Windows.Markup.XamlParseException)
            {
                // A damaged or incompatible rich-text package falls back to the plain prompt.
            }
        }

        cell.Blocks.Add(new Paragraph(new Run(question.Prompt ?? string.Empty))
        {
            FlowDirection = FlowDirection.RightToLeft,
            TextAlignment = TextAlignment.Right,
            FontSize = fontSizePt * 96d / 72d,
            Margin = new Thickness(1, 2, 1, 2)
        });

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

    private static FlowDocument CreateDocument(ExamDocument exam) => new()
    {
        FlowDirection = FlowDirection.RightToLeft,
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

    private static Table CreateTable(double[] widths)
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

    private static TableCell CreateMinistryCell(string text)
    {
        var cell = new TableCell
        {
            FlowDirection = FlowDirection.RightToLeft,
            BorderBrush = Border,
            BorderThickness = new Thickness(0.6),
            Padding = new Thickness(3),
            Background = Brushes.White,
            TextAlignment = TextAlignment.Center
        };

        var logo = new Image
        {
            Source = new BitmapImage(MinistryLogoUri),
            Width = 48,
            Height = 38,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        cell.Blocks.Add(new BlockUIContainer(logo) { TextAlignment = TextAlignment.Center });

        foreach (var line in text.Split('\n'))
        {
            cell.Blocks.Add(new Paragraph(new Run(line))
            {
                FlowDirection = FlowDirection.RightToLeft,
                TextAlignment = TextAlignment.Center,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(1, 2, 1, 2)
            });
        }
        return cell;
    }

    private static TableCell CreateCell(string text, TextAlignment alignment, Brush? background = null, bool bold = false)
    {
        var cell = new TableCell
        {
            FlowDirection = FlowDirection.RightToLeft,
            BorderBrush = Border,
            BorderThickness = new Thickness(0.6),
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
                Margin = new Thickness(1, 2, 1, 2)
            });
        }
        return cell;
    }

    private static void AddRow(Table table, string first, string second, string third, Brush? background = null, bool bold = false)
    {
        var row = new TableRow { FlowDirection = FlowDirection.RightToLeft };
        row.Cells.Add(CreateCell(first, TextAlignment.Center, background, bold));
        row.Cells.Add(CreateCell(second, TextAlignment.Center, background, bold));
        row.Cells.Add(CreateCell(third, TextAlignment.Center, background, bold));
        table.RowGroups[0].Rows.Add(row);
    }
}
