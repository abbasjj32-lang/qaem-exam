using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using QaemExam.Domain.Models;
using QaemExam.Domain.Services;

namespace QaemExam.Desktop.Services;

public enum PreflightSeverity { Warning, Error }

public sealed record PreflightIssue(
    PreflightSeverity Severity,
    string Message,
    string? QuestionId = null,
    int? QuestionNumber = null);

public static class ExamPreflightValidator
{
    public static IReadOnlyList<PreflightIssue> Validate(ExamDocument exam)
    {
        ArgumentNullException.ThrowIfNull(exam);
        var issues = new List<PreflightIssue>();

        if (!MarkCalculator.IsValidExamTotal(exam.TotalMarks))
            issues.Add(new(PreflightSeverity.Error, "نمره کل باید مثبت و مضرب ۰٫۲۵ باشد."));
        if (!double.IsFinite(exam.Page.WidthMm) || !double.IsFinite(exam.Page.HeightMm) ||
            exam.Page.WidthMm <= 0 || exam.Page.HeightMm <= 0)
            issues.Add(new(PreflightSeverity.Error, "ابعاد صفحه معتبر نیست."));
        if (exam.Page.LeftMarginMm + exam.Page.RightMarginMm >= exam.Page.WidthMm ||
            exam.Page.TopMarginMm + exam.Page.BottomMarginMm >= exam.Page.HeightMm)
            issues.Add(new(PreflightSeverity.Error, "حاشیه‌ها فضای قابل چاپ صفحه را از بین می‌برند."));

        var questions = exam.Sections.SelectMany(section => section.Questions).ToList();
        if (questions.Count == 0)
            issues.Add(new(PreflightSeverity.Warning, "آزمون هنوز سؤالی ندارد."));

        foreach (var section in exam.Sections)
        {
            if (section.Questions.Count == 0)
                issues.Add(new(PreflightSeverity.Warning, $"بخش «{section.Title}» خالی است."));

            foreach (var question in section.Questions)
            {
                if (!MarkCalculator.IsValidQuestionMark(question.Marks))
                    issues.Add(new(PreflightSeverity.Error,
                        $"بارم سؤال {question.Number} باید غیرمنفی و مضرب ۰٫۲۵ باشد.",
                        question.Id, question.Number));

                var hasStructuredQuestionContent = question.SubQuestions?.Any(item =>
                    !string.IsNullOrWhiteSpace(item.Prompt) ||
                    item.Options?.Any(option => !string.IsNullOrWhiteSpace(option)) == true) == true ||
                    question.MatchingRightItems?.Any(item => !string.IsNullOrWhiteSpace(item)) == true;
                var hasPrompt = !string.IsNullOrWhiteSpace(question.Prompt) || hasStructuredQuestionContent;
                var hasImageOption = question.ImageOptions.Any(option => !string.IsNullOrWhiteSpace(option.ImageBase64));
                var hasRichContent = !string.IsNullOrWhiteSpace(question.RichContentPackageBase64) &&
                    IsValidRichContentPackage(question.RichContentPackageBase64);
                if (!hasPrompt && !hasImageOption && !hasRichContent)
                    issues.Add(new(PreflightSeverity.Error,
                        $"متن یا محتوای سؤال {question.Number} خالی است.",
                        question.Id, question.Number));

                if (question.Kind == QuestionKind.MultipleChoice)
                {
                    if (question.SubQuestions is { Count: > 0 })
                    {
                        foreach (var sub in question.SubQuestions)
                        {
                            if (sub.Options is null || sub.Options.Count is < 2 or > 4)
                                issues.Add(new(PreflightSeverity.Error,
                                    $"زیرسؤال {sub.Label} در سؤال {question.Number} باید ۲ تا ۴ گزینه داشته باشد.",
                                    question.Id, question.Number));
                            else if (sub.Options.Count(option => !string.IsNullOrWhiteSpace(option)) < 2)
                                issues.Add(new(PreflightSeverity.Warning,
                                    $"زیرسؤال {sub.Label} در سؤال {question.Number} کمتر از دو گزینهٔ نوشته‌شده دارد.",
                                    question.Id, question.Number));

                            if (sub.CorrectOptionIndices.Any(index => index < 0 || index >= (sub.Options?.Count ?? 0)))
                                issues.Add(new(PreflightSeverity.Error,
                                    $"کلید زیرسؤال {sub.Label} در سؤال {question.Number} به گزینه‌ای خارج از محدوده اشاره می‌کند.",
                                    question.Id, question.Number));
                            if (!question.AllowMultipleAnswers && sub.CorrectOptionIndices.Distinct().Count() > 1)
                                issues.Add(new(PreflightSeverity.Error,
                                    $"زیرسؤال {sub.Label} در سؤال {question.Number} تک‌پاسخی است اما چند پاسخ صحیح دارد.",
                                    question.Id, question.Number));
                            if (sub.CorrectOptionIndices.Count == 0)
                                issues.Add(new(PreflightSeverity.Warning,
                                    $"برای زیرسؤال {sub.Label} در سؤال {question.Number} کلید پاسخ انتخاب نشده است.",
                                    question.Id, question.Number));
                        }
                    }
                    else
                    {
                        if (question.OptionCount is < 2 or > 8)
                            issues.Add(new(PreflightSeverity.Error,
                                $"تعداد گزینه‌های سؤال {question.Number} باید بین ۲ تا ۸ باشد.",
                                question.Id, question.Number));

                        var visibleQuestionText = ReadQuestionText(question);
                        var markedOptions = Regex.Matches(
                            visibleQuestionText,
                            @"(?:◯|☐)\s*(?:الف|ب|ج|د|هـ|و|ز|ح)\)")
                            .Count;
                        if (question.Options.Count < 2 && markedOptions < 2)
                            issues.Add(new(PreflightSeverity.Warning,
                                $"سؤال چندگزینه‌ای {question.Number} کمتر از دو گزینه قابل تشخیص دارد.",
                                question.Id, question.Number));

                        if (question.CorrectOptionIndices.Any(index => index < 0 || index >= question.OptionCount))
                            issues.Add(new(PreflightSeverity.Error,
                                $"کلید سؤال {question.Number} به گزینه‌ای خارج از محدوده اشاره می‌کند.",
                                question.Id, question.Number));
                        if (!question.AllowMultipleAnswers && question.CorrectOptionIndices.Distinct().Count() > 1)
                            issues.Add(new(PreflightSeverity.Error,
                                $"سؤال {question.Number} تک‌پاسخی است اما بیش از یک پاسخ صحیح دارد.",
                                question.Id, question.Number));
                        if (question.CorrectOptionIndices.Count == 0)
                            issues.Add(new(PreflightSeverity.Warning,
                                $"برای سؤال چندگزینه‌ای {question.Number} پاسخ صحیح مشخص نشده است.",
                                question.Id, question.Number));
                    }
                }

                if (question.Kind == QuestionKind.TrueFalse)
                {
                    if (question.SubQuestions is { Count: > 0 })
                    {
                        foreach (var sub in question.SubQuestions.Where(item => !item.CorrectBooleanAnswer.HasValue))
                            issues.Add(new(PreflightSeverity.Warning,
                                $"کلید درست/نادرست زیرسؤال {sub.Label} در سؤال {question.Number} تعیین نشده است.",
                                question.Id, question.Number));
                    }
                    else if (question.CorrectBooleanAnswer is null)
                    {
                        issues.Add(new(PreflightSeverity.Warning,
                            $"پاسخ صحیح سؤال درست/نادرست {question.Number} تعیین نشده است.",
                            question.Id, question.Number));
                    }
                }

                if (question.Kind == QuestionKind.Matching)
                {
                    if (question.SubQuestions is { Count: > 0 })
                    {
                        if (question.SubQuestions.Count < 2 || question.MatchingRightItems.Count < 2)
                            issues.Add(new(PreflightSeverity.Error,
                                $"سؤال وصل‌کردنی {question.Number} باید حداقل دو مورد در هر ستون داشته باشد.",
                                question.Id, question.Number));
                        if (question.SubQuestions.Count != question.MatchingRightItems.Count)
                            issues.Add(new(PreflightSeverity.Error,
                                $"تعداد موارد دو ستون سؤال وصل‌کردنی {question.Number} باید برابر باشد.",
                                question.Id, question.Number));
                        for (var index = 0; index < question.SubQuestions.Count; index++)
                        {
                            var mapped = question.SubQuestions[index].CorrectRightItemIndex;
                            if (mapped.HasValue && (mapped.Value < 0 || mapped.Value >= question.MatchingRightItems.Count))
                                issues.Add(new(PreflightSeverity.Error,
                                    $"کلید جفت‌سازی مورد {question.SubQuestions[index].Label} در سؤال {question.Number} معتبر نیست.",
                                    question.Id, question.Number));
                        }
                    }
                    else if (question.OptionCount is < 2 or > 8)
                    {
                        issues.Add(new(PreflightSeverity.Error,
                            $"تعداد جفت‌های سؤال وصل‌کردنی {question.Number} باید بین ۲ تا ۸ باشد.",
                            question.Id, question.Number));
                    }
                }
                if (question.Kind == QuestionKind.FourImageChoice &&
                    question.ImageOptions.Count(option => !string.IsNullOrWhiteSpace(option.ImageBase64)) < 2)
                    issues.Add(new(PreflightSeverity.Warning,
                        $"سؤال تصویری {question.Number} کمتر از دو تصویر گزینه دارد.",
                        question.Id, question.Number));

                foreach (var option in question.ImageOptions.Where(option => !string.IsNullOrWhiteSpace(option.ImageBase64)))
                {
                    if (!IsValidImage(option.ImageBase64!))
                        issues.Add(new(PreflightSeverity.Error,
                            $"تصویر گزینه «{option.Label}» در سؤال {question.Number} قابل خواندن نیست.",
                            question.Id, question.Number));
                }

                if (!string.IsNullOrWhiteSpace(question.RichContentPackageBase64))
                {
                    try
                    {
                        var bytes = Convert.FromBase64String(question.RichContentPackageBase64);
                        using var stream = new MemoryStream(bytes);
                        var document = new FlowDocument();
                        new TextRange(document.ContentStart, document.ContentEnd).Load(stream, DataFormats.XamlPackage);
                        ValidateRichBlocks(document.Blocks, question, issues);
                    }
                    catch (Exception exception) when (exception is FormatException or InvalidOperationException or XamlParseException)
                    {
                        issues.Add(new(PreflightSeverity.Error,
                            $"محتوای غنی سؤال {question.Number} خراب یا ناسازگار است.",
                            question.Id, question.Number));
                    }
                }
            }
        }

        var assigned = MarkCalculator.SumAssignedMarks(exam);
        if (assigned > exam.TotalMarks)
            issues.Add(new(PreflightSeverity.Error,
                $"مجموع بارم سؤال‌ها ({assigned}) از نمره کل ({exam.TotalMarks}) بیشتر است."));
        else if (assigned < exam.TotalMarks)
            issues.Add(new(PreflightSeverity.Warning,
                $"هنوز {exam.TotalMarks - assigned} نمره از بارم کل تخصیص نیافته است."));

        foreach (var answer in exam.AnswerKey)
        {
            if (string.IsNullOrWhiteSpace(answer.Answer))
                continue;
            if (answer.QuestionId is null && !questions.Any(question => question.Number == answer.QuestionNumber))
                issues.Add(new(PreflightSeverity.Warning,
                    $"پاسخ‌نامه به سؤال شماره {answer.QuestionNumber} متصل نیست."));
        }

        return issues;
    }

    private static string ReadQuestionText(QuestionItem question)
    {
        if (!string.IsNullOrWhiteSpace(question.RichContentPackageBase64))
        {
            try
            {
                var bytes = Convert.FromBase64String(question.RichContentPackageBase64);
                using var stream = new MemoryStream(bytes);
                var document = new FlowDocument();
                new TextRange(document.ContentStart, document.ContentEnd).Load(stream, DataFormats.XamlPackage);
                return new TextRange(document.ContentStart, document.ContentEnd).Text;
            }
            catch (Exception exception) when (
                exception is FormatException or InvalidOperationException or XamlParseException)
            {
                // Fall back to the plain prompt so the validator still reports a useful content issue.
            }
        }

        return string.Join(Environment.NewLine, new[] { question.Prompt }.Concat(question.Parts).Concat(question.Options));
    }

    private static bool IsValidRichContentPackage(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64))
            return false;

        try
        {
            var bytes = Convert.FromBase64String(base64);
            using var stream = new MemoryStream(bytes);
            var document = new FlowDocument();
            new TextRange(document.ContentStart, document.ContentEnd).Load(stream, DataFormats.XamlPackage);
            return new TextRange(document.ContentStart, document.ContentEnd).Text
                .Any(character => !char.IsWhiteSpace(character)) ||
                document.Blocks.OfType<Table>().Any(table =>
                    table.RowGroups.SelectMany(group => group.Rows).Any(row => row.Cells.Count > 0));
        }
        catch (Exception exception) when (exception is FormatException or InvalidOperationException or XamlParseException)
        {
            return false;
        }
    }

    private static bool IsValidImage(string base64)
    {
        try
        {
            var bytes = Convert.FromBase64String(base64);
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image.PixelWidth > 0 && image.PixelHeight > 0;
        }
        catch
        {
            return false;
        }
    }

    private static void ValidateRichBlocks(
        BlockCollection blocks,
        QuestionItem question,
        ICollection<PreflightIssue> issues)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Paragraph paragraph:
                    ValidateRichInlines(paragraph.Inlines, question, issues);
                    break;
                case Section section:
                    ValidateRichBlocks(section.Blocks, question, issues);
                    break;
                case System.Windows.Documents.List list:
                    foreach (var item in list.ListItems)
                        ValidateRichBlocks(item.Blocks, question, issues);
                    break;
                case Table table:
                    if (table.Columns.Count == 0 || table.RowGroups.SelectMany(group => group.Rows).Any(row => row.Cells.Count == 0))
                        issues.Add(new(PreflightSeverity.Warning,
                            $"جدول سؤال {question.Number} ساختار کامل ندارد.",
                            question.Id, question.Number));
                    foreach (var cell in table.RowGroups.SelectMany(group => group.Rows).SelectMany(row => row.Cells))
                        ValidateRichBlocks(cell.Blocks, question, issues);
                    break;
            }
        }
    }

    private static void ValidateRichInlines(
        InlineCollection inlines,
        QuestionItem question,
        ICollection<PreflightIssue> issues)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case Span span:
                    ValidateRichInlines(span.Inlines, question, issues);
                    break;
                case InlineUIContainer container when container.Child is Image image:
                    if (image.Source is null)
                        issues.Add(new(PreflightSeverity.Error,
                            $"تصویر داخل سؤال {question.Number} منبع معتبر ندارد.",
                            question.Id, question.Number));
                    break;
            }
        }
    }
}
