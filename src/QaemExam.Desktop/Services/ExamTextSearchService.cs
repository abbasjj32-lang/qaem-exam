using System.IO;
using System.Windows;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Documents;
using System.Windows.Markup;
using QaemExam.Domain.Models;

namespace QaemExam.Desktop.Services;

public static class ExamTextSearchService
{
    public static int ReplaceAll(ExamDocument exam, string searchText, string replacement, bool matchCase = false)
    {
        ArgumentNullException.ThrowIfNull(exam);
        if (string.IsNullOrEmpty(searchText))
            throw new ArgumentException("متن جست‌وجو نمی‌تواند خالی باشد.", nameof(searchText));

        var count = 0;
        count += ReplaceStringProperty(exam, nameof(ExamDocument.Title), searchText, replacement, matchCase);
        count += ReplaceStringProperties(exam.Letterhead, searchText, replacement, matchCase);

        foreach (var section in exam.Sections)
        {
            section.Title = ReplaceText(section.Title, searchText, replacement, matchCase, ref count);
            foreach (var question in section.Questions)
            {
                question.Prompt = ReplaceText(question.Prompt, searchText, replacement, matchCase, ref count);
                for (var index = 0; index < question.Parts.Count; index++)
                    question.Parts[index] = ReplaceText(question.Parts[index], searchText, replacement, matchCase, ref count);
                for (var index = 0; index < question.Options.Count; index++)
                    question.Options[index] = ReplaceText(question.Options[index], searchText, replacement, matchCase, ref count);

                foreach (var imageOption in question.ImageOptions)
                    imageOption.Label = ReplaceText(imageOption.Label, searchText, replacement, matchCase, ref count);

                count += ReplaceRichContent(question, searchText, replacement, matchCase);
            }
        }

        foreach (var answer in exam.AnswerKey)
            answer.Answer = ReplaceText(answer.Answer, searchText, replacement, matchCase, ref count);

        return count;
    }

    private static int ReplaceStringProperty(object target, string propertyName, string search, string replacement, bool matchCase)
    {
        var property = target.GetType().GetProperty(propertyName);
        if (property?.PropertyType != typeof(string) || !property.CanRead || !property.CanWrite)
            return 0;

        var count = 0;
        var current = property.GetValue(target) as string ?? string.Empty;
        property.SetValue(target, ReplaceText(current, search, replacement, matchCase, ref count));
        return count;
    }

    private static int ReplaceStringProperties(object target, string search, string replacement, bool matchCase)
    {
        var count = 0;
        foreach (var property in target.GetType().GetProperties())
        {
            if (property.PropertyType != typeof(string) || !property.CanRead || !property.CanWrite)
                continue;

            var current = property.GetValue(target) as string;
            if (string.IsNullOrEmpty(current))
                continue;

            property.SetValue(target, ReplaceText(current, search, replacement, matchCase, ref count));
        }

        return count;
    }

    private static string ReplaceText(
        string? source,
        string search,
        string replacement,
        bool matchCase,
        ref int count)
    {
        if (string.IsNullOrEmpty(source))
            return source ?? string.Empty;

        var options = RegexOptions.CultureInvariant | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
        var localCount = 0;
        var result = Regex.Replace(source, Regex.Escape(search), _ =>
        {
            localCount++;
            return replacement;
        }, options);
        count += localCount;
        return result;
    }

    private static int ReplaceRichContent(QuestionItem question, string search, string replacement, bool matchCase)
    {
        if (string.IsNullOrWhiteSpace(question.RichContentPackageBase64))
            return 0;

        try
        {
            var bytes = Convert.FromBase64String(question.RichContentPackageBase64);
            using var input = new MemoryStream(bytes);
            var document = new FlowDocument();
            new TextRange(document.ContentStart, document.ContentEnd).Load(input, DataFormats.XamlPackage);

            var count = ReplaceBlocks(document.Blocks, search, replacement, matchCase);
            if (count == 0)
                return 0;

            using var output = new MemoryStream();
            new TextRange(document.ContentStart, document.ContentEnd).Save(output, DataFormats.XamlPackage);
            question.RichContentPackageBase64 = Convert.ToBase64String(output.ToArray());
            return count;
        }
        catch (Exception exception) when (exception is FormatException or XamlParseException)
        {
            // Preserve a legacy or unsupported rich-content package without corrupting it.
            return 0;
        }
    }

    private static int ReplaceBlocks(BlockCollection blocks, string search, string replacement, bool matchCase)
    {
        var count = 0;
        foreach (var block in blocks.ToList())
        {
            switch (block)
            {
                case Paragraph paragraph:
                    var inlineCount = ReplaceInlines(paragraph.Inlines, search, replacement, matchCase);
                    count += inlineCount;
                    if (inlineCount == 0)
                        count += ReplaceParagraphFallback(paragraph, search, replacement, matchCase);
                    break;
                case Section section:
                    count += ReplaceBlocks(section.Blocks, search, replacement, matchCase);
                    break;
                case System.Windows.Documents.List list:
                    foreach (var item in list.ListItems.ToList())
                        count += ReplaceBlocks(item.Blocks, search, replacement, matchCase);
                    break;
                case Table table:
                    foreach (var cell in table.RowGroups.ToList().SelectMany(group => group.Rows.ToList()).SelectMany(row => row.Cells.ToList()).ToList())
                        count += ReplaceBlocks(cell.Blocks, search, replacement, matchCase);
                    break;
            }
        }
        return count;
    }

    private static int ReplaceParagraphFallback(
        Paragraph paragraph,
        string search,
        string replacement,
        bool matchCase)
    {
        var range = new TextRange(paragraph.ContentStart, paragraph.ContentEnd);
        var originalText = range.Text;
        var count = 0;
        var updatedText = ReplaceText(originalText, search, replacement, matchCase, ref count);
        if (count == 0)
            return 0;

        // Some clipboard-originated XAML contains text-bearing inline containers
        // that are not exposed as Run nodes. Keep paragraph-level typography while
        // replacing that paragraph's visible text instead of silently missing it.
        var firstRun = paragraph.Inlines.OfType<Run>().FirstOrDefault();
        var run = new Run(updatedText)
        {
            FontFamily = firstRun?.FontFamily ?? paragraph.FontFamily,
            FontSize = firstRun?.FontSize ?? paragraph.FontSize,
            FontWeight = firstRun?.FontWeight ?? paragraph.FontWeight,
            FontStyle = firstRun?.FontStyle ?? paragraph.FontStyle,
            Foreground = firstRun?.Foreground ?? paragraph.Foreground,
            Background = firstRun?.Background ?? paragraph.Background
        };
        paragraph.Inlines.Clear();
        paragraph.Inlines.Add(run);
        return count;
    }

    private static int ReplaceInlines(InlineCollection inlines, string search, string replacement, bool matchCase)
    {
        var count = 0;
        var consecutiveRuns = new List<Run>();

        void FlushRuns()
        {
            if (consecutiveRuns.Count == 0)
                return;
            count += ReplaceAcrossRuns(consecutiveRuns, search, replacement, matchCase);
            consecutiveRuns.Clear();
        }

        void CollectRuns(InlineCollection source)
        {
            foreach (var inline in source.ToList())
            {
                switch (inline)
                {
                    case Run run:
                        consecutiveRuns.Add(run);
                        break;
                    case Span span:
                        // Formatting spans do not break textual continuity: Word may store
                        // one visible phrase across multiple differently-styled runs.
                        CollectRuns(span.Inlines);
                        break;
                    default:
                        // Images, line breaks and other non-text inlines remain hard boundaries.
                        FlushRuns();
                        break;
                }
            }
        }

        CollectRuns(inlines);
        FlushRuns();
        return count;
    }

    private static int ReplaceAcrossRuns(IReadOnlyList<Run> runs, string search, string replacement, bool matchCase)
    {
        if (runs.Count == 0)
            return 0;

        var text = string.Concat(runs.Select(run => run.Text));
        if (text.Length == 0)
            return 0;

        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var matchStarts = new List<int>();
        var searchOffset = 0;
        while (searchOffset <= text.Length - search.Length)
        {
            var matchIndex = text.IndexOf(search, searchOffset, comparison);
            if (matchIndex < 0)
                break;
            matchStarts.Add(matchIndex);
            searchOffset = matchIndex + search.Length;
        }

        if (matchStarts.Count == 0)
            return 0;

        var starts = new int[runs.Count];
        var cursor = 0;
        for (var index = 0; index < runs.Count; index++)
        {
            starts[index] = cursor;
            cursor += runs[index].Text.Length;
        }

        for (var matchIndex = matchStarts.Count - 1; matchIndex >= 0; matchIndex--)
        {
            var start = matchStarts[matchIndex];
            var end = start + search.Length;
            var startRunIndex = FindRunIndex(starts, runs, start);
            var endRunIndex = FindRunIndex(starts, runs, end - 1);
            var startOffset = start - starts[startRunIndex];
            var endOffset = end - starts[endRunIndex];

            if (startRunIndex == endRunIndex)
            {
                var value = runs[startRunIndex].Text;
                runs[startRunIndex].Text = value[..startOffset] + replacement + value[endOffset..];
                continue;
            }

            var firstRun = runs[startRunIndex];
            var lastRun = runs[endRunIndex];
            firstRun.Text = firstRun.Text[..startOffset] + replacement;
            lastRun.Text = lastRun.Text[endOffset..];
            for (var runIndex = startRunIndex + 1; runIndex < endRunIndex; runIndex++)
                runs[runIndex].Text = string.Empty;
        }

        return matchStarts.Count;
    }

    private static int FindRunIndex(IReadOnlyList<int> starts, IReadOnlyList<Run> runs, int offset)
    {
        for (var index = runs.Count - 1; index >= 0; index--)
        {
            if (offset >= starts[index] && offset < starts[index] + runs[index].Text.Length)
                return index;
        }

        return runs.Count - 1;
    }
}
