using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using QaemExam.Domain.Models;

namespace QaemExam.Desktop;

/// <summary>
/// A guided, card-based first step for creating a question.
/// It keeps type selection explicit instead of relying on a small hidden toolbar selector.
/// </summary>
public sealed class QuestionTypePickerWindow : Window
{
    public QuestionKind? SelectedKind { get; private set; }

    public QuestionTypePickerWindow()
    {
        Title = "نوع سؤال جدید";
        Width = 760;
        Height = 560;
        MinWidth = 680;
        MinHeight = 500;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FlowDirection = FlowDirection.RightToLeft;
        Background = new SolidColorBrush(Color.FromRgb(243, 247, 251));
        FontFamily = new FontFamily("Tahoma");
        ShowInTaskbar = false;

        var root = new Grid { Margin = new Thickness(22) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var heading = new TextBlock
        {
            Text = "چه نوع سؤالی می‌خواهید بسازید؟",
            FontSize = 23,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(27, 55, 82)),
            Margin = new Thickness(2, 0, 2, 6)
        };
        root.Children.Add(heading);

        var description = new TextBlock
        {
            Text = "نوع سؤال را انتخاب کنید؛ قائم ابزارها و فرم مناسب همان نوع را برایتان آماده می‌کند. متن، گزینه‌ها و کلید پاسخ بعداً قابل تغییر هستند.",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(91, 109, 128)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 0, 2, 14)
        };
        Grid.SetRow(description, 1);
        root.Children.Add(description);

        var choices = new[]
        {
            (QuestionKind.Essay, "✎", "تشریحی", "برای پاسخ‌های توضیحی، اثبات و حل مسئله؛ فضای پاسخ قابل تنظیم."),
            (QuestionKind.ShortAnswer, "≡", "پاسخ کوتاه", "برای جواب یک‌خطی یا چندخطی با کادر پاسخ آماده."),
            (QuestionKind.MultipleChoice, "◉", "چندگزینه‌ای", "هر سؤال چند زیرسؤال؛ برای هر زیرسؤال ۲ تا ۴ گزینه و کلید جداگانه."),
            (QuestionKind.TrueFalse, "☑", "درست / نادرست", "هر عبارت یک زیرسؤال مستقل با دو انتخاب درست و نادرست."),
            (QuestionKind.Matching, "↔", "وصل‌کردنی", "دو ستون قابل ویرایش؛ دانش‌آموز می‌تواند خط بکشد یا حرف جفت را بنویسد."),
            (QuestionKind.FillInTheBlank, "___", "جای خالی", "تعداد جای خالی‌ها را تعیین کنید و خط پاسخ درج کنید."),
            (QuestionKind.FourImageChoice, "▧", "چهارگزینه‌ای تصویری", "چهار تصویر مستقل با امکان درج و جایگزینی هر تصویر."),
            (QuestionKind.Mixed, "▦", "ترکیبی", "برای برگه‌هایی که چند قالب سؤال را در یک سؤال ترکیب می‌کنند.")
        };

        var cards = new UniformGrid { Columns = 2, Rows = 4, Margin = new Thickness(0, 0, 0, 8) };
        foreach (var choice in choices)
        {
            var button = new Button
            {
                Margin = new Thickness(5),
                Padding = new Thickness(14),
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(213, 225, 237)),
                BorderThickness = new Thickness(1),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                ToolTip = choice.Item4
            };
            var content = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.RightToLeft };
            var glyph = new Border
            {
                Width = 42,
                Height = 42,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromRgb(231, 240, 249)),
                Child = new TextBlock
                {
                    Text = choice.Item2,
                    FontSize = 23,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(15, 76, 129)),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                }
            };
            content.Children.Add(glyph);
            var textStack = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            textStack.Children.Add(new TextBlock
            {
                Text = choice.Item3,
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(29, 55, 79))
            });
            textStack.Children.Add(new TextBlock
            {
                Text = choice.Item4,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                Margin = new Thickness(0, 4, 0, 0)
            });
            content.Children.Add(textStack);
            button.Content = content;
            button.Click += (_, _) =>
            {
                SelectedKind = choice.Item1;
                DialogResult = true;
            };
            cards.Children.Add(button);
        }
        Grid.SetRow(cards, 2);
        root.Children.Add(cards);

        var footer = new DockPanel { LastChildFill = true, Margin = new Thickness(4, 10, 4, 0) };
        var cancel = new Button
        {
            Content = "انصراف",
            Padding = new Thickness(18, 8, 18, 8),
            MinWidth = 90,
            HorizontalAlignment = HorizontalAlignment.Left,
            IsCancel = true,
            Background = Brushes.White
        };
        DockPanel.SetDock(cancel, Dock.Right);
        footer.Children.Add(cancel);
        footer.Children.Add(new TextBlock
        {
            Text = "پس از انتخاب، می‌توانید هر زیرسؤال و ابزار آن را جداگانه ویرایش کنید.",
            Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0),
            FontSize = 11
        });
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);

        Content = root;
    }
}
