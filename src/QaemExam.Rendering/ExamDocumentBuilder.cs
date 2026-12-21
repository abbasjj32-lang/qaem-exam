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
    private static readonly Uri MinistryLogoUri = new("pack://application:,,,/QaemExam.Rendering;component/Assets/logo.png", UriKind.Absolute);

    public FlowDocument BuildExamDocument(ExamDocument exam)
    {
        ArgumentNullException.ThrowIfNull(exam);
        var doc = Create(exam);

        if (exam.Letterhead.ShowBismillah)
            doc.Blocks.Add(new Paragraph(new Run("بسمه تعالی")) { TextAlignment = TextAlignment.Center });

        var header = Table([57, 66, 57]);
        var headerRow = new TableRow();
        headerRow.Cells.Add(Cell($"{exam.Letterhead.StudentNameLabel}\n{exam.Letterhead.ClassLabel}\n{exam.Letterhead.TeacherLabel}"));
        headerRow.Cells.Add(CenterHeaderCell($"{exam.Letterhead.ProvinceOffice}\n{exam.Letterhead.DistrictOffice}\n{exam.Letterhead.SchoolName}"));
        headerRow.Cells.Add(Cell($"{exam.Letterhead.ExamTitle}\n{exam.Letterhead.GradeAndTerm}\nمدت زمان آزمون: {exam.Letterhead.Duration}\nتاریخ: {exam.Letterhead.ExamDate}", true));
        foreach (var cell in headerRow.Cells)
            cell.Padding = new Thickness(4);

        header.RowGroups[0].Rows.Add(headerRow);
        doc.Blocks.Add(header);
        doc.Blocks.Add(new Paragraph(new Run("برگه آزمون"))
        {
            TextAlignment = TextAlignment.Center,
            FontSize = 10,
            Margin = new Thickness(0, 2, 0, 4)
        });

        var questionsTable = Table([11, 160, 9]);
        AddRow(questionsTable, "ردیف", "سؤالات", "بارم", Grey, true);

        foreach (var section in exam.Sections)
        {
            var sectionRow = new TableRow();
            var sectionCell = Cell(section.Title, true, true, Grey);
            sectionCell.ColumnSpan = 3;
            sectionRow.Cells.Add(sectionCell);
            questionsTable.RowGroups[0].Rows.Add(sectionRow);

            foreach (var question in section.Questions)
            {
                var row = new TableRow();
                row.Cells.Add(Cell(PersianDigits.ToPersian(question.Number.ToString()), true));

                var body = Cell(question.Prompt, false, true);
                foreach (var part in question.Parts)
                    body.Blocks.Add(new Paragraph(new Run(part)) { Margin = new Thickness(1, 2, 1, 2) });

                if (question.Options.Count > 0)
                    body.Blocks.Add(new Paragraph(new Run(string.Join("     ", question.Options))));

                row.Cells.Add(body);
                row.Cells.Add(Cell(PersianDigits.FormatMark(question.Marks), true));
                questionsTable.RowGroups[0].Rows.Add(row);
            }
        }

        var totalRow = new TableRow();
        var totalLabel = Cell("جمع نمرات", true, true, Grey);
        totalLabel.ColumnSpan = 2;
        totalRow.Cells.Add(totalLabel);
        totalRow.Cells.Add(Cell(PersianDigits.FormatMark(exam.TotalMarks), true, true, Grey));
        questionsTable.RowGroups[0].Rows.Add(totalRow);
        doc.Blocks.Add(questionsTable);

        var signatureTable = Table([45, 45, 45, 45]);
        var signatureHeader = new TableRow();
        foreach (var label in new[] { "نمره به عدد", "نمره به حروف", "تاریخ", "امضای مصحح" })
            signatureHeader.Cells.Add(Cell(label, true, true, Grey));
        signatureTable.RowGroups[0].Rows.Add(signatureHeader);

        var signatureBlank = new TableRow();
        for (var index = 0; index < 4; index++)
            signatureBlank.Cells.Add(Cell(" ", true));
        signatureTable.RowGroups[0].Rows.Add(signatureBlank);
        doc.Blocks.Add(signatureTable);

        doc.Blocks.Add(new Paragraph(new Run("موفق و سربلند باشید ...."))
        {
            TextAlignment = TextAlignment.Center,
            FontWeight = FontWeights.Bold
        });

        return doc;
    }

    public FlowDocument BuildAnswerKeyDocument(ExamDocument exam)
    {
        ArgumentNullException.ThrowIfNull(exam);
        var doc = Create(exam);
        doc.Blocks.Add(new Paragraph(new Run($"پاسخ‌نامه آزمون {exam.Title}"))
        {
            TextAlignment = TextAlignment.Center,
            FontWeight = FontWeights.Bold,
            FontSize = 16
        });

        var table = Table([11, 160, 9]);
        AddRow(table, "ردیف", "پاسخ صحیح", "بارم", Grey, true);
        foreach (var answer in exam.AnswerKey.OrderBy(item => item.QuestionNumber))
            AddRow(table,
                PersianDigits.ToPersian(answer.QuestionNumber.ToString()),
                answer.Answer,
                PersianDigits.FormatMark(answer.Marks));

        AddRow(table, "جمع نمرات", "", PersianDigits.FormatMark(exam.TotalMarks), Grey, true);
        doc.Blocks.Add(table);
        return doc;
    }

    private static FlowDocument Create(ExamDocument exam) => new()
    {
        FlowDirection = FlowDirection.RightToLeft,
        FontFamily = new FontFamily(exam.Page.PersianFontFamily),
        FontSize = exam.Page.BodyFontSizePt * 96 / 72,
        PageWidth = exam.Page.WidthMm * 96 / 25.4,
        PageHeight = exam.Page.HeightMm * 96 / 25.4,
        PagePadding = new Thickness(
            exam.Page.LeftMarginMm * 96 / 25.4,
            exam.Page.TopMarginMm * 96 / 25.4,
            exam.Page.RightMarginMm * 96 / 25.4,
            exam.Page.BottomMarginMm * 96 / 25.4),
        ColumnWidth = (exam.Page.WidthMm - exam.Page.LeftMarginMm - exam.Page.RightMarginMm) * 96 / 25.4,
        IsColumnWidthFlexible = false
    };

    private static Table Table(double[] widths)
    {
        var table = new Table
        {
            FlowDirection = FlowDirection.RightToLeft,
            CellSpacing = 0,
            Margin = new Thickness(0, 0, 0, 5)
        };
        foreach (var width in widths)
            table.Columns.Add(new TableColumn { Width = new GridLength(width * 96 / 25.4) });
        table.RowGroups.Add(new TableRowGroup());
        return table;
    }

    private static TableCell CenterHeaderCell(string text)
    {
        var cell = new TableCell
        {
            BorderBrush = Border,
            BorderThickness = new Thickness(0.6),
            Padding = new Thickness(3),
            Background = Brushes.White,
            TextAlignment = TextAlignment.Center
        };

        var logo = new Image
        {
            Source = new BitmapImage(MinistryLogoUri),
            Width = 36,
            Height = 29,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        cell.Blocks.Add(new BlockUIContainer(logo) { TextAlignment = TextAlignment.Center });

        foreach (var line in text.Split('\n'))
        {
            cell.Blocks.Add(new Paragraph(new Run(line))
            {
                TextAlignment = TextAlignment.Center,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(1, 2, 1, 2)
            });
        }
        return cell;
    }

    private static TableCell Cell(string text, bool center = false, bool bold = false, Brush? background = null)
    {
        var cell = new TableCell
        {
            BorderBrush = Border,
            BorderThickness = new Thickness(0.6),
            Padding = new Thickness(3),
            Background = background ?? Brushes.White,
            TextAlignment = center ? TextAlignment.Center : TextAlignment.Right
        };

        foreach (var line in text.Split('\n'))
        {
            cell.Blocks.Add(new Paragraph(new Run(line))
            {
                TextAlignment = center ? TextAlignment.Center : TextAlignment.Right,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
                Margin = new Thickness(1, 2, 1, 2)
            });
        }
        return cell;
    }

    private static void AddRow(Table table, string first, string second, string third, Brush? background = null, bool bold = false)
    {
        var row = new TableRow();
        row.Cells.Add(Cell(first, true, bold, background));
        row.Cells.Add(Cell(second, true, bold, background));
        row.Cells.Add(Cell(third, true, bold, background));
        table.RowGroups[0].Rows.Add(row);
    }
}
