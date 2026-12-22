using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace QaemExam.Desktop.Services;

/// <summary>
/// Keeps question images inline in the document flow, so text wraps around the
/// image vertically without overlapping adjacent question content.
/// </summary>
public static class RichTextImageEditor
{
    private const double MinimumWidth = 28;
    private const double MaximumWidth = 1200;

    public static bool ResizeSelectedImage(RichTextBox editor, double scale)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (!double.IsFinite(scale) || scale is <= 0 or > 4)
            throw new ArgumentOutOfRangeException(nameof(scale));

        if (!TryFindSelectedImage(editor, out var image, out _))
            return false;

        var source = image.Source;
        if (source is null || source.Width <= 0 || source.Height <= 0)
            return false;

        var currentWidth = GetCurrentWidth(image);
        var availableWidth = GetAvailableWidth(editor);
        var nextWidth = Math.Clamp(currentWidth * scale, MinimumWidth, Math.Min(MaximumWidth, availableWidth));
        ApplySize(image, nextWidth, source.Width / source.Height);
        return true;
    }

    public static bool SetSelectedImageWidth(RichTextBox editor, double requestedWidth)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (!double.IsFinite(requestedWidth) || requestedWidth <= 0 || requestedWidth > MaximumWidth)
            throw new ArgumentOutOfRangeException(nameof(requestedWidth));

        if (!TryFindSelectedImage(editor, out var image, out _))
            return false;

        var source = image.Source;
        if (source is null || source.Width <= 0 || source.Height <= 0)
            return false;

        var width = Math.Clamp(requestedWidth, MinimumWidth, GetAvailableWidth(editor));
        ApplySize(image, width, source.Width / source.Height);
        return true;
    }

    public static bool FitSelectedImageToEditorWidth(RichTextBox editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (!TryFindSelectedImage(editor, out var image, out _))
            return false;

        var source = image.Source;
        if (source is null || source.Width <= 0 || source.Height <= 0)
            return false;

        var width = Math.Min(GetAvailableWidth(editor), Math.Max(MinimumWidth, source.Width));
        ApplySize(image, width, source.Width / source.Height);
        return true;
    }

    public static bool SetSelectedImageAlignment(RichTextBox editor, TextAlignment alignment)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (!TryFindSelectedImage(editor, out _, out var paragraph))
            return false;

        paragraph.TextAlignment = alignment;
        return true;
    }

    public static bool TryFindSelectedImage(
        RichTextBox editor,
        out Image image,
        out Paragraph paragraph)
    {
        ArgumentNullException.ThrowIfNull(editor);
        var pointer = editor.Selection.IsEmpty ? editor.CaretPosition : editor.Selection.Start;

        for (DependencyObject? current = pointer.Parent; current is not null; current = GetParent(current))
        {
            if (current is InlineUIContainer inline && inline.Child is Image inlineImage)
            {
                image = inlineImage;
                paragraph = FindAncestor<Paragraph>(inline) ?? inline.Parent as Paragraph
                    ?? new Paragraph();
                return paragraph.Parent is not null;
            }

            if (current is BlockUIContainer block && block.Child is Image blockImage)
            {
                image = blockImage;
                paragraph = block.Parent as Paragraph ?? new Paragraph();
                return paragraph.Parent is not null;
            }
        }

        foreach (var direction in new[] { LogicalDirection.Forward, LogicalDirection.Backward })
        {
            if (pointer.GetAdjacentElement(direction) is InlineUIContainer adjacent && adjacent.Child is Image adjacentImage)
            {
                var parentParagraph = FindAncestor<Paragraph>(adjacent);
                if (parentParagraph is null)
                    continue;

                image = adjacentImage;
                paragraph = parentParagraph;
                return true;
            }
        }

        image = null!;
        paragraph = null!;
        return false;
    }

    private static double GetCurrentWidth(Image image)
    {
        if (double.IsFinite(image.Width) && image.Width > 0)
            return image.Width;
        if (double.IsFinite(image.ActualWidth) && image.ActualWidth > 0)
            return image.ActualWidth;
        return image.Source?.Width ?? 180;
    }

    private static double GetAvailableWidth(RichTextBox editor)
    {
        var width = editor.ActualWidth;
        if (!double.IsFinite(width) || width <= 0)
            width = editor.Width;
        if (!double.IsFinite(width) || width <= 0)
            width = 440;

        return Math.Clamp(width - editor.Padding.Left - editor.Padding.Right - 28, 64, MaximumWidth);
    }

    private static void ApplySize(Image image, double width, double aspectRatio)
    {
        image.Width = width;
        image.Height = width / aspectRatio;
        image.MaxWidth = width;
        image.MaxHeight = 1200;
        image.Stretch = Stretch.Uniform;
        image.HorizontalAlignment = HorizontalAlignment.Center;
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
                return match;
            current = GetParent(current);
        }
        return null;
    }

    private static DependencyObject? GetParent(DependencyObject current) =>
        current switch
        {
            FrameworkContentElement content => content.Parent,
            FrameworkElement element => element.Parent,
            _ => LogicalTreeHelper.GetParent(current)
        };
}
