using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using QaemExam.Domain.Models;
using QaemExam.Domain.Services;
namespace QaemExam.Rendering;
public sealed class ExamDocumentBuilder
{
    private static readonly Brush Border = new SolidColorBrush(Color.FromRgb(50,50,50));
    private static readonly Brush Grey = new SolidColorBrush(Color.FromRgb(225,225,225));
    public FlowDocument BuildExamDocument(ExamDocument exam)
    {
        var doc = Create(exam);
        if (exam.Letterhead.ShowBismillah) doc.Blocks.Add(new Paragraph(new Run("بسمه تعالی")) { TextAlignment=TextAlignment.Center });
        var header = Table([57,66,57]);
        var hr = new TableRow();
        hr.Cells.Add(Cell($"{exam.Letterhead.StudentNameLabel}\n{exam.Letterhead.ClassLabel}\n{exam.Letterhead.TeacherLabel}", false));
        hr.Cells.Add(Cell($"{exam.Letterhead.ProvinceOffice}\n{exam.Letterhead.DistrictOffice}\n{exam.Letterhead.SchoolName}", true, true));
        hr.Cells.Add(Cell($"{exam.Letterhead.ExamTitle}\n{exam.Letterhead.GradeAndTerm}\nمدت: {exam.Letterhead.Duration}\nتاریخ: {exam.Letterhead.ExamDate}", true));
        foreach (var c in hr.Cells) hr.Cells[hr.Cells.IndexOf(c)].Padding = new Thickness(4);
        header.RowGroups[0].Rows.Add(hr); doc.Blocks.Add(header);
        doc.Blocks.Add(new Paragraph(new Run("برگه آزمون")) { TextAlignment=TextAlignment.Center, FontSize=10, Margin=new Thickness(0,2,0,4) });
        var table = Table([11,160,9]);
        AddRow(table,"ردیف","سؤالات","بارم",Grey,true);
        foreach (var section in exam.Sections) {
            var sr = new TableRow(); var sc = Cell(section.Title,true,true,Grey); sc.ColumnSpan=3; sr.Cells.Add(sc); table.RowGroups[0].Rows.Add(sr);
            foreach (var q in section.Questions) {
                var r = new TableRow(); r.Cells.Add(Cell(PersianDigits.ToPersian(q.Number.ToString()),true));
                var body = Cell(q.Prompt,false,true); foreach (var p in q.Parts) body.Blocks.Add(new Paragraph(new Run(p)) { Margin=new Thickness(1,2,1,2) });
                if (q.Options.Count>0) body.Blocks.Add(new Paragraph(new Run(string.Join("     ",q.Options))));
                r.Cells.Add(body); r.Cells.Add(Cell(PersianDigits.FormatMark(q.Marks),true)); table.RowGroups[0].Rows.Add(r);
            }
        }
        var total = new TableRow(); var label=Cell("جمع نمرات",true,true,Grey); label.ColumnSpan=2; total.Cells.Add(label); total.Cells.Add(Cell(PersianDigits.FormatMark(exam.TotalMarks),true,true,Grey)); table.RowGroups[0].Rows.Add(total);
        doc.Blocks.Add(table);
        var sign=Table([58,58,58,58]); var row=new TableRow();
        foreach(var s in new[]{"نمره به عدد","نمره به حروف","تاریخ","امضای مصحح"}) row.Cells.Add(Cell(s,true,true,Grey));
        sign.RowGroups[0].Rows.Add(row); var blank=new TableRow(); for(int i=0;i<4;i++) blank.Cells.Add(Cell(" ",true)); sign.RowGroups[0].Rows.Add(blank); doc.Blocks.Add(sign);
        doc.Blocks.Add(new Paragraph(new Run("موفق و سربلند باشید")) { TextAlignment=TextAlignment.Center, FontWeight=FontWeights.Bold });
        return doc;
    }
    public FlowDocument BuildAnswerKeyDocument(ExamDocument exam)
    {
        var doc=Create(exam); doc.Blocks.Add(new Paragraph(new Run("پاسخ‌نامه - "+exam.Title)) { TextAlignment=TextAlignment.Center, FontWeight=FontWeights.Bold, FontSize=16 });
        var t=Table([11,160,9]); AddRow(t,"ردیف","پاسخ صحیح","بارم",Grey,true);
        foreach(var a in exam.AnswerKey.OrderBy(x=>x.QuestionNumber)) AddRow(t,PersianDigits.ToPersian(a.QuestionNumber.ToString()),a.Answer,PersianDigits.FormatMark(a.Marks));
        AddRow(t,"جمع نمرات","",PersianDigits.FormatMark(exam.TotalMarks),Grey,true); doc.Blocks.Add(t); return doc;
    }
    private static FlowDocument Create(ExamDocument e) => new() { FlowDirection=FlowDirection.RightToLeft, FontFamily=new FontFamily(e.Page.PersianFontFamily), FontSize=e.Page.BodyFontSizePt*96/72, PageWidth=e.Page.WidthMm*96/25.4, PageHeight=e.Page.HeightMm*96/25.4, PagePadding=new Thickness(e.Page.LeftMarginMm*96/25.4,e.Page.TopMarginMm*96/25.4,e.Page.RightMarginMm*96/25.4,e.Page.BottomMarginMm*96/25.4), ColumnWidth=(e.Page.WidthMm-e.Page.LeftMarginMm-e.Page.RightMarginMm)*96/25.4, IsColumnWidthFlexible=false };
    private static Table Table(double[] widths) { var t=new Table { FlowDirection=FlowDirection.RightToLeft, CellSpacing=0, Margin=new Thickness(0,0,0,5) }; foreach(var w in widths)t.Columns.Add(new TableColumn{Width=new GridLength(w*96/25.4)}); t.RowGroups.Add(new TableRowGroup()); return t; }
    private static TableCell Cell(string text,bool center=false,bool bold=false,Brush? bg=null) { var c=new TableCell { BorderBrush=Border, BorderThickness=new Thickness(.6), Padding=new Thickness(3), Background=bg??Brushes.White, TextAlignment=center?TextAlignment.Center:TextAlignment.Right }; foreach(var line in text.Split('\n')) c.Blocks.Add(new Paragraph(new Run(line)){TextAlignment=center?TextAlignment.Center:TextAlignment.Right,FontWeight=bold?FontWeights.Bold:FontWeights.Normal,Margin=new Thickness(1,2,1,2)}); return c; }
    private static void AddRow(Table t,string a,string b,string c,Brush? bg=null,bool bold=false) { var r=new TableRow(); r.Cells.Add(Cell(a,true,bold,bg)); r.Cells.Add(Cell(b,true,bold,bg)); r.Cells.Add(Cell(c,true,bold,bg)); t.RowGroups[0].Rows.Add(r); }
}
