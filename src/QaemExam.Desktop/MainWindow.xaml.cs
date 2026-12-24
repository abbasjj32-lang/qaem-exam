using System.Globalization;
using System.IO;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using QaemExam.Domain.Models;
using QaemExam.Domain.Services;
using QaemExam.Infrastructure.Storage;
using QaemExam.Rendering;
using QaemExam.Desktop.Services;

namespace QaemExam.Desktop;

public partial class MainWindow : Window
{
    private readonly ExamDocumentBuilder _builder = new();
    private readonly ExamDocxExporter _docxExporter = new();
    private readonly FlowDocumentPdfExporter _pdfExporter = new();
    private readonly QexamFileStore _fileStore = new();
    private readonly ExamLibraryService _libraryService = new();
    private readonly QBankFileReader _qbankReader = new();
    private readonly QuestionLibraryStore _questionLibraryStore = new();
    private List<QuestionLibraryEntry> _questionLibraryEntries = [];
    private readonly ExamVersionHistoryStore _versionHistoryStore = new();
    private readonly ExamDocumentHistory _history = new();
    private QBankBank? _openedBank;
    private readonly DispatcherTimer _autosaveTimer = new();
    private readonly DispatcherTimer _previewTimer = new();
    private readonly Dictionary<string, RichTextBox> _paperEditors = new(StringComparer.Ordinal);
    private readonly HashSet<string> _dirtyPaperQuestions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextBox> _paperMarkEditors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextBox> _paperAnswerEditors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Image[]> _paperImagePreviews = new(StringComparer.Ordinal);
    private RichTextBox? _activePaperEditor;
    private bool _buildingPaper;
    private Point _questionDragStart;
    private Border? _questionDragSource;
    private bool _isDarkTheme;

    private RichTextBox ActiveQuestionEditor => _activePaperEditor ?? QuestionEditor;

    private static ContextMenu CreatePersianEditingContextMenu()
    {
        var menu = new ContextMenu { FlowDirection = FlowDirection.RightToLeft };
        var commands = new[]
        {
            ("برش", "Ctrl+X", ApplicationCommands.Cut),
            ("کپی", "Ctrl+C", ApplicationCommands.Copy),
            ("جای‌گذاری", "Ctrl+V", ApplicationCommands.Paste),
            ("بازگردانی", "Ctrl+Z", ApplicationCommands.Undo),
            ("تکرار", "Ctrl+Y", ApplicationCommands.Redo),
            ("انتخاب همه", "Ctrl+A", ApplicationCommands.SelectAll)
        };

        for (var index = 0; index < commands.Length; index++)
        {
            if (index == 3 || index == 5)
                menu.Items.Add(new Separator());

            var (header, gesture, command) = commands[index];
            menu.Items.Add(new MenuItem
            {
                Header = header,
                InputGestureText = gesture,
                Command = command,
                FlowDirection = FlowDirection.RightToLeft
            });
        }

        menu.Opened += (_, _) =>
        {
            foreach (var item in menu.Items.OfType<MenuItem>())
                item.CommandTarget = menu.PlacementTarget;
        };
        return menu;
    }

    private static void ApplyPersianEditingContextMenus(DependencyObject root)
    {
        var pending = new Stack<DependencyObject>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (current is TextBoxBase textInput)
            {
                textInput.ContextMenu = CreatePersianEditingContextMenu();
                textInput.AllowDrop = true;
            }

            foreach (var child in LogicalTreeHelper.GetChildren(current))
            {
                if (child is DependencyObject dependencyChild)
                    pending.Push(dependencyChild);
            }
        }
    }

    private readonly IReadOnlyList<string> _installedFonts;
    private ExamDocument _exam;
    private QuestionItem? _selectedQuestion;
    private QuestionSection? _selectedSection;
    private string? _currentFilePath;
    private bool _loadingUi;
    private bool _showAnswerKey;
    private bool _readyForEdits;
    private bool _updatingDateSelectors;
    private bool _hasPendingChanges;
    private bool _autoSaveInProgress;
    private bool _closeRequestedAfterAutoSave;
    private bool _closeAfterSaved;
    private bool _restoringHistory;

    private void ToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        _isDarkTheme = !_isDarkTheme;
        ApplyTheme(_isDarkTheme);
        ThemeToggleButton.Content = _isDarkTheme ? "حالت روشن" : "حالت تیره";
    }

    private void ApplyTheme(bool dark)
    {
        var windowColor = dark ? Color.FromRgb(17, 26, 39) : Color.FromRgb(241, 244, 248);
        var panelColor = dark ? Color.FromRgb(28, 41, 57) : Color.FromRgb(255, 255, 255);
        var controlColor = dark ? Color.FromRgb(40, 56, 75) : Color.FromRgb(255, 255, 255);
        var borderColor = dark ? Color.FromRgb(63, 79, 98) : Color.FromRgb(220, 228, 236);
        var textColor = dark ? Color.FromRgb(232, 238, 245) : Color.FromRgb(38, 59, 80);
        var inputTextColor = dark ? Color.FromRgb(245, 248, 252) : Color.FromRgb(23, 43, 61);
        var workspaceColor = dark ? Color.FromRgb(20, 31, 45) : Color.FromRgb(233, 238, 244);

        Background = new SolidColorBrush(windowColor);
        PaperWorkspaceScroll.Background = new SolidColorBrush(workspaceColor);

        ApplyThemeToChrome(CommandBarBorder, panelColor, controlColor, borderColor, textColor, inputTextColor);
        ApplyThemeToChrome(SidebarBorder, panelColor, controlColor, borderColor, textColor, inputTextColor);
        ApplyThemeToChrome(EditorToolsBorder, panelColor, controlColor, borderColor, textColor, inputTextColor);
        ApplyThemeToChrome(StatusBarBorder, panelColor, controlColor, borderColor, textColor, inputTextColor);
    }

    private static void ApplyThemeToChrome(
        DependencyObject root,
        Color panelColor,
        Color controlColor,
        Color borderColor,
        Color textColor,
        Color inputTextColor)
    {
        if (root is FrameworkElement element &&
            string.Equals(element.Tag as string, "PaperSurface", StringComparison.Ordinal))
            return;

        switch (root)
        {
            case Border border:
                border.Background = new SolidColorBrush(panelColor);
                border.BorderBrush = new SolidColorBrush(borderColor);
                break;
            case Panel panel:
                panel.Background = new SolidColorBrush(panelColor);
                break;
            case TextBlock textBlock:
                textBlock.Foreground = new SolidColorBrush(textColor);
                break;
            case TextBox textBox:
                textBox.Background = new SolidColorBrush(controlColor);
                textBox.Foreground = new SolidColorBrush(inputTextColor);
                textBox.BorderBrush = new SolidColorBrush(borderColor);
                textBox.CaretBrush = new SolidColorBrush(inputTextColor);
                break;
            case ComboBox comboBox:
                comboBox.Background = new SolidColorBrush(controlColor);
                comboBox.Foreground = new SolidColorBrush(inputTextColor);
                comboBox.BorderBrush = new SolidColorBrush(borderColor);
                break;
            case Button button:
                button.Background = new SolidColorBrush(controlColor);
                button.Foreground = new SolidColorBrush(textColor);
                button.BorderBrush = new SolidColorBrush(borderColor);
                break;
            case Menu menu:
                menu.Background = new SolidColorBrush(panelColor);
                menu.Foreground = new SolidColorBrush(textColor);
                break;
            case MenuItem menuItem:
                menuItem.Background = new SolidColorBrush(panelColor);
                menuItem.Foreground = new SolidColorBrush(textColor);
                break;
            case ListBox listBox:
                listBox.Background = new SolidColorBrush(controlColor);
                listBox.Foreground = new SolidColorBrush(textColor);
                listBox.BorderBrush = new SolidColorBrush(borderColor);
                break;
            case TreeView treeView:
                treeView.Background = new SolidColorBrush(controlColor);
                treeView.Foreground = new SolidColorBrush(textColor);
                break;
            case CheckBox checkBox:
                checkBox.Foreground = new SolidColorBrush(textColor);
                break;
            case TabControl tabControl:
                tabControl.Background = new SolidColorBrush(panelColor);
                tabControl.Foreground = new SolidColorBrush(textColor);
                break;
            case TabItem tabItem:
                tabItem.Foreground = new SolidColorBrush(textColor);
                break;
            case ScrollViewer scrollViewer:
                scrollViewer.Background = new SolidColorBrush(panelColor);
                break;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
            ApplyThemeToChrome(
                VisualTreeHelper.GetChild(root, index),
                panelColor,
                controlColor,
                borderColor,
                textColor,
                inputTextColor);
    }

    private static void SelectComboTag(ComboBox box, string? tag)
    {
        if (box is null)
            return;

        box.SelectedIndex = -1;
        if (string.IsNullOrWhiteSpace(tag))
            return;

        for (var index = 0; index < box.Items.Count; index++)
        {
            if (box.Items[index] is ComboBoxItem item &&
                string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                box.SelectedIndex = index;
                return;
            }
        }
    }

    private static string? SelectedComboTag(ComboBox box) =>
        (box.SelectedItem as ComboBoxItem)?.Tag?.ToString();

    private void LoadAppearanceControls()
    {
        if (ExamThemeBox is null || _exam is null)
            return;

        _exam.Appearance ??= new ExamAppearanceSettings();
        _loadingUi = true;
        try
        {
            SelectComboTag(ExamThemeBox, _exam.Appearance.ThemeId);
            SelectComboTag(ExamTableBorderStyleBox, _exam.Appearance.TableBorderStyle);
            SelectComboTag(ExamTableBorderThicknessBox,
                _exam.Appearance.TableBorderThickness.ToString("0.0", CultureInfo.InvariantCulture));
            SelectComboTag(ExamTableBorderColorBox, _exam.Appearance.TableBorderColor);
            ExamHeaderFillColorBox.Text = _exam.Appearance.HeaderFillColor;
            ExamSectionFillColorBox.Text = _exam.Appearance.SectionFillColor;
            ExamAccentColorBox.Text = _exam.Appearance.AccentColor;
            ExamHeaderTextColorBox.Text = _exam.Appearance.HeaderTextColor;
            ExamSectionTextColorBox.Text = _exam.Appearance.SectionTextColor;
            ExamLetterheadFillColorBox.Text = _exam.Appearance.LetterheadFillColor;
            ExamQuestionFillColorBox.Text = _exam.Appearance.QuestionFillColor;
            ExamAlternateQuestionFillColorBox.Text = _exam.Appearance.AlternateQuestionFillColor;
            MinistryLogoSizeSlider.Value = Math.Clamp(_exam.Appearance.MinistryLogoHeight, 64, 160);
            MinistryLogoSizeText.Text = PersianDigits.ToPersian(
                ((int)Math.Round(MinistryLogoSizeSlider.Value)).ToString(CultureInfo.InvariantCulture));
            MinistryHeaderLogo.Height = _exam.Appearance.MinistryLogoHeight;
            MinistryHeaderLogo.MaxWidth = _exam.Appearance.MinistryLogoWidth;
            ApplyLetterheadAppearance();
            ShowQuestionNumbersCheck.IsChecked = _exam.Appearance.ShowQuestionNumbers;
            ShowMarksColumnCheck.IsChecked = _exam.Appearance.ShowMarksColumn;
            CompactQuestionRowsCheck.IsChecked = _exam.Appearance.CompactQuestionRows;
        }
        finally
        {
            _loadingUi = false;
        }
    }

    private void ApplyLetterheadAppearance()
    {
        if (LetterheadBorder is null || _exam is null)
            return;

        var appearance = _exam.Appearance;
        var border = CreateAppearanceBrush(appearance.TableBorderColor, Color.FromRgb(203, 213, 225));
        var fill = CreateAppearanceBrush(appearance.LetterheadFillColor, Colors.White);
        var thickness = new Thickness(GetPaperBorderWidth());
        LetterheadBorder.BorderBrush = border;
        LetterheadBorder.Background = fill;
        LetterheadBorder.BorderThickness = thickness;
        foreach (var cell in new[] { StudentLetterheadCell, MinistryDetailsCell, ExamDetailsLetterheadCell, MinistryHeaderLogoCell })
        {
            if (cell is null) continue;
            cell.BorderBrush = border;
            cell.BorderThickness = thickness;
            cell.Background = fill;
        }
    }

    private void ExamTheme_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || _exam is null)
            return;

        var theme = SelectedComboTag(ExamThemeBox) ?? "official";
        var appearance = new ExamAppearanceSettings { ThemeId = theme };
        switch (theme)
        {
            case "modern-blue":
                appearance.AccentColor = "#164A82";
                appearance.HeaderFillColor = "#173F68";
                appearance.HeaderTextColor = "#FFFFFF";
                appearance.SectionFillColor = "#E8F1FC";
                appearance.SectionTextColor = "#174879";
                appearance.LetterheadFillColor = "#F5F9FF";
                appearance.QuestionFillColor = "#FFFFFF";
                appearance.AlternateQuestionFillColor = "#F0F6FD";
                appearance.TableBorderColor = "#789CC8";
                appearance.TableBorderStyle = "double";
                appearance.TableBorderThickness = 1.0;
                break;
            case "academic-green":
                appearance.AccentColor = "#185B3D";
                appearance.HeaderFillColor = "#245D45";
                appearance.HeaderTextColor = "#FFFFFF";
                appearance.SectionFillColor = "#E7F2E9";
                appearance.SectionTextColor = "#185B3D";
                appearance.LetterheadFillColor = "#F5FAF6";
                appearance.QuestionFillColor = "#FFFFFF";
                appearance.AlternateQuestionFillColor = "#EFF7F0";
                appearance.TableBorderColor = "#78A58A";
                appearance.TableBorderStyle = "single";
                appearance.TableBorderThickness = 1.1;
                break;
            case "minimal":
                appearance.AccentColor = "#252A31";
                appearance.HeaderFillColor = "#F1F2F3";
                appearance.HeaderTextColor = "#20252B";
                appearance.SectionFillColor = "#E8E9EB";
                appearance.SectionTextColor = "#30343B";
                appearance.LetterheadFillColor = "#FFFFFF";
                appearance.QuestionFillColor = "#FFFFFF";
                appearance.AlternateQuestionFillColor = "#FAFAFA";
                appearance.TableBorderColor = "#AEB4BA";
                appearance.TableBorderStyle = "single";
                appearance.TableBorderThickness = 0.5;
                break;
            case "classroom":
                appearance.AccentColor = "#5B3C87";
                appearance.HeaderFillColor = "#523775";
                appearance.HeaderTextColor = "#FFFFFF";
                appearance.SectionFillColor = "#EFE7FA";
                appearance.SectionTextColor = "#56377D";
                appearance.LetterheadFillColor = "#FBF8FF";
                appearance.QuestionFillColor = "#FFFFFF";
                appearance.AlternateQuestionFillColor = "#F7F1FD";
                appearance.TableBorderColor = "#B99BD8";
                appearance.TableBorderStyle = "triple";
                appearance.TableBorderThickness = 0.9;
                break;
            default:
                appearance.ThemeId = "official";
                appearance.AccentColor = "#0F4C81";
                appearance.HeaderFillColor = "#EEF2F6";
                appearance.HeaderTextColor = "#263B50";
                appearance.SectionFillColor = "#F8FAFC";
                appearance.SectionTextColor = "#0F4C81";
                appearance.LetterheadFillColor = "#FFFFFF";
                appearance.QuestionFillColor = "#FFFFFF";
                appearance.AlternateQuestionFillColor = "#FAFCFE";
                appearance.TableBorderColor = "#B9C5D0";
                appearance.TableBorderStyle = "single";
                appearance.TableBorderThickness = 0.8;
                break;
        }

        appearance.MinistryLogoHeight = _exam.Appearance.MinistryLogoHeight;
        appearance.MinistryLogoWidth = _exam.Appearance.MinistryLogoWidth;
        appearance.ShowQuestionNumbers = _exam.Appearance.ShowQuestionNumbers;
        appearance.ShowMarksColumn = _exam.Appearance.ShowMarksColumn;
        appearance.CompactQuestionRows = _exam.Appearance.CompactQuestionRows;
        _exam.Appearance = appearance;

        LoadAppearanceControls();
        BuildQuestionPaper();
        UpdatePreview();
        StatusText.Text = "قالب نمایشی برگه تغییر کرد؛ نسخه رسمی پیش‌فرض نیز همیشه در دسترس است.";
    }

    private void ExamAppearance_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || _exam is null)
            return;

        if (!string.IsNullOrWhiteSpace(SelectedComboTag(ExamTableBorderStyleBox)))
            _exam.Appearance.TableBorderStyle = SelectedComboTag(ExamTableBorderStyleBox)!;
        if (double.TryParse(SelectedComboTag(ExamTableBorderThicknessBox),
                NumberStyles.Float, CultureInfo.InvariantCulture, out var thickness))
            _exam.Appearance.TableBorderThickness = Math.Clamp(thickness, 0.25, 4);
        if (!string.IsNullOrWhiteSpace(SelectedComboTag(ExamTableBorderColorBox)))
            _exam.Appearance.TableBorderColor = SelectedComboTag(ExamTableBorderColorBox)!;

        _exam.Appearance.ThemeId = "custom";
        BuildQuestionPaper();
        UpdatePreview();
    }

    private static string NormalizeAppearanceColor(string value, string label)
    {
        var normalized = value.Trim();
        if (!normalized.StartsWith("#", StringComparison.Ordinal))
            normalized = "#" + normalized;

        if (normalized.Length != 7 ||
            normalized.Skip(1).Any(character => !Uri.IsHexDigit(character)))
            throw new InvalidOperationException($"کد رنگ «{label}» باید به‌شکل #RRGGBB باشد.");

        return normalized.ToUpperInvariant();
    }

    private void ExamAppearanceColor_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loadingUi || _exam is null)
            return;

        if (sender is not TextBox source)
            return;

        try
        {
            var value = NormalizeAppearanceColor(source.Text, source.Name);
            source.Text = value;
            switch (source.Name)
            {
                case nameof(ExamHeaderFillColorBox):
                    _exam.Appearance.HeaderFillColor = value;
                    break;
                case nameof(ExamSectionFillColorBox):
                    _exam.Appearance.SectionFillColor = value;
                    break;
                case nameof(ExamAccentColorBox):
                    _exam.Appearance.AccentColor = value;
                    break;
                case nameof(ExamHeaderTextColorBox):
                    _exam.Appearance.HeaderTextColor = value;
                    break;
                case nameof(ExamSectionTextColorBox):
                    _exam.Appearance.SectionTextColor = value;
                    break;
                case nameof(ExamLetterheadFillColorBox):
                    _exam.Appearance.LetterheadFillColor = value;
                    break;
                case nameof(ExamQuestionFillColorBox):
                    _exam.Appearance.QuestionFillColor = value;
                    break;
                case nameof(ExamAlternateQuestionFillColorBox):
                    _exam.Appearance.AlternateQuestionFillColor = value;
                    break;
            }

            _exam.Appearance.ThemeId = "custom";
            BuildQuestionPaper();
            UpdatePreview();
            StatusText.Text = "رنگ سفارشی برگه اعمال شد.";
        }
        catch (InvalidOperationException exception)
        {
            ShowRtlMessageBox(exception.Message, "رنگ قالب برگه",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            LoadAppearanceControls();
        }
    }

    private void MinistryLogoSize_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingUi || _exam is null || MinistryHeaderLogo is null || MinistryLogoSizeText is null)
            return;

        var size = Math.Clamp(e.NewValue, 64, 160);
        _exam.Appearance.MinistryLogoHeight = size;
        _exam.Appearance.MinistryLogoWidth = size * 1.27;
        MinistryHeaderLogo.Height = size;
        MinistryHeaderLogo.MaxWidth = _exam.Appearance.MinistryLogoWidth;
        MinistryLogoSizeText.Text = PersianDigits.ToPersian(
            ((int)Math.Round(size)).ToString(CultureInfo.InvariantCulture));
        SchedulePreviewUpdate();
    }

    private void ExamAppearanceOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi || _exam is null)
            return;

        _exam.Appearance.ShowQuestionNumbers = ShowQuestionNumbersCheck.IsChecked == true;
        _exam.Appearance.ShowMarksColumn = ShowMarksColumnCheck.IsChecked == true;
        _exam.Appearance.CompactQuestionRows = CompactQuestionRowsCheck.IsChecked == true;
        BuildQuestionPaper();
        UpdatePreview();
    }

    private void ResetExamAppearance_Click(object sender, RoutedEventArgs e)
    {
        if (_exam is null)
            return;
        _exam.Appearance = new ExamAppearanceSettings();
        LoadAppearanceControls();
        BuildQuestionPaper();
        UpdatePreview();
        StatusText.Text = "قالب رسمی پیش‌فرض قائم بازیابی شد.";
    }

    private static SolidColorBrush CreateAppearanceBrush(string? hex, Color fallback)
    {
        try
        {
            var value = (hex ?? string.Empty).Trim();
            if (!value.StartsWith("#", StringComparison.Ordinal))
                value = "#" + value;
            var color = ColorConverter.ConvertFromString(value);
            if (color is Color parsed)
                return new SolidColorBrush(parsed);
        }
        catch (Exception exception) when (exception is FormatException or NotSupportedException)
        {
            // Fall through to the theme's safe default color.
        }

        return new SolidColorBrush(fallback);
    }

    private double GetPaperBorderWidth()
    {
        var multiplier = _exam.Appearance.TableBorderStyle.ToLowerInvariant() switch
        {
            "double" => 1.65,
            "triple" => 2.35,
            "none" => 0,
            _ => 1
        };
        return Math.Clamp(_exam.Appearance.TableBorderThickness * multiplier, 0, 6);
    }

    private MessageBoxResult ShowRtlMessageBox(
        string message,
        string caption,
        MessageBoxButton buttons,
        MessageBoxImage image)
    {
        return MessageBox.Show(
            this,
            message,
            caption,
            buttons,
            image,
            MessageBoxResult.None,
            MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
    }

    public MainWindow()
    {
        InitializeComponent();
        ApplyPersianEditingContextMenus(this);
        MinistryHeaderLogo.Source = MinistryLogoImage.Get();
        ConfigureWindowForDisplay();
        PopulateDateSelectors();

        _autosaveTimer.Interval = TimeSpan.FromSeconds(3);
        _autosaveTimer.Tick += AutoSaveTimer_Tick;
        _previewTimer.Interval = TimeSpan.FromMilliseconds(350);
        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            UpdatePreview();
        };

        _installedFonts = FontCatalog.GetInstalledFonts();
        _exam = new ExamDocument();
        _exam.Sections.Add(new QuestionSection { Title = "بخش اول" });
        _selectedSection = _exam.Sections[0];
        _exam.Page.PersianFontFamily = FontCatalog.ChoosePersianDefault(_installedFonts);
        FontFamily = new FontFamily(_exam.Page.PersianFontFamily);

        _loadingUi = true;
        FontFamilyBox.ItemsSource = _installedFonts;
        FontFamilyBox.SelectedItem = _exam.Page.PersianFontFamily;
        _loadingUi = false;

        LoadEditorFromModel();
        RefreshQuestionList(_exam.Sections.SelectMany(section => section.Questions).FirstOrDefault());
        RefreshQuestionLibrary();
        UpdatePreview();
        UpdateMarksStatus();
        _history.Reset(_exam);
        _readyForEdits = true;
    }

    public void RunSmokeChecks()
    {
        if (FlowDirection != FlowDirection.RightToLeft)
            throw new InvalidOperationException("The main window is not right-to-left.");

        if (ActiveQuestionEditor.FlowDirection != FlowDirection.RightToLeft)
            throw new InvalidOperationException("The question editor is not right-to-left.");

        if (PreviewReader.Document?.FlowDirection != FlowDirection.RightToLeft)
            throw new InvalidOperationException("The exam preview document is not right-to-left.");

        if (MinistryHeaderLogo.Source is null)
            throw new InvalidOperationException("The Ministry crest is missing from the editable central letterhead column.");
        if (ApplicationBrandLogo.Source is not BitmapSource softwareLogo ||
            softwareLogo.PixelWidth != 512 || softwareLogo.PixelHeight != 512)
            throw new InvalidOperationException("The official root logo.png is not embedded as the application brand image.");

        var rtlInputs = new TextBox[]
        {
            StudentNameBox, ClassLabelBox, TeacherLabelBox,
            ProvinceOfficeBox, DistrictOfficeBox, SchoolNameBox,
            ExamTitleBox, SubjectNameBox, GradeAndTermBox,
            StudentClassNumberBox, StudentSeatNumberBox, StudentIdNumberBox
        };
        if (rtlInputs.Any(input => input.FlowDirection != FlowDirection.RightToLeft ||
                                   input.TextAlignment != TextAlignment.Right))
            throw new InvalidOperationException("A primary letterhead text input is not Persian RTL/right-aligned.");

        if (StudentNameBox.ContextMenu is null ||
            StudentNameBox.ContextMenu.FlowDirection != FlowDirection.RightToLeft ||
            ActiveQuestionEditor.ContextMenu is null ||
            ActiveQuestionEditor.ContextMenu.FlowDirection != FlowDirection.RightToLeft)
            throw new InvalidOperationException("Persian RTL editing context menus are not available on text inputs.");

        if (QuestionList.FlowDirection != FlowDirection.RightToLeft ||
            WorkspaceTabs.FlowDirection != FlowDirection.RightToLeft)
            throw new InvalidOperationException("The navigation and workspace tabs are not right-to-left.");

        if (Grid.GetRow(EditorToolsBorder) != 4 ||
            Grid.GetRow(PaperSurface) < 0 ||
            EditorToolsTabs.Items.Count < 6 ||
            QuestionTypeToolsHost is null ||
            ExamThemeBox.Items.Count < 5)
            throw new InvalidOperationException("The bottom editing dock or the live paper workspace is missing.");

        var initialPaperBrush = PaperSurface.Background as SolidColorBrush;
        if (initialPaperBrush?.Color != Colors.White)
            throw new InvalidOperationException("The paper surface must remain white in the default theme.");

        ApplyTheme(dark: true);
        var darkModePaperBrush = PaperSurface.Background as SolidColorBrush;
        if (darkModePaperBrush?.Color != Colors.White)
            throw new InvalidOperationException("Dark mode must not tint the white paper surface.");
        ApplyTheme(dark: false);

        if (!_installedFonts.Contains(_exam.Page.PersianFontFamily, StringComparer.CurrentCultureIgnoreCase))
            throw new InvalidOperationException("The selected Persian font is not installed.");

        var assignedMarks = MarkCalculator.SumAssignedMarks(_exam);
        if (assignedMarks > _exam.TotalMarks)
            throw new InvalidOperationException("The blank exam template starts with an invalid mark total.");
        if (AllQuestions.Any())
            throw new InvalidOperationException("A new installation should open a blank exam, not a city-specific sample.");

        VerifyInPaperEditingOperations();
        VerifyRichTextTableEditorOperations();
        VerifyRichTextImageEditorOperations();
        VerifyExamTextSearchOperations();
        VerifyExamPreflightOperations();
        VerifyQuestionDragReordering();
        VerifyAppearancePresetRendering();
        VerifyQuestionTypeTooling();
        VerifyQuestionLibraryStorage();
    }

    private void VerifyAppearancePresetRendering()
    {
        var testExam = new ExamDocument
        {
            Appearance = new ExamAppearanceSettings
            {
                ThemeId = "classroom",
                AccentColor = "#7444A8",
                HeaderFillColor = "#EAF2FF",
                SectionFillColor = "#F5F8FF",
                TableBorderColor = "#123456",
                TableBorderStyle = "triple",
                TableBorderThickness = 1.0,
                MinistryLogoHeight = 120,
                MinistryLogoWidth = 152
            },
            Letterhead = new LetterheadSettings
            {
                ProvinceOffice = "اداره کل",
                SchoolName = "مدرسه آزمون",
                ExamTitle = "آزمون ظاهر"
            },
            Sections =
            [
                new QuestionSection
                {
                    Title = "بخش رنگی",
                    Questions =
                    [
                        new QuestionItem
                        {
                            Id = "appearance-smoke",
                            Number = 1,
                            Kind = QuestionKind.Essay,
                            Prompt = "سؤال آزمون قالب",
                            Marks = 1m
                        }
                    ]
                }
            ]
        };

        var rendered = _builder.BuildExamDocument(testExam);
        var tables = rendered.Blocks.OfType<Table>().ToList();
        if (tables.Count < 2)
            throw new InvalidOperationException("The appearance smoke document is missing the letterhead or question table.");

        var letterheadRows = tables[0].RowGroups.SelectMany(group => group.Rows).ToList();
        var logo = letterheadRows[0].Cells[1].Blocks.OfType<BlockUIContainer>()
            .Select(block => block.Child).OfType<Image>().SingleOrDefault();
        if (logo is null || Math.Abs(logo.Height - 120) > 0.1 || Math.Abs(logo.Width - 152) > 0.1)
            throw new InvalidOperationException("The Ministry logo size setting was not applied to the rendered letterhead.");

        var questionTable = tables[1];
        var header = questionTable.RowGroups.SelectMany(group => group.Rows).First();
        if (header.Cells[0].Background is not SolidColorBrush fill ||
            fill.Color != (Color)ColorConverter.ConvertFromString("#EAF2FF") ||
            Math.Abs(header.Cells[0].BorderThickness.Top - 2.35) > 0.1)
            throw new InvalidOperationException("The exam theme did not apply its header fill and triple-line border appearance.");
    }

    private void VerifyQuestionTypeTooling()
    {
        var originalQuestion = _selectedQuestion;
        try
        {
            _selectedQuestion = new QuestionItem
            {
                Id = "type-tools-mcq",
                Number = 1,
                Kind = QuestionKind.MultipleChoice,
                OptionCount = 4,
                AllowMultipleAnswers = true,
                CorrectOptionIndices = [0, 2]
            };
            RefreshQuestionTypeTools();
            if (QuestionTypeToolsHost.Children.Count < 2 ||
                !QuestionTypeToolsHost.Children.OfType<Panel>().Any())
                throw new InvalidOperationException("The multiple-choice authoring assistant did not render.");

            _selectedQuestion.Kind = QuestionKind.TrueFalse;
            _selectedQuestion.CorrectBooleanAnswer = true;
            RefreshQuestionTypeTools();
            if (!QuestionTypeToolsHost.Children.OfType<Panel>()
                    .SelectMany(panel => panel.Children.OfType<StackPanel>())
                    .Any(panel => panel.Children.OfType<RadioButton>().Count() == 2))
                throw new InvalidOperationException("The true/false answer selector did not render.");

            _selectedQuestion.Kind = QuestionKind.Matching;
            RefreshQuestionTypeTools();
            if (!QuestionTypeToolsHost.Children.OfType<Panel>().Any())
                throw new InvalidOperationException("The matching-question authoring assistant did not render.");
        }
        finally
        {
            _selectedQuestion = originalQuestion;
            RefreshQuestionTypeTools();
        }
    }

    private static void VerifyQuestionLibraryStorage()
    {
        var temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "QaemExam-Library-Smoke-" + Guid.NewGuid().ToString("N"));
        var localPath = Path.Combine(temporaryDirectory, "questions.json");
        var portablePath = Path.Combine(temporaryDirectory, "backup.qslibrary");

        try
        {
            var store = new QuestionLibraryStore(localPath);
            var entry = new QuestionLibraryEntry
            {
                Category = "علوم",
                Title = "سؤال چندگزینه‌ای آزمایشی",
                KindLabel = "چندگزینه‌ای",
                Question = new QuestionItem
                {
                    Id = "library-smoke-source",
                    Number = 1,
                    Kind = QuestionKind.MultipleChoice,
                    Prompt = "کدام گزینه درست است؟",
                    OptionCount = 4,
                    AllowMultipleAnswers = true,
                    CorrectOptionIndices = [1, 3],
                    Marks = 2m
                }
            };

            store.Save([entry]);
            var loaded = store.Load();
            if (loaded.Count != 1 ||
                loaded[0].Category != "علوم" ||
                !loaded[0].Question.CorrectOptionIndices.SequenceEqual([1, 3]) ||
                !loaded[0].Question.AllowMultipleAnswers)
                throw new InvalidOperationException("The local question library did not preserve its category or structured answer key.");

            store.ExportPortable(portablePath, loaded);
            var imported = store.ReadPortable(portablePath);
            if (imported.Count != 1 ||
                imported[0].Id == loaded[0].Id ||
                imported[0].Question.Id == loaded[0].Question.Id ||
                imported[0].Question.CorrectOptionIndices.Count != 2 ||
                imported[0].Question.RichContentPackageBase64 is not null)
                throw new InvalidOperationException("Portable question-library export/import did not preserve safe question data, sanitize executable rich packages or generate independent IDs.");
        }
        finally
        {
            if (Directory.Exists(temporaryDirectory))
                Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private void VerifyQuestionDragReordering()
    {
        var section = _exam.Sections.FirstOrDefault()
            ?? throw new InvalidOperationException("The blank exam has no section for the drag-order test.");
        var first = new QuestionItem
        {
            Id = "drag-order-first",
            Number = 1,
            Prompt = "سؤال اول",
            Marks = 2m,
            RichContentPackageBase64 = "preserved-rich-content"
        };
        var second = new QuestionItem
        {
            Id = "drag-order-second",
            Number = 2,
            Prompt = "سؤال دوم",
            Marks = 3m
        };

        section.Questions.Add(first);
        section.Questions.Add(second);
        try
        {
            if (!MoveQuestionBefore(second, first) ||
                !ReferenceEquals(section.Questions[0], second) ||
                !ReferenceEquals(section.Questions[1], first) ||
                first.Marks != 2m ||
                first.RichContentPackageBase64 != "preserved-rich-content")
                throw new InvalidOperationException(
                    "Dragging a question must reorder it without changing its marks or rich content.");
        }
        finally
        {
            section.Questions.Remove(first);
            section.Questions.Remove(second);
            ExamNumbering.Renumber(_exam);
        }
    }

    private void VerifyInPaperEditingOperations()
    {
        var section = _exam.Sections.FirstOrDefault()
            ?? throw new InvalidOperationException("A blank exam must contain an editable section.");
        var fixture = new QuestionItem
        {
            Id = "paper-editor-smoke-question",
            Number = 1,
            Kind = QuestionKind.Essay,
            Prompt = "متن پایه",
            Parts = ["زیرسؤال آزمایشی"],
            Options = ["گزینه آزمایشی"],
            Marks = 2m
        };

        section.Questions.Add(fixture);
        try
        {
            BuildQuestionPaper();
            if (!_paperEditors.TryGetValue(fixture.Id, out var editor))
                throw new InvalidOperationException("The question was not rendered as an editable RichTextBox on the paper.");
            if (!editor.AllowDrop)
                throw new InvalidOperationException("The in-paper rich-text editor must support native text drag-and-drop.");
            if (!_paperMarkEditors.TryGetValue(fixture.Id, out var marksEditor) ||
                !_paperAnswerEditors.TryGetValue(fixture.Id, out var answerEditor))
                throw new InvalidOperationException("The paper does not expose inline mark and answer editors.");

            var initialText = new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd).Text;
            if (!initialText.Contains("متن پایه", StringComparison.Ordinal) ||
                !initialText.Contains("زیرسؤال آزمایشی", StringComparison.Ordinal) ||
                !initialText.Contains("گزینه آزمایشی", StringComparison.Ordinal))
                throw new InvalidOperationException("Legacy prompt, parts and options were not migrated into the on-paper editor.");

            editor.Selection.Select(editor.Document.ContentEnd, editor.Document.ContentEnd);
            editor.Selection.Text = " متن ویرایش‌شده";
            marksEditor.Text = PersianDigits.FormatMark(2.5m);
            answerEditor.Text = "پاسخ آزمایشی";
            CommitQuestionEditor();

            if (string.IsNullOrWhiteSpace(fixture.RichContentPackageBase64) ||
                !fixture.RichContentIncludesStructuredContent ||
                !fixture.Prompt.Contains("متن ویرایش‌شده", StringComparison.Ordinal) ||
                fixture.Parts.Count != 0 || fixture.Options.Count != 0 ||
                fixture.Marks != 2.5m ||
                FindAnswerEntry(fixture)?.Answer != "پاسخ آزمایشی")
                throw new InvalidOperationException("Inline paper edits were not persisted in the unified question model.");

            var restored = CreateEmptyQuestionDocument();
            using (var stream = new MemoryStream(Convert.FromBase64String(fixture.RichContentPackageBase64)))
                new TextRange(restored.ContentStart, restored.ContentEnd).Load(stream, DataFormats.XamlPackage);

            var persistedText = new TextRange(restored.ContentStart, restored.ContentEnd).Text;
            if (!persistedText.Contains("زیرسؤال آزمایشی", StringComparison.Ordinal) ||
                !persistedText.Contains("گزینه آزمایشی", StringComparison.Ordinal) ||
                !persistedText.Contains("متن ویرایش‌شده", StringComparison.Ordinal))
                throw new InvalidOperationException("The unified rich-text package did not survive a serialization round trip.");

            var rendered = _builder.BuildExamDocument(_exam);
            var letterhead = rendered.Blocks.OfType<Table>().FirstOrDefault()
                ?? throw new InvalidOperationException("The letterhead table is missing from the preview document.");
            var letterheadRows = letterhead.RowGroups.SelectMany(group => group.Rows).ToList();
            if (letterheadRows.Count != 2 ||
                letterheadRows.Any(row => row.Cells.Count != 3) ||
                letterheadRows[0].Cells[0].Blocks.OfType<BlockUIContainer>().Any() ||
                !letterheadRows[0].Cells[1].Blocks.OfType<BlockUIContainer>().Any(block => block.Child is Image) ||
                letterheadRows[0].Cells[2].Blocks.OfType<BlockUIContainer>().Any() ||
                letterheadRows[1].Cells[1].Blocks.OfType<BlockUIContainer>().Any())
                throw new InvalidOperationException(
                    "The Ministry logo must occupy the upper center row, with the student and exam cells starting in the next row.");
            var renderedText = new TextRange(rendered.ContentStart, rendered.ContentEnd).Text;
            if (renderedText.Split("زیرسؤال آزمایشی", StringSplitOptions.None).Length - 1 != 1 ||
                renderedText.Split("گزینه آزمایشی", StringSplitOptions.None).Length - 1 != 1)
                throw new InvalidOperationException("The print preview duplicated legacy parts or options after rich-content migration.");
        }
        finally
        {
            _dirtyPaperQuestions.Remove(fixture.Id);
            section.Questions.Remove(fixture);
            _exam.AnswerKey.RemoveAll(item => item.QuestionId == fixture.Id);
            _selectedQuestion = null;
            _activePaperEditor = null;
            _selectedSection = section;
            _loadingUi = true;
            try
            {
                QuestionList.SelectedItem = null;
            }
            finally
            {
                _loadingUi = false;
            }
            BuildQuestionPaper();
        }
    }

    private static void VerifyExamPreflightOperations()
    {
        var validExam = new ExamDocument
        {
            TotalMarks = 2m,
            Sections =
            [
                new QuestionSection
                {
                    Title = "بخش اول",
                    Questions =
                    [
                        new QuestionItem
                        {
                            Id = "valid-question",
                            Number = 1,
                            Kind = QuestionKind.Essay,
                            Prompt = "سؤال معتبر",
                            Marks = 2m
                        }
                    ]
                }
            ]
        };
        if (ExamPreflightValidator.Validate(validExam).Count != 0)
            throw new InvalidOperationException("The preflight validator reported issues for a valid exam.");

        var invalidExam = new ExamDocument
        {
            TotalMarks = 20m,
            Sections =
            [
                new QuestionSection
                {
                    Title = "بخش اول",
                    Questions =
                    [
                        new QuestionItem
                        {
                            Id = "invalid-question",
                            Number = 1,
                            Kind = QuestionKind.MultipleChoice,
                            Prompt = "",
                            Marks = 0.1m,
                            Options = ["فقط یک گزینه"],
                            RichContentPackageBase64 = "not-a-valid-xaml-package"
                        }
                    ]
                }
            ]
        };
        var issues = ExamPreflightValidator.Validate(invalidExam);
        if (!issues.Any(issue => issue.Severity == PreflightSeverity.Error &&
                                 issue.QuestionId == "invalid-question" &&
                                 issue.Message.Contains("بارم", StringComparison.Ordinal)) ||
            !issues.Any(issue => issue.Severity == PreflightSeverity.Error &&
                                 issue.QuestionId == "invalid-question" &&
                                 issue.Message.Contains("خالی", StringComparison.Ordinal)) ||
            !issues.Any(issue => issue.Severity == PreflightSeverity.Warning &&
                                 issue.QuestionId == "invalid-question"))
            throw new InvalidOperationException("The preflight validator did not detect and locate invalid question content.");
    }

    private static void VerifyExamTextSearchOperations()
    {
        var richDocument = new FlowDocument { FlowDirection = FlowDirection.RightToLeft };
        var richParagraph = new Paragraph { FlowDirection = FlowDirection.RightToLeft };
        richParagraph.Inlines.Add(new Run("نوشته "));
        richParagraph.Inlines.Add(new Run("ویژه") { FontWeight = FontWeights.Bold });
        richDocument.Blocks.Add(richParagraph);

        using var richContent = new MemoryStream();
        new TextRange(richDocument.ContentStart, richDocument.ContentEnd).Save(richContent, DataFormats.XamlPackage);

        var exam = new ExamDocument
        {
            Title = "آزمون",
            Letterhead = new LetterheadSettings { SchoolName = "مدرسه آزمون" },
            Sections =
            [
                new QuestionSection
                {
                    Title = "بخش نخست",
                    Questions =
                    [
                        new QuestionItem
                        {
                            Prompt = "سؤال آزمون",
                            Parts = ["پیش از آزمون"],
                            Options = ["آزمون"],
                            RichContentPackageBase64 = Convert.ToBase64String(richContent.ToArray())
                        }
                    ]
                }
            ],
            AnswerKey = [new AnswerKeyEntry { QuestionNumber = 1, Answer = "پاسخ آزمون" }]
        };

        var originalRichText = new FlowDocument();
        using (var originalRichStream = new MemoryStream(Convert.FromBase64String(
                   exam.Sections[0].Questions[0].RichContentPackageBase64!)))
            new TextRange(originalRichText.ContentStart, originalRichText.ContentEnd)
                .Load(originalRichStream, DataFormats.XamlPackage);
        var originalVisibleText = new TextRange(originalRichText.ContentStart, originalRichText.ContentEnd).Text;
        var originalRuns = string.Join(" | ", originalRichText.Blocks.OfType<Paragraph>()
            .SelectMany(paragraph => paragraph.Inlines.OfType<Run>())
            .Select(run => run.Text));

        var replacedPhraseCount = ExamTextSearchService.ReplaceAll(exam, "نوشته ویژه", "متن تازه");
        if (replacedPhraseCount != 1)
            throw new InvalidOperationException(
                $"Search and replace did not find a phrase split across rich-text runs. " +
                $"Count={replacedPhraseCount}; VisibleText=[{originalVisibleText}]; DirectRuns=[{originalRuns}]");

        using var updatedRichContent = new MemoryStream(Convert.FromBase64String(
            exam.Sections[0].Questions[0].RichContentPackageBase64!));
        var updatedDocument = new FlowDocument();
        new TextRange(updatedDocument.ContentStart, updatedDocument.ContentEnd)
            .Load(updatedRichContent, DataFormats.XamlPackage);
        if (!new TextRange(updatedDocument.ContentStart, updatedDocument.ContentEnd).Text.Contains("متن تازه", StringComparison.Ordinal))
            throw new InvalidOperationException("The rich-text phrase was not persisted after replacement.");

        var count = ExamTextSearchService.ReplaceAll(exam, "آزمون", "ارزیابی");
        if (count != 6 ||
            exam.Title != "ارزیابی" ||
            exam.Letterhead.SchoolName != "مدرسه ارزیابی" ||
            exam.Sections[0].Questions[0].Prompt != "سؤال ارزیابی" ||
            exam.Sections[0].Questions[0].Parts[0] != "پیش از ارزیابی" ||
            exam.Sections[0].Questions[0].Options[0] != "ارزیابی" ||
            exam.AnswerKey[0].Answer != "پاسخ ارزیابی")
            throw new InvalidOperationException("Exam-wide replacement did not update all expected exam fields.");
    }

    private static void VerifyRichTextImageEditorOperations()
    {
        var editor = new RichTextBox { FlowDirection = FlowDirection.RightToLeft, Width = 480 };
        var paragraph = new Paragraph { FlowDirection = FlowDirection.RightToLeft };
        var source = MinistryLogoImage.Get();
        var image = new System.Windows.Controls.Image
        {
            Source = source,
            Width = 120,
            Height = 120 * source.Height / source.Width,
            Stretch = Stretch.Uniform
        };
        var container = new InlineUIContainer(image);
        paragraph.Inlines.Add(container);
        editor.Document.Blocks.Clear();
        editor.Document.Blocks.Add(paragraph);
        editor.CaretPosition = container.ElementStart;

        if (!RichTextImageEditor.TryFindSelectedImage(editor, out var selected, out var selectedParagraph) ||
            !ReferenceEquals(selected, image) || !ReferenceEquals(selectedParagraph, paragraph))
            throw new InvalidOperationException("The selected inline image could not be located.");

        var initialRatio = image.Width / image.Height;
        if (!RichTextImageEditor.ResizeSelectedImage(editor, 1.2) ||
            Math.Abs(image.Width - 144) > 0.1 ||
            Math.Abs(image.Width / image.Height - initialRatio) > 0.001)
            throw new InvalidOperationException("Image resizing did not preserve the aspect ratio.");

        if (!RichTextImageEditor.SetSelectedImageAlignment(editor, TextAlignment.Center) ||
            paragraph.TextAlignment != TextAlignment.Center)
            throw new InvalidOperationException("Image paragraph alignment could not be changed.");

        if (!RichTextImageEditor.FitSelectedImageToEditorWidth(editor) ||
            image.Width > 440 || image.Width < 64 ||
            Math.Abs(image.Width / image.Height - initialRatio) > 0.001)
            throw new InvalidOperationException("Image fit-to-width did not respect the editor width or aspect ratio.");

        if (!RichTextImageEditor.SetSelectedImageWidth(editor, 200) ||
            Math.Abs(image.Width - 200) > 0.1 ||
            Math.Abs(image.Width / image.Height - initialRatio) > 0.001)
            throw new InvalidOperationException("Manual image width did not apply while preserving the original aspect ratio.");

        using var package = new MemoryStream();
        new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd).Save(package, DataFormats.XamlPackage);
        package.Position = 0;
        var restored = new FlowDocument();
        new TextRange(restored.ContentStart, restored.ContentEnd).Load(package, DataFormats.XamlPackage);
        var restoredParagraph = restored.Blocks.OfType<Paragraph>().Single();
        var restoredImage = restoredParagraph.Inlines.OfType<InlineUIContainer>().Single().Child as System.Windows.Controls.Image;
        if (restoredImage is null || Math.Abs(restoredImage.Width - image.Width) > 0.1 ||
            restoredParagraph.TextAlignment != TextAlignment.Center)
            throw new InvalidOperationException("Image size and alignment were not preserved by the question content package.");

        var styledTableEditor = new RichTextBox();
        var styledTable = new Table();
        styledTable.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        var styledCell = new TableCell { Tag = TableCellBorderMetadataStore.Write(
            new TableCellBorderMetadata(
                new TableCellBorderEdge("double", "C43D3D", 1.2),
                new TableCellBorderEdge("triple", "2F6FAD", 2),
                new TableCellBorderEdge("single", "222222", 0.8),
                new TableCellBorderEdge("none", "9BAAB9", 0))) };
        styledCell.Blocks.Add(new Paragraph(new Run("مرزهای مستقل")));
        var styledRow = new TableRow();
        styledRow.Cells.Add(styledCell);
        var styledGroup = new TableRowGroup();
        styledGroup.Rows.Add(styledRow);
        styledTable.RowGroups.Add(styledGroup);
        styledTableEditor.Document.Blocks.Clear();
        styledTableEditor.Document.Blocks.Add(styledTable);
        var borderSidecar = TableCellBorderMetadataStore.Capture(styledTableEditor.Document);
        if (string.IsNullOrWhiteSpace(borderSidecar))
            throw new InvalidOperationException("Table border metadata sidecar was not generated.");

        using var tablePackage = new MemoryStream();
        new TextRange(styledTableEditor.Document.ContentStart, styledTableEditor.Document.ContentEnd)
            .Save(tablePackage, DataFormats.XamlPackage);
        tablePackage.Position = 0;
        var restoredTableDocument = new FlowDocument();
        new TextRange(restoredTableDocument.ContentStart, restoredTableDocument.ContentEnd)
            .Load(tablePackage, DataFormats.XamlPackage);
        TableCellBorderMetadataStore.Apply(restoredTableDocument, borderSidecar);
        var restoredCell = restoredTableDocument.Blocks.OfType<Table>().Single()
            .RowGroups.Single().Rows.Single().Cells.Single();
        if (!TableCellBorderMetadataStore.TryRead(restoredCell.Tag, out var restoredBorderMetadata) ||
            restoredBorderMetadata.Top.Style != "double" ||
            restoredBorderMetadata.Right.Style != "triple" ||
            restoredBorderMetadata.Left.Style != "none")
            throw new InvalidOperationException("Independent table border metadata was not preserved by XamlPackage serialization.");
    }

    private static void VerifyRichTextTableEditorOperations()
    {
        var testEditor = new RichTextBox { FlowDirection = FlowDirection.RightToLeft };
        var paragraph = new Paragraph(new Run("محل آزمون جدول"))
        {
            FlowDirection = FlowDirection.RightToLeft,
            TextAlignment = TextAlignment.Right
        };
        testEditor.Document.Blocks.Clear();
        testEditor.Document.Blocks.Add(paragraph);
        testEditor.CaretPosition = paragraph.ContentStart;

        if (!RichTextTableEditor.InsertTable(testEditor, 2, 2))
            throw new InvalidOperationException("The table editor could not insert a table.");

        var table = RichTextTableEditor.GetSelectedTable(testEditor)
            ?? throw new InvalidOperationException("The inserted table is not reachable from the caret.");
        var rows = table.RowGroups.SelectMany(group => group.Rows).ToList();
        if (rows.Count != 2 || rows.Any(row => row.Cells.Count != 2))
            throw new InvalidOperationException("The inserted table does not have the requested 2×2 shape.");

        var styledCell = rows[0].Cells[0];
        if (!RichTextTableEditor.SetSelectedCellAlignment(testEditor, TextAlignment.Center) ||
            !RichTextTableEditor.SetSelectedCellBackground(testEditor, "blue") ||
            !RichTextTableEditor.SetSelectedCellBorderPreset(testEditor, "horizontal") ||
            !RichTextTableEditor.SetSelectedCellPadding(testEditor, 8))
            throw new InvalidOperationException("The table editor could not format the selected cell.");
        if (styledCell.TextAlignment != TextAlignment.Center ||
            styledCell.Blocks.OfType<Paragraph>().Single().TextAlignment != TextAlignment.Center ||
            styledCell.Background is not SolidColorBrush background ||
            background.Color != Color.FromRgb(232, 242, 252) ||
            styledCell.BorderThickness.Left != 0 ||
            styledCell.BorderThickness.Top <= 0 ||
            styledCell.Padding.Left != 8)
            throw new InvalidOperationException("The table editor did not apply cell formatting as requested.");

        if (!RichTextTableEditor.SetSelectedCellBorder(testEditor, "top", "double", "#C43D3D", 1.2) ||
            !TableCellBorderMetadataStore.TryRead(styledCell.Tag, out var savedCellBorders) ||
            savedCellBorders.Top.Style != "double" || savedCellBorders.Top.Color != "C43D3D" ||
            savedCellBorders.Bottom.Style != "single")
            throw new InvalidOperationException("The table editor did not store independent per-edge border settings.");

        if (!RichTextTableEditor.ApplyTablePreset(testEditor, "answer") ||
            styledCell.Background is not SolidColorBrush answerHeader ||
            answerHeader.Color != Color.FromRgb(230, 243, 233) ||
            styledCell.TextAlignment != TextAlignment.Center ||
            !TableCellBorderMetadataStore.TryRead(styledCell.Tag, out var presetBorders) ||
            presetBorders.Top.Color != "6F9475")
            throw new InvalidOperationException("The answer-key table preset was not applied to the full table.");

        if (!RichTextTableEditor.MergeWithNextCell(testEditor))
            throw new InvalidOperationException("The table editor could not merge the selected cell with its neighbor.");
        if (rows[0].Cells.Count != 1 || rows[0].Cells[0].ColumnSpan != 2)
            throw new InvalidOperationException("The table editor did not merge adjacent cells into a two-column cell.");
        if (!RichTextTableEditor.SplitCell(testEditor))
            throw new InvalidOperationException("The table editor could not split a merged cell.");
        if (rows[0].Cells.Count != 2 || rows[0].Cells.Any(cell => cell.ColumnSpan != 1))
            throw new InvalidOperationException("The table editor did not restore independent cells after splitting.");

        if (!RichTextTableEditor.AddRow(testEditor))
            throw new InvalidOperationException("The table editor could not add a row.");
        if (!RichTextTableEditor.AddColumn(testEditor))
            throw new InvalidOperationException("The table editor could not add a column.");

        rows = table.RowGroups.SelectMany(group => group.Rows).ToList();
        if (rows.Count != 3 || rows.Any(row => row.Cells.Count != 3))
            throw new InvalidOperationException("The table editor did not add rows and columns consistently.");

        if (!RichTextTableEditor.DeleteColumn(testEditor) || !RichTextTableEditor.DeleteRow(testEditor))
            throw new InvalidOperationException("The table editor could not remove a row and column.");

        rows = table.RowGroups.SelectMany(group => group.Rows).ToList();
        if (rows.Count != 2 || rows.Any(row => row.Cells.Count != 2))
            throw new InvalidOperationException("The table editor did not restore the expected 2×2 shape after deletion.");
        if (!ReferenceEquals(RichTextTableEditor.GetSelectedTable(testEditor), table))
            throw new InvalidOperationException("The caret was not restored to a remaining table cell after deletion.");

        var singleCellEditor = new RichTextBox { FlowDirection = FlowDirection.RightToLeft };
        var singleCellParagraph = new Paragraph(new Run(string.Empty));
        singleCellEditor.Document.Blocks.Clear();
        singleCellEditor.Document.Blocks.Add(singleCellParagraph);
        singleCellEditor.CaretPosition = singleCellParagraph.ContentStart;
        RichTextTableEditor.InsertTable(singleCellEditor, 1, 1);
        var singleCellTable = RichTextTableEditor.GetSelectedTable(singleCellEditor)
            ?? throw new InvalidOperationException("The one-cell table could not be located.");
        if (!RichTextTableEditor.DeleteRow(singleCellEditor) ||
            !RichTextTableEditor.DeleteColumn(singleCellEditor))
            throw new InvalidOperationException("The editor could not safely clear a one-row, one-column table.");
        var onlyRow = singleCellTable.RowGroups.SelectMany(group => group.Rows).Single();
        if (onlyRow.Cells.Count != 1 ||
            !ReferenceEquals(RichTextTableEditor.GetSelectedTable(singleCellEditor), singleCellTable))
            throw new InvalidOperationException("Deleting the final row or column must preserve one editable cell.");
    }

    public async Task<bool> OfferRestoreLatestAutosaveAsync()
    {
        try
        {
            var latestPath = await _libraryService.FindLatestAutosavePathAsync();
            if (string.IsNullOrWhiteSpace(latestPath))
                return false;

            var savedAt = File.GetLastWriteTime(latestPath).ToString("yyyy/MM/dd HH:mm");
            var answer = ShowRtlMessageBox(
                $"یک نسخه ذخیره خودکار از آزمون «{Path.GetFileNameWithoutExtension(latestPath)}» پیدا شد.\n" +
                $"آخرین ذخیره: {savedAt}\n\nآیا می‌خواهید آن را بازیابی کنید؟",
                "بازیابی آزمون ذخیره‌شده",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (answer != MessageBoxResult.Yes)
                return false;

            _autosaveTimer.Stop();
            _exam = await _fileStore.LoadAsync(latestPath);
            ExamNumbering.Renumber(_exam);
            _history.Reset(_exam);
            _selectedSection = _exam.Sections.FirstOrDefault();
            _selectedQuestion = null;
            _currentFilePath = null;
            _showAnswerKey = false;
            LoadEditorFromModel();
            RefreshQuestionList();
            UpdatePreview();
            _autosaveTimer.Stop();
            _hasPendingChanges = false;
            StatusText.Text = "آخرین نسخه ذخیره خودکار بازیابی شد.";
            return true;
        }
        catch (Exception exception)
        {
            ShowRtlMessageBox(
                "بازیابی نسخه خودکار ناموفق بود؛ فایل ذخیره‌شده حذف نشده است.\n" + exception.Message,
                "خطا در بازیابی",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }
    }

    private void ConfigureWindowForDisplay()
    {
        var workArea = SystemParameters.WorkArea;
        MinWidth = Math.Min(960, Math.Max(560, workArea.Width * 0.72));
        MinHeight = Math.Min(640, Math.Max(420, workArea.Height * 0.72));
        Width = Math.Min(1500, Math.Max(MinWidth, workArea.Width * 0.94));
        Height = Math.Min(960, Math.Max(MinHeight, workArea.Height * 0.92));
    }

    private static void AddDateItems(ComboBox box, IEnumerable<(string Label, int? Value)> values)
    {
        box.Items.Clear();
        box.Items.Add(new ComboBoxItem { Content = "....", Tag = null });
        foreach (var item in values)
            box.Items.Add(new ComboBoxItem
            {
                Content = item.Label,
                Tag = item.Value?.ToString(CultureInfo.InvariantCulture)
            });
        box.SelectedIndex = 0;
    }

    private void PopulateDateSelectors()
    {
        _updatingDateSelectors = true;
        try
        {
            var currentYear = PersianExamDate.CurrentYear;
            var firstSupportedYear = 1300;
            AddDateItems(ExamYearBox, Enumerable.Range(firstSupportedYear, currentYear + 10 - firstSupportedYear + 1)
                .Select(year => (PersianDigits.ToPersian(year.ToString()), (int?)year)));
            var monthNames = new[]
            {
                "فروردین", "اردیبهشت", "خرداد", "تیر", "مرداد", "شهریور",
                "مهر", "آبان", "آذر", "دی", "بهمن", "اسفند"
            };
            AddDateItems(ExamMonthBox, monthNames.Select((name, index) =>
                ($"{PersianDigits.ToPersian((index + 1).ToString("00"))} - {name}", (int?)(index + 1))));
            AddDateItems(ExamDayBox, Enumerable.Range(1, 31)
                .Select(day => (PersianDigits.ToPersian(day.ToString("00")), (int?)day)));
            AddDateItems(ExamHourBox, Enumerable.Range(0, 24)
                .Select(hour => (PersianDigits.ToPersian(hour.ToString("00")), (int?)hour)));
            AddDateItems(ExamMinuteBox, Enumerable.Range(0, 60)
                .Select(minute => (PersianDigits.ToPersian(minute.ToString("00")), (int?)minute)));
        }
        finally
        {
            _updatingDateSelectors = false;
        }
    }

    private static int? SelectedNumber(ComboBox box)
    {
        if (box.SelectedItem is not ComboBoxItem item ||
            !int.TryParse(item.Tag?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            return null;
        return value;
    }

    private static void SelectNumber(ComboBox box, int? value)
    {
        var target = value?.ToString(CultureInfo.InvariantCulture);
        box.SelectedIndex = 0;
        if (target is null)
            return;
        for (var index = 1; index < box.Items.Count; index++)
        {
            if (box.Items[index] is ComboBoxItem item &&
                string.Equals(item.Tag?.ToString(), target, StringComparison.Ordinal))
            {
                box.SelectedIndex = index;
                return;
            }
        }
    }

    private void UpdateDayItems()
    {
        var selectedDay = SelectedNumber(ExamDayBox);
        var year = SelectedNumber(ExamYearBox);
        var month = SelectedNumber(ExamMonthBox);
        var maximum = year.HasValue && month.HasValue
            ? PersianExamDate.DaysInMonth(year.Value, month.Value)
            : month is >= 1 and <= 6
                ? 31
                : month is >= 7 and <= 12
                    ? 30
                    : 31;

        _updatingDateSelectors = true;
        try
        {
            AddDateItems(ExamDayBox, Enumerable.Range(1, maximum)
                .Select(day => (PersianDigits.ToPersian(day.ToString("00")), (int?)day)));
            SelectNumber(ExamDayBox, selectedDay <= maximum ? selectedDay : null);
        }
        finally
        {
            _updatingDateSelectors = false;
        }
    }

    private static string AlignmentTag(ComboBox box, string fallback)
    {
        return (box.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? fallback;
    }

    private static void SelectAlignment(ComboBox box, string value)
    {
        for (var index = 0; index < box.Items.Count; index++)
        {
            if (box.Items[index] is ComboBoxItem item &&
                string.Equals(item.Tag?.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                box.SelectedIndex = index;
                return;
            }
        }
        box.SelectedIndex = 0;
    }

    private IEnumerable<QuestionItem> AllQuestions => _exam.Sections.SelectMany(section => section.Questions);

    private QuestionSection GetCurrentSection()
    {
        if (_selectedQuestion is not null)
        {
            var owner = _exam.Sections.FirstOrDefault(section => section.Questions.Contains(_selectedQuestion));
            if (owner is not null)
                return owner;
        }

        if (_exam.Sections.Count == 0)
            _exam.Sections.Add(new QuestionSection { Title = "بخش اول" });

        if (_selectedSection is not null && _exam.Sections.Contains(_selectedSection))
            return _selectedSection;

        _selectedSection = _exam.Sections[0];
        return _selectedSection;
    }

    private void LoadEditorFromModel()
    {
        _loadingUi = true;
        try
        {
            ShowBismillahCheck.IsChecked = _exam.Letterhead.ShowBismillah;
            ProvinceOfficeBox.Text = _exam.Letterhead.ProvinceOffice;
            DistrictOfficeBox.Text = _exam.Letterhead.DistrictOffice;
            SchoolNameBox.Text = _exam.Letterhead.SchoolName;
            SubjectNameBox.Text = _exam.Letterhead.SubjectName;
            if (string.IsNullOrWhiteSpace(BankSubjectBox.Text))
                BankSubjectBox.Text = _exam.Letterhead.SubjectName;
            if (string.IsNullOrWhiteSpace(BankGradeBox.Text))
                BankGradeBox.Text = _exam.Letterhead.GradeAndTerm;
            ExamTitleBox.Text = _exam.Letterhead.ExamTitle;
            GradeAndTermBox.Text = _exam.Letterhead.GradeAndTerm;
            DurationBox.Text = _exam.Letterhead.Duration;
            StudentNameBox.Text = _exam.Letterhead.StudentNameLabel;
            ClassLabelBox.Text = _exam.Letterhead.ClassLabel;
            TeacherLabelBox.Text = _exam.Letterhead.TeacherLabel;
            StudentClassNumberBox.Text = _exam.Letterhead.StudentClassNumberLabel;
            StudentSeatNumberBox.Text = _exam.Letterhead.StudentSeatNumberLabel;
            StudentIdNumberBox.Text = _exam.Letterhead.StudentIdNumberLabel;
            ShowWeekdayCheck.IsChecked = _exam.Letterhead.ShowWeekday;
            SelectNumber(ExamYearBox, _exam.Letterhead.ExamYear);
            SelectNumber(ExamMonthBox, _exam.Letterhead.ExamMonth);
            UpdateDayItems();
            SelectNumber(ExamDayBox, _exam.Letterhead.ExamDay);
            SelectNumber(ExamHourBox, _exam.Letterhead.ExamHour);
            SelectNumber(ExamMinuteBox, _exam.Letterhead.ExamMinute);
            SelectAlignment(StudentColumnAlignmentBox, _exam.Letterhead.StudentColumnAlignment);
            SelectAlignment(ExamColumnAlignmentBox, _exam.Letterhead.ExamColumnAlignment);
            ExamDateBox.Text = PersianExamDate.Format(_exam.Letterhead);

            TotalMarksBox.Text = PersianDigits.FormatMark(_exam.TotalMarks);
            RightMarginBox.Text = PersianDigits.ToPersian(_exam.Page.RightMarginMm.ToString(CultureInfo.InvariantCulture));
            LeftMarginBox.Text = PersianDigits.ToPersian(_exam.Page.LeftMarginMm.ToString(CultureInfo.InvariantCulture));
            TopMarginBox.Text = PersianDigits.ToPersian(_exam.Page.TopMarginMm.ToString(CultureInfo.InvariantCulture));
            BottomMarginBox.Text = PersianDigits.ToPersian(_exam.Page.BottomMarginMm.ToString(CultureInfo.InvariantCulture));
            FontFamilyBox.SelectedItem = _exam.Page.PersianFontFamily;
            BodyFontSizeBox.Text = PersianDigits.ToPersian(_exam.Page.BodyFontSizePt.ToString(CultureInfo.InvariantCulture));
            SectionTitleBox.Text = GetCurrentSection().Title;
        }
        finally
        {
            _loadingUi = false;
        }

        LoadAppearanceControls();
    }

    private void RefreshQuestionList(QuestionItem? select = null)
    {
        _loadingUi = true;
        try
        {
            var items = AllQuestions.ToList();
            QuestionList.ItemsSource = null;
            QuestionList.ItemsSource = items;
            if (select is not null && items.Contains(select))
                QuestionList.SelectedItem = select;
            else if (items.Count > 0)
                QuestionList.SelectedIndex = 0;
            else
            {
                _selectedQuestion = null;
                _selectedSection = _exam.Sections.FirstOrDefault();
            }
        }
        finally
        {
            _loadingUi = false;
        }

        BuildQuestionPaper();
        LoadSelectedQuestion();
    }

    private void QuestionCard_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is TextBoxBase || e.OriginalSource is TextBox)
        {
            _questionDragSource = null;
            return;
        }

        _questionDragSource = sender as Border;
        _questionDragStart = e.GetPosition(this);
    }

    private void QuestionCard_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_questionDragSource is not Border card ||
            !ReferenceEquals(card, sender) ||
            e.LeftButton != MouseButtonState.Pressed ||
            card.Tag is not QuestionItem question)
            return;

        var current = e.GetPosition(this);
        if (Math.Abs(current.X - _questionDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - _questionDragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        _questionDragSource = null;
        var data = new DataObject(typeof(QuestionItem), question);
        DragDrop.DoDragDrop(card, data, DragDropEffects.Move);
    }

    private void QuestionCard_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(typeof(QuestionItem)) &&
            e.Data.GetData(typeof(QuestionItem)) is QuestionItem dragged &&
            sender is Border targetCard &&
            targetCard.Tag is QuestionItem target &&
            !ReferenceEquals(dragged, target))
        {
            e.Effects = DragDropEffects.Move;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void QuestionCard_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(QuestionItem)) is not QuestionItem dragged ||
            sender is not Border targetCard ||
            targetCard.Tag is not QuestionItem target ||
            !MoveQuestionBefore(dragged, target))
            return;

        RefreshQuestionList(dragged);
        UpdatePreview();
        StatusText.Text = "سؤال جابه‌جا شد؛ بارم، متن قالب‌بندی‌شده و پاسخ آن حفظ شد.";
        e.Handled = true;
    }

    private bool MoveQuestionBefore(QuestionItem dragged, QuestionItem target)
    {
        if (ReferenceEquals(dragged, target))
            return false;

        var sourceSection = _exam.Sections.FirstOrDefault(section => section.Questions.Contains(dragged));
        var targetSection = _exam.Sections.FirstOrDefault(section => section.Questions.Contains(target));
        if (sourceSection is null || targetSection is null)
            return false;

        sourceSection.Questions.Remove(dragged);
        var targetIndex = targetSection.Questions.IndexOf(target);
        if (targetIndex < 0)
            return false;

        targetSection.Questions.Insert(targetIndex, dragged);
        ExamNumbering.Renumber(_exam);
        return true;
    }

    private void LoadSelectedQuestion()
    {
        _loadingUi = true;
        try
        {
            if (QuestionList.SelectedItem is not QuestionItem question)
            {
                _selectedQuestion = null;
                _activePaperEditor = null;
                _selectedSection = _selectedSection is not null && _exam.Sections.Contains(_selectedSection)
                    ? _selectedSection
                    : _exam.Sections.FirstOrDefault();
                QuestionEditor.Document = CreateEmptyQuestionDocument();
                QuestionMarksBox.Text = string.Empty;
                QuestionPartsBox.Text = string.Empty;
                QuestionOptionsBox.Text = string.Empty;
                AnswerTextBox.Text = string.Empty;
                SectionTitleBox.Text = _selectedSection?.Title ?? string.Empty;
                UpdateImageOptionPreviews();
                RefreshQuestionTypeTools();
                return;
            }

            _selectedQuestion = question;
            EnsureStructuredQuestionModel(question);
            _selectedSection = _exam.Sections.FirstOrDefault(section => section.Questions.Contains(question));
            if (!_installedFonts.Contains(_exam.Page.PersianFontFamily, StringComparer.CurrentCultureIgnoreCase))
                _exam.Page.PersianFontFamily = FontCatalog.ChoosePersianDefault(_installedFonts);

            FontFamily = new FontFamily(_exam.Page.PersianFontFamily);
            _paperEditors.TryGetValue(question.Id, out _activePaperEditor);
            QuestionMarksBox.Text = PersianDigits.FormatMark(question.Marks);
            QuestionPartsBox.Text = string.Join(Environment.NewLine, question.Parts);
            QuestionOptionsBox.Text = string.Join(Environment.NewLine, question.Options);
            AnswerTextBox.Text = FindAnswerEntry(question)?.Answer ?? string.Empty;
            QuestionKindBox.SelectedIndex = FindQuestionKindIndex(question.Kind);
            SectionTitleBox.Text = _selectedSection?.Title ?? string.Empty;
            EnsureImageOptionSlots(question);
            UpdateImageOptionPreviews(question);
        }
        finally
        {
            _loadingUi = false;
        }

        RefreshQuestionTypeTools();
    }

    private FlowDocument CreateEmptyQuestionDocument()
    {
        return new FlowDocument(new Paragraph(new Run(string.Empty))
        {
            FlowDirection = FlowDirection.RightToLeft,
            TextAlignment = TextAlignment.Right
        })
        {
            FlowDirection = FlowDirection.RightToLeft,
            Language = XmlLanguage.GetLanguage("fa-IR"),
            FontFamily = new FontFamily(_exam.Page.PersianFontFamily),
            FontSize = _exam.Page.QuestionFontSizePt * 96d / 72d,
            PagePadding = new Thickness(0)
        };
    }

    private FlowDocument CreateQuestionEditorDocument(QuestionItem question)
    {
        var document = CreateEmptyQuestionDocument();
        var loaded = false;
        if (!string.IsNullOrWhiteSpace(question.RichContentPackageBase64))
        {
            try
            {
                var bytes = Convert.FromBase64String(question.RichContentPackageBase64);
                using var stream = new MemoryStream(bytes);
                new TextRange(document.ContentStart, document.ContentEnd).Load(stream, DataFormats.XamlPackage);
                TableCellBorderMetadataStore.Apply(document, question.RichContentTableMetadataJson);
                loaded = document.Blocks.Count > 0;
            }
            catch (Exception exception) when (exception is FormatException or InvalidDataException or ArgumentException or XamlParseException)
            {
                StatusText.Text = "قالب متن غنی این سؤال قابل بازیابی نبود؛ متن ساده بارگذاری شد.";
            }
        }

        if (!loaded)
        {
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph(new Run(question.Prompt ?? string.Empty))
            {
                FlowDirection = FlowDirection.RightToLeft,
                TextAlignment = TextAlignment.Right,
                Margin = new Thickness(1, 3, 1, 3)
            });
        }

        // محتوای قدیمی شامل متن اصلی و فهرست‌های جداگانه زیرسؤال/گزینه است.
        // در اولین ویرایش، همه این اجزا به یک سند غنی قابل ویرایش تبدیل می‌شوند.
        if (!question.RichContentIncludesStructuredContent)
        {
            foreach (var part in question.Parts)
                document.Blocks.Add(new Paragraph(new Run(part))
                {
                    FlowDirection = FlowDirection.RightToLeft,
                    TextAlignment = TextAlignment.Right,
                    Margin = new Thickness(1, 3, 1, 3)
                });

            if (question.Options.Count > 0)
                document.Blocks.Add(new Paragraph(new Run(string.Join("     ", question.Options)))
                {
                    FlowDirection = FlowDirection.RightToLeft,
                    TextAlignment = TextAlignment.Right,
                    Margin = new Thickness(1, 3, 1, 3)
                });
        }

        document.FlowDirection = FlowDirection.RightToLeft;
        document.Language = XmlLanguage.GetLanguage("fa-IR");
        document.FontFamily = new FontFamily(_exam.Page.PersianFontFamily);
        return document;
    }

    private void BuildQuestionPaper()
    {
        if (QuestionPaperHost is null)
            return;

        CommitQuestionEditor();
        _buildingPaper = true;
        _activePaperEditor = null;
        var appearance = _exam.Appearance ??= new ExamAppearanceSettings();
        var themeBorder = CreateAppearanceBrush(appearance.TableBorderColor, Color.FromRgb(203, 213, 225));
        var themeHeader = CreateAppearanceBrush(appearance.HeaderFillColor, Color.FromRgb(238, 242, 246));
        var themeSection = CreateAppearanceBrush(appearance.SectionFillColor, Color.FromRgb(248, 250, 252));
        var themeAccent = CreateAppearanceBrush(appearance.AccentColor, Color.FromRgb(15, 76, 129));
        var themeHeaderText = CreateAppearanceBrush(appearance.HeaderTextColor, Color.FromRgb(38, 59, 80));
        var themeSectionText = CreateAppearanceBrush(appearance.SectionTextColor, Color.FromRgb(15, 76, 129));
        var themeBorderWidth = GetPaperBorderWidth();
        ApplyLetterheadAppearance();
        try
        {
            QuestionPaperHost.Children.Clear();
            _paperEditors.Clear();
            _paperMarkEditors.Clear();
            _paperAnswerEditors.Clear();
            _paperImagePreviews.Clear();
            _dirtyPaperQuestions.Clear();

            if (_exam.Sections.Count == 0 || !_exam.Sections.Any(section => section.Questions.Count > 0))
            {
                QuestionPaperHost.Children.Add(new Border
                {
                    BorderBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                    BorderThickness = new Thickness(1),
                    Background = new SolidColorBrush(Color.FromRgb(248, 250, 252)),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(24),
                    Margin = new Thickness(0, 4, 0, 12),
                    Child = new TextBlock
                    {
                        Text = "هنوز سؤالی به برگه اضافه نشده است. از دکمه «سؤال» برای شروع استفاده کنید.",
                        FontSize = 14,
                        Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                        TextAlignment = TextAlignment.Center,
                        TextWrapping = TextWrapping.Wrap
                    }
                });
                return;
            }

            var paperHeader = new Grid
            {
                FlowDirection = FlowDirection.RightToLeft,
                Background = themeHeader,
                Margin = new Thickness(0, 0, 0, 6)
            };
            paperHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(appearance.ShowQuestionNumbers ? 58 : 0) });
            paperHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            paperHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(appearance.ShowMarksColumn ? 74 : 0) });
            foreach (var column in new[] { "ردیف", "سؤالات", "بارم" })
            {
                var index = Array.IndexOf(new[] { "ردیف", "سؤالات", "بارم" }, column);
                var cell = new Border
                {
                    BorderBrush = themeBorder,
                    BorderThickness = new Thickness(themeBorderWidth),
                    Padding = new Thickness(6),
                    Child = new TextBlock
                    {
                        Text = column,
                        FontWeight = FontWeights.Bold,
                        Foreground = themeHeaderText,
                        TextAlignment = TextAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Stretch
                    }
                };
                Grid.SetColumn(cell, index);
                paperHeader.Children.Add(cell);
            }
            QuestionPaperHost.Children.Add(paperHeader);

            var questionOrdinal = 0;
            foreach (var section in _exam.Sections)
            {
                var sectionTitle = new TextBox
                {
                    ContextMenu = CreatePersianEditingContextMenu(),
                    AllowDrop = true,
                    Text = section.Title,
                    FontSize = 14,
                    FontWeight = FontWeights.Bold,
                    Foreground = themeSectionText,
                    TextAlignment = TextAlignment.Center,
                    FlowDirection = FlowDirection.RightToLeft,
                    Background = themeSection,
                    BorderBrush = themeBorder,
                    BorderThickness = new Thickness(0, themeBorderWidth, 0, themeBorderWidth),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 10, 0, 6),
                    ToolTip = "عنوان بخش را مستقیماً روی برگه ویرایش کنید."
                };
                sectionTitle.GotFocus += (_, _) =>
                {
                    _selectedSection = section;
                    _selectedQuestion = null;
                };
                sectionTitle.TextChanged += (_, _) =>
                {
                    if (_buildingPaper || _loadingUi)
                        return;
                    section.Title = sectionTitle.Text;
                    if (ReferenceEquals(section, _selectedSection))
                        SectionTitleBox.Text = section.Title;
                    SchedulePreviewUpdate();
                };
                QuestionPaperHost.Children.Add(sectionTitle);

                foreach (var question in section.Questions)
                {
                    EnsureImageOptionSlots(question);
                    var questionFill = CreateAppearanceBrush(
                        questionOrdinal++ % 2 == 0 ? appearance.QuestionFillColor : appearance.AlternateQuestionFillColor,
                        Colors.White);
                    var row = new Grid
                    {
                        FlowDirection = FlowDirection.RightToLeft,
                        Margin = appearance.CompactQuestionRows
                            ? new Thickness(0, 0, 0, 2)
                            : new Thickness(0, 0, 0, 6),
                        Background = questionFill
                    };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(appearance.ShowQuestionNumbers ? 58 : 0) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(appearance.ShowMarksColumn ? 74 : 0) });

                    var numberCell = new Border
                    {
                        Cursor = Cursors.SizeAll,
                        Tag = question,
                        ToolTip = "برای جابه‌جایی آهنربایی سؤال، این قسمت را بکشید.",
                        BorderBrush = themeBorder,
                        BorderThickness = new Thickness(0, 0, 0, themeBorderWidth),
                        Background = themeHeader,
                        Visibility = appearance.ShowQuestionNumbers ? Visibility.Visible : Visibility.Collapsed,
                        Padding = new Thickness(4),
                        Child = new TextBlock
                        {
                            Text = PersianDigits.ToPersian(question.Number.ToString(CultureInfo.InvariantCulture)),
                            FontSize = 13,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = themeHeaderText,
                            TextAlignment = TextAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center,
                            HorizontalAlignment = HorizontalAlignment.Center
                        }
                    };
                    numberCell.PreviewMouseLeftButtonDown += QuestionCard_PreviewMouseLeftButtonDown;
                    numberCell.PreviewMouseMove += QuestionCard_PreviewMouseMove;
                    Grid.SetColumn(numberCell, 0);
                    row.Children.Add(numberCell);

                    var contentStack = new StackPanel { FlowDirection = FlowDirection.RightToLeft };
                    var editor = new RichTextBox
                    {
                        ContextMenu = CreatePersianEditingContextMenu(),
                        AllowDrop = true,
                        Document = CreateQuestionEditorDocument(question),
                        FontFamily = new FontFamily(_exam.Page.PersianFontFamily),
                        FontSize = _exam.Page.QuestionFontSizePt * 96d / 72d,
                        FlowDirection = FlowDirection.RightToLeft,
                        Language = XmlLanguage.GetLanguage("fa-IR"),
                        Background = questionFill,
                        BorderThickness = new Thickness(0),
                        Padding = new Thickness(10, 8, 10, 8),
                        MinHeight = appearance.CompactQuestionRows ? 72 : 105,
                        MaxHeight = 1200,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                        AcceptsTab = true,
                        Tag = question.Id,
                        ToolTip = "متن سؤال را مستقیماً در همین محل ویرایش کنید."
                    };
                    editor.GotFocus += (_, _) => SelectQuestionInPaper(question, editor);
                    editor.PreviewMouseDown += (_, _) => SelectQuestionInPaper(question, editor);
                    editor.TextChanged += (_, _) =>
                    {
                        if (_buildingPaper || _loadingUi)
                            return;
                        SelectQuestionInPaper(question, editor);
                        _dirtyPaperQuestions.Add(question.Id);
                        SchedulePreviewUpdate();
                    };
                    editor.LostFocus += (_, _) => CommitQuestionContent(question, editor);
                    _paperEditors[question.Id] = editor;

                    var editorBorder = new Border
                    {
                        BorderBrush = themeBorder,
                        BorderThickness = new Thickness(0, 0, 0, themeBorderWidth),
                        Background = questionFill,
                        Child = editor
                    };
                    contentStack.Children.Add(editorBorder);

                    var structuredPreview = BuildStructuredQuestionPreview(
                        question, themeAccent, themeHeaderText, themeBorder, questionFill, themeBorderWidth);
                    if (structuredPreview is not null)
                        contentStack.Children.Add(structuredPreview);

                    var answerExpander = new Expander
                    {
                        Header = "کلید پاسخ / پاسخ تشریحی",
                        IsExpanded = false,
                        Margin = new Thickness(6, 4, 6, 6),
                        FlowDirection = FlowDirection.RightToLeft
                    };
                    var answerEditor = new TextBox
                    {
                        ContextMenu = CreatePersianEditingContextMenu(),
                        AllowDrop = true,
                        Text = FindAnswerEntry(question)?.Answer ?? string.Empty,
                        AcceptsReturn = true,
                        TextWrapping = TextWrapping.Wrap,
                        MinHeight = 46,
                        MaxHeight = 150,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        Margin = new Thickness(2, 5, 2, 5),
                        ToolTip = "پاسخ یا راهنمای تصحیح این سؤال"
                    };
                    answerEditor.GotFocus += (_, _) => SelectQuestionInPaper(question, editor);
                    answerEditor.TextChanged += (_, _) =>
                    {
                        if (_buildingPaper || _loadingUi)
                            return;
                        SelectQuestionInPaper(question, editor);
                        GetOrCreateAnswerEntry(question).Answer = answerEditor.Text;
                        SchedulePreviewUpdate();
                    };
                    _paperAnswerEditors[question.Id] = answerEditor;
                    answerExpander.Content = answerEditor;
                    contentStack.Children.Add(answerExpander);

                    var imageExpander = new Expander
                    {
                        Header = "گزینه‌های تصویری",
                        IsExpanded = false,
                        Margin = new Thickness(6, 0, 6, 8),
                        FlowDirection = FlowDirection.RightToLeft
                    };
                    var imageGrid = new UniformGrid { Columns = 2, Margin = new Thickness(2) };
                    var previewImages = new Image[4];
                    for (var imageIndex = 0; imageIndex < 4; imageIndex++)
                    {
                        var capturedIndex = imageIndex;
                        var optionPanel = new StackPanel { Margin = new Thickness(4), FlowDirection = FlowDirection.RightToLeft };
                        optionPanel.Children.Add(new TextBlock
                        {
                            Text = "گزینه " + ImageOptionLabels[capturedIndex],
                            FontWeight = FontWeights.SemiBold,
                            TextAlignment = TextAlignment.Center,
                            Margin = new Thickness(0, 2, 0, 3)
                        });
                        var imagePreview = new Image
                        {
                            Height = 86,
                            Stretch = Stretch.Uniform,
                            Margin = new Thickness(2),
                            HorizontalAlignment = HorizontalAlignment.Center
                        };
                        previewImages[capturedIndex] = imagePreview;
                        optionPanel.Children.Add(new Border
                        {
                            BorderBrush = themeBorder,
                            BorderThickness = new Thickness(1),
                            Padding = new Thickness(3),
                            Child = imagePreview
                        });
                        var chooseButton = new Button { Content = "انتخاب تصویر", Tag = capturedIndex, Padding = new Thickness(7, 4, 7, 4) };
                        chooseButton.Click += (sender, args) =>
                        {
                            SelectQuestionInPaper(question, editor);
                            ChooseImageOption_Click(sender, args);
                        };
                        optionPanel.Children.Add(chooseButton);
                        var clearButton = new Button { Content = "حذف تصویر", Tag = capturedIndex, Padding = new Thickness(7, 3, 7, 3) };
                        clearButton.Click += (sender, args) =>
                        {
                            SelectQuestionInPaper(question, editor);
                            ClearImageOption_Click(sender, args);
                        };
                        optionPanel.Children.Add(clearButton);
                        imageGrid.Children.Add(optionPanel);
                    }
                    _paperImagePreviews[question.Id] = previewImages;
                    imageExpander.Content = imageGrid;
                    contentStack.Children.Add(imageExpander);

                    var contentCell = new Border
                    {
                        BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                        BorderThickness = new Thickness(0, 0, 0, 1),
                        Child = contentStack
                    };
                    Grid.SetColumn(contentCell, 1);
                    row.Children.Add(contentCell);

                    var marksEditor = new TextBox
                    {
                        ContextMenu = CreatePersianEditingContextMenu(),
                        Text = PersianDigits.FormatMark(question.Marks),
                        Width = 58,
                        Height = 34,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextAlignment = TextAlignment.Center,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        Padding = new Thickness(2),
                        Margin = new Thickness(2),
                        BorderBrush = themeBorder,
                        Background = questionFill,
                        Foreground = themeHeaderText,
                        ToolTip = "بارم سؤال را همین‌جا تغییر دهید."
                    };
                    marksEditor.GotFocus += (_, _) => SelectQuestionInPaper(question, editor);
                    marksEditor.TextChanged += (_, _) =>
                    {
                        if (_buildingPaper || _loadingUi)
                            return;
                        SelectQuestionInPaper(question, editor);
                        if (PersianDigits.TryParseMark(marksEditor.Text, out var mark) && mark >= 0)
                        {
                            question.Marks = mark;
                            var answer = FindAnswerEntry(question);
                            if (answer is not null)
                                answer.Marks = mark;
                            SchedulePreviewUpdate();
                        }
                    };
                    marksEditor.LostFocus += (_, _) =>
                    {
                        if (!PersianDigits.TryParseMark(marksEditor.Text, out var mark) || mark < 0)
                        {
                            StatusText.Text = "بارم این سؤال معتبر نیست؛ مقدار قبلی حفظ شد.";
                            _loadingUi = true;
                            marksEditor.Text = PersianDigits.FormatMark(question.Marks);
                            _loadingUi = false;
                        }
                    };
                    _paperMarkEditors[question.Id] = marksEditor;
                    var marksCell = new Border
                    {
                        BorderBrush = themeBorder,
                        BorderThickness = new Thickness(themeBorderWidth, 0, 0, themeBorderWidth),
                        Background = themeHeader,
                        Visibility = appearance.ShowMarksColumn ? Visibility.Visible : Visibility.Collapsed,
                        Child = marksEditor
                    };
                    Grid.SetColumn(marksCell, 2);
                    row.Children.Add(marksCell);

                    var questionCard = new Border
                    {
                        BorderBrush = themeBorder,
                        BorderThickness = new Thickness(themeBorderWidth),
                        Background = Brushes.White,
                        Margin = new Thickness(0, 0, 0, 4),
                        Child = row,
                        Tag = question,
                        AllowDrop = true,
                        ToolTip = "برای جابه‌جایی سؤال، آن را از ناحیه شماره بکشید و روی محل مقصد رها کنید."
                    };
                    questionCard.DragOver += QuestionCard_DragOver;
                    questionCard.Drop += QuestionCard_Drop;
                    QuestionPaperHost.Children.Add(questionCard);
                }
            }

            foreach (var question in AllQuestions)
                UpdateImageOptionPreviews(question);
        }
        finally
        {
            _buildingPaper = false;
        }

        if (_selectedQuestion is not null && _paperEditors.TryGetValue(_selectedQuestion.Id, out var active))
            _activePaperEditor = active;
        else
            _activePaperEditor = _paperEditors.Values.FirstOrDefault();
    }

    private void SelectQuestionInPaper(QuestionItem question, RichTextBox editor)
    {
        _activePaperEditor = editor;
        _selectedQuestion = question;
        _selectedSection = _exam.Sections.FirstOrDefault(section => section.Questions.Contains(question));
        if (!ReferenceEquals(QuestionList.SelectedItem, question))
        {
            _loadingUi = true;
            try
            {
                QuestionList.SelectedItem = question;
                QuestionKindBox.SelectedIndex = FindQuestionKindIndex(question.Kind);
                QuestionMarksBox.Text = PersianDigits.FormatMark(question.Marks);
                SectionTitleBox.Text = _selectedSection?.Title ?? string.Empty;
            }
            finally
            {
                _loadingUi = false;
            }
        }
    }

    private void MarkActiveQuestionDirty()
    {
        if (_selectedQuestion is null)
            return;
        _dirtyPaperQuestions.Add(_selectedQuestion.Id);
        SchedulePreviewUpdate();
    }

    private void CommitQuestionContent(QuestionItem question, RichTextBox editor)
    {
        if (_loadingUi || _buildingPaper)
            return;

        var range = new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd);
        question.Prompt = range.Text.TrimEnd('\r', '\n', '\a').Trim();

        try
        {
            using var stream = new MemoryStream();
            range.Save(stream, DataFormats.XamlPackage);
            question.RichContentPackageBase64 = Convert.ToBase64String(stream.ToArray());
            question.RichContentTableMetadataJson = TableCellBorderMetadataStore.Capture(editor.Document);
            question.RichContentIncludesStructuredContent = true;
            question.Parts.Clear();
            question.Options.Clear();
            _dirtyPaperQuestions.Remove(question.Id);
        }
        catch (InvalidOperationException)
        {
            StatusText.Text = "ذخیره محتوای غنی سؤال ناموفق بود؛ متن فعلی در ویرایشگر باقی مانده است.";
        }
    }

    private static int FindQuestionKindIndex(QuestionKind kind) => kind switch
    {
        QuestionKind.Essay => 0,
        QuestionKind.ShortAnswer => 1,
        QuestionKind.MultipleChoice => 2,
        QuestionKind.TrueFalse => 3,
        QuestionKind.FillInTheBlank => 4,
        QuestionKind.Matching => 5,
        QuestionKind.FourImageChoice => 6,
        QuestionKind.Mixed => 7,
        _ => 0
    };

    private static readonly string[] ImageOptionLabels = ["الف", "ب", "ج", "د"];

    private static void EnsureImageOptionSlots(QuestionItem question)
    {
        while (question.ImageOptions.Count < 4)
        {
            var index = question.ImageOptions.Count;
            question.ImageOptions.Add(new QuestionImageOption { Label = ImageOptionLabels[index] });
        }
        for (var index = 0; index < 4; index++)
            question.ImageOptions[index].Label = ImageOptionLabels[index];
    }

    private static BitmapImage? DecodeImageOption(string? imageBase64)
    {
        if (string.IsNullOrWhiteSpace(imageBase64))
            return null;

        var bytes = Convert.FromBase64String(imageBase64);
        using var stream = new MemoryStream(bytes);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private void UpdateImageOptionPreviews(QuestionItem? question = null)
    {
        var previews = new[] { ImageOptionPreview0, ImageOptionPreview1, ImageOptionPreview2, ImageOptionPreview3 };
        if (question is null)
        {
            foreach (var preview in previews)
                preview.Source = null;
            foreach (var group in _paperImagePreviews.Values)
                foreach (var preview in group)
                    preview.Source = null;
            return;
        }

        EnsureImageOptionSlots(question);
        _paperImagePreviews.TryGetValue(question.Id, out var paperPreviews);
        for (var index = 0; index < previews.Length; index++)
        {
            try
            {
                var image = DecodeImageOption(question.ImageOptions[index].ImageBase64);
                previews[index].Source = image;
                if (paperPreviews is not null && index < paperPreviews.Length)
                    paperPreviews[index].Source = image;
            }
            catch (Exception exception) when (exception is FormatException or IOException or NotSupportedException or ArgumentException)
            {
                previews[index].Source = null;
                if (paperPreviews is not null && index < paperPreviews.Length)
                    paperPreviews[index].Source = null;
                StatusText.Text = $"تصویر گزینه {ImageOptionLabels[index]} قابل بازیابی نبود.";
            }
        }
    }

    private void ChooseImageOption_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedQuestion is null || sender is not Button button ||
            !int.TryParse(button.Tag?.ToString(), out var index) || index is < 0 or > 3)
        {
            ShowRtlMessageBox("ابتدا یک سؤال را انتخاب کنید.", "گزینه تصویری",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = $"انتخاب تصویر گزینه {ImageOptionLabels[index]}",
            Filter = "تصاویر|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|همه فایل‌ها|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(dialog.FileName, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();

            BitmapSource source = bitmap;
            if (ImageGrayscaleCheck.IsChecked == true)
            {
                var grey = new FormatConvertedBitmap(bitmap, PixelFormats.Gray8, null, 0);
                grey.Freeze();
                source = grey;
            }

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var stream = new MemoryStream();
            encoder.Save(stream);

            EnsureImageOptionSlots(_selectedQuestion);
            _selectedQuestion.ImageOptions[index].ImageBase64 = Convert.ToBase64String(stream.ToArray());
            if (_selectedQuestion.Kind is not (QuestionKind.FourImageChoice or QuestionKind.Mixed))
            {
                _selectedQuestion.Kind = QuestionKind.FourImageChoice;
                _loadingUi = true;
                QuestionKindBox.SelectedIndex = FindQuestionKindIndex(_selectedQuestion.Kind);
                _loadingUi = false;
            }

            UpdateImageOptionPreviews(_selectedQuestion);
            UpdatePreview();
            StatusText.Text = $"تصویر گزینه {ImageOptionLabels[index]} افزوده شد.";
        }
        catch (Exception exception)
        {
            ShowRtlMessageBox("بارگذاری تصویر گزینه ناموفق بود:\n" + exception.Message,
                "گزینه تصویری", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ClearImageOption_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedQuestion is null || sender is not Button button ||
            !int.TryParse(button.Tag?.ToString(), out var index) || index is < 0 or > 3)
            return;

        EnsureImageOptionSlots(_selectedQuestion);
        _selectedQuestion.ImageOptions[index].ImageBase64 = null;
        UpdateImageOptionPreviews(_selectedQuestion);
        UpdatePreview();
    }

    private void CommitQuestionEditor()
    {
        if (_loadingUi || _buildingPaper || _dirtyPaperQuestions.Count == 0)
            return;

        foreach (var questionId in _dirtyPaperQuestions.ToArray())
        {
            var question = AllQuestions.FirstOrDefault(item =>
                string.Equals(item.Id, questionId, StringComparison.Ordinal));
            if (question is not null && _paperEditors.TryGetValue(questionId, out var editor))
                CommitQuestionContent(question, editor);
            else
                _dirtyPaperQuestions.Remove(questionId);
        }
    }

    private static List<string> SplitEditorLines(string? text)
    {
        return (text ?? string.Empty)
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
    }

    private AnswerKeyEntry? FindAnswerEntry(QuestionItem question)
    {
        return _exam.AnswerKey.FirstOrDefault(answer =>
                   string.Equals(answer.QuestionId, question.Id, StringComparison.Ordinal))
            ?? _exam.AnswerKey.FirstOrDefault(answer =>
                   string.IsNullOrWhiteSpace(answer.QuestionId) && answer.QuestionNumber == question.Number);
    }

    private AnswerKeyEntry GetOrCreateAnswerEntry(QuestionItem question)
    {
        var entry = FindAnswerEntry(question);
        if (entry is null)
        {
            entry = new AnswerKeyEntry
            {
                QuestionId = question.Id,
                QuestionNumber = question.Number,
                Answer = string.Empty,
                Marks = question.Marks
            };
            _exam.AnswerKey.Add(entry);
        }
        else
        {
            entry.QuestionId = question.Id;
            entry.QuestionNumber = question.Number;
        }
        return entry;
    }

    private void QuestionParts_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loadingUi)
            return;
        CommitQuestionEditor();
        UpdatePreview();
    }

    private void QuestionOptions_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loadingUi)
            return;
        CommitQuestionEditor();
        UpdatePreview();
    }

    private void AnswerTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loadingUi || _selectedQuestion is null)
            return;
        GetOrCreateAnswerEntry(_selectedQuestion).Answer = AnswerTextBox.Text.Trim();
        UpdatePreview();
        StatusText.Text = "کلید پاسخ سؤال ثبت شد.";
    }

    private void ApplyLetterheadFields()
    {
        _exam.Letterhead.ShowBismillah = ShowBismillahCheck.IsChecked == true;
        _exam.Letterhead.ProvinceOffice = ProvinceOfficeBox.Text.Trim();
        _exam.Letterhead.DistrictOffice = DistrictOfficeBox.Text.Trim();
        _exam.Letterhead.SchoolName = SchoolNameBox.Text.Trim();
        _exam.Letterhead.SubjectName = SubjectNameBox.Text.Trim();
        _exam.Letterhead.ExamTitle = ExamTitleBox.Text.Trim();
        _exam.Letterhead.GradeAndTerm = GradeAndTermBox.Text.Trim();
        _exam.Letterhead.Duration = DurationBox.Text.Trim();
        _exam.Letterhead.StudentNameLabel = StudentNameBox.Text.Trim();
        _exam.Letterhead.ClassLabel = ClassLabelBox.Text.Trim();
        _exam.Letterhead.TeacherLabel = TeacherLabelBox.Text.Trim();
        _exam.Letterhead.StudentClassNumberLabel = StudentClassNumberBox.Text.Trim();
        _exam.Letterhead.StudentSeatNumberLabel = StudentSeatNumberBox.Text.Trim();
        _exam.Letterhead.StudentIdNumberLabel = StudentIdNumberBox.Text.Trim();
        _exam.Letterhead.ExamYear = SelectedNumber(ExamYearBox);
        _exam.Letterhead.ExamMonth = SelectedNumber(ExamMonthBox);
        _exam.Letterhead.ExamDay = SelectedNumber(ExamDayBox);
        _exam.Letterhead.ExamHour = SelectedNumber(ExamHourBox);
        _exam.Letterhead.ExamMinute = SelectedNumber(ExamMinuteBox);
        _exam.Letterhead.ShowWeekday = ShowWeekdayCheck.IsChecked == true;
        _exam.Letterhead.StudentColumnAlignment = AlignmentTag(StudentColumnAlignmentBox, "Right");
        _exam.Letterhead.ExamColumnAlignment = AlignmentTag(ExamColumnAlignmentBox, "Right");
        _exam.Letterhead.ExamDate = PersianExamDate.Format(_exam.Letterhead);
        ExamDateBox.Text = _exam.Letterhead.ExamDate;
        _exam.Title = string.IsNullOrWhiteSpace(_exam.Letterhead.ExamTitle) ? "آزمون جدید" : _exam.Letterhead.ExamTitle;
    }

    private void ApplyPageFields()
    {
        var right = ParseMillimeters(RightMarginBox.Text, "حاشیه راست");
        var left = ParseMillimeters(LeftMarginBox.Text, "حاشیه چپ");
        var top = ParseMillimeters(TopMarginBox.Text, "حاشیه بالا");
        var bottom = ParseMillimeters(BottomMarginBox.Text, "حاشیه پایین");

        if (right < 5 || left < 5 || top < 5 || bottom < 5)
            throw new InvalidOperationException("حاشیه چاپ نباید از ۵ میلی‌متر کمتر باشد.");
        if (right + left > 190 || top + bottom > 277)
            throw new InvalidOperationException("مجموع حاشیه‌ها برای کاغذ A4 بیش از اندازه است.");

        _exam.Page.RightMarginMm = right;
        _exam.Page.LeftMarginMm = left;
        _exam.Page.TopMarginMm = top;
        _exam.Page.BottomMarginMm = bottom;
    }

    private static double ParseMillimeters(string text, string label)
    {
        var normalized = PersianDigits.ToLatin(text).Trim();
        if (!double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            throw new InvalidOperationException($"مقدار «{label}» معتبر نیست.");
        return value;
    }

    private void UpdatePreview()
    {
        try
        {
            CommitQuestionEditor();
            ApplyLetterheadFields();
            var document = _showAnswerKey
                ? _builder.BuildAnswerKeyDocument(_exam)
                : IncludeAnswerKeyCheck.IsChecked == true
                    ? _builder.BuildExamWithAnswerKeyDocument(_exam)
                    : _builder.BuildExamDocument(_exam);
            PreviewReader.Document = document;
            PreviewModeText.Text = _showAnswerKey ? "پاسخ‌نامه" : "برگه آزمون";
            UpdateMarksStatus();
            if (_readyForEdits && !_restoringHistory)
                _history.Capture(_exam);
            if (_readyForEdits)
            {
                _hasPendingChanges = true;
                _autosaveTimer.Stop();
                _autosaveTimer.Start();
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = "خطا در به‌روزرسانی پیش‌نمایش: " + ex.Message;
        }
    }

    private void UpdateMarksStatus()
    {
        var assigned = MarkCalculator.SumAssignedMarks(_exam);
        var remaining = _exam.TotalMarks - assigned;
        MarksStatusText.Text = assigned == _exam.TotalMarks
            ? $"بارم‌بندی کامل است: {PersianDigits.FormatMark(assigned)} از {PersianDigits.FormatMark(_exam.TotalMarks)}"
            : remaining > 0
                ? $"باقی‌مانده بارم: {PersianDigits.FormatMark(remaining)} از نمره کل"
                : $"مغایرت بارم: {PersianDigits.FormatMark(Math.Abs(remaining))} نمره بیشتر از حد مجاز";
        MarksStatusText.Foreground = assigned == _exam.TotalMarks
            ? new SolidColorBrush(Color.FromRgb(26, 128, 83))
            : assigned > _exam.TotalMarks
                ? new SolidColorBrush(Color.FromRgb(190, 60, 55))
                : new SolidColorBrush(Color.FromRgb(15, 76, 129));

        var questions = AllQuestions.ToList();
        var typeNames = new Dictionary<QuestionKind, string>
        {
            [QuestionKind.MultipleChoice] = "چندگزینه‌ای",
            [QuestionKind.TrueFalse] = "صحیح/غلط",
            [QuestionKind.Matching] = "وصل‌کردنی",
            [QuestionKind.FillInTheBlank] = "جای‌خالی",
            [QuestionKind.ShortAnswer] = "پاسخ کوتاه",
            [QuestionKind.Essay] = "تشریحی",
            [QuestionKind.FourImageChoice] = "چهار تصویری",
            [QuestionKind.Mixed] = "ترکیبی"
        };
        var breakdown = questions.GroupBy(question => question.Kind)
            .OrderBy(group => group.Key)
            .Select(group => $"{typeNames.GetValueOrDefault(group.Key, group.Key.ToString())}: {PersianDigits.ToPersian(group.Count().ToString(CultureInfo.InvariantCulture))}")
            .ToList();

        var pageCount = 0;
        try
        {
            if (PreviewReader.Document is IDocumentPaginatorSource source)
            {
                var paginator = source.DocumentPaginator;
                if (!paginator.IsPageCountValid)
                    paginator.ComputePageCount();
                pageCount = Math.Max(1, paginator.PageCount);
            }
        }
        catch
        {
            pageCount = 0;
        }

        StatsStatusText.Text = $"{PersianDigits.ToPersian(questions.Count.ToString(CultureInfo.InvariantCulture))} سؤال | " +
            $"{(pageCount > 0 ? PersianDigits.ToPersian(pageCount.ToString(CultureInfo.InvariantCulture)) : "—")} صفحه";
        StatsStatusText.ToolTip = breakdown.Count == 0
            ? "هنوز سؤالی در آزمون وجود ندارد."
            : "تعداد سؤال‌ها به تفکیک نوع: " + string.Join("، ", breakdown);
    }

    private async Task<bool> SaveCurrentBeforeSwitchAsync()
    {
        _autosaveTimer.Stop();
        try
        {
            CommitQuestionEditor();
            ApplyLetterheadFields();
            if (!_hasPendingChanges)
                return true;

            var savedPath = await _libraryService.SaveAutosaveAsync(_exam);
            await _versionHistoryStore.CreateVersionAsync(_exam, "پیش از تعویض آزمون", force: true);
            _hasPendingChanges = false;
            StatusText.Text = "نسخه فعلی پیش از تعویض سند ذخیره شد: " + Path.GetFileName(savedPath);
            return true;
        }
        catch (Exception exception)
        {
            ShowRtlMessageBox(
                "تعویض سند انجام نشد تا تغییرات فعلی از دست نرود.\n" + exception.Message,
                "ذخیره پیش از تعویض سند ناموفق بود",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return false;
        }
    }

    private async void New_Click(object sender, RoutedEventArgs e)
    {
        var answer = ShowRtlMessageBox("یک آزمون جدید ساخته شود؟ ابتدا نسخه‌ای از وضعیت فعلی در کتابخانه محلی ذخیره می‌شود.",
            "آزمون جدید", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
            return;

        if (!await SaveCurrentBeforeSwitchAsync())
            return;

        _exam = new ExamDocument();
        _exam.Sections.Add(new QuestionSection { Title = "بخش اول" });
        _selectedSection = _exam.Sections[0];
        _exam.Page.PersianFontFamily = FontCatalog.ChoosePersianDefault(_installedFonts);
        _currentFilePath = null;
        _showAnswerKey = false;
        _history.Reset(_exam);
        LoadEditorFromModel();
        RefreshQuestionList();
        UpdatePreview();
        StatusText.Text = "آزمون جدید ایجاد شد.";
    }

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        if (!await SaveCurrentBeforeSwitchAsync())
            return;

        try
        {
            var path = ChooseSavedExam(_libraryService.ListSavedExams());
            if (path is null)
                return;

            var loaded = await _fileStore.LoadAsync(path);
            _autosaveTimer.Stop();
            _exam = loaded;
            ExamNumbering.Renumber(_exam);
            _selectedSection = _exam.Sections.FirstOrDefault();
            _selectedQuestion = null;
            _currentFilePath = null;
            _showAnswerKey = false;
            _history.Reset(_exam);
            LoadEditorFromModel();
            RefreshQuestionList();
            UpdatePreview();
            _autosaveTimer.Stop();
            _hasPendingChanges = false;
            StatusText.Text = "آزمون از کتابخانه داخلی باز شد.";
        }
        catch (Exception ex)
        {
            ShowRtlMessageBox("باز کردن آزمون ناموفق بود:\n" + ex.Message,
                "باز کردن آزمون", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private string? ChooseSavedExam(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            ShowRtlMessageBox("هنوز آزمونی در کتابخانه داخلی ذخیره نشده است.",
                "آزمون‌های من", MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }

        var list = new ListBox { Margin = new Thickness(10), DisplayMemberPath = "DisplayText" };
        foreach (var path in paths)
        {
            var fileName = Path.GetFileNameWithoutExtension(path);
            var modified = File.GetLastWriteTime(path);
            list.Items.Add(new SavedExamChoice(path, fileName.Replace('_', '،'), modified));
        }
        list.SelectedIndex = 0;

        var open = new Button
        {
            Content = "باز کردن",
            IsDefault = true,
            Margin = new Thickness(10, 0, 10, 10),
            Padding = new Thickness(16, 8, 16, 8)
        };
        var panel = new DockPanel();
        DockPanel.SetDock(open, Dock.Bottom);
        panel.Children.Add(open);
        panel.Children.Add(list);

        var window = new Window
        {
            Title = "آزمون‌های ذخیره‌شده",
            Owner = this,
            Content = panel,
            Width = 560,
            Height = 420,
            FlowDirection = FlowDirection.RightToLeft,
            FontFamily = FontFamily,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.CanResize
        };
        open.Click += (_, _) => window.DialogResult = true;
        list.MouseDoubleClick += (_, _) => window.DialogResult = true;
        return window.ShowDialog() == true
            ? (list.SelectedItem as SavedExamChoice)?.Path
            : null;
    }

    private sealed record SavedExamChoice(string Path, string Name, DateTime Modified)
    {
        public string DisplayText => $"{Name}  —  {Modified:yyyy/MM/dd  HH:mm}";
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        CommitQuestionEditor();
        ApplyLetterheadFields();

        try
        {
            await _libraryService.SaveAutosaveAsync(_exam);
            await _versionHistoryStore.CreateVersionAsync(_exam, "ذخیره دستی", force: true);
            _autosaveTimer.Stop();
            _hasPendingChanges = false;
            StatusText.Text = "آزمون در کتابخانه داخلی ذخیره شد؛ نسخه تاریخچه نیز ثبت شد.";
        }
        catch (Exception ex)
        {
            ShowRtlMessageBox("ذخیره آزمون ناموفق بود:\n" + ex.Message,
                "ذخیره آزمون", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void History_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var versions = await _versionHistoryStore.ListVersionsAsync(_exam.Id);
            if (versions.Count == 0)
            {
                ShowRtlMessageBox("برای این آزمون هنوز نسخه تاریخی ثبت نشده است.",
                    "تاریخچه نسخه‌ها", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var list = new ListBox { Margin = new Thickness(10), DisplayMemberPath = "DisplayText" };
            foreach (var version in versions)
                list.Items.Add(version);
            list.SelectedIndex = 0;

            var restore = new Button
            {
                Content = "بازیابی نسخه انتخاب‌شده",
                IsDefault = true,
                Margin = new Thickness(10, 0, 10, 10),
                Padding = new Thickness(14, 8, 14, 8)
            };
            var panel = new DockPanel();
            DockPanel.SetDock(restore, Dock.Bottom);
            panel.Children.Add(restore);
            panel.Children.Add(list);

            var window = new Window
            {
                Title = "تاریخچه نسخه‌های آزمون",
                Owner = this,
                Content = panel,
                Width = 620,
                Height = 440,
                FlowDirection = FlowDirection.RightToLeft,
                FontFamily = FontFamily,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            restore.Click += (_, _) => window.DialogResult = true;

            if (window.ShowDialog() != true || list.SelectedItem is not ExamVersionInfo selected)
                return;

            var confirm = ShowRtlMessageBox(
                "نسخه انتخاب‌شده بازیابی می‌شود. وضعیت فعلی ابتدا در تاریخچه نگهداری خواهد شد. ادامه می‌دهید؟",
                "بازیابی نسخه", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes)
                return;

            await _versionHistoryStore.CreateVersionAsync(_exam, "پیش از بازیابی نسخه", force: true);
            var restored = await _versionHistoryStore.LoadVersionAsync(_exam.Id, selected.VersionId);

            _autosaveTimer.Stop();
            _restoringHistory = true;
            try
            {
                _exam = restored;
                ExamNumbering.Renumber(_exam);
                _selectedSection = _exam.Sections.FirstOrDefault();
                _selectedQuestion = null;
                _currentFilePath = null;
                _showAnswerKey = false;
                _history.Reset(_exam);
                LoadEditorFromModel();
                RefreshQuestionList();
                UpdatePreview();
                await _libraryService.SaveAutosaveAsync(_exam);
                await _versionHistoryStore.CreateVersionAsync(_exam, "بازیابی نسخه قدیمی", force: true);
                _history.Reset(_exam);
                _autosaveTimer.Stop();
                _hasPendingChanges = false;
            }
            finally
            {
                _restoringHistory = false;
            }

            StatusText.Text = "نسخه انتخاب‌شده بازیابی شد؛ نسخه‌های قبلی و وضعیت پیشین محفوظ هستند.";
        }
        catch (Exception ex)
        {
            ShowRtlMessageBox("بازیابی نسخه ناموفق بود:\n" + ex.Message,
                "تاریخچه نسخه‌ها", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportPdf_Click(object sender, RoutedEventArgs e)
    {
        CommitQuestionEditor();
        ApplyLetterheadFields();

        var dialog = new SaveFileDialog
        {
            Title = "خروجی PDF آماده چاپ",
            Filter = "سند PDF (*.pdf)|*.pdf",
            DefaultExt = ".pdf",
            AddExtension = true,
            FileName = string.IsNullOrWhiteSpace(_exam.Letterhead.ExamTitle)
                ? "آزمون.pdf"
                : _exam.Letterhead.ExamTitle + ".pdf",
            OverwritePrompt = true
        };

        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            var document = _showAnswerKey
                ? _builder.BuildAnswerKeyDocument(_exam)
                : IncludeAnswerKeyCheck.IsChecked == true
                    ? _builder.BuildExamWithAnswerKeyDocument(_exam)
                    : _builder.BuildExamDocument(_exam);
            _pdfExporter.Export(document, dialog.FileName,
                _exam.Page.WidthMm, _exam.Page.HeightMm, dpi: 240);
            StatusText.Text = "PDF آماده چاپ صادر شد؛ متن این نسخه تصویرمحور است و برای ویرایش از خروجی Word استفاده کنید.";
        }
        catch (Exception exception)
        {
            ShowRtlMessageBox("ساخت فایل PDF ناموفق بود:\n" + exception.Message,
                "خروجی PDF", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportDocx_Click(object sender, RoutedEventArgs e)
    {
        CommitQuestionEditor();
        ApplyLetterheadFields();

        var dialog = new SaveFileDialog
        {
            Title = "خروجی Word قابل ویرایش",
            Filter = "سند Word (*.docx)|*.docx",
            DefaultExt = ".docx",
            AddExtension = true,
            FileName = string.IsNullOrWhiteSpace(_exam.Letterhead.ExamTitle)
                ? "آزمون.docx"
                : _exam.Letterhead.ExamTitle + ".docx",
            OverwritePrompt = true
        };

        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            _docxExporter.Export(_exam, dialog.FileName, IncludeAnswerKeyCheck.IsChecked == true);
            StatusText.Text = "سند Word قابل ویرایش با موفقیت صادر شد.";
        }
        catch (Exception exception)
        {
            ShowRtlMessageBox("ساخت فایل Word ناموفق بود:\n" + exception.Message,
                "خروجی Word", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        CommitQuestionEditor();
        UpdatePreview();
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true)
            return;

        try
        {
            if (PrintDuplexCheck.IsChecked == true)
            {
                var ticket = dialog.PrintTicket ?? new System.Printing.PrintTicket();
                ticket.Duplexing = System.Printing.Duplexing.TwoSidedLongEdge;
                dialog.PrintTicket = ticket;
            }

            var document = _showAnswerKey
                ? _builder.BuildAnswerKeyDocument(_exam)
                : IncludeAnswerKeyCheck.IsChecked == true
                    ? _builder.BuildExamWithAnswerKeyDocument(_exam)
                    : _builder.BuildExamDocument(_exam);
            dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator,
                _showAnswerKey ? "پاسخ‌نامه آزمون" : "برگه آزمون");
            StatusText.Text = PrintDuplexCheck.IsChecked == true
                ? "فرمان چاپ دورو ارسال شد. پشتیبانی نهایی به درایور چاپگر بستگی دارد."
                : "فرمان چاپ ارسال شد. برای PDF چاپگر Microsoft Print to PDF را انتخاب کنید.";
        }
        catch (Exception ex)
        {
            ShowRtlMessageBox("چاپ ناموفق بود:\n" + ex.Message, "خطا", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ShowAppearanceTools_Click(object sender, RoutedEventArgs e)
    {
        EditorToolsTabs.SelectedIndex = 5;
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "نسخه آزمایشی";
        ShowRtlMessageBox(
            $"آزمون‌ساز قائم\nطراحی، ساختاردهی و صفحه‌آرایی آزمون‌های آموزشی\nنسخه {version}\n\nساخته‌شده توسط Qaem System",
            "درباره آزمون‌ساز قائم",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void KeyboardHelp_Click(object sender, RoutedEventArgs e)
    {
        ShowRtlMessageBox(
            "میانبرهای پرکاربرد:\n" +
            "Ctrl+S — ذخیره آزمون\n" +
            "Ctrl+O — باز کردن آزمون\n" +
            "Ctrl+Z — بازگشت\n" +
            "Ctrl+Y — تکرار\n" +
            "Ctrl+B / Ctrl+I / Ctrl+U — قالب متن\n" +
            "Ctrl+F — جست‌وجو در آزمون\n" +
            "برای جابه‌جایی سؤال‌ها، خانه شماره را بکشید.",
            "راهنمای میانبرها",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void ShowExam_Click(object sender, RoutedEventArgs e)
    {
        _showAnswerKey = false;
        UpdatePreview();
    }

    private void ShowAnswerKey_Click(object sender, RoutedEventArgs e)
    {
        CommitQuestionEditor();
        _showAnswerKey = true;
        UpdatePreview();
    }

    private void QuestionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi)
            return;
        CommitQuestionEditor();
        _selectedQuestion = QuestionList.SelectedItem as QuestionItem;
        LoadSelectedQuestion();
    }

    private void AddSection_Click(object sender, RoutedEventArgs e)
    {
        CommitQuestionEditor();
        var section = new QuestionSection { Title = $"بخش {_exam.Sections.Count + 1}" };
        _exam.Sections.Add(section);
        _selectedSection = section;
        _selectedQuestion = null;

        _loadingUi = true;
        try
        {
            QuestionList.SelectedItem = null;
        }
        finally
        {
            _loadingUi = false;
        }

        BuildQuestionPaper();
        LoadSelectedQuestion();
        SectionTitleBox.Text = section.Title;
        UpdatePreview();
        StatusText.Text = "بخش جدید اضافه شد؛ عنوان آن را می‌توانید مستقیماً روی برگه تغییر دهید.";
    }

    private void RefreshQuestionLibrary()
    {
        try
        {
            _questionLibraryEntries = _questionLibraryStore.Load()
                .OrderByDescending(entry => entry.SavedAtUtc)
                .ToList();
            ApplyQuestionLibraryFilter();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _questionLibraryEntries = [];
            QuestionLibraryList.ItemsSource = null;
            StatusText.Text = "کتابخانه سؤال قابل خواندن نبود: " + exception.Message;
        }
    }

    private void ApplyQuestionLibraryFilter()
    {
        if (QuestionLibraryList is null)
            return;

        var query = QuestionLibrarySearchBox.Text.Trim();
        var filtered = _questionLibraryEntries
            .Where(entry => string.IsNullOrWhiteSpace(query) ||
                entry.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                entry.Category.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                entry.Question.Prompt.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(entry => entry.Category, StringComparer.CurrentCulture)
            .ThenBy(entry => entry.Title, StringComparer.CurrentCulture)
            .ToList();
        QuestionLibraryList.ItemsSource = filtered;
    }

    private void QuestionLibrarySearch_Changed(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded)
            ApplyQuestionLibraryFilter();
    }

    private void SaveCurrentQuestionToLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedQuestion is null)
        {
            ShowRtlMessageBox("ابتدا یک سؤال را برای ذخیره در کتابخانه انتخاب کنید.",
                "کتابخانه سؤال", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            CommitQuestionEditor();
            var category = string.IsNullOrWhiteSpace(QuestionLibraryCategoryBox.Text)
                ? "عمومی"
                : QuestionLibraryCategoryBox.Text.Trim();
            var questionCopy = QuestionLibraryStore.CloneQuestion(_selectedQuestion);
            var title = (questionCopy.Prompt ?? string.Empty)
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault()?.Trim();
            if (string.IsNullOrWhiteSpace(title))
                title = QuestionLibraryStore.KindLabel(questionCopy.Kind);

            _questionLibraryEntries.Add(new QuestionLibraryEntry
            {
                Category = category,
                Title = title.Length > 90 ? title[..90] + "…" : title,
                KindLabel = QuestionLibraryStore.KindLabel(questionCopy.Kind),
                SavedAtUtc = DateTime.UtcNow,
                Question = questionCopy
            });
            _questionLibraryStore.Save(_questionLibraryEntries);
            RefreshQuestionLibrary();
            StatusText.Text = $"سؤال در دسته «{category}» به کتابخانه محلی افزوده شد.";
        }
        catch (Exception exception)
        {
            ShowRtlMessageBox("ذخیره سؤال در کتابخانه ناموفق بود:\n" + exception.Message,
                "کتابخانه سؤال", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportQuestionLibrary_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new SaveFileDialog
            {
                Title = "پشتیبان‌گیری از کتابخانه سؤال قائم",
                Filter = "کتابخانه سؤال قائم (*.qslibrary)|*.qslibrary",
                DefaultExt = ".qslibrary",
                AddExtension = true,
                FileName = "Qaem-Question-Library.qslibrary",
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(this) != true)
                return;

            _questionLibraryStore.ExportPortable(dialog.FileName, _questionLibraryEntries);
            StatusText.Text = $"پشتیبان کتابخانه با {_questionLibraryEntries.Count} سؤال ذخیره شد.";
        }
        catch (Exception exception)
        {
            ShowRtlMessageBox("پشتیبان‌گیری از کتابخانه ناموفق بود:\n" + exception.Message,
                "کتابخانه سؤال", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ImportQuestionLibrary_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "بازیابی یا ادغام کتابخانه سؤال قائم",
            Filter = "کتابخانه سؤال قائم (*.qslibrary)|*.qslibrary",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            var imported = _questionLibraryStore.ReadPortable(dialog.FileName);
            if (imported.Count == 0)
            {
                StatusText.Text = "فایل انتخاب‌شده کتابخانه خالی است.";
                return;
            }

            var known = new HashSet<string>(
                _questionLibraryEntries.Select(LibraryFingerprint),
                StringComparer.OrdinalIgnoreCase);
            var added = 0;
            foreach (var entry in imported)
            {
                var fingerprint = LibraryFingerprint(entry);
                if (!known.Add(fingerprint))
                    continue;

                _questionLibraryEntries.Add(entry);
                added++;
            }

            _questionLibraryStore.Save(_questionLibraryEntries);
            RefreshQuestionLibrary();
            StatusText.Text = added == 0
                ? "سؤال جدیدی برای ادغام پیدا نشد؛ موارد تکراری اضافه نشدند."
                : $"{PersianDigits.ToPersian(added.ToString())} سؤال جدید از فایل کتابخانه ادغام شد.";
        }
        catch (Exception exception)
        {
            ShowRtlMessageBox("بازیابی کتابخانه ناموفق بود؛ کتابخانه فعلی دست‌نخورده باقی ماند.\n" + exception.Message,
                "کتابخانه سؤال", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string LibraryFingerprint(QuestionLibraryEntry entry)
    {
        var title = (entry.Title ?? string.Empty).Trim();
        var category = (entry.Category ?? string.Empty).Trim();
        var prompt = (entry.Question?.Prompt ?? string.Empty).Trim();
        return string.Join("|", category, title, prompt, entry.KindLabel);
    }

    private void InsertLibraryQuestion_Click(object sender, RoutedEventArgs e)
    {
        if (QuestionLibraryList.SelectedItem is not QuestionLibraryEntry entry)
        {
            StatusText.Text = "ابتدا یک سؤال از کتابخانه انتخاب کنید.";
            return;
        }

        try
        {
            var copy = QuestionLibraryStore.CloneQuestion(entry.Question);
            copy.Number = AllQuestions.Select(question => question.Number).DefaultIfEmpty(0).Max() + 1;
            GetCurrentSection().Questions.Add(copy);
            _exam.AnswerKey.Add(new AnswerKeyEntry
            {
                QuestionId = copy.Id,
                QuestionNumber = copy.Number,
                Answer = string.Empty,
                Marks = copy.Marks
            });
            ExamNumbering.Renumber(_exam);
            RefreshQuestionList(copy);
            UpdatePreview();
            StatusText.Text = $"سؤال «{entry.Title}» از کتابخانه به آزمون افزوده شد.";
        }
        catch (Exception exception)
        {
            ShowRtlMessageBox("افزودن سؤال از کتابخانه ناموفق بود:\n" + exception.Message,
                "کتابخانه سؤال", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void DeleteQuestionLibraryEntry_Click(object sender, RoutedEventArgs e)
    {
        if (QuestionLibraryList.SelectedItem is not QuestionLibraryEntry entry)
        {
            StatusText.Text = "برای حذف، ابتدا یک سؤال از کتابخانه انتخاب کنید.";
            return;
        }

        var answer = ShowRtlMessageBox(
            $"سؤال «{entry.Title}» از کتابخانه محلی حذف شود؟",
            "حذف از کتابخانه",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            _questionLibraryEntries.RemoveAll(item => item.Id == entry.Id);
            _questionLibraryStore.Save(_questionLibraryEntries);
            ApplyQuestionLibraryFilter();
            StatusText.Text = "سؤال از کتابخانه محلی حذف شد.";
        }
        catch (Exception exception)
        {
            ShowRtlMessageBox("حذف از کتابخانه ناموفق بود:\n" + exception.Message,
                "کتابخانه سؤال", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void OpenQBank_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "فراخوانی فایل بانک سؤال قائم",
            Filter = "بانک سؤال قائم (*.qbank)|*.qbank",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            var bank = await _qbankReader.OpenAsync(dialog.FileName);
            _openedBank = bank;
            BankSubjectBox.Text = bank.Subject;
            BankGradeBox.Text = string.Join(" / ", new[] { bank.Grade, bank.Term }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
            BankSearchBox.Clear();
            BankInfoText.Text = bank.Name + " — " + Path.GetFileName(dialog.FileName);
            SearchBank_Click(this, new RoutedEventArgs());
            StatusText.Text = "بانک «" + bank.Name + "» با " +
                PersianDigits.ToPersian(bank.Questions.Count.ToString()) + " سؤال فقط‌خواندنی باز شد.";
        }
        catch (Exception ex)
        {
            _openedBank = null;
            BankQuestionList.ItemsSource = null;
            BankInfoText.Text = "هیچ بانکی باز نیست.";
            ShowRtlMessageBox("باز کردن بانک سؤال ناموفق بود:\n" + ex.Message,
                "بانک سؤال قائم", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SearchBank_Click(object sender, RoutedEventArgs e)
    {
        if (_openedBank is null)
        {
            ShowRtlMessageBox("ابتدا فایل بانک سؤال با پسوند .qbank را فراخوانی کنید.",
                "بانک سؤال", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var subject = BankSubjectBox.Text.Trim();
        var grade = BankGradeBox.Text.Trim();
        var query = BankSearchBox.Text.Trim();
        var results = _openedBank.Questions
            .Where(record =>
                (string.IsNullOrWhiteSpace(subject) || record.Subject.Contains(subject, StringComparison.CurrentCultureIgnoreCase)) &&
                (string.IsNullOrWhiteSpace(grade) ||
                 record.Grade.Contains(grade, StringComparison.CurrentCultureIgnoreCase) ||
                 record.Term.Contains(grade, StringComparison.CurrentCultureIgnoreCase)) &&
                (string.IsNullOrWhiteSpace(query) ||
                 record.Prompt.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                 record.Options.Any(option => option.Contains(query, StringComparison.CurrentCultureIgnoreCase)) ||
                 record.GroupTitle.Contains(query, StringComparison.CurrentCultureIgnoreCase)))
            .ToList();

        BankQuestionList.ItemsSource = null;
        BankQuestionList.ItemsSource = results;
        StatusText.Text = results.Count == 0
            ? "سؤالی با این معیارها در فایل بانک پیدا نشد."
            : PersianDigits.ToPersian(results.Count.ToString()) + " سؤال از بانک فقط‌خواندنی پیدا شد.";
    }

    private void ClearBankSelection_Click(object sender, RoutedEventArgs e)
    {
        BankQuestionList.SelectedItems.Clear();
        StatusText.Text = "انتخاب سؤال‌های بانک پاک شد؛ خود فایل بانک تغییری نکرده است.";
    }

    private void AddBankQuestion_Click(object sender, RoutedEventArgs e)
    {
        var selected = BankQuestionList.SelectedItems.Cast<QBankQuestionRecord>().ToList();
        if (selected.Count == 0)
        {
            ShowRtlMessageBox("ابتدا یک یا چند سؤال از فهرست بانک انتخاب کنید.",
                "بانک سؤال", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var section = GetCurrentSection();
        var nextNumber = AllQuestions.Select(question => question.Number).DefaultIfEmpty(0).Max() + 1;
        QuestionItem? lastAdded = null;

        foreach (var record in selected)
        {
            var question = new QuestionItem
            {
                Number = nextNumber,
                Kind = record.Kind,
                Prompt = record.Prompt,
                Marks = 0m,
                Parts = [.. record.Parts],
                Options = [.. record.Options],
                ImageOptions = record.ImageOptions.Select(option => new QuestionImageOption
                {
                    Label = option.Label,
                    ImageBase64 = option.ImageBase64
                }).ToList(),
                SourceQBankId = record.BankId,
                SourceQBankQuestionId = record.Id,
                SourceQBankQuestionJson = record.RawQuestionJson,
                SourceQBankAssetsBase64 = new Dictionary<string, string>(record.AssetBase64ById, StringComparer.OrdinalIgnoreCase),
                RichContentPackageBase64 = QBankRichContentRenderer.CreatePackage(
                    record.RawQuestionJson,
                    record.AssetBase64ById,
                    _exam.Page.PersianFontFamily,
                    _exam.Page.QuestionFontSizePt)
            };

            section.Questions.Add(question);
            _exam.AnswerKey.Add(new AnswerKeyEntry
            {
                QuestionId = question.Id,
                QuestionNumber = nextNumber,
                Answer = record.Answer,
                Marks = 0m
            });
            lastAdded = question;
            nextNumber++;
        }

        ExamNumbering.Renumber(_exam);
        _showAnswerKey = false;
        RefreshQuestionList(lastAdded);
        UpdatePreview();
        BankQuestionList.SelectedItems.Clear();
        StatusText.Text = PersianDigits.ToPersian(selected.Count.ToString()) +
            " سؤال به‌صورت نسخه مستقل از بانک وارد آزمون شد؛ بانک اصلی بدون تغییر باقی ماند.";
    }

    private void AddQuestion_Click(object sender, RoutedEventArgs e)
    {
        CommitQuestionEditor();
        var picker = new QuestionTypePickerWindow { Owner = this };
        if (picker.ShowDialog() != true || picker.SelectedKind is not QuestionKind kind)
            return;

        var section = GetCurrentSection();
        var nextNumber = AllQuestions.Select(question => question.Number).DefaultIfEmpty(0).Max() + 1;
        var question = new QuestionItem
        {
            Number = nextNumber,
            Kind = kind,
            Prompt = "",
            Marks = 0m,
            OptionCount = kind == QuestionKind.FillInTheBlank ? 1 : 4
        };
        EnsureStructuredQuestionModel(question, createDefaults: true);
        section.Questions.Add(question);
        _exam.AnswerKey.Add(new AnswerKeyEntry { QuestionId = question.Id, QuestionNumber = nextNumber, Answer = "", Marks = 0m });
        ExamNumbering.Renumber(_exam);
        RefreshQuestionList(question);
        _showAnswerKey = false;
        EditorToolsTabs.SelectedIndex = 4;
        UpdatePreview();
        StatusText.Text = $"سؤال {QuestionLibraryStore.KindLabel(kind)} ساخته شد؛ صورت سؤال و زیرسؤال‌ها را در پنل «ساختار سؤال» تکمیل کنید.";
    }

    private void DeleteQuestion_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedQuestion is null)
            return;

        var section = GetCurrentSection();
        var number = _selectedQuestion.Number;
        var questionId = _selectedQuestion.Id;
        section.Questions.Remove(_selectedQuestion);
        _exam.AnswerKey.RemoveAll(answer =>
            string.Equals(answer.QuestionId, questionId, StringComparison.Ordinal) ||
            (string.IsNullOrWhiteSpace(answer.QuestionId) && answer.QuestionNumber == number));
        _selectedQuestion = null;
        ExamNumbering.Renumber(_exam);
        RefreshQuestionList();
        UpdatePreview();
        StatusText.Text = "سؤال حذف شد.";
    }

    private void ApplyQuestion_Click(object sender, RoutedEventArgs e)
    {
        CommitQuestionEditor();
        if (_selectedQuestion is not null && !PersianDigits.TryParseMark(QuestionMarksBox.Text, out _))
        {
            ShowRtlMessageBox("بارم سؤال را به‌صورت عدد معتبر وارد کنید؛ برای نیم نمره از ۰/۵ استفاده کنید.",
                "بارم نامعتبر", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        UpdatePreview();
        StatusText.Text = "تغییرات سؤال ثبت شد.";
    }

    private void InsertInlineSymbol_Click(object sender, RoutedEventArgs e)
    {
        if (!_readyForEdits || sender is not Button button ||
            string.IsNullOrEmpty(button.Tag?.ToString()))
            return;

        var symbol = button.Tag.ToString()!;
        var editor = ActiveQuestionEditor;
        editor.Focus();
        editor.Selection.Text = symbol;
        editor.CaretPosition = editor.Selection.End;
        SchedulePreviewUpdate();
        StatusText.Text = $"نماد «{symbol}» در متن سؤال درج شد.";
    }

    private void MathSymbol_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || !_readyForEdits ||
            MathSymbolBox.SelectedItem is not ComboBoxItem item ||
            string.IsNullOrWhiteSpace(item.Tag?.ToString()))
            return;

        ActiveQuestionEditor.Focus();
        ActiveQuestionEditor.Selection.Text = item.Tag.ToString();
        MathSymbolBox.SelectedIndex = 0;
        UpdatePreview();
    }

    private void QuestionEditorLive_TextChanged(object sender, TextChangedEventArgs e)
    {
        SchedulePreviewUpdate();
    }

    private void LetterheadTextChanged(object sender, TextChangedEventArgs e)
    {
        SchedulePreviewUpdate();
    }

    private void LetterheadCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        SchedulePreviewUpdate();
    }

    private void SchedulePreviewUpdate()
    {
        if (_loadingUi || !_readyForEdits)
            return;

        // Rebuilding and paginating the complete exam on every keystroke can
        // re-enter RichTextBox layout while the caret is moving. Coalesce text
        // and selector changes, then serialize the editor after input settles.
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    private void AnswerKeyPrintOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi || !_readyForEdits)
            return;
        if (!_showAnswerKey)
            UpdatePreview();
    }

    private void ExamDateSelection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || _updatingDateSelectors || !_readyForEdits)
            return;
        if (ReferenceEquals(sender, ExamYearBox) || ReferenceEquals(sender, ExamMonthBox))
            UpdateDayItems();
        UpdatePreview();
    }


    private void FinalCheck_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CommitQuestionEditor();
            var issues = ExamPreflightValidator.Validate(_exam);
            var errors = issues.Count(issue => issue.Severity == PreflightSeverity.Error);
            var warnings = issues.Count - errors;

            var dialog = new Window
            {
                Title = "گزارش بررسی نهایی آزمون",
                Owner = this,
                Width = 680,
                Height = 500,
                MinWidth = 540,
                MinHeight = 360,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                FlowDirection = FlowDirection.RightToLeft,
                FontFamily = FontFamily
            };

            var root = new DockPanel { Margin = new Thickness(16) };
            var summary = new TextBlock
            {
                Text = issues.Count == 0
                    ? "هیچ خطا یا هشداری شناسایی نشد. آزمون از نظر بررسی‌های خودکار آماده خروجی است."
                    : $"خطا: {PersianDigits.ToPersian(errors.ToString(CultureInfo.InvariantCulture))}   |   هشدار: {PersianDigits.ToPersian(warnings.ToString(CultureInfo.InvariantCulture))}\nبرای رفتن به محل هر مورد، روی آن کلیک کنید.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12),
                FontWeight = FontWeights.SemiBold
            };
            DockPanel.SetDock(summary, Dock.Top);
            root.Children.Add(summary);

            var list = new ListBox
            {
                ItemsSource = issues.Select(issue =>
                    $"{(issue.Severity == PreflightSeverity.Error ? "خطا" : "هشدار")}  •  {issue.Message}").ToList(),
                DisplayMemberPath = null
            };
            list.SelectionChanged += (_, _) =>
            {
                if (list.SelectedIndex < 0 || list.SelectedIndex >= issues.Count)
                    return;

                var issue = issues[list.SelectedIndex];
                if (issue.QuestionId is null)
                    return;

                var question = AllQuestions.FirstOrDefault(item =>
                    string.Equals(item.Id, issue.QuestionId, StringComparison.Ordinal));
                if (question is null)
                    return;

                QuestionList.SelectedItem = question;
                ActiveQuestionEditor.Focus();
                StatusText.Text = $"به سؤال {PersianDigits.ToPersian(question.Number.ToString(CultureInfo.InvariantCulture))} منتقل شدید؛ مورد گزارش‌شده را اصلاح کنید.";
            };
            root.Children.Add(list);

            var footer = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 12, 0, 0)
            };
            var close = new Button { Content = "بستن", MinWidth = 90, IsCancel = true };
            close.Click += (_, _) => dialog.Close();
            footer.Children.Add(close);
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            dialog.Content = root;
            dialog.ShowDialog();
        }
        catch (Exception exception)
        {
            ShowRtlMessageBox("بررسی نهایی آزمون ناموفق بود:\n" + exception.Message,
                "بررسی نهایی", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void FindReplace_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Window
        {
            Title = "جست‌وجو و جایگزینی در کل آزمون",
            Owner = this,
            Width = 480,
            Height = 310,
            MinWidth = 420,
            MinHeight = 280,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.CanResize,
            FlowDirection = FlowDirection.RightToLeft,
            FontFamily = FontFamily
        };

        var root = new StackPanel { Margin = new Thickness(18) };
        root.Children.Add(new TextBlock { Text = "عبارت مورد جست‌وجو", Margin = new Thickness(0, 0, 0, 5) });
        var searchBox = new TextBox
        {
            Height = 34,
            Margin = new Thickness(0, 0, 0, 12),
            FlowDirection = FlowDirection.RightToLeft,
            TextAlignment = TextAlignment.Right
        };
        root.Children.Add(searchBox);
        root.Children.Add(new TextBlock { Text = "جایگزین با", Margin = new Thickness(0, 0, 0, 5) });
        var replacementBox = new TextBox
        {
            Height = 34,
            Margin = new Thickness(0, 0, 0, 8),
            FlowDirection = FlowDirection.RightToLeft,
            TextAlignment = TextAlignment.Right
        };
        root.Children.Add(replacementBox);
        var matchCase = new CheckBox
        {
            Content = "تمایز حروف بزرگ و کوچک انگلیسی",
            Margin = new Thickness(0, 2, 0, 8)
        };
        root.Children.Add(matchCase);
        var resultText = new TextBlock
        {
            Text = "جست‌وجو در سربرگ، سؤال‌ها، جدول‌ها، گزینه‌ها و کلید پاسخ انجام می‌شود.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(90, 105, 120)),
            Margin = new Thickness(0, 4, 0, 12)
        };
        root.Children.Add(resultText);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        var replaceButton = new Button
        {
            Content = "جایگزینی در کل آزمون",
            MinWidth = 150,
            IsDefault = true
        };
        var closeButton = new Button
        {
            Content = "بستن",
            MinWidth = 80,
            IsCancel = true
        };
        closeButton.Click += (_, _) => dialog.Close();
        replaceButton.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(searchBox.Text))
            {
                resultText.Text = "عبارت جست‌وجو را وارد کنید.";
                searchBox.Focus();
                return;
            }

            try
            {
                CommitQuestionEditor();
                var count = ExamTextSearchService.ReplaceAll(
                    _exam, searchBox.Text, replacementBox.Text, matchCase.IsChecked == true);

                if (count > 0)
                {
                    LoadEditorFromModel();
                    RefreshQuestionList(_selectedQuestion);
                    UpdatePreview();
                    StatusText.Text = $"{PersianDigits.ToPersian(count.ToString(CultureInfo.InvariantCulture))} مورد در کل آزمون جایگزین شد.";
                    resultText.Text = $"{PersianDigits.ToPersian(count.ToString(CultureInfo.InvariantCulture))} مورد جایگزین شد. تغییرات در آزمون ثبت و ذخیره خودکار فعال شد.";
                }
                else
                {
                    resultText.Text = "موردی مطابق عبارت جست‌وجو پیدا نشد.";
                }
            }
            catch (Exception exception)
            {
                resultText.Text = "جایگزینی انجام نشد: " + exception.Message;
            }
        };
        actions.Children.Add(replaceButton);
        actions.Children.Add(closeButton);
        root.Children.Add(actions);
        dialog.Content = root;
        dialog.ShowDialog();
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        RestoreHistorySnapshot(_history.Undo(_exam), "آخرین تغییر بازگردانده شد.");
    }

    private void Redo_Click(object sender, RoutedEventArgs e)
    {
        RestoreHistorySnapshot(_history.Redo(_exam), "تغییر بازگردانی‌شده دوباره اعمال شد.");
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != ModifierKeys.Control)
            return;

        // Let the focused WPF text editor undo/redo its own current typing operation first.
        if (Keyboard.FocusedElement is TextBoxBase textEditor &&
            ((e.Key == Key.Z && textEditor.CanUndo) || (e.Key == Key.Y && textEditor.CanRedo)))
            return;

        if (e.Key == Key.Z)
        {
            Undo_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Y)
        {
            Redo_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.S)
        {
            Save_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.O)
        {
            Open_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.N)
        {
            New_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.F)
        {
            FindReplace_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.P)
        {
            Print_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void RestoreHistorySnapshot(ExamDocument? restored, string message)
    {
        if (restored is null)
        {
            StatusText.Text = "تغییری برای بازگردانی وجود ندارد.";
            return;
        }

        var selectedQuestionId = _selectedQuestion?.Id;
        _autosaveTimer.Stop();
        _restoringHistory = true;
        try
        {
            _exam = restored;
            ExamNumbering.Renumber(_exam);
            _selectedSection = _exam.Sections.FirstOrDefault();
            _selectedQuestion = string.IsNullOrWhiteSpace(selectedQuestionId)
                ? null
                : _exam.Sections.SelectMany(section => section.Questions)
                    .FirstOrDefault(question => string.Equals(question.Id, selectedQuestionId, StringComparison.Ordinal));
            if (_selectedQuestion is not null)
                _selectedSection = _exam.Sections.First(section => section.Questions.Contains(_selectedQuestion));

            LoadEditorFromModel();
            RefreshQuestionList(_selectedQuestion);
            UpdatePreview();
            _hasPendingChanges = true;
            _autosaveTimer.Stop();
            _autosaveTimer.Start();
            StatusText.Text = message;
        }
        finally
        {
            _restoringHistory = false;
        }
    }

    private async void AutoSaveTimer_Tick(object? sender, EventArgs e)
    {
        _autosaveTimer.Stop();
        if (!_hasPendingChanges)
            return;

        _autoSaveInProgress = true;
        try
        {
            CommitQuestionEditor();
            ApplyLetterheadFields();
            var path = await _libraryService.SaveAutosaveAsync(_exam);
            await _versionHistoryStore.CreateVersionAsync(
                _exam, "ذخیره خودکار", force: false, minimumInterval: TimeSpan.FromMinutes(5));
            _hasPendingChanges = false;
            StatusText.Text = "ذخیره خودکار انجام شد: " + Path.GetFileName(path);
        }
        catch (Exception ex)
        {
            StatusText.Text = "ذخیره خودکار ناموفق بود: " + ex.Message;
            if (_closeRequestedAfterAutoSave)
                ShowRtlMessageBox("ذخیره خودکار انجام نشد؛ برنامه باز می‌ماند تا اطلاعات از دست نرود.\n" + ex.Message,
                    "خطای ذخیره خودکار", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _autoSaveInProgress = false;
            if (_closeRequestedAfterAutoSave && !_hasPendingChanges)
            {
                _closeRequestedAfterAutoSave = false;
                Close();
            }
            else
            {
                _closeRequestedAfterAutoSave = false;
            }
        }
    }

    private async void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (_closeAfterSaved || !_hasPendingChanges)
            return;

        e.Cancel = true;
        _autosaveTimer.Stop();

        if (_autoSaveInProgress)
        {
            _closeRequestedAfterAutoSave = true;
            return;
        }

        _autoSaveInProgress = true;
        try
        {
            CommitQuestionEditor();
            ApplyLetterheadFields();
            await _libraryService.SaveAutosaveAsync(_exam);
            await _versionHistoryStore.CreateVersionAsync(_exam, "ذخیره هنگام بستن برنامه", force: true);
            _hasPendingChanges = false;
            _closeAfterSaved = true;
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = "ذخیره نهایی ناموفق بود؛ برنامه بسته نشد.";
            ShowRtlMessageBox("برای جلوگیری از ازدست‌رفتن اطلاعات، برنامه بسته نشد.\n" + ex.Message,
                "خطای ذخیره‌سازی", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _autoSaveInProgress = false;
        }
    }

    private void QuestionEditor_LostFocus(object sender, RoutedEventArgs e)
    {
        CommitQuestionEditor();
        UpdateMarksStatus();
    }

    private void QuestionMarksBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loadingUi || _selectedQuestion is null)
            return;
        if (!PersianDigits.TryParseMark(QuestionMarksBox.Text, out var mark) || mark < 0)
        {
            StatusText.Text = "بارم سؤال معتبر نیست.";
            return;
        }
        _selectedQuestion.Marks = mark;
        var answer = FindAnswerEntry(_selectedQuestion);
        if (answer is not null)
            answer.Marks = mark;
        UpdatePreview();
    }

    private void SectionTitleBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loadingUi)
            return;
        GetCurrentSection().Title = SectionTitleBox.Text.Trim();
        UpdatePreview();
    }

    private void LetterheadField_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loadingUi)
            return;
        ApplyLetterheadFields();
        UpdatePreview();
    }

    private void LetterheadOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi)
            return;
        ApplyLetterheadFields();
        UpdatePreview();
    }

    private void ApplyLetterhead_Click(object sender, RoutedEventArgs e)
    {
        ApplyLetterheadFields();
        UpdatePreview();
        StatusText.Text = "تنظیمات سربرگ اعمال شد.";
    }

    private void TotalMarksBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loadingUi)
            return;
        if (!PersianDigits.TryParseMark(TotalMarksBox.Text, out var total) || total <= 0)
        {
            StatusText.Text = "نمره کل باید عددی بزرگ‌تر از صفر باشد.";
            return;
        }
        _exam.TotalMarks = total;
        UpdatePreview();
    }

    private void ApplyPageSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ApplyPageFields();
            UpdatePreview();
            StatusText.Text = "تنظیمات صفحه اعمال شد.";
        }
        catch (Exception ex)
        {
            ShowRtlMessageBox(ex.Message, "تنظیمات صفحه", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void PageSetting_LostFocus(object sender, RoutedEventArgs e)
    {
        // Changes are applied by the explicit button so partial input is not rejected while tabbing.
    }

    private void BodyFontSize_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loadingUi && IsLoaded)
            ApplyBodyFontSize();
    }

    private void BodyFontSize_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_loadingUi)
            ApplyBodyFontSize();
    }

    private void ApplyBodyFontSize()
    {
        var text = PersianDigits.ToLatin(BodyFontSizeBox.Text);
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var size) ||
            size is < 8 or > 36)
            return;
        _exam.Page.BodyFontSizePt = size;
        UpdatePreview();
    }

    private void FontFamily_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi)
            return;
        var family = FontFamilyBox.SelectedItem?.ToString() ?? FontFamilyBox.Text;
        if (string.IsNullOrWhiteSpace(family))
            return;
        _exam.Page.PersianFontFamily = family;
        FontFamily = new FontFamily(family);
        ActiveQuestionEditor.FontFamily = new FontFamily(family);
        MarkActiveQuestionDirty();
        UpdatePreview();
    }

    private void ToggleBullets_Click(object sender, RoutedEventArgs e)
    {
        ActiveQuestionEditor.Focus();
        EditingCommands.ToggleBullets.Execute(null, ActiveQuestionEditor);
        MarkActiveQuestionDirty();
    }

    private void ToggleNumbering_Click(object sender, RoutedEventArgs e)
    {
        ActiveQuestionEditor.Focus();
        EditingCommands.ToggleNumbering.Execute(null, ActiveQuestionEditor);
        MarkActiveQuestionDirty();
    }

    private void ToggleSuperscript_Click(object sender, RoutedEventArgs e)
    {
        ActiveQuestionEditor.Focus();
        EditingCommands.ToggleSuperscript.Execute(null, ActiveQuestionEditor);
        MarkActiveQuestionDirty();
    }

    private void ToggleSubscript_Click(object sender, RoutedEventArgs e)
    {
        ActiveQuestionEditor.Focus();
        EditingCommands.ToggleSubscript.Execute(null, ActiveQuestionEditor);
        MarkActiveQuestionDirty();
    }

    private void Highlight_Click(object sender, RoutedEventArgs e)
    {
        ActiveQuestionEditor.Focus();
        if (ActiveQuestionEditor.Selection.IsEmpty)
        {
            StatusText.Text = "ابتدا بخشی از متن را انتخاب کنید تا هایلایت شود.";
            return;
        }
        ActiveQuestionEditor.Selection.ApplyPropertyValue(
            TextElement.BackgroundProperty,
            new SolidColorBrush(Color.FromRgb(255, 242, 174)));
        MarkActiveQuestionDirty();
    }

    private void ClearFormatting_Click(object sender, RoutedEventArgs e)
    {
        ActiveQuestionEditor.Focus();
        if (ActiveQuestionEditor.Selection.IsEmpty)
        {
            StatusText.Text = "برای پاک‌کردن قالب، ابتدا متن موردنظر را انتخاب کنید.";
            return;
        }

        var selection = ActiveQuestionEditor.Selection;
        selection.ApplyPropertyValue(TextElement.FontFamilyProperty,
            new FontFamily(_exam.Page.PersianFontFamily));
        selection.ApplyPropertyValue(TextElement.FontSizeProperty,
            _exam.Page.QuestionFontSizePt * 96d / 72d);
        selection.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Normal);
        selection.ApplyPropertyValue(TextElement.FontStyleProperty, FontStyles.Normal);
        selection.ApplyPropertyValue(Inline.TextDecorationsProperty, null);
        selection.ApplyPropertyValue(TextElement.ForegroundProperty, Brushes.Black);
        selection.ApplyPropertyValue(TextElement.BackgroundProperty, Brushes.Transparent);
        MarkActiveQuestionDirty();
    }

    private void InlineFontFamily_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || InlineFontFamilyBox is null || string.IsNullOrWhiteSpace(InlineFontFamilyBox.Text))
            return;

        var family = InlineFontFamilyBox.Text.Trim();
        try
        {
            ActiveQuestionEditor.Focus();
            var value = new FontFamily(family);
            if (ActiveQuestionEditor.Selection.IsEmpty)
                ActiveQuestionEditor.FontFamily = value;
            else
                ActiveQuestionEditor.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, value);
            MarkActiveQuestionDirty();
        }
        catch (ArgumentException)
        {
            StatusText.Text = "نام قلم انتخاب‌شده معتبر نیست.";
        }
    }

    private void InlineFontColor_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || InlineFontColorBox.SelectedItem is not ComboBoxItem item ||
            string.IsNullOrWhiteSpace(item.Tag?.ToString()))
            return;

        var brush = CreateAppearanceBrush(item.Tag.ToString(), Colors.Black);
        ActiveQuestionEditor.Focus();
        if (ActiveQuestionEditor.Selection.IsEmpty)
            ActiveQuestionEditor.Foreground = brush;
        else
            ActiveQuestionEditor.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, brush);
        MarkActiveQuestionDirty();
    }

    private void InsertAnswerSpace_Click(object sender, RoutedEventArgs e) =>
        InsertAnswerSpace();

    private void InsertAnswerSpace()
    {
        InsertTextAtCaret(Environment.NewLine +
            "┌────────────────────────────────────────────────────────────────────┐" +
            Environment.NewLine +
            "│                                                                            │" +
            Environment.NewLine +
            "└────────────────────────────────────────────────────────────────────┘");
    }

    private void InsertHorizontalRule_Click(object sender, RoutedEventArgs e) =>
        InsertTextAtCaret(Environment.NewLine + "ـــــــــــــــــــــــــــــــــــــــــــــــــــــــــــــــــــــــــــــ");

    private void InsertPageBreak_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedQuestion is null)
        {
            StatusText.Text = "ابتدا سؤال موردنظر را انتخاب کنید.";
            return;
        }

        var paragraph = new Paragraph(new Run(" "))
        {
            FlowDirection = FlowDirection.RightToLeft,
            BreakPageBefore = true,
            Margin = new Thickness(0)
        };
        ActiveQuestionEditor.Document.Blocks.Add(paragraph);
        ActiveQuestionEditor.CaretPosition = paragraph.ContentStart;
        MarkActiveQuestionDirty();
        StatusText.Text = "شکست صفحه قبل از این نقطه درج شد.";
    }

    private void InsertPromptBlock_Click(object sender, RoutedEventArgs e) =>
        InsertTextAtCaret(Environment.NewLine + "توضیح / راهنمای پاسخ: ");

    private void QuestionKind_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || _selectedQuestion is null)
            return;

        var tag = (QuestionKindBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        if (Enum.TryParse<QuestionKind>(tag, out var kind))
        {
            _selectedQuestion.Kind = kind;
            EnsureStructuredQuestionModel(_selectedQuestion);
            StatusText.Text = "نوع سؤال تغییر کرد؛ زیرسؤال‌ها و ابزارهای متناسب با آن آماده شدند.";
            RefreshQuestionTypeTools();
            UpdatePreview();
        }
    }

    private void ChangeSelectedQuestionKind_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedQuestion is null)
            return;

        var picker = new QuestionTypePickerWindow { Owner = this };
        if (picker.ShowDialog() != true || picker.SelectedKind is not QuestionKind kind)
            return;

        _selectedQuestion.Kind = kind;
        var previousLoading = _loadingUi;
        _loadingUi = true;
        QuestionKindBox.SelectedIndex = FindQuestionKindIndex(kind);
        _loadingUi = previousLoading;

        EnsureStructuredQuestionModel(_selectedQuestion, createDefaults: true);
        SyncStructuredAnswerKey(_selectedQuestion);
        EditorToolsTabs.SelectedIndex = 4;
        RefreshQuestionTypeTools();
        BuildQuestionPaper();
        UpdatePreview();
        StatusText.Text = "نوع سؤال تغییر کرد و ابزارهای جدید آماده‌اند.";
    }

    private void RefreshQuestionTypeTools()
    {
        if (QuestionTypeToolsHost is null)
            return;

        QuestionTypeToolsHost.Children.Clear();
        if (_selectedQuestion is null)
        {
            QuestionTypeToolsTitle.Text = "ابتدا یک سؤال را روی برگه یا از فهرست انتخاب کنید.";
            return;
        }

        var question = _selectedQuestion;
        var kindLabel = QuestionLibraryStore.KindLabel(question.Kind);
        QuestionTypeToolsTitle.Text = $"ابزارهای اختصاصی سؤال {PersianDigits.ToPersian(question.Number.ToString())} — {kindLabel}";
        var changeTypeButton = new Button
        {
            Content = "↻ تغییر نوع سؤال",
            ToolTip = "نوع سؤال انتخاب‌شده را تغییر دهید و ابزارهای مرتبط را جایگزین کنید.",
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(2, 2, 2, 7),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        changeTypeButton.Click += ChangeSelectedQuestionKind_Click;
        QuestionTypeToolsHost.Children.Add(changeTypeButton);
        if ((question.Kind is QuestionKind.MultipleChoice or QuestionKind.TrueFalse or QuestionKind.Matching) &&
            question.SubQuestions is { Count: > 0 })
        {
            EnsureStructuredQuestionModel(question);
            BuildAdvancedQuestionTools(question);
            return;
        }

        var controls = new WrapPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            VerticalAlignment = VerticalAlignment.Center
        };

        if (question.Kind is QuestionKind.MultipleChoice or QuestionKind.Mixed or
            QuestionKind.FillInTheBlank or QuestionKind.Matching)
        {
            var countLabel = new TextBlock
            {
                Text = question.Kind switch
                {
                    QuestionKind.FillInTheBlank => "تعداد جای خالی",
                    QuestionKind.Matching => "تعداد جفت‌ها",
                    QuestionKind.FourImageChoice => "تعداد گزینه‌ها",
                    _ => "تعداد گزینه‌ها"
                },
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(5, 0, 5, 0)
            };
            controls.Children.Add(countLabel);

            var optionCountBox = new ComboBox
            {
                Width = 75,
                Margin = new Thickness(3),
                FlowDirection = FlowDirection.RightToLeft
            };
            for (var value = 2; value <= 8; value++)
            {
                optionCountBox.Items.Add(new ComboBoxItem
                {
                    Content = PersianDigits.ToPersian(value.ToString(CultureInfo.InvariantCulture)),
                    Tag = value.ToString(CultureInfo.InvariantCulture)
                });
            }
            optionCountBox.SelectedIndex = Math.Clamp(question.OptionCount, 2, 8) - 2;
            optionCountBox.SelectionChanged += (_, _) =>
            {
                if (optionCountBox.SelectedItem is ComboBoxItem item &&
                    int.TryParse(item.Tag?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                {
                    question.OptionCount = value;
                    question.CorrectOptionIndices.RemoveAll(index => index >= value);
                    SyncStructuredAnswerKey(question);
                }
            };
            controls.Children.Add(optionCountBox);
        }

        if (question.Kind is QuestionKind.MultipleChoice or QuestionKind.Mixed)
        {
            controls.Children.Add(new TextBlock
            {
                Text = "چیدمان گزینه‌ها",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 4, 0)
            });
            var layoutBox = new ComboBox
            {
                Width = 145,
                Margin = new Thickness(3),
                FlowDirection = FlowDirection.RightToLeft,
                ToolTip = "گزینه‌ها بدون جدول و با حفظ ترتیب خواندن نمایش داده می‌شوند."
            };
            layoutBox.Items.Add(new ComboBoxItem { Content = "دو گزینه در هر ردیف", Tag = "TwoPerRow" });
            layoutBox.Items.Add(new ComboBoxItem { Content = "چهار گزینه در یک ردیف", Tag = "FourInRow" });
            layoutBox.Items.Add(new ComboBoxItem { Content = "هر گزینه یک ردیف", Tag = "OnePerLine" });
            layoutBox.SelectedIndex = question.MultipleChoiceLayout switch
            {
                "FourInRow" => 1,
                "OnePerLine" => 2,
                _ => 0
            };
            layoutBox.SelectionChanged += (_, _) =>
            {
                if (layoutBox.SelectedItem is ComboBoxItem selected &&
                    selected.Tag?.ToString() is string layout)
                {
                    question.MultipleChoiceLayout = layout;
                    SchedulePreviewUpdate();
                }
            };
            controls.Children.Add(layoutBox);

            var multiSelect = new CheckBox
            {
                Content = "امکان انتخاب چند پاسخ",
                IsChecked = question.AllowMultipleAnswers,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 3, 8, 3)
            };
            multiSelect.Checked += (_, _) =>
            {
                question.AllowMultipleAnswers = true;
                SyncStructuredAnswerKey(question);
            };
            multiSelect.Unchecked += (_, _) =>
            {
                question.AllowMultipleAnswers = false;
                if (question.CorrectOptionIndices.Count > 1)
                    question.CorrectOptionIndices = [question.CorrectOptionIndices[0]];
                SyncStructuredAnswerKey(question);
                RefreshQuestionTypeTools();
            };
            controls.Children.Add(multiSelect);
        }

        void AddTool(string label, Action action, bool prominent = false)
        {
            var button = new Button
            {
                Content = label,
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(3),
                Background = prominent
                    ? new SolidColorBrush(Color.FromRgb(234, 243, 250))
                    : new SolidColorBrush(Color.FromRgb(255, 255, 255))
            };
            button.Click += (_, _) => action();
            controls.Children.Add(button);
        }

        if (question.Kind is QuestionKind.MultipleChoice or QuestionKind.Mixed)
            AddCorrectOptionSelector(controls, question);

        if (question.Kind == QuestionKind.TrueFalse)
            AddTrueFalseAnswerSelector(controls, question);

        switch (question.Kind)
        {
            case QuestionKind.MultipleChoice:
                AddTool("درج گزینه‌ها", () => InsertChoiceOptions(question, question.OptionCount), true);
                AddTool("افزودن گزینه", () => AppendChoiceOption(question));
                AddTool("نمایش نمونه علامت‌زدنی", () => InsertChoiceOptions(question, question.OptionCount));
                break;
            case QuestionKind.TrueFalse:
                AddTool("درج درست / نادرست", InsertTrueFalseOptions, true);
                AddTool("درج صحیح / غلط", InsertCorrectWrongOptions);
                break;
            case QuestionKind.Matching:
                AddTool("درج جدول وصل‌کردنی", InsertMatchingQuestionTable, true);
                AddTool("افزودن ردیف جدول", () => ApplyTableOperation(
                    RichTextTableEditor.AddRow, "یک ردیف برای ارتباط‌دادن موارد افزوده شد."));
                break;
            case QuestionKind.FillInTheBlank:
                AddTool("درج جای خالی‌ها", () => InsertBlankFields(question.OptionCount), true);
                AddTool("افزودن یک جای خالی", () => InsertBlankFields(1));
                break;
            case QuestionKind.ShortAnswer:
                AddTool("درج کادر پاسخ کوتاه", InsertShortAnswerLine, true);
                AddTool("درج چند خط پاسخ", () => InsertAnswerLines(3));
                break;
            case QuestionKind.Essay:
                AddTool("درج فضای پاسخ تشریحی", () => InsertAnswerLines(5), true);
                AddTool("درج کادر پاسخ", InsertAnswerSpace);
                AddTool("درج زیرسؤال", () => InsertTextAtCaret(Environment.NewLine + "الف) "));
                break;
            case QuestionKind.FourImageChoice:
                AddTool("درج چهار گزینه تصویری", InsertImageChoiceLayout, true);
                AddTool("مدیریت تصاویر گزینه‌ها", () =>
                    StatusText.Text = "در کارت سؤال، بخش «گزینه‌های تصویری» را باز کنید و برای هر گزینه تصویر جداگانه انتخاب کنید.");
                break;
            case QuestionKind.Mixed:
                AddTool("گزینه‌های چندانتخابی", () => InsertChoiceOptions(question, question.OptionCount), true);
                AddTool("درست / نادرست", InsertTrueFalseOptions);
                AddTool("جای خالی", () => InsertBlankFields(1));
                AddTool("پاسخ کوتاه", InsertShortAnswerLine);
                AddTool("جدول وصل‌کردنی", InsertMatchingQuestionTable);
                break;
        }

        QuestionTypeToolsHost.Children.Add(controls);
        QuestionTypeToolsHost.Children.Add(new TextBlock
        {
            Text = "ساختار درج‌شده داخل متن غنی سؤال ذخیره می‌شود و در پیش‌نمایش و خروجی Word/PDF همراه سؤال می‌ماند.",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
            Margin = new Thickness(6, 8, 6, 3)
        });
    }

    private UIElement? BuildStructuredQuestionPreview(
        QuestionItem question,
        Brush accent,
        Brush headerText,
        Brush border,
        Brush rowFill,
        double borderWidth)
    {
        if (question.SubQuestions is null || question.SubQuestions.Count == 0 ||
            question.Kind is not (QuestionKind.MultipleChoice or QuestionKind.TrueFalse or QuestionKind.Matching))
            return null;

        var content = new StackPanel { FlowDirection = FlowDirection.RightToLeft, Margin = new Thickness(8, 4, 8, 7) };
        var fontSize = Math.Clamp(_exam.Page.QuestionFontSizePt * 96d / 72d, 12, 24);

        TextBlock Text(string value, bool bold = false, Brush? foreground = null)
        {
            return new TextBlock
            {
                Text = value,
                FontSize = fontSize,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = foreground ?? Brushes.Black,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(3)
            };
        }

        if (question.Kind == QuestionKind.MultipleChoice)
        {
            var digits = new[] { "۱", "۲", "۳", "۴" };
            foreach (var sub in question.SubQuestions)
            {
                content.Children.Add(Text(sub.Label + ") " + sub.Prompt, true, accent));
                var optionColumns = question.MultipleChoiceLayout switch
                {
                    "OnePerLine" => 1,
                    "FourInRow" => 4,
                    _ => 2
                };
                var options = new UniformGrid
                {
                    Columns = optionColumns,
                    FlowDirection = FlowDirection.RightToLeft,
                    Margin = new Thickness(2, 0, 2, 4)
                };
                for (var index = 0; index < Math.Min(4, sub.Options.Count); index++)
                {
                    var prefix = question.AllowMultipleAnswers ? "☐ " : "◯ ";
                    options.Children.Add(new Border
                    {
                        Background = rowFill,
                        Padding = new Thickness(5, 3, 5, 3),
                        Margin = new Thickness(2),
                        Child = Text(prefix + digits[index] + ". " + sub.Options[index])
                    });
                }
                content.Children.Add(options);
            }
        }
        else if (question.Kind == QuestionKind.TrueFalse)
        {
            foreach (var sub in question.SubQuestions)
                content.Children.Add(Text(sub.Label + ") " + sub.Prompt + "     □ درست     □ نادرست"));
        }
        else if (question.Kind == QuestionKind.Matching)
        {
            var grid = new Grid { FlowDirection = FlowDirection.RightToLeft, Margin = new Thickness(2, 4, 2, 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var leftHeader = new Border
            {
                Background = CreateAppearanceBrush(_exam.Appearance.HeaderFillColor, Colors.LightGray),
                BorderBrush = border,
                BorderThickness = new Thickness(0.6),
                Padding = new Thickness(4),
                Child = Text("ستون اول — عبارت‌ها", true, headerText)
            };
            var rightHeader = new Border
            {
                Background = CreateAppearanceBrush(_exam.Appearance.HeaderFillColor, Colors.LightGray),
                BorderBrush = border,
                BorderThickness = new Thickness(0.6),
                Padding = new Thickness(4),
                Child = Text("ستون دوم — گزینه‌ها", true, headerText)
            };
            Grid.SetColumn(leftHeader, 0);
            Grid.SetColumn(rightHeader, 1);
            grid.Children.Add(leftHeader);
            grid.Children.Add(rightHeader);
            var rowCount = Math.Max(question.SubQuestions.Count, question.MatchingRightItems.Count);
            for (var index = 0; index < rowCount; index++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var left = index < question.SubQuestions.Count ? question.SubQuestions[index] : null;
                var right = index < question.MatchingRightItems.Count ? question.MatchingRightItems[index] : "";
                var blank = question.MatchingAnswerMode == "letter" ? " (........)" : " ─────────────";
                var leftCell = new Border
                {
                    BorderBrush = border,
                    BorderThickness = new Thickness(0.6),
                    Padding = new Thickness(4),
                    Background = rowFill,
                    Child = Text(left is null ? "" : left.Label + ") " + left.Prompt + blank)
                };
                var rightCell = new Border
                {
                    BorderBrush = border,
                    BorderThickness = new Thickness(0.6),
                    Padding = new Thickness(4),
                    Background = Brushes.White,
                    Child = Text(PersianDigits.ToPersian((index + 1).ToString()) + ". " + right)
                };
                Grid.SetRow(leftCell, index + 1);
                Grid.SetRow(rightCell, index + 1);
                Grid.SetColumn(leftCell, 0);
                Grid.SetColumn(rightCell, 1);
                grid.Children.Add(leftCell);
                grid.Children.Add(rightCell);
            }
            content.Children.Add(grid);
        }

        return new Border
        {
            BorderBrush = border,
            BorderThickness = new Thickness(0, 0, 0, Math.Max(0.6, borderWidth)),
            Background = rowFill,
            Child = content
        };
    }

    private static readonly string[] PersianSubQuestionLabels =
        ["الف", "ب", "پ", "ت", "ث", "ج", "چ", "ح", "خ", "د", "ذ", "ر", "ز", "ژ", "س", "ش", "ص", "ض", "ط", "ظ", "ع", "غ", "ف", "ق", "ک", "گ", "ل", "م", "ن", "و", "ه", "ی"];

    private static string GetSubQuestionLabel(int index) =>
        index >= 0 && index < PersianSubQuestionLabels.Length
            ? PersianSubQuestionLabels[index]
            : PersianDigits.ToPersian((index + 1).ToString(CultureInfo.InvariantCulture));

    private void EnsureStructuredQuestionModel(QuestionItem question, bool createDefaults = false)
    {
        question.SubQuestions ??= [];
        question.MatchingRightItems ??= [];

        if (question.Kind == QuestionKind.MultipleChoice)
        {
            if (question.SubQuestions.Count == 0 && createDefaults)
                question.SubQuestions.Add(new QuestionSubItem { Label = "الف" });
            if (question.SubQuestions.Count == 0)
                return;

            question.OptionCount = Math.Clamp(question.OptionCount == 0 ? 4 : question.OptionCount, 2, 4);
            for (var index = 0; index < question.SubQuestions.Count; index++)
            {
                var sub = question.SubQuestions[index];
                sub.Label = GetSubQuestionLabel(index);
                sub.Options ??= [];
                while (sub.Options.Count < question.OptionCount) sub.Options.Add("");
                if (sub.Options.Count > question.OptionCount)
                    sub.Options = sub.Options.Take(question.OptionCount).ToList();
                sub.CorrectOptionIndices.RemoveAll(value => value < 0 || value >= question.OptionCount);
            }
        }
        else if (question.Kind == QuestionKind.TrueFalse)
        {
            if (question.SubQuestions.Count == 0 && createDefaults)
                question.SubQuestions.Add(new QuestionSubItem
                {
                    Label = "الف",
                    Prompt = question.Prompt,
                    CorrectBooleanAnswer = question.CorrectBooleanAnswer
                });
            if (question.SubQuestions.Count == 0)
                return;

            question.OptionCount = 2;
            for (var index = 0; index < question.SubQuestions.Count; index++)
            {
                question.SubQuestions[index].Label = GetSubQuestionLabel(index);
                question.SubQuestions[index].Options = [];
            }
        }
        else if (question.Kind == QuestionKind.Matching)
        {
            if (question.SubQuestions.Count == 0 && createDefaults)
                for (var index = 0; index < 4; index++)
                    question.SubQuestions.Add(new QuestionSubItem { Label = GetSubQuestionLabel(index) });
            if (question.SubQuestions.Count == 0)
                return;

            while (question.MatchingRightItems.Count < question.SubQuestions.Count)
                question.MatchingRightItems.Add("");
            while (question.MatchingRightItems.Count > question.SubQuestions.Count)
                question.MatchingRightItems.RemoveAt(question.MatchingRightItems.Count - 1);
            for (var index = 0; index < question.SubQuestions.Count; index++)
                question.SubQuestions[index].Label = GetSubQuestionLabel(index);
        }
    }

    private void BuildAdvancedQuestionTools(QuestionItem question)
    {
        var accent = new SolidColorBrush(Color.FromRgb(15, 76, 129));
        var muted = new SolidColorBrush(Color.FromRgb(100, 116, 139));
        var panel = new StackPanel { FlowDirection = FlowDirection.RightToLeft, Margin = new Thickness(4) };

        panel.Children.Add(new TextBlock
        {
            Text = question.Kind switch
            {
                QuestionKind.MultipleChoice => "هر زیرسؤال صورت مستقل و ۲ تا ۴ گزینه دارد. گزینه‌ها با ۱، ۲، ۳ و ۴ و زیرسؤال‌ها با الف، ب، پ و ... شماره‌گذاری می‌شوند.",
                QuestionKind.TrueFalse => "برای هر زیرسؤال یک عبارت بنویسید و پاسخ درست یا نادرست را در کلید انتخاب کنید.",
                _ => "عبارت‌های ستون راست و چپ را جداگانه وارد کنید. دانش‌آموز می‌تواند با خط آن‌ها را وصل کند یا حرف جفت را بنویسد."
            },
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Foreground = muted,
            Margin = new Thickness(4, 0, 4, 8)
        });

        Button MakeButton(string caption, Action action, bool primary = false)
        {
            var button = new Button
            {
                Content = caption,
                Padding = new Thickness(12, 7, 12, 7),
                Margin = new Thickness(3),
                Background = primary
                    ? new SolidColorBrush(Color.FromRgb(229, 241, 251))
                    : Brushes.White,
                BorderBrush = primary
                    ? new SolidColorBrush(Color.FromRgb(154, 190, 219))
                    : new SolidColorBrush(Color.FromRgb(213, 225, 237))
            };
            button.Click += (_, _) => action();
            return button;
        }

        TextBox MakePromptBox(string value, string toolTip, Action<string> onChanged)
        {
            var box = new TextBox
            {
                Text = value,
                Height = 38,
                Margin = new Thickness(2, 4, 2, 7),
                TextWrapping = TextWrapping.Wrap,
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = toolTip
            };
            box.TextChanged += (_, _) => onChanged(box.Text);
            box.LostFocus += (_, _) =>
            {
                BuildQuestionPaper();
                UpdatePreview();
            };
            return box;
        }

        void Rebuild()
        {
            RefreshQuestionTypeTools();
            BuildQuestionPaper();
            SchedulePreviewUpdate();
        }

        if (question.Kind == QuestionKind.MultipleChoice)
        {
            var settings = new WrapPanel { FlowDirection = FlowDirection.RightToLeft, Margin = new Thickness(0, 0, 0, 6) };
            settings.Children.Add(new TextBlock { Text = "تعداد گزینه در هر زیرسؤال:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5) });
            var count = new ComboBox { Width = 70, Margin = new Thickness(3) };
            for (var value = 2; value <= 4; value++)
                count.Items.Add(new ComboBoxItem { Content = PersianDigits.ToPersian(value.ToString()), Tag = value });
            count.SelectedIndex = Math.Clamp(question.OptionCount, 2, 4) - 2;
            count.SelectionChanged += (_, _) =>
            {
                if (count.SelectedItem is ComboBoxItem item && item.Tag is int value)
                {
                    question.OptionCount = value;
                    foreach (var sub in question.SubQuestions)
                    {
                        while (sub.Options.Count < value) sub.Options.Add("");
                        if (sub.Options.Count > value) sub.Options = sub.Options.Take(value).ToList();
                        sub.CorrectOptionIndices.RemoveAll(index => index >= value);
                    }
                    SyncStructuredAnswerKey(question);
                    Rebuild();
                }
            };
            settings.Children.Add(count);

            var multi = new CheckBox
            {
                Content = "امکان انتخاب چند پاسخ صحیح",
                IsChecked = question.AllowMultipleAnswers,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 4, 10, 4),
                ToolTip = "این گزینه را فقط زمانی فعال کنید که در هر زیرسؤال بیش از یک پاسخ درست وجود دارد."
            };
            multi.Checked += (_, _) => { question.AllowMultipleAnswers = true; Rebuild(); };
            multi.Unchecked += (_, _) =>
            {
                question.AllowMultipleAnswers = false;
                foreach (var sub in question.SubQuestions)
                    if (sub.CorrectOptionIndices.Count > 1)
                        sub.CorrectOptionIndices = [sub.CorrectOptionIndices[0]];
                SyncStructuredAnswerKey(question);
                Rebuild();
            };
            settings.Children.Add(multi);
            panel.Children.Add(settings);

            panel.Children.Add(MakeButton("＋ افزودن زیرسؤال", () =>
            {
                var sub = new QuestionSubItem { Label = GetSubQuestionLabel(question.SubQuestions.Count) };
                sub.Options = Enumerable.Repeat("", question.OptionCount).ToList();
                question.SubQuestions.Add(sub);
                Rebuild();
            }, true));

            for (var subIndex = 0; subIndex < question.SubQuestions.Count; subIndex++)
            {
                var index = subIndex;
                var sub = question.SubQuestions[index];
                var cardContent = new StackPanel { Margin = new Thickness(9), FlowDirection = FlowDirection.RightToLeft };
                var top = new DockPanel { LastChildFill = true };
                var remove = MakeButton("حذف زیرسؤال", () =>
                {
                    if (question.SubQuestions.Count <= 1) return;
                    question.SubQuestions.Remove(sub);
                    EnsureStructuredQuestionModel(question);
                    SyncStructuredAnswerKey(question);
                    Rebuild();
                });
                DockPanel.SetDock(remove, Dock.Left);
                top.Children.Add(remove);
                top.Children.Add(new TextBlock
                {
                    Text = $"زیرسؤال {GetSubQuestionLabel(index)}",
                    FontWeight = FontWeights.Bold,
                    Foreground = accent,
                    VerticalAlignment = VerticalAlignment.Center
                });
                cardContent.Children.Add(top);
                cardContent.Children.Add(new TextBlock { Text = "صورت این زیرسؤال", FontSize = 11, Foreground = muted });
                cardContent.Children.Add(MakePromptBox(sub.Prompt, "متن مستقل این زیرسؤال را وارد کنید.", value =>
                {
                    sub.Prompt = value;
                    SchedulePreviewUpdate();
                }));

                var optionList = new StackPanel { Margin = new Thickness(2, 2, 2, 0) };
                var optionDigits = new[] { "۱", "۲", "۳", "۴" };
                for (var optionIndex = 0; optionIndex < question.OptionCount; optionIndex++)
                {
                    var capturedOption = optionIndex;
                    var optionRow = new Grid { Margin = new Thickness(2, 2, 2, 2) };
                    optionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    optionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    optionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var markerLabel = new TextBlock
                    {
                        Text = optionDigits[optionIndex] + ".",
                        FontWeight = FontWeights.SemiBold,
                        Width = 28,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextAlignment = TextAlignment.Center
                    };
                    Grid.SetColumn(markerLabel, 0);
                    optionRow.Children.Add(markerLabel);
                    var optionBox = new TextBox
                    {
                        Text = sub.Options.ElementAtOrDefault(optionIndex) ?? "",
                        Margin = new Thickness(3),
                        MinWidth = 150,
                        Height = 34,
                        ToolTip = $"متن گزینه {optionDigits[optionIndex]} را وارد کنید."
                    };
                    optionBox.TextChanged += (_, _) =>
                    {
                        sub.Options[capturedOption] = optionBox.Text;
                        SchedulePreviewUpdate();
                    };
                    optionBox.LostFocus += (_, _) =>
                    {
                        BuildQuestionPaper();
                        UpdatePreview();
                    };
                    Grid.SetColumn(optionBox, 1);
                    optionRow.Children.Add(optionBox);
                    if (question.AllowMultipleAnswers)
                    {
                        var correct = new CheckBox
                        {
                            Content = "صحیح",
                            IsChecked = sub.CorrectOptionIndices.Contains(capturedOption),
                            Margin = new Thickness(8, 3, 8, 3),
                            VerticalAlignment = VerticalAlignment.Center,
                            ToolTip = "این گزینه را جزو کلید پاسخ صحیح قرار دهید."
                        };
                        correct.Checked += (_, _) =>
                        {
                            if (!sub.CorrectOptionIndices.Contains(capturedOption)) sub.CorrectOptionIndices.Add(capturedOption);
                            sub.CorrectOptionIndices.Sort();
                            SyncStructuredAnswerKey(question);
                        };
                        correct.Unchecked += (_, _) =>
                        {
                            sub.CorrectOptionIndices.Remove(capturedOption);
                            SyncStructuredAnswerKey(question);
                        };
                        Grid.SetColumn(correct, 2);
                        optionRow.Children.Add(correct);
                    }
                    else
                    {
                        var correct = new RadioButton
                        {
                            Content = "صحیح",
                            GroupName = $"mcq-{question.Id}-{sub.Id}",
                            IsChecked = sub.CorrectOptionIndices.Contains(capturedOption),
                            Margin = new Thickness(8, 3, 8, 3),
                            VerticalAlignment = VerticalAlignment.Center,
                            ToolTip = "گزینه صحیح این زیرسؤال را انتخاب کنید."
                        };
                        correct.Checked += (_, _) =>
                        {
                            sub.CorrectOptionIndices = [capturedOption];
                            SyncStructuredAnswerKey(question);
                        };
                        Grid.SetColumn(correct, 2);
                        optionRow.Children.Add(correct);
                    }
                    optionList.Children.Add(optionRow);
                }
                cardContent.Children.Add(optionList);
                panel.Children.Add(new Border
                {
                    BorderBrush = new SolidColorBrush(Color.FromRgb(220, 228, 236)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Background = Brushes.White,
                    Margin = new Thickness(2, 5, 2, 5),
                    Child = cardContent
                });
            }
        }
        else if (question.Kind == QuestionKind.TrueFalse)
        {
            panel.Children.Add(MakeButton("＋ افزودن عبارت", () =>
            {
                question.SubQuestions.Add(new QuestionSubItem { Label = GetSubQuestionLabel(question.SubQuestions.Count) });
                Rebuild();
            }, true));
            for (var subIndex = 0; subIndex < question.SubQuestions.Count; subIndex++)
            {
                var index = subIndex;
                var sub = question.SubQuestions[index];
                var card = new StackPanel { Margin = new Thickness(9) };
                var top = new DockPanel();
                var remove = MakeButton("حذف", () =>
                {
                    if (question.SubQuestions.Count <= 1) return;
                    question.SubQuestions.Remove(sub);
                    EnsureStructuredQuestionModel(question);
                    SyncStructuredAnswerKey(question);
                    Rebuild();
                });
                DockPanel.SetDock(remove, Dock.Left);
                top.Children.Add(remove);
                top.Children.Add(new TextBlock
                {
                    Text = $"عبارت {GetSubQuestionLabel(index)}",
                    FontWeight = FontWeights.Bold,
                    Foreground = accent,
                    VerticalAlignment = VerticalAlignment.Center
                });
                card.Children.Add(top);
                card.Children.Add(MakePromptBox(sub.Prompt, "عبارت مورد ارزیابی درست یا نادرست را بنویسید.", value =>
                {
                    sub.Prompt = value;
                    SchedulePreviewUpdate();
                }));
                var answers = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.RightToLeft };
                answers.Children.Add(new TextBlock { Text = "کلید پاسخ:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4) });
                foreach (var (value, label) in new[] { (true, "درست"), (false, "نادرست") })
                {
                    var radio = new RadioButton
                    {
                        Content = label,
                        GroupName = $"tf-{question.Id}-{sub.Id}",
                        IsChecked = sub.CorrectBooleanAnswer == value,
                        Margin = new Thickness(8, 3, 8, 3),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    radio.Checked += (_, _) =>
                    {
                        sub.CorrectBooleanAnswer = value;
                        SyncStructuredAnswerKey(question);
                    };
                    answers.Children.Add(radio);
                }
                card.Children.Add(answers);
                panel.Children.Add(new Border
                {
                    BorderBrush = new SolidColorBrush(Color.FromRgb(220, 228, 236)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Background = Brushes.White,
                    Margin = new Thickness(2, 5, 2, 5),
                    Child = card
                });
            }
        }
        else if (question.Kind == QuestionKind.Matching)
        {
            var modeRow = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.RightToLeft, Margin = new Thickness(2, 0, 2, 8) };
            modeRow.Children.Add(new TextBlock { Text = "روش پاسخ دانش‌آموز:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4) });
            var mode = new ComboBox { Width = 180, Margin = new Thickness(3) };
            mode.Items.Add(new ComboBoxItem { Content = "وصل‌کردن با خط", Tag = "line" });
            mode.Items.Add(new ComboBoxItem { Content = "نوشتن شماره جفت", Tag = "letter" });
            mode.SelectedIndex = question.MatchingAnswerMode == "letter" ? 1 : 0;
            mode.SelectionChanged += (_, _) =>
            {
                if (mode.SelectedItem is ComboBoxItem item)
                {
                    question.MatchingAnswerMode = item.Tag?.ToString() ?? "line";
                    BuildQuestionPaper();
                    UpdatePreview();
                }
            };
            modeRow.Children.Add(mode);
            panel.Children.Add(modeRow);
            panel.Children.Add(MakeButton("＋ افزودن جفت", () =>
            {
                question.SubQuestions.Add(new QuestionSubItem { Label = GetSubQuestionLabel(question.SubQuestions.Count) });
                question.MatchingRightItems.Add("");
                Rebuild();
            }, true));

            var columns = new Grid { FlowDirection = FlowDirection.RightToLeft, Margin = new Thickness(2, 4, 2, 4) };
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var left = new StackPanel { Margin = new Thickness(3) };
            var right = new StackPanel { Margin = new Thickness(3) };
            left.Children.Add(new TextBlock { Text = "ستون اول — عبارت‌ها", FontWeight = FontWeights.Bold, Foreground = accent, Margin = new Thickness(3) });
            right.Children.Add(new TextBlock { Text = "ستون دوم — گزینه‌های جفت", FontWeight = FontWeights.Bold, Foreground = accent, Margin = new Thickness(3) });
            for (var index = 0; index < question.SubQuestions.Count; index++)
            {
                var captured = index;
                var sub = question.SubQuestions[index];
                var leftBox = MakePromptBox(sub.Prompt, $"عبارت {GetSubQuestionLabel(index)} را بنویسید.", value =>
                {
                    sub.Prompt = value;
                    SchedulePreviewUpdate();
                });
                left.Children.Add(new TextBlock { Text = GetSubQuestionLabel(index) + ")", FontWeight = FontWeights.SemiBold, Margin = new Thickness(3, 4, 3, 0) });
                left.Children.Add(leftBox);

                var mapping = new ComboBox { Margin = new Thickness(3), ToolTip = "جفت صحیح را برای تولید پاسخ‌نامه مشخص کنید." };
                mapping.Items.Add(new ComboBoxItem { Content = "کلید پاسخ تعیین نشده", Tag = -1 });
                for (var rightIndex = 0; rightIndex < question.MatchingRightItems.Count; rightIndex++)
                    mapping.Items.Add(new ComboBoxItem
                    {
                        Content = $"{PersianDigits.ToPersian((rightIndex + 1).ToString())} — {question.MatchingRightItems[rightIndex]}",
                        Tag = rightIndex
                    });
                var selectedMapping = sub.CorrectRightItemIndex ?? -1;
                mapping.SelectedIndex = Math.Clamp(selectedMapping + 1, 0, mapping.Items.Count - 1);
                mapping.SelectionChanged += (_, _) =>
                {
                    if (mapping.SelectedItem is ComboBoxItem item && item.Tag is int value)
                        sub.CorrectRightItemIndex = value < 0 ? null : value;
                    SyncStructuredAnswerKey(question);
                };
                left.Children.Add(mapping);

                right.Children.Add(new TextBlock { Text = PersianDigits.ToPersian((captured + 1).ToString()) + ".", FontWeight = FontWeights.SemiBold, Margin = new Thickness(3, 4, 3, 0) });
                right.Children.Add(MakePromptBox(question.MatchingRightItems.ElementAtOrDefault(index) ?? "",
                    "عبارت متناظر این ردیف را وارد کنید.", value =>
                    {
                        question.MatchingRightItems[captured] = value;
                        SchedulePreviewUpdate();
                    }));
            }
            Grid.SetColumn(left, 0);
            Grid.SetColumn(right, 1);
            columns.Children.Add(left);
            columns.Children.Add(right);
            panel.Children.Add(columns);
            if (question.SubQuestions.Count > 2)
                panel.Children.Add(MakeButton("− حذف آخرین جفت", () =>
                {
                    question.SubQuestions.RemoveAt(question.SubQuestions.Count - 1);
                    if (question.MatchingRightItems.Count > 0)
                        question.MatchingRightItems.RemoveAt(question.MatchingRightItems.Count - 1);
                    Rebuild();
                }));
        }

        QuestionTypeToolsHost.Children.Add(panel);
        QuestionTypeToolsHost.Children.Add(new TextBlock
        {
            Text = "اطلاعات هر زیرسؤال در سند ذخیره می‌شود و در پیش‌نمایش، Word و PDF با همان ترتیب نمایش داده خواهد شد.",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = muted,
            Margin = new Thickness(7, 8, 7, 3)
        });
    }

    private void AddCorrectOptionSelector(Panel host, QuestionItem question)
    {
        var wrapper = new StackPanel
        {
            Margin = new Thickness(5, 4, 5, 4),
            Orientation = Orientation.Vertical,
            FlowDirection = FlowDirection.RightToLeft
        };
        wrapper.Children.Add(new TextBlock
        {
            Text = "کلید پاسخ — گزینه‌های صحیح",
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(3)
        });

        var choices = new WrapPanel { FlowDirection = FlowDirection.RightToLeft };
        var labels = new[] { "الف", "ب", "ج", "د", "هـ", "و", "ز", "ح" };
        var checks = new List<CheckBox>();

        for (var index = 0; index < Math.Clamp(question.OptionCount, 2, 8); index++)
        {
            var capturedIndex = index;
            var check = new CheckBox
            {
                Content = labels[index],
                IsChecked = question.CorrectOptionIndices.Contains(index),
                Margin = new Thickness(9, 3, 9, 3),
                VerticalAlignment = VerticalAlignment.Center
            };
            check.Checked += (_, _) =>
            {
                if (!question.AllowMultipleAnswers)
                {
                    var previousLoading = _loadingUi;
                    _loadingUi = true;
                    foreach (var other in checks.Where(other => !ReferenceEquals(other, check)))
                        other.IsChecked = false;
                    _loadingUi = previousLoading;
                    question.CorrectOptionIndices.Clear();
                }
                if (!question.CorrectOptionIndices.Contains(capturedIndex))
                    question.CorrectOptionIndices.Add(capturedIndex);
                question.CorrectOptionIndices.Sort();
                SyncStructuredAnswerKey(question);
            };
            check.Unchecked += (_, _) =>
            {
                question.CorrectOptionIndices.Remove(capturedIndex);
                SyncStructuredAnswerKey(question);
            };
            checks.Add(check);
            choices.Children.Add(check);
        }

        wrapper.Children.Add(choices);
        host.Children.Add(wrapper);
    }

    private void AddTrueFalseAnswerSelector(Panel host, QuestionItem question)
    {
        var wrapper = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = new Thickness(8, 4, 8, 4)
        };
        wrapper.Children.Add(new TextBlock
        {
            Text = "کلید پاسخ:",
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        });

        var group = "TrueFalse-" + question.Id;
        var trueRadio = new RadioButton
        {
            Content = "درست / صحیح",
            GroupName = group,
            IsChecked = question.CorrectBooleanAnswer == true,
            Margin = new Thickness(8, 2, 8, 2),
            VerticalAlignment = VerticalAlignment.Center
        };
        var falseRadio = new RadioButton
        {
            Content = "نادرست / غلط",
            GroupName = group,
            IsChecked = question.CorrectBooleanAnswer == false,
            Margin = new Thickness(8, 2, 8, 2),
            VerticalAlignment = VerticalAlignment.Center
        };
        trueRadio.Checked += (_, _) =>
        {
            question.CorrectBooleanAnswer = true;
            SyncStructuredAnswerKey(question);
        };
        falseRadio.Checked += (_, _) =>
        {
            question.CorrectBooleanAnswer = false;
            SyncStructuredAnswerKey(question);
        };
        wrapper.Children.Add(trueRadio);
        wrapper.Children.Add(falseRadio);
        host.Children.Add(wrapper);
    }

    private void SyncStructuredAnswerKey(QuestionItem question)
    {
        var answer = GetOrCreateAnswerEntry(question);
        var original = answer.Answer ?? string.Empty;
        var generatedMarker = original.IndexOf("کلید ساختاری:", StringComparison.Ordinal);
        if (generatedMarker >= 0)
            original = original[..generatedMarker];

        var legacyMarkers = new[] { "گزینه‌های صحیح:", "پاسخ صحیح:" };
        var content = string.Join(Environment.NewLine,
            original.Replace("\r\n", "\n").Split('\n')
                .Where(line => !legacyMarkers.Any(marker =>
                    line.TrimStart().StartsWith(marker, StringComparison.Ordinal)))).Trim();

        var generatedLines = new List<string>();
        if (question.Kind == QuestionKind.MultipleChoice && question.SubQuestions.Count > 0)
        {
            foreach (var sub in question.SubQuestions)
            {
                var indices = (sub.CorrectOptionIndices ?? [])
                    .Where(index => index >= 0 && index < (sub.Options?.Count ?? 0))
                    .Distinct().OrderBy(index => index)
                    .Select(index => PersianDigits.ToPersian((index + 1).ToString(CultureInfo.InvariantCulture)))
                    .ToArray();
                if (indices.Length > 0)
                    generatedLines.Add(sub.Label + ": " + string.Join("، ", indices));
            }
        }
        else if (question.Kind == QuestionKind.TrueFalse && question.SubQuestions.Count > 0)
        {
            foreach (var sub in question.SubQuestions.Where(item => item.CorrectBooleanAnswer.HasValue))
                generatedLines.Add(sub.Label + ": " +
                    (sub.CorrectBooleanAnswer == true ? "درست" : "نادرست"));
        }
        else if (question.Kind == QuestionKind.Matching && question.SubQuestions.Count > 0)
        {
            for (var index = 0; index < question.SubQuestions.Count; index++)
            {
                var sub = question.SubQuestions[index];
                if (sub.CorrectRightItemIndex is int rightIndex &&
                    rightIndex >= 0 && rightIndex < question.MatchingRightItems.Count)
                    generatedLines.Add(sub.Label + " ↔ " +
                        PersianDigits.ToPersian((rightIndex + 1).ToString(CultureInfo.InvariantCulture)));
            }
        }
        else if ((question.Kind is QuestionKind.MultipleChoice or QuestionKind.Mixed) &&
                 question.CorrectOptionIndices.Count > 0)
        {
            var labels = new[] { "الف", "ب", "ج", "د", "هـ", "و", "ز", "ح" };
            generatedLines.Add("گزینه‌های صحیح: " + string.Join("، ",
                question.CorrectOptionIndices.Where(index => index >= 0 && index < labels.Length)
                    .OrderBy(index => index).Select(index => labels[index])));
        }
        else if (question.Kind == QuestionKind.TrueFalse && question.CorrectBooleanAnswer.HasValue)
        {
            generatedLines.Add("پاسخ صحیح: " + (question.CorrectBooleanAnswer.Value ? "درست" : "نادرست"));
        }

        var generated = generatedLines.Count == 0
            ? null
            : "کلید ساختاری:" + Environment.NewLine + string.Join(Environment.NewLine, generatedLines);
        answer.Answer = string.IsNullOrWhiteSpace(generated)
            ? content
            : string.IsNullOrWhiteSpace(content)
                ? generated
                : content + Environment.NewLine + generated;

        if (_paperAnswerEditors.TryGetValue(question.Id, out var answerEditor) &&
            answerEditor.Text != answer.Answer)
        {
            var previousLoading = _loadingUi;
            _loadingUi = true;
            answerEditor.Text = answer.Answer;
            _loadingUi = previousLoading;
        }

        SchedulePreviewUpdate();
    }

    private void InsertTextAtCaret(string text)
    {
        if (_selectedQuestion is null)
        {
            StatusText.Text = "ابتدا سؤال موردنظر را انتخاب کنید.";
            return;
        }

        var editor = ActiveQuestionEditor;
        editor.Focus();
        var insertion = editor.CaretPosition.GetInsertionPosition(LogicalDirection.Forward);
        var range = new TextRange(insertion, insertion);
        range.Text = text;
        editor.CaretPosition = range.End;
        MarkActiveQuestionDirty();
    }

    private void InsertChoiceOptions(QuestionItem question, int count)
    {
        count = Math.Clamp(count, 2, 8);
        question.OptionCount = count;
        var labels = new[] { "الف", "ب", "ج", "د", "هـ", "و", "ز", "ح" };
        var marker = question.AllowMultipleAnswers ? "☐" : "◯";
        var lines = Enumerable.Range(0, count)
            .Select(index => $"{marker} {labels[index]}) گزینه {labels[index]}");
        InsertTextAtCaret(Environment.NewLine + string.Join(Environment.NewLine, lines));
        StatusText.Text = question.AllowMultipleAnswers
            ? "گزینه‌های چندپاسخی با خانه‌های علامت‌زدنی درج شدند."
            : "گزینه‌های تک‌پاسخی با نشان انتخاب درج شدند.";
    }

    private void AppendChoiceOption(QuestionItem question)
    {
        if (question.OptionCount >= 8)
        {
            StatusText.Text = "حداکثر ۸ گزینه برای هر سؤال پشتیبانی می‌شود.";
            return;
        }

        var labels = new[] { "الف", "ب", "ج", "د", "هـ", "و", "ز", "ح" };
        var index = question.OptionCount;
        question.OptionCount++;
        var marker = question.AllowMultipleAnswers ? "☐" : "◯";
        InsertTextAtCaret(Environment.NewLine + $"{marker} {labels[index]}) گزینه {labels[index]}");
        RefreshQuestionTypeTools();
    }

    private void InsertTrueFalseOptions() =>
        InsertTrueFalseOptions("درست", "نادرست");

    private void InsertCorrectWrongOptions() =>
        InsertTrueFalseOptions("صحیح", "غلط");

    private void InsertTrueFalseOptions(string positiveLabel, string negativeLabel)
    {
        InsertTextAtCaret(Environment.NewLine + $"☐ {positiveLabel}" + "        " + $"☐ {negativeLabel}");
        StatusText.Text = $"دو گزینه «{positiveLabel}» و «{negativeLabel}» درج شدند.";
    }

    private void InsertBlankFields(int count)
    {
        count = Math.Clamp(count, 1, 8);
        var lines = Enumerable.Range(1, count)
            .Select(index => $"{PersianDigits.ToPersian(index.ToString())})  ........................................");
        InsertTextAtCaret(Environment.NewLine + string.Join(Environment.NewLine, lines));
        StatusText.Text = "جای خالی‌های قابل تکمیل درج شدند.";
    }

    private void InsertShortAnswerLine()
    {
        InsertTextAtCaret(Environment.NewLine + "پاسخ:  ................................................................");
    }

    private void InsertAnswerLines(int count)
    {
        count = Math.Clamp(count, 1, 12);
        var lines = string.Join(Environment.NewLine, Enumerable.Repeat(
            "................................................................................................", count));
        InsertTextAtCaret(Environment.NewLine + lines);
    }

    private void InsertImageChoiceLayout()
    {
        EnsureImageOptionSlots(_selectedQuestion!);
        var labels = ImageOptionLabels;
        var options = string.Join("        ", labels.Select(label => $"☐ {label}"));
        InsertTextAtCaret(Environment.NewLine + options +
                          Environment.NewLine + "تصاویر گزینه‌ها را از پنل «گزینه‌های تصویری» همین سؤال اضافه کنید.");
        StatusText.Text = "ساختار گزینه‌های تصویری آماده شد؛ فایل هر گزینه را جداگانه در کارت سؤال انتخاب کنید.";
    }

    private void InsertMatchingQuestionTable()
    {
        var editor = ActiveQuestionEditor;
        editor.Focus();
        var pairCount = Math.Clamp(_selectedQuestion?.OptionCount ?? 3, 2, 8);
        if (!RichTextTableEditor.InsertTable(editor, pairCount + 1, 2))
        {
            StatusText.Text = "درج جدول وصل‌کردنی در محل فعلی ممکن نشد.";
            return;
        }

        var table = editor.Document.Blocks.OfType<Table>().LastOrDefault();
        if (table is not null)
        {
            var rows = table.RowGroups.SelectMany(group => group.Rows).ToList();
            var labels = new[] { "الف", "ب", "ج", "د", "هـ", "و", "ز", "ح" };
            for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
            {
                var left = rowIndex == 0 ? "ستون الف" : $"{PersianDigits.ToPersian(rowIndex.ToString())}) ..........";
                var right = rowIndex == 0 ? "ستون ب" : $"{labels[rowIndex - 1]}) ..........";
                rows[rowIndex].Cells[0].Blocks.Clear();
                rows[rowIndex].Cells[0].Blocks.Add(new Paragraph(new Run(left)));
                rows[rowIndex].Cells[1].Blocks.Clear();
                rows[rowIndex].Cells[1].Blocks.Add(new Paragraph(new Run(right)));
            }
        }

        MarkActiveQuestionDirty();
        StatusText.Text = "جدول دو ستونه وصل‌کردنی درج شد؛ متن هر خانه مستقیماً قابل ویرایش است.";
    }

    private void QuestionFontSize_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loadingUi && IsLoaded)
            ApplyQuestionFontSize();
    }

    private void QuestionFontSize_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_loadingUi)
            ApplyQuestionFontSize();
    }

    private void ApplyQuestionFontSize()
    {
        var text = QuestionFontSizeBox.Text;
        if (!double.TryParse(PersianDigits.ToLatin(text), NumberStyles.Float, CultureInfo.InvariantCulture, out var size))
            return;
        if (size is < 8 or > 36)
            return;

        _exam.Page.QuestionFontSizePt = size;
        ActiveQuestionEditor.FontSize = size * 96d / 72d;
        if (!ActiveQuestionEditor.Selection.IsEmpty)
            ActiveQuestionEditor.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, size * 96d / 72d);
        MarkActiveQuestionDirty();
    }

    private void Bold_Click(object sender, RoutedEventArgs e)
    {
        ActiveQuestionEditor.Focus();
        EditingCommands.ToggleBold.Execute(null, ActiveQuestionEditor);
        MarkActiveQuestionDirty();
    }

    private void Italic_Click(object sender, RoutedEventArgs e)
    {
        ActiveQuestionEditor.Focus();
        EditingCommands.ToggleItalic.Execute(null, ActiveQuestionEditor);
        MarkActiveQuestionDirty();
    }

    private void Underline_Click(object sender, RoutedEventArgs e)
    {
        ActiveQuestionEditor.Focus();
        EditingCommands.ToggleUnderline.Execute(null, ActiveQuestionEditor);
        MarkActiveQuestionDirty();
    }

    private void AlignRight_Click(object sender, RoutedEventArgs e)
    {
        ActiveQuestionEditor.Focus();
        EditingCommands.AlignRight.Execute(null, ActiveQuestionEditor);
        MarkActiveQuestionDirty();
    }

    private void AlignCenter_Click(object sender, RoutedEventArgs e)
    {
        ActiveQuestionEditor.Focus();
        EditingCommands.AlignCenter.Execute(null, ActiveQuestionEditor);
        MarkActiveQuestionDirty();
    }

    private void AlignLeft_Click(object sender, RoutedEventArgs e)
    {
        ActiveQuestionEditor.Focus();
        EditingCommands.AlignLeft.Execute(null, ActiveQuestionEditor);
        MarkActiveQuestionDirty();
    }

    private void TableCellAlignment_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || !_readyForEdits ||
            TableCellAlignmentBox.SelectedItem is not ComboBoxItem item ||
            !Enum.TryParse<TextAlignment>(item.Tag?.ToString(), out var alignment))
            return;

        ApplyTableOperation(editor => RichTextTableEditor.SetSelectedCellAlignment(editor, alignment),
            "تراز متن سلول تغییر کرد.");
    }

    private void TableCellBackground_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || !_readyForEdits ||
            TableCellBackgroundBox.SelectedItem is not ComboBoxItem item ||
            string.IsNullOrWhiteSpace(item.Tag?.ToString()))
            return;

        ApplyTableOperation(editor => RichTextTableEditor.SetSelectedCellBackground(editor, item.Tag.ToString()!),
            "پس‌زمینه سلول تغییر کرد.");
    }

    private void TableCellBorder_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || !_readyForEdits ||
            TableCellBorderBox.SelectedItem is not ComboBoxItem item ||
            string.IsNullOrWhiteSpace(item.Tag?.ToString()))
            return;

        ApplyTableOperation(editor => RichTextTableEditor.SetSelectedCellBorderPreset(editor, item.Tag.ToString()!),
            "مرزهای سلول تغییر کرد.");
    }

    private void ApplyTablePreset_Click(object sender, RoutedEventArgs e)
    {
        if (TablePresetBox.SelectedItem is not ComboBoxItem item ||
            string.IsNullOrWhiteSpace(item.Tag?.ToString()))
        {
            StatusText.Text = "قالب جدول انتخاب نشده است.";
            return;
        }

        ApplyTableOperation(
            editor => RichTextTableEditor.ApplyTablePreset(editor, item.Tag.ToString()!),
            "قالب حرفه‌ای روی کل جدول اعمال شد.");
    }

    private void ApplyTableBorder_Click(object sender, RoutedEventArgs e)
    {
        if (TableBorderSideBox.SelectedItem is not ComboBoxItem sideItem ||
            TableBorderStyleBox.SelectedItem is not ComboBoxItem styleItem ||
            TableBorderColorBox.SelectedItem is not ComboBoxItem colorItem ||
            TableBorderThicknessBox.SelectedItem is not ComboBoxItem widthItem ||
            string.IsNullOrWhiteSpace(sideItem.Tag?.ToString()) ||
            string.IsNullOrWhiteSpace(styleItem.Tag?.ToString()) ||
            string.IsNullOrWhiteSpace(colorItem.Tag?.ToString()) ||
            !double.TryParse(widthItem.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var width))
        {
            StatusText.Text = "تنظیمات خطوط جدول معتبر نیست.";
            return;
        }

        ApplyTableOperation(editor => RichTextTableEditor.SetSelectedCellBorder(
                editor, sideItem.Tag!.ToString()!, styleItem.Tag!.ToString()!,
                colorItem.Tag!.ToString()!, width),
            "نوع، رنگ و ضخامت ضلع انتخاب‌شده ذخیره شد.");
    }

    private void TableCellPadding_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || !_readyForEdits ||
            TableCellPaddingBox.SelectedItem is not ComboBoxItem item ||
            !double.TryParse(item.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var padding))
            return;

        ApplyTableOperation(editor => RichTextTableEditor.SetSelectedCellPadding(editor, padding),
            "فاصله داخلی سلول تغییر کرد.");
    }

    private void InsertTable_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedQuestion is null)
        {
            StatusText.Text = "ابتدا یک سؤال را انتخاب کنید.";
            return;
        }

        ApplyTableOperation(editor => RichTextTableEditor.InsertTable(editor, 2, 2),
            "جدول ۲×۲ در متن سؤال درج شد.");
    }

    private void MergeTableCell_Click(object sender, RoutedEventArgs e) =>
        ApplyTableOperation(RichTextTableEditor.MergeWithNextCell,
            "سلول با سلول بعدی ادغام شد.", requiresSimpleGrid: true);

    private void SplitTableCell_Click(object sender, RoutedEventArgs e) =>
        ApplyTableOperation(RichTextTableEditor.SplitCell, "سلول ادغام‌شده تفکیک شد.");

    private void AddTableRow_Click(object sender, RoutedEventArgs e) =>
        ApplyTableOperation(RichTextTableEditor.AddRow, "یک ردیف به جدول افزوده شد.", requiresSimpleGrid: true);

    private void DeleteTableRow_Click(object sender, RoutedEventArgs e) =>
        ApplyTableOperation(RichTextTableEditor.DeleteRow, "ردیف جاری حذف یا در جدول تک‌ردیفی خالی شد.", requiresSimpleGrid: true);

    private void AddTableColumn_Click(object sender, RoutedEventArgs e) =>
        ApplyTableOperation(RichTextTableEditor.AddColumn, "یک ستون به جدول افزوده شد.", requiresSimpleGrid: true);

    private void DeleteTableColumn_Click(object sender, RoutedEventArgs e) =>
        ApplyTableOperation(RichTextTableEditor.DeleteColumn, "ستون جاری حذف یا محتوای تنها ستون پاک شد.", requiresSimpleGrid: true);

    private void ApplyTableOperation(
        Func<RichTextBox, bool> operation,
        string successMessage,
        bool requiresSimpleGrid = false)
    {
        ActiveQuestionEditor.Focus();
        if (!operation(ActiveQuestionEditor))
        {
            if (RichTextTableEditor.GetSelectedTable(ActiveQuestionEditor) is null)
                StatusText.Text = "برای تغییر ساختار، نشانگر را داخل یکی از سلول‌های جدول قرار دهید.";
            else if (requiresSimpleGrid && !RichTextTableEditor.SupportsStructuralEditing(ActiveQuestionEditor))
                StatusText.Text = "این جدول سلول ادغام‌شده یا ساختار نامنظم دارد؛ ابتدا سلول‌ها را تفکیک کنید.";
            else
                StatusText.Text = "این عملیات برای سلول جاری امکان‌پذیر نیست؛ سلول مجاور یا وضعیت ادغام آن را بررسی کنید.";
            return;
        }

        MarkActiveQuestionDirty();
        CommitQuestionEditor();
        UpdatePreview();
        StatusText.Text = successMessage;
    }

    private void ShrinkImage_Click(object sender, RoutedEventArgs e) =>
        ApplyImageOperation(editor => RichTextImageEditor.ResizeSelectedImage(editor, 0.85),
            "اندازه تصویر ۱۵٪ کوچک شد.");

    private void EnlargeImage_Click(object sender, RoutedEventArgs e) =>
        ApplyImageOperation(editor => RichTextImageEditor.ResizeSelectedImage(editor, 1.15),
            "اندازه تصویر ۱۵٪ بزرگ شد.");

    private void ApplyImageWidth_Click(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(PersianDigits.ToLatin(ImageWidthBox.Text), NumberStyles.Float,
                CultureInfo.InvariantCulture, out var width) || !double.IsFinite(width) || width <= 0)
        {
            StatusText.Text = "عرض تصویر باید یک عدد مثبت باشد.";
            return;
        }

        ApplyImageOperation(editor => RichTextImageEditor.SetSelectedImageWidth(editor, width),
            "عرض دستی تصویر با حفظ نسبت تصویر اعمال شد.");
    }

    private void FitImage_Click(object sender, RoutedEventArgs e) =>
        ApplyImageOperation(RichTextImageEditor.FitSelectedImageToEditorWidth,
            "اندازه تصویر متناسب با عرض ناحیه سؤال تنظیم شد.");

    private void CenterImage_Click(object sender, RoutedEventArgs e) =>
        ApplyImageOperation(editor => RichTextImageEditor.SetSelectedImageAlignment(editor, TextAlignment.Center),
            "تصویر وسط‌چین شد.");

    private void AlignImageRight_Click(object sender, RoutedEventArgs e) =>
        ApplyImageOperation(editor => RichTextImageEditor.SetSelectedImageAlignment(editor, TextAlignment.Right),
            "تصویر راست‌چین شد.");

    private void AlignImageLeft_Click(object sender, RoutedEventArgs e) =>
        ApplyImageOperation(editor => RichTextImageEditor.SetSelectedImageAlignment(editor, TextAlignment.Left),
            "تصویر چپ‌چین شد.");

    private void ApplyImageOperation(Func<RichTextBox, bool> operation, string successMessage)
    {
        if (!operation(ActiveQuestionEditor))
        {
            StatusText.Text = "ابتدا تصویر موردنظر را در متن سؤال انتخاب کنید.";
            return;
        }

        MarkActiveQuestionDirty();
        CommitQuestionEditor();
        UpdatePreview();
        StatusText.Text = successMessage;
    }

    private void InsertImage_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedQuestion is null)
        {
            StatusText.Text = "ابتدا یک سؤال را انتخاب کنید تا تصویر درون همان سؤال درج شود.";
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "انتخاب تصویر سؤال",
            Filter = "تصاویر|*.png;*.jpg;*.jpeg;*.bmp;*.gif|همه فایل‌ها|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(dialog.FileName, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();

            BitmapSource source = bitmap;
            if (ImageGrayscaleCheck.IsChecked == true)
            {
                var grey = new FormatConvertedBitmap(bitmap, PixelFormats.Gray8, null, 0);
                grey.Freeze();
                source = grey;
            }

            var initialWidth = Math.Min(source.Width, 420d);
            var image = new System.Windows.Controls.Image
            {
                Source = source,
                Width = initialWidth,
                Height = initialWidth * source.Height / source.Width,
                MaxWidth = 440,
                MaxHeight = 1200,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(4),
                SnapsToDevicePixels = true
            };

            var paragraph = ActiveQuestionEditor.CaretPosition.Paragraph;
            if (paragraph is null)
            {
                paragraph = new Paragraph();
                ActiveQuestionEditor.Document.Blocks.Add(paragraph);
            }
            _ = new InlineUIContainer(image, ActiveQuestionEditor.CaretPosition);
            ActiveQuestionEditor.Focus();
            MarkActiveQuestionDirty();
            CommitQuestionEditor();
            UpdatePreview();
            StatusText.Text = "تصویر به سؤال افزوده شد؛ اندازه آن در محدوده برگه تنظیم می‌شود.";
        }
        catch (Exception ex)
        {
            ShowRtlMessageBox("درج تصویر ناموفق بود:\n" + ex.Message, "تصویر سؤال",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
