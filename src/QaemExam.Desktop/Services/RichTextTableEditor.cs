using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using QaemExam.Rendering;

namespace QaemExam.Desktop.Services;

/// <summary>
/// Structural editing helpers for tables embedded in the question RichTextBox.
/// All operations mutate the editor's existing FlowDocument so the normal autosave,
/// undo snapshot and preview pipeline continues to capture the changes.
/// </summary>
public static class RichTextTableEditor
{
    private static readonly Brush DefaultBorder = new SolidColorBrush(Color.FromRgb(155, 170, 185));

    public static bool InsertTable(RichTextBox editor, int rows = 2, int columns = 2)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (rows is < 1 or > 20 || columns is < 1 or > 12)
            throw new ArgumentOutOfRangeException(nameof(rows), "جدول باید بین ۱ تا ۲۰ ردیف و ۱ تا ۱۲ ستون داشته باشد.");

        editor.Focus();
        if (!editor.Selection.IsEmpty)
            editor.Selection.Text = string.Empty;

        var paragraph = editor.CaretPosition.Paragraph
            ?? editor.Document.Blocks.OfType<Paragraph>().LastOrDefault();

        if (paragraph is null)
        {
            paragraph = new Paragraph(new Run(string.Empty))
            {
                FlowDirection = FlowDirection.RightToLeft,
                TextAlignment = TextAlignment.Right
            };
            editor.Document.Blocks.Add(paragraph);
        }

        var table = new Table
        {
            CellSpacing = 0,
            FlowDirection = FlowDirection.RightToLeft
        };

        for (var column = 0; column < columns; column++)
            table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });

        var group = new TableRowGroup();
        for (var rowIndex = 0; rowIndex < rows; rowIndex++)
        {
            var row = new TableRow();
            for (var columnIndex = 0; columnIndex < columns; columnIndex++)
                row.Cells.Add(CreateCell());
            group.Rows.Add(row);
        }
        table.RowGroups.Add(group);
        ConfigureTablePagination(table);

        switch (paragraph.Parent)
        {
            case FlowDocument document:
                document.Blocks.InsertAfter(paragraph, table);
                break;
            case TableCell parentCell:
                parentCell.Blocks.InsertAfter(paragraph, table);
                break;
            case Section section:
                section.Blocks.InsertAfter(paragraph, table);
                break;
            case ListItem listItem:
                listItem.Blocks.InsertAfter(paragraph, table);
                break;
            default:
                editor.Document.Blocks.Add(table);
                break;
        }

        editor.CaretPosition = group.Rows.First().Cells.First().ContentStart;
        return true;
    }

    public static bool AddRow(RichTextBox editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (!TryGetContext(editor, out var context) || !IsSimpleGrid(context.Table))
            return false;

        var columnCount = Math.Max(context.Table.Columns.Count,
            context.Table.RowGroups.SelectMany(group => group.Rows).Max(row => row.Cells.Count));
        columnCount = Math.Max(1, columnCount);

        var newRow = new TableRow();
        for (var column = 0; column < columnCount; column++)
        {
            var template = context.Row.Cells.Cast<TableCell>()
                .ElementAtOrDefault(Math.Min(column, context.Row.Cells.Count - 1));
            newRow.Cells.Add(CreateCell(template));
        }

        var currentRowIndex = context.RowGroup.Rows.IndexOf(context.Row);
        context.RowGroup.Rows.Insert(currentRowIndex + 1, newRow);
        ConfigureTablePagination(context.Table);
        editor.CaretPosition = newRow.Cells.ElementAt(Math.Min(context.ColumnIndex, newRow.Cells.Count - 1)).ContentStart;
        return true;
    }

    public static bool DeleteRow(RichTextBox editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (!TryGetContext(editor, out var context) || !IsSimpleGrid(context.Table))
            return false;

        var rows = context.RowGroup.Rows.Cast<TableRow>().ToList();
        if (rows.Count <= 1)
        {
            foreach (var cell in context.Row.Cells)
                ClearCell(cell);
            ConfigureTablePagination(context.Table);
            editor.CaretPosition = context.Row.Cells.First().ContentStart;
            return true;
        }

        var rowIndex = rows.IndexOf(context.Row);
        context.RowGroup.Rows.Remove(context.Row);
        var remainingRows = context.RowGroup.Rows.Cast<TableRow>().ToList();
        var targetRow = remainingRows.ElementAt(Math.Min(rowIndex, remainingRows.Count - 1));
        var targetCell = targetRow.Cells.ElementAt(Math.Min(context.ColumnIndex, targetRow.Cells.Count - 1));
        ConfigureTablePagination(context.Table);
        editor.CaretPosition = targetCell.ContentStart;
        return true;
    }

    public static bool AddColumn(RichTextBox editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (!TryGetContext(editor, out var context) || !IsSimpleGrid(context.Table))
            return false;

        context.Table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        TableCell? selectedCell = null;

        foreach (var row in context.Table.RowGroups.SelectMany(group => group.Rows))
        {
            var template = row.Cells.LastOrDefault();
            var cell = CreateCell(template);
            row.Cells.Add(cell);
            if (ReferenceEquals(row, context.Row))
                selectedCell = cell;
        }

        ConfigureTablePagination(context.Table);
        if (selectedCell is not null)
            editor.CaretPosition = selectedCell.ContentStart;
        return true;
    }

    public static bool DeleteColumn(RichTextBox editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (!TryGetContext(editor, out var context) || !IsSimpleGrid(context.Table))
            return false;

        var rows = context.Table.RowGroups.SelectMany(group => group.Rows).ToList();
        var canRemoveColumn = rows.Any(row => row.Cells.Count > 1);
        if (!canRemoveColumn)
        {
            foreach (var row in rows)
                foreach (var cell in row.Cells)
                    ClearCell(cell);
            ConfigureTablePagination(context.Table);
            editor.CaretPosition = context.Cell.ContentStart;
            return true;
        }

        foreach (var row in rows)
        {
            if (row.Cells.Count <= 1)
                continue;

            var index = Math.Min(context.ColumnIndex, row.Cells.Count - 1);
            row.Cells.Remove(row.Cells.ElementAt(index));
        }

        if (context.Table.Columns.Count > 1)
        {
            var columnIndex = Math.Min(context.ColumnIndex, context.Table.Columns.Count - 1);
            context.Table.Columns.Remove(context.Table.Columns.ElementAt(columnIndex));
        }

        var targetCell = context.Row.Cells.ElementAt(Math.Min(context.ColumnIndex, context.Row.Cells.Count - 1));
        ConfigureTablePagination(context.Table);
        editor.CaretPosition = targetCell.ContentStart;
        return true;
    }

    public static bool MergeWithNextCell(RichTextBox editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (!TryGetContext(editor, out var context) || !IsSimpleGrid(context.Table))
            return false;
        if (context.ColumnIndex >= context.Row.Cells.Count - 1)
            return false;

        var nextCell = context.Row.Cells[context.ColumnIndex + 1];
        if (nextCell.RowSpan != 1 || nextCell.ColumnSpan != 1)
            return false;

        if (context.Cell.Blocks.Count == 1 &&
            context.Cell.Blocks.FirstBlock is Paragraph paragraph &&
            string.IsNullOrWhiteSpace(new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text))
            context.Cell.Blocks.Clear();

        foreach (var block in nextCell.Blocks.ToList())
        {
            nextCell.Blocks.Remove(block);
            context.Cell.Blocks.Add(block);
        }

        context.Cell.ColumnSpan = 2;
        context.Row.Cells.RemoveAt(context.ColumnIndex + 1);
        ConfigureTablePagination(context.Table);
        editor.CaretPosition = context.Cell.ContentStart;
        return true;
    }

    public static bool SplitCell(RichTextBox editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (!TryGetContext(editor, out var context))
            return false;

        var span = context.Cell.ColumnSpan;
        if (span <= 1 || context.Cell.RowSpan != 1)
            return false;

        var rows = context.Table.RowGroups.SelectMany(group => group.Rows).ToList();
        if (rows.Any(row => row.Cells.Any(cell => cell.RowSpan != 1)) ||
            context.Row.Cells.Cast<TableCell>().Sum(cell => cell.ColumnSpan) != context.Table.Columns.Count)
            return false;

        var insertAt = context.Row.Cells.IndexOf(context.Cell) + 1;
        var styleTemplate = context.Cell;
        context.Cell.ColumnSpan = 1;

        for (var index = 1; index < span; index++)
        {
            var newCell = CreateCell(styleTemplate);
            newCell.TextAlignment = styleTemplate.TextAlignment;
            context.Row.Cells.Insert(insertAt++, newCell);
        }

        ConfigureTablePagination(context.Table);
        editor.CaretPosition = context.Cell.ContentStart;
        return true;
    }

    public static bool ApplyTablePreset(RichTextBox editor, string preset)
    {
        ArgumentNullException.ThrowIfNull(editor);
        var table = GetSelectedTable(editor);
        if (table is null)
            return false;

        var rows = table.RowGroups.SelectMany(group => group.Rows).ToList();
        if (rows.Count == 0)
            return false;

        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            foreach (var cell in rows[rowIndex].Cells)
            {
                var isHeader = rowIndex == 0;
                var shade = preset switch
                {
                    "comparison" => isHeader
                        ? "#E9EDF2"
                        : rowIndex % 2 == 0 ? "#F5F8FB" : "#FFFFFF",
                    "answer" => isHeader ? "#E6F3E9" : rowIndex % 2 == 0 ? "#F4FAF5" : "#FFFFFF",
                    "science" => isHeader ? "#E8F0E8" : "#FFFFFF",
                    _ => isHeader ? "#E8F2FC" : "#FFFFFF"
                };

                cell.Background = new SolidColorBrush(Color.FromRgb(
                    Convert.ToByte(shade.Substring(1, 2), 16),
                    Convert.ToByte(shade.Substring(3, 2), 16),
                    Convert.ToByte(shade.Substring(5, 2), 16)));
                cell.Padding = new Thickness(isHeader ? 6 : 5);
                cell.TextAlignment = isHeader ? TextAlignment.Center : TextAlignment.Right;
                ApplyAlignment(cell.Blocks, cell.TextAlignment);

                var style = preset == "science" && isHeader ? "double" : "single";
                var color = preset switch
                {
                    "answer" => "#6F9475",
                    "science" => "#6F8272",
                    "comparison" => "#929EAA",
                    _ => "#8399AF"
                };
                SetCellBorder(cell, "all", style, color, isHeader && style == "double" ? 1.2 : 0.8);
            }
        }

        ConfigureTablePagination(table);
        return true;
    }

    public static bool SetSelectedCellAlignment(RichTextBox editor, TextAlignment alignment)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (!TryGetContext(editor, out var context))
            return false;

        context.Cell.TextAlignment = alignment;
        ApplyAlignment(context.Cell.Blocks, alignment);
        return true;
    }

    public static bool SetSelectedCellBackground(RichTextBox editor, string preset)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (!TryGetContext(editor, out var context))
            return false;

        context.Cell.Background = preset switch
        {
            "grey" => new SolidColorBrush(Color.FromRgb(245, 247, 250)),
            "blue" => new SolidColorBrush(Color.FromRgb(232, 242, 252)),
            "yellow" => new SolidColorBrush(Color.FromRgb(255, 248, 220)),
            "green" => new SolidColorBrush(Color.FromRgb(232, 245, 233)),
            "white" => Brushes.White,
            _ => Brushes.White
        };
        return true;
    }

    public static bool SetSelectedCellBorderPreset(RichTextBox editor, string preset)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (!TryGetContext(editor, out var context))
            return false;

        var color = context.Cell.BorderBrush is SolidColorBrush solid
            ? $"#{solid.Color.R:X2}{solid.Color.G:X2}{solid.Color.B:X2}"
            : "#9BAAB9";
        var width = Math.Max(0.6, Math.Max(
            Math.Max(context.Cell.BorderThickness.Left, context.Cell.BorderThickness.Right),
            Math.Max(context.Cell.BorderThickness.Top, context.Cell.BorderThickness.Bottom)));

        return preset switch
        {
            "horizontal" => SetCellBorder(context.Cell, "horizontal", "single", color, width),
            "vertical" => SetCellBorder(context.Cell, "vertical", "single", color, width),
            "none" => SetCellBorder(context.Cell, "all", "none", color, 0),
            _ => SetCellBorder(context.Cell, "all", "single", color, width)
        };
    }

    public static bool SetSelectedCellBorder(
        RichTextBox editor,
        string side,
        string style,
        string color,
        double width)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (!TryGetContext(editor, out var context))
            return false;

        if (side is not ("all" or "top" or "right" or "bottom" or "left"))
            throw new ArgumentOutOfRangeException(nameof(side));
        if (style is not ("none" or "single" or "double" or "triple"))
            throw new ArgumentOutOfRangeException(nameof(style));
        if (!double.IsFinite(width) || width is < 0 or > 12)
            throw new ArgumentOutOfRangeException(nameof(width));

        return SetCellBorder(context.Cell, side, style, color, width);
    }

    private static bool SetCellBorder(TableCell cell, string side, string style, string color, double width)
    {
        var normalizedColor = TableCellBorderMetadataStore.NormalizeColor(color);
        var brush = new SolidColorBrush(Color.FromRgb(
            Convert.ToByte(normalizedColor.Substring(0, 2), 16),
            Convert.ToByte(normalizedColor.Substring(2, 2), 16),
            Convert.ToByte(normalizedColor.Substring(4, 2), 16)));
        var current = TableCellBorderMetadataStore.TryRead(cell.Tag, out var existing)
            ? existing
            : new TableCellBorderMetadata(
                TableCellBorderMetadataStore.CreateDefault(cell.BorderThickness.Top, GetColor(cell.BorderBrush)),
                TableCellBorderMetadataStore.CreateDefault(cell.BorderThickness.Right, GetColor(cell.BorderBrush)),
                TableCellBorderMetadataStore.CreateDefault(cell.BorderThickness.Bottom, GetColor(cell.BorderBrush)),
                TableCellBorderMetadataStore.CreateDefault(cell.BorderThickness.Left, GetColor(cell.BorderBrush)));

        var updated = new TableCellBorderEdge(style, normalizedColor, style == "none" ? 0 : width);
        var next = side switch
        {
            "top" => current with { Top = updated },
            "right" => current with { Right = updated },
            "bottom" => current with { Bottom = updated },
            "left" => current with { Left = updated },
            "horizontal" => current with { Top = updated, Bottom = updated },
            "vertical" => current with { Left = updated, Right = updated },
            _ => new TableCellBorderMetadata(updated, updated, updated, updated)
        };

        cell.Tag = TableCellBorderMetadataStore.Write(next);
        cell.BorderBrush = brush;
        cell.BorderThickness = new Thickness(
            VisualThickness(next.Left), VisualThickness(next.Top),
            VisualThickness(next.Right), VisualThickness(next.Bottom));
        return true;
    }

    private static string GetColor(Brush brush) =>
        brush is SolidColorBrush solid
            ? $"{solid.Color.R:X2}{solid.Color.G:X2}{solid.Color.B:X2}"
            : "9BAAB9";

    private static double VisualThickness(TableCellBorderEdge edge) =>
        edge.Style == "none" ? 0 : Math.Max(0.1, edge.Width);

    public static bool SetSelectedCellPadding(RichTextBox editor, double padding)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (!TryGetContext(editor, out var context))
            return false;
        if (!double.IsFinite(padding) || padding is < 0 or > 24)
            throw new ArgumentOutOfRangeException(nameof(padding));

        context.Cell.Padding = new Thickness(padding);
        return true;
    }

    public static bool SupportsStructuralEditing(RichTextBox editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        return TryGetContext(editor, out var context) && IsSimpleGrid(context.Table);
    }

    public static Table? GetSelectedTable(RichTextBox editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        var pointer = editor.Selection.IsEmpty ? editor.CaretPosition : editor.Selection.Start;
        var cell = FindAncestor<TableCell>(pointer.Parent);
        return cell is null ? null : FindAncestor<Table>(cell);
    }

    private static bool TryGetContext(RichTextBox editor, out TableContext context)
    {
        context = default;
        var pointer = editor.Selection.IsEmpty ? editor.CaretPosition : editor.Selection.Start;
        var cell = FindAncestor<TableCell>(pointer.Parent);
        if (cell is null)
            return false;

        var row = FindAncestor<TableRow>(cell);
        var rowGroup = FindAncestor<TableRowGroup>(row);
        var table = FindAncestor<Table>(rowGroup);
        if (row is null || rowGroup is null || table is null)
            return false;

        var columnIndex = row.Cells.Cast<TableCell>().TakeWhile(item => !ReferenceEquals(item, cell)).Count();
        if (columnIndex >= row.Cells.Count)
            return false;

        context = new TableContext(table, rowGroup, row, cell, columnIndex);
        return true;
    }

    private static bool IsSimpleGrid(Table table)
    {
        var rows = table.RowGroups.SelectMany(group => group.Rows).ToList();
        var columnCount = table.Columns.Count;
        return rows.Count > 0 && columnCount > 0 &&
            rows.All(row => row.Cells.Count == columnCount &&
                row.Cells.All(cell => cell.ColumnSpan == 1 && cell.RowSpan == 1));
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
                return match;

            current = current switch
            {
                FrameworkContentElement contentElement => contentElement.Parent,
                FrameworkElement element => element.Parent,
                _ => LogicalTreeHelper.GetParent(current)
            };
        }

        return null;
    }

    private static TableCell CreateCell(TableCell? template = null)
    {
        var cell = new TableCell
        {
            FlowDirection = FlowDirection.RightToLeft,
            BorderBrush = template?.BorderBrush ?? DefaultBorder,
            BorderThickness = template?.BorderThickness ?? new Thickness(0.6),
            Padding = template?.Padding ?? new Thickness(5),
            Background = template?.Background ?? Brushes.White,
            Tag = template?.Tag,
            TextAlignment = template?.TextAlignment ?? TextAlignment.Right,
            KeepTogether = true
        };
        cell.Blocks.Add(new Paragraph(new Run(string.Empty))
        {
            FlowDirection = FlowDirection.RightToLeft,
            TextAlignment = TextAlignment.Right,
            Margin = new Thickness(0)
        });
        return cell;
    }

    private static void ApplyAlignment(BlockCollection blocks, TextAlignment alignment)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Paragraph paragraph:
                    paragraph.TextAlignment = alignment;
                    break;
                case Section section:
                    ApplyAlignment(section.Blocks, alignment);
                    break;
                case System.Windows.Documents.List list:
                    foreach (var item in list.ListItems)
                        ApplyAlignment(item.Blocks, alignment);
                    break;
                case Table nestedTable:
                    foreach (var cell in nestedTable.RowGroups.SelectMany(group => group.Rows)
                                 .SelectMany(row => row.Cells))
                    {
                        cell.TextAlignment = alignment;
                        ApplyAlignment(cell.Blocks, alignment);
                    }
                    break;
            }
        }
    }

    public static void ConfigureTablePagination(Table table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var cells = table.RowGroups.SelectMany(group => group.Rows)
            .SelectMany(row => row.Cells).ToList();

        for (var index = 0; index < cells.Count; index++)
        {
            var cell = cells[index];
            var isLastCell = index == cells.Count - 1;
            cell.KeepTogether = true;
            cell.KeepWithNext = !isLastCell;

            var paragraphs = EnumerateParagraphs(cell.Blocks).ToList();
            for (var paragraphIndex = 0; paragraphIndex < paragraphs.Count; paragraphIndex++)
            {
                paragraphs[paragraphIndex].KeepTogether = true;
                paragraphs[paragraphIndex].KeepWithNext =
                    paragraphIndex < paragraphs.Count - 1 || !isLastCell;
            }
        }
    }

    private static IEnumerable<Paragraph> EnumerateParagraphs(BlockCollection blocks)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Paragraph paragraph:
                    yield return paragraph;
                    break;
                case Section section:
                    foreach (var nested in EnumerateParagraphs(section.Blocks))
                        yield return nested;
                    break;
                case Table nestedTable:
                    foreach (var cell in nestedTable.RowGroups.SelectMany(group => group.Rows).SelectMany(row => row.Cells))
                        foreach (var nested in EnumerateParagraphs(cell.Blocks))
                            yield return nested;
                    break;
                case System.Windows.Documents.List list:
                    foreach (var item in list.ListItems)
                        foreach (var nested in EnumerateParagraphs(item.Blocks))
                            yield return nested;
                    break;
            }
        }
    }

    private static void ClearCell(TableCell cell)
    {
        cell.Blocks.Clear();
        cell.Blocks.Add(new Paragraph(new Run(string.Empty))
        {
            FlowDirection = FlowDirection.RightToLeft,
            TextAlignment = TextAlignment.Right,
            Margin = new Thickness(0)
        });
    }

    private readonly record struct TableContext(
        Table Table,
        TableRowGroup RowGroup,
        TableRow Row,
        TableCell Cell,
        int ColumnIndex);
}
