namespace QaemExam.Domain.Models;

public sealed class ExamDocument
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public int SchemaVersion { get; set; } = 1;
    public string Title { get; set; } = "آزمون جدید";
    public decimal TotalMarks { get; set; } = 20m;
    public LetterheadSettings Letterhead { get; set; } = new();
    public PageSettings Page { get; set; } = new();
    public ExamAppearanceSettings Appearance { get; set; } = new();
    public List<QuestionSection> Sections { get; set; } = [];
    public List<AnswerKeyEntry> AnswerKey { get; set; } = [];
}

public sealed class LetterheadSettings
{
    public bool ShowBismillah { get; set; }
    public string StudentNameLabel { get; set; } = "نام و نام خانوادگی: ................................";
    public string ClassLabel { get; set; } = "کلاس:";
    public string TeacherLabel { get; set; } = "دبیر: ................................";
    public string StudentClassNumberLabel { get; set; } = "";
    public string StudentSeatNumberLabel { get; set; } = "";
    public string StudentIdNumberLabel { get; set; } = "";
    public string ProvinceOffice { get; set; } = "";
    public string DistrictOffice { get; set; } = "";
    public string SchoolName { get; set; } = "";
    public string SubjectName { get; set; } = "";
    public string ExamTitle { get; set; } = "";
    public string GradeAndTerm { get; set; } = "";
    public string Duration { get; set; } = "";
    public string ExamDate { get; set; } = "";
    public int? ExamYear { get; set; }
    public int? ExamMonth { get; set; }
    public int? ExamDay { get; set; }
    public int? ExamHour { get; set; }
    public int? ExamMinute { get; set; }
    public bool ShowWeekday { get; set; }
    public string StudentColumnAlignment { get; set; } = "Right";
    public string ExamColumnAlignment { get; set; } = "Right";
    public string LogoAsset { get; set; } = "ministry-crest.png";
    // Balanced, Compact or Minimal. Controls the unified, border-light exam letterhead layout.
    public string LayoutPreset { get; set; } = "Balanced";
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

public sealed class ExamAppearanceSettings
{
    // Stable built-in presets. "official" is the classic default appearance.
    public string ThemeId { get; set; } = "official";
    public string AccentColor { get; set; } = "#0F4C81";
    public string HeaderFillColor { get; set; } = "#EEF2F6";
    public string HeaderTextColor { get; set; } = "#263B50";
    public string SectionFillColor { get; set; } = "#F8FAFC";
    public string SectionTextColor { get; set; } = "#0F4C81";
    public string LetterheadFillColor { get; set; } = "#FFFFFF";
    public string QuestionFillColor { get; set; } = "#FFFFFF";
    public string AlternateQuestionFillColor { get; set; } = "#FAFCFE";
    public string TableBorderColor { get; set; } = "#CBD5E1";
    public string TableBorderStyle { get; set; } = "single";
    public double TableBorderThickness { get; set; } = 0.8;
    public double MinistryLogoHeight { get; set; } = 88;
    public double MinistryLogoWidth { get; set; } = 112;
    public bool ShowQuestionNumbers { get; set; } = true;
    public bool ShowMarksColumn { get; set; } = true;
    public bool CompactQuestionRows { get; set; }
}

public sealed class QuestionSection
{
    public string Title { get; set; } = "";
    public decimal? SectionMarks { get; set; }
    public List<QuestionItem> Questions { get; set; } = [];
}

public enum QuestionKind { MultipleChoice, TrueFalse, Matching, FillInTheBlank, ShortAnswer, Essay, FourImageChoice, Mixed }

public sealed class QuestionItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public int Number { get; set; }
    public QuestionKind Kind { get; set; }
    public string Prompt { get; set; } = "";
    public decimal Marks { get; set; }
    public List<string> Parts { get; set; } = [];
    public List<string> Options { get; set; } = [];
    public int OptionCount { get; set; } = 4;
    // OnePerLine, TwoPerRow, or FourInRow; defaults to a compact two-column layout for older documents.
    public string MultipleChoiceLayout { get; set; } = "TwoPerRow";
    public bool AllowMultipleAnswers { get; set; }
    public List<QuestionSubItem> SubQuestions { get; set; } = [];
    public List<string> MatchingRightItems { get; set; } = [];
    public string MatchingAnswerMode { get; set; } = "line";
    public List<int> CorrectOptionIndices { get; set; } = [];
    public bool? CorrectBooleanAnswer { get; set; }
    public List<QuestionImageOption> ImageOptions { get; set; } = [];
    public string? RichContentPackageBase64 { get; set; }
    public string? RichContentTableMetadataJson { get; set; }
    // True when the rich-text package contains the complete editable question body,
    // including legacy parts/options. Older documents default to false.
    public bool RichContentIncludesStructuredContent { get; set; }
    public string? SourceQBankId { get; set; }
    public string? SourceQBankQuestionId { get; set; }
    public string? SourceQBankQuestionJson { get; set; }
    public Dictionary<string, string> SourceQBankAssetsBase64 { get; set; } = [];
}

public sealed class QuestionSubItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Label { get; set; } = "الف";
    public string Prompt { get; set; } = "";
    public List<string> Options { get; set; } = [];
    public List<int> CorrectOptionIndices { get; set; } = [];
    public bool? CorrectBooleanAnswer { get; set; }
    public int? CorrectRightItemIndex { get; set; }
}

public sealed class QuestionImageOption
{
    public string Label { get; set; } = "";
    public string? ImageBase64 { get; set; }
}

public sealed class AnswerKeyEntry
{
    public string? QuestionId { get; set; }
    public int QuestionNumber { get; set; }
    public string Answer { get; set; } = "";
    public decimal Marks { get; set; }
}
