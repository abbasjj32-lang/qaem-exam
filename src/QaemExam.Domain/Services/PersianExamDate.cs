using System.Globalization;
using QaemExam.Domain.Models;

namespace QaemExam.Domain.Services;

public static class PersianExamDate
{
    private static readonly PersianCalendar Calendar = new();
    private static readonly string[] WeekdayNames =
    [
        "یکشنبه", "دوشنبه", "سه‌شنبه", "چهارشنبه", "پنجشنبه", "جمعه", "شنبه"
    ];

    public static int CurrentYear => Calendar.GetYear(DateTime.Today);

    public static int DaysInMonth(int year, int month)
    {
        if (year < 1 || year > 9378 || month < 1 || month > 12)
            return 31;

        return Calendar.GetDaysInMonth(year, month);
    }

    public static string Format(LetterheadSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var hasStructuredDate =
            settings.ExamYear.HasValue ||
            settings.ExamMonth.HasValue ||
            settings.ExamDay.HasValue ||
            settings.ExamHour.HasValue ||
            settings.ExamMinute.HasValue;

        if (!hasStructuredDate && !string.IsNullOrWhiteSpace(settings.ExamDate))
            return settings.ExamDate.Trim();

        var year = settings.ExamYear?.ToString("0000", CultureInfo.InvariantCulture) ?? "....";
        var month = settings.ExamMonth?.ToString("00", CultureInfo.InvariantCulture) ?? "....";
        var day = settings.ExamDay?.ToString("00", CultureInfo.InvariantCulture) ?? "....";
        var date = $"{year}/{month}/{day}";

        if (settings.ShowWeekday && settings.ExamYear is int y &&
            settings.ExamMonth is int m && settings.ExamDay is int d)
        {
            try
            {
                var value = Calendar.ToDateTime(y, m, d, 0, 0, 0, 0);
                date = $"{WeekdayNames[(int)value.DayOfWeek]}، {date}";
            }
            catch (ArgumentOutOfRangeException)
            {
                // Incomplete or invalid Jalali dates remain visible as entered.
            }
        }

        if (settings.ExamHour.HasValue || settings.ExamMinute.HasValue)
        {
            var hour = settings.ExamHour?.ToString("00", CultureInfo.InvariantCulture) ?? "..";
            var minute = settings.ExamMinute?.ToString("00", CultureInfo.InvariantCulture) ?? "..";
            date += $" - ساعت {hour}:{minute}";
        }

        return PersianDigits.ToPersian(date);
    }
}
