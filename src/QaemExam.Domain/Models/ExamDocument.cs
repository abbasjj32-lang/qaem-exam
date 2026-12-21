namespace QaemExam.Domain.Models;

public sealed class ExamDocument
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public int SchemaVersion { get; set; } = 1;
    public string Title { get; set; } = "آزمون جدید";
    public decimal TotalMarks { get; set; } = 20m;
    public LetterheadSettings Letterhead { get; set; } = new();
    public PageSettings Page { get; set; } = new();
    public List<QuestionSection> Sections { get; set; } = [];
    public List<AnswerKeyEntry> AnswerKey { get; set; } = [];
}

public sealed class LetterheadSettings
{
    public bool ShowBismillah { get; set; }
    public string StudentNameLabel { get; set; } = "نام و نام خانوادگی: ................................";
    public string ClassLabel { get; set; } = "کلاس:";
    public string TeacherLabel { get; set; } = "دبیر: ................................";
    public string ProvinceOffice { get; set; } = "اداره کل آموزش و پرورش استان خوزستان";
    public string DistrictOffice { get; set; } = "اداره آموزش و پرورش ناحیه ۱ اهواز";
    public string SchoolName { get; set; } = "نام مدرسه";
    public string ExamTitle { get; set; } = "عنوان آزمون";
    public string GradeAndTerm { get; set; } = "پایه و نیمسال";
    public string Duration { get; set; } = "۶۰ دقیقه";
    public string ExamDate { get; set; } = "تاریخ آزمون";
    public string LogoAsset { get; set; } = "logo.png";
}

public sealed class PageSettings
{
    public double WidthMm { get; set; } = 210;
    public double HeightMm { get; set; } = 297;
    public double LeftMarginMm { get; set; } = 15;
    public double RightMarginMm { get; set; } = 15;
    public double TopMarginMm { get; set; } = 8;
    public double BottomMarginMm { get; set; } = 8;
    public string PersianFontFamily { get; set; } = "Tahoma";
    public double BodyFontSizePt { get; set; } = 12;
    public double QuestionFontSizePt { get; set; } = 13;
}

public sealed class QuestionSection
{
    public string Title { get; set; } = "";
    public decimal? SectionMarks { get; set; }
    public List<QuestionItem> Questions { get; set; } = [];
}

public enum QuestionKind { MultipleChoice, TrueFalse, Matching, FillInTheBlank, ShortAnswer, Essay }

public sealed class QuestionItem
{
    public int Number { get; set; }
    public QuestionKind Kind { get; set; }
    public string Prompt { get; set; } = "";
    public decimal Marks { get; set; }
    public List<string> Parts { get; set; } = [];
    public List<string> Options { get; set; } = [];
    public string? RichContentPackageBase64 { get; set; }
}

public sealed class AnswerKeyEntry
{
    public int QuestionNumber { get; set; }
    public string Answer { get; set; } = "";
    public decimal Marks { get; set; }
}
