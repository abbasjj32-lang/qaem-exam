using System.Windows;
using QaemExam.Application.Samples;
using QaemExam.Rendering;
namespace QaemExam.Desktop;
public partial class MainWindow : Window
{
    private readonly ExamDocumentBuilder builder = new();
    private readonly QaemExam.Domain.Models.ExamDocument sample = SampleExamFactory.CreateGeographySample();
    public MainWindow() { InitializeComponent(); PreviewReader.Document = builder.BuildExamDocument(sample); }
    private void ShowExam_Click(object sender, RoutedEventArgs e) { PreviewReader.Document = builder.BuildExamDocument(sample); StatusText.Text = "پیش‌نمایش برگه آزمون"; }
    private void ShowAnswerKey_Click(object sender, RoutedEventArgs e) { PreviewReader.Document = builder.BuildAnswerKeyDocument(sample); StatusText.Text = "پیش‌نمایش پاسخ‌نامه"; }
}
