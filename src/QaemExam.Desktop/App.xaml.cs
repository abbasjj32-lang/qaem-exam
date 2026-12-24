using System.IO;
using System.Globalization;
using System.Threading;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QaemExam.Domain.Models;
using QaemExam.Rendering;
using QaemExam.Desktop.Services;

namespace QaemExam.Desktop;

public partial class App : System.Windows.Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        // تمام پنجره‌ها و رشته‌های رابط، مستقل از تنظیمات منطقه‌ای ویندوز،
        // با فرهنگ فارسی و جهت راست‌به‌چپ آغاز می‌شوند.
        var persianCulture = CultureInfo.GetCultureInfo("fa-IR");
        CultureInfo.DefaultThreadCurrentCulture = persianCulture;
        CultureInfo.DefaultThreadCurrentUICulture = persianCulture;
        Thread.CurrentThread.CurrentCulture = persianCulture;
        Thread.CurrentThread.CurrentUICulture = persianCulture;
        // Language and FlowDirection are applied by implicit WPF styles in App.xaml
        // and by the document/editor builders. Avoid global dependency-property
        // metadata overrides after WPF types may already have initialized.

        base.OnStartup(e);

        if (e.Args.Any(argument => string.Equals(argument, "--activation-test", StringComparison.OrdinalIgnoreCase)))
        {
            Shutdown(ActivationService.IsActivated() ? 0 : 3);
            return;
        }

        if (e.Args.Any(argument => string.Equals(argument, "--pdf-smoke-test", StringComparison.OrdinalIgnoreCase)))
        {
            var outputPath = Path.Combine(Path.GetTempPath(), $"QaemExam-pdf-{Guid.NewGuid():N}.pdf");
            try
            {
                var exam = new ExamDocument
                {
                    Title = "آزمون آزمایشی PDF",
                    Letterhead = new LetterheadSettings
                    {
                        ProvinceOffice = "اداره کل آموزش و پرورش",
                        SchoolName = "مدرسه آزمون",
                        SubjectName = "علوم",
                        ExamTitle = "آزمون PDF",
                        GradeAndTerm = "پایه نهم",
                        ExamDate = "۱۴۰۵/۰۹/۰۱"
                    },
                    Sections =
                    [
                        new QuestionSection
                        {
                            Title = "بخش نخست",
                            Questions =
                            [
                                new QuestionItem
                                {
                                    Number = 1,
                                    Kind = QuestionKind.Essay,
                                    Prompt = "یک سؤال آزمایشی برای بررسی خروجی PDF.",
                                    Marks = 2m
                                }
                            ]
                        }
                    ],
                    AnswerKey =
                    [
                        new AnswerKeyEntry { QuestionNumber = 1, Answer = "پاسخ آزمایشی", Marks = 2m }
                    ]
                };

                var document = new ExamDocumentBuilder().BuildExamWithAnswerKeyDocument(exam);
                new FlowDocumentPdfExporter().Export(document, outputPath, 210, 297, dpi: 120);

                var bytes = File.ReadAllBytes(outputPath);
                var pdfText = Encoding.Latin1.GetString(bytes);
                if (!pdfText.StartsWith("%PDF-1.4", StringComparison.Ordinal))
                    throw new InvalidDataException("PDF header is missing.");
                if (!pdfText.Contains("/Type /Pages", StringComparison.Ordinal) ||
                    !pdfText.Contains("/Type /Page", StringComparison.Ordinal))
                    throw new InvalidDataException("PDF page tree is missing.");
                if (!pdfText.Contains("%%EOF", StringComparison.Ordinal))
                    throw new InvalidDataException("PDF end marker is missing.");
                if (bytes.Length < 1500)
                    throw new InvalidDataException("PDF output is unexpectedly small.");

                Shutdown(0);
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
                Shutdown(6);
            }
            finally
            {
                if (File.Exists(outputPath))
                    File.Delete(outputPath);
            }
            return;
        }

        if (e.Args.Any(argument => string.Equals(argument, "--docx-smoke-test", StringComparison.OrdinalIgnoreCase)))
        {
            var outputPath = Path.Combine(Path.GetTempPath(), $"QaemExam-docx-{Guid.NewGuid():N}.docx");
            try
            {
                var bitmap = MinistryLogoImage.Get();
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var imageStream = new MemoryStream();
                encoder.Save(imageStream);
                var imageBase64 = Convert.ToBase64String(imageStream.ToArray());

                var richDocument = new FlowDocument { FlowDirection = FlowDirection.RightToLeft };
                var richTable = new Table { CellSpacing = 0, FlowDirection = FlowDirection.RightToLeft };
                richTable.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
                richTable.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
                var richRow = new TableRow();
                var richCell = new TableCell
                {
                    ColumnSpan = 2,
                    FlowDirection = FlowDirection.RightToLeft,
                    TextAlignment = TextAlignment.Center,
                    Background = new SolidColorBrush(Color.FromRgb(232, 242, 252)),
                    BorderBrush = Brushes.SlateGray,
                    BorderThickness = new Thickness(0, 0.8, 0, 0.8),
                    Padding = new Thickness(8),
                    Tag = TableCellBorderMetadataStore.Write(new TableCellBorderMetadata(
                        new TableCellBorderEdge("double", "C43D3D", 1.2),
                        new TableCellBorderEdge("triple", "2F6FAD", 2),
                        new TableCellBorderEdge("single", "222222", 0.8),
                        new TableCellBorderEdge("none", "9BAAB9", 0)))
                };
                richCell.Blocks.Add(new Paragraph(new Run("سلول قالب‌بندی‌شده"))
                {
                    FlowDirection = FlowDirection.RightToLeft,
                    TextAlignment = TextAlignment.Center
                });
                richRow.Cells.Add(richCell);
                var richGroup = new TableRowGroup();
                richGroup.Rows.Add(richRow);
                richTable.RowGroups.Add(richGroup);
                richDocument.Blocks.Add(richTable);
                var richTableMetadataJson = TableCellBorderMetadataStore.Capture(richDocument);
                if (string.IsNullOrWhiteSpace(richTableMetadataJson))
                    throw new InvalidDataException("The DOCX smoke fixture did not capture its per-edge table metadata.");

                using var richStream = new MemoryStream();
                new TextRange(richDocument.ContentStart, richDocument.ContentEnd).Save(richStream, DataFormats.XamlPackage);
                var richPackageBytes = richStream.ToArray();
                var richContentPackageBase64 = Convert.ToBase64String(richPackageBytes);

                var roundTripDocument = new FlowDocument { FlowDirection = FlowDirection.RightToLeft };
                using (var roundTripStream = new MemoryStream(richPackageBytes))
                    new TextRange(roundTripDocument.ContentStart, roundTripDocument.ContentEnd)
                        .Load(roundTripStream, DataFormats.XamlPackage);
                TableCellBorderMetadataStore.Apply(roundTripDocument, richTableMetadataJson);
                var roundTripCell = roundTripDocument.Blocks.OfType<Table>().Single()
                    .RowGroups.SelectMany(group => group.Rows).Single().Cells.Single();
                if (!TableCellBorderMetadataStore.TryRead(roundTripCell.Tag, out var roundTripBorders) ||
                    roundTripBorders.Top.Style != "double" ||
                    roundTripBorders.Right.Style != "triple" ||
                    roundTripBorders.Left.Style != "none" ||
                    roundTripCell.Background is not SolidColorBrush roundTripFill ||
                    roundTripFill.Color != Color.FromRgb(232, 242, 252) ||
                    roundTripCell.Padding.Left != 8)
                    throw new InvalidDataException(
                        "The rich table metadata sidecar did not restore after XamlPackage round-trip. " +
                        richTableMetadataJson);

                var exam = new ExamDocument
                {
                    Title = "آزمون آزمایشی Word",
                    Appearance = new ExamAppearanceSettings
                    {
                        ThemeId = "classroom",
                        AccentColor = "#7444A8",
                        HeaderFillColor = "#EAF2FF",
                        SectionFillColor = "#F5F8FF",
                        TableBorderColor = "#1A2B3C",
                        TableBorderStyle = "triple",
                        TableBorderThickness = 1.0,
                        MinistryLogoHeight = 120,
                        MinistryLogoWidth = 152
                    },
                    Letterhead = new LetterheadSettings
                    {
                        ProvinceOffice = "اداره کل آموزش و پرورش",
                        SchoolName = "مدرسه آزمون",
                        SubjectName = "علوم",
                        ExamTitle = "آزمون Word",
                        GradeAndTerm = "پایه نهم",
                        ExamDate = "۱۴۰۵/۰۹/۰۱"
                    },
                    Sections =
                    [
                        new QuestionSection
                        {
                            Title = "بخش نخست",
                            Questions =
                            [
                                new QuestionItem
                                {
                                    Number = 1,
                                    Kind = QuestionKind.FourImageChoice,
                                    Prompt = "گزینه صحیح را انتخاب کنید.",
                                    Marks = 2m,
                                    RichContentPackageBase64 = richContentPackageBase64,
                                    RichContentTableMetadataJson = richTableMetadataJson,
                                    ImageOptions =
                                    [
                                        new QuestionImageOption { Label = "الف", ImageBase64 = imageBase64 },
                                        new QuestionImageOption { Label = "ب", ImageBase64 = imageBase64 },
                                        new QuestionImageOption { Label = "ج", ImageBase64 = imageBase64 },
                                        new QuestionImageOption { Label = "د", ImageBase64 = imageBase64 }
                                    ]
                                }
                            ]
                        }
                    ],
                    AnswerKey =
                    [
                        new AnswerKeyEntry { QuestionNumber = 1, Answer = "گزینه الف", Marks = 2m }
                    ]
                };

                new ExamDocxExporter().Export(
                    exam,
                    outputPath,
                    includeAnswerKey: true,
                    richContentFallbackLogger: exception =>
                        throw new InvalidDataException("Rich question content fell back during DOCX export.", exception));

                using var archive = ZipFile.OpenRead(outputPath);
                var documentEntry = archive.GetEntry("word/document.xml")
                    ?? throw new InvalidDataException("DOCX is missing word/document.xml.");
                using var xmlReader = new StreamReader(documentEntry.Open(), Encoding.UTF8);
                var documentXml = xmlReader.ReadToEnd();

                if (!documentXml.Contains("کلید پاسخ", StringComparison.Ordinal))
                    throw new InvalidDataException("DOCX does not contain the appended answer-key section.");
                if (!documentXml.Contains("سلول قالب‌بندی‌شده", StringComparison.Ordinal))
                    throw new InvalidDataException("DOCX does not contain the rich table cell content.");
                if (!documentXml.Contains("w:fill=\"EAF2FF\"", StringComparison.Ordinal) ||
                    !documentXml.Contains("w:fill=\"F5F8FF\"", StringComparison.Ordinal) ||
                    !documentXml.Contains("w:color=\"1A2B3C\"", StringComparison.Ordinal) ||
                    !documentXml.Contains("w:val=\"triple\"", StringComparison.Ordinal))
                    throw new InvalidDataException("DOCX did not preserve the selected exam theme, section fill and triple table borders.");

                if (!documentXml.Contains("w:shd", StringComparison.Ordinal) ||
                    !documentXml.Contains("w:fill=\"E8F2FC\"", StringComparison.Ordinal) ||
                    !documentXml.Contains("w:tcBorders", StringComparison.Ordinal) ||
                    !documentXml.Contains("w:tcMar", StringComparison.Ordinal) ||
                    !documentXml.Contains("w:val=\"double\"", StringComparison.Ordinal) ||
                    !documentXml.Contains("w:val=\"triple\"", StringComparison.Ordinal) ||
                    !documentXml.Contains("w:color=\"C43D3D\"", StringComparison.Ordinal) ||
                    !documentXml.Contains("w:color=\"2F6FAD\"", StringComparison.Ordinal) ||
                    !documentXml.Contains("w:val=\"nil\"", StringComparison.Ordinal))
                {
                    var tableCellProperties = string.Join(" || ",
                        System.Text.RegularExpressions.Regex.Matches(documentXml, "<w:tcPr.*?</w:tcPr>")
                            .Select(match => match.Value).Take(8));
                    throw new InvalidDataException(
                        "DOCX does not preserve per-edge border styles/colors, shading and padding. " +
                        "Cell properties: " + tableCellProperties);
                }
                if (!documentXml.Contains("w:gridSpan", StringComparison.Ordinal) ||
                    !documentXml.Contains("w:val=\"2\"", StringComparison.Ordinal))
                    throw new InvalidDataException("DOCX does not preserve a horizontally merged table cell.");
                var embeddedImages = archive.Entries
                    .Where(entry => entry.FullName.Contains("media/", StringComparison.OrdinalIgnoreCase))
                    .Select(entry => entry.FullName)
                    .ToArray();
                var relationshipEntry = archive.GetEntry("word/_rels/document.xml.rels");
                string relationshipsXml = "";
                if (relationshipEntry is not null)
                {
                    using var relationshipReader = new StreamReader(relationshipEntry.Open(), Encoding.UTF8);
                    relationshipsXml = relationshipReader.ReadToEnd();
                }

                var allPackageEntries = string.Join(", ", archive.Entries.Select(entry => entry.FullName));
                var hasDrawingMarkup = documentXml.Contains("drawing", StringComparison.OrdinalIgnoreCase);
                if (embeddedImages.Length < 5 || !hasDrawingMarkup)
                    throw new InvalidDataException(
                        $"DOCX image check failed. Media parts={embeddedImages.Length}; drawings={hasDrawingMarkup}; " +
                        $"media=[{string.Join(", ", embeddedImages)}]; relationships=[{relationshipsXml}]; " +
                        $"package=[{allPackageEntries}]");

                Shutdown(0);
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
                File.WriteAllText(
                    Path.Combine(Path.GetTempPath(), "QaemExam-docx-smoke-error.txt"),
                    exception.ToString(),
                    Encoding.UTF8);
                Shutdown(5);
            }
            finally
            {
                if (File.Exists(outputPath))
                    File.Delete(outputPath);
            }
            return;
        }

        if (e.Args.Any(argument => string.Equals(argument, "--smoke-test", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var window = new MainWindow();
                window.RunSmokeChecks();

                var ministryLogo = MinistryLogoImage.Get();
                if (ministryLogo.PixelWidth != 143 || ministryLogo.PixelHeight != 115)
                    throw new InvalidOperationException("The embedded Ministry logo has unexpected dimensions.");

                // Show the actual WPF window invisibly and let the dispatcher perform layout/render work.
                window.Opacity = 0;
                window.Show();
                Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
                window.Close();

                Shutdown(0);
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
                File.WriteAllText(
                    Path.Combine(Path.GetTempPath(), "QaemExam-smoke-error.txt"),
                    exception.ToString(),
                    Encoding.UTF8);
                Shutdown(1);
            }
            return;
        }

#if !DEBUG
        if (!ActivationService.IsActivated())
        {
            MessageBox.Show(
                null,
                "این نسخه از آزمون‌ساز قائم برای این رایانه فعال نشده است.\nلطفاً برنامه را از طریق نصب‌کننده رسمی و با سریال معتبر نصب کنید.",
                "نیاز به فعال‌سازی",
                MessageBoxButton.OK,
                MessageBoxImage.Warning,
                MessageBoxResult.OK,
                MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
            Shutdown(2);
            return;
        }
#endif

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
        await mainWindow.OfferRestoreLatestAutosaveAsync();
    }
}
