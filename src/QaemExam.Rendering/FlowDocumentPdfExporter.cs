using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QaemExam.Rendering;

/// <summary>
/// Creates a standalone, print-ready PDF by rasterizing each WPF paginator page.
/// This preserves the exact WPF RTL layout and fonts without a third-party PDF license.
/// Text in this PDF is image-based and is not selectable; use DOCX export for editable text.
/// </summary>
public sealed class FlowDocumentPdfExporter
{
    private const int DefaultDpi = 240;

    public void Export(
        FlowDocument document,
        string path,
        double widthMm,
        double heightMm,
        int dpi = DefaultDpi)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (dpi is < 96 or > 600)
            throw new ArgumentOutOfRangeException(nameof(dpi), "PDF raster resolution must be between 96 and 600 DPI.");
        if (widthMm <= 0 || heightMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(widthMm), "Page dimensions must be positive.");

        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        var source = (IDocumentPaginatorSource)document;
        var paginator = source.DocumentPaginator;
        var pageSize = new Size(widthMm * 96d / 25.4d, heightMm * 96d / 25.4d);
        paginator.PageSize = pageSize;

        if (paginator is DynamicDocumentPaginator dynamicPaginator)
            dynamicPaginator.ComputePageCount();

        var pageCount = paginator.PageCount;
        if (pageCount <= 0)
            throw new InvalidOperationException("The WPF paginator did not produce any pages.");

        using var output = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None);
        WriteAscii(output, "%PDF-1.4\n%");
        output.Write(new byte[] { 0xE2, 0xE3, 0xCF, 0xD3 });
        WriteAscii(output, "\n");

        var objectCount = 2 + pageCount * 3;
        var offsets = new long[objectCount + 1];

        WriteObject(output, offsets, 1, "<< /Type /Catalog /Pages 2 0 R >>");

        var pageReferences = string.Join(" ", Enumerable.Range(0, pageCount)
            .Select(index => $"{3 + index * 3} 0 R"));
        WriteObject(output, offsets, 2,
            $"<< /Type /Pages /Kids [{pageReferences}] /Count {pageCount} >>");

        var pageWidthPoints = widthMm * 72d / 25.4d;
        var pageHeightPoints = heightMm * 72d / 25.4d;
        for (var index = 0; index < pageCount; index++)
        {
            var pageObject = 3 + index * 3;
            var imageObject = pageObject + 1;
            var contentObject = pageObject + 2;

            var page = paginator.GetPage(index);
            try
            {
                if (page.Visual is null)
                    throw new InvalidOperationException($"Page {index + 1} has no visual content.");

                var jpegBytes = RenderPageAsJpeg(page.Visual, pageSize, dpi);
                var pixelWidth = (int)Math.Ceiling(pageSize.Width * dpi / 96d);
                var pixelHeight = (int)Math.Ceiling(pageSize.Height * dpi / 96d);

                WriteObject(output, offsets, pageObject,
                    $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PdfNumber(pageWidthPoints)} {PdfNumber(pageHeightPoints)}] " +
                    $"/Resources << /XObject << /Im0 {imageObject} 0 R >> >> /Contents {contentObject} 0 R >>");

                WriteImageObject(output, offsets, imageObject, jpegBytes, pixelWidth, pixelHeight);

                var content = Encoding.ASCII.GetBytes(
                    $"q\n{PdfNumber(pageWidthPoints)} 0 0 {PdfNumber(pageHeightPoints)} 0 0 cm\n/Im0 Do\nQ\n");
                WriteStreamObject(output, offsets, contentObject, content);
            }
            finally
            {
                page.Dispose();
            }
        }

        var xrefOffset = output.Position;
        WriteAscii(output, $"xref\n0 {objectCount + 1}\n");
        WriteAscii(output, "0000000000 65535 f \n");
        for (var number = 1; number <= objectCount; number++)
            WriteAscii(output, $"{offsets[number]:D10} 00000 n \n");

        WriteAscii(output,
            $"trailer\n<< /Size {objectCount + 1} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n");
        output.Flush();
    }

    private static byte[] RenderPageAsJpeg(Visual pageVisual, Size pageSize, int dpi)
    {
        var scale = dpi / 96d;
        var pixelWidth = Math.Max(1, (int)Math.Ceiling(pageSize.Width * scale));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(pageSize.Height * scale));

        var composite = new DrawingVisual();
        using (var context = composite.RenderOpen())
        {
            context.DrawRectangle(Brushes.White, null, new Rect(0, 0, pageSize.Width, pageSize.Height));
            context.PushTransform(new ScaleTransform(scale, scale));
            context.DrawRectangle(
                new VisualBrush(pageVisual) { Stretch = Stretch.Fill },
                null,
                new Rect(0, 0, pageSize.Width, pageSize.Height));
            context.Pop();
        }

        var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(composite);

        var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static void WriteImageObject(
        Stream output,
        long[] offsets,
        int objectNumber,
        byte[] imageBytes,
        int pixelWidth,
        int pixelHeight)
    {
        var header =
            $"<< /Type /XObject /Subtype /Image /Width {pixelWidth} /Height {pixelHeight} " +
            $"/ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {imageBytes.Length} >>";
        WriteStreamObject(output, offsets, objectNumber, imageBytes, header);
    }

    private static void WriteStreamObject(
        Stream output,
        long[] offsets,
        int objectNumber,
        byte[] streamBytes,
        string? dictionary = null)
    {
        offsets[objectNumber] = output.Position;
        WriteAscii(output, $"{objectNumber} 0 obj\n");
        if (dictionary is null)
            WriteAscii(output, $"<< /Length {streamBytes.Length} >>\nstream\n");
        else
            WriteAscii(output, $"{dictionary}\nstream\n");
        output.Write(streamBytes);
        WriteAscii(output, "\nendstream\nendobj\n");
    }

    private static void WriteObject(Stream output, long[] offsets, int objectNumber, string value)
    {
        offsets[objectNumber] = output.Position;
        WriteAscii(output, $"{objectNumber} 0 obj\n{value}\nendobj\n");
    }

    private static string PdfNumber(double value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);

    private static void WriteAscii(Stream output, string text)
    {
        var bytes = Encoding.ASCII.GetBytes(text);
        output.Write(bytes);
    }
}
