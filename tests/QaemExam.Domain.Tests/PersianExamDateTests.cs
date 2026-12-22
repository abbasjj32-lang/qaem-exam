using QaemExam.Domain.Models;
using QaemExam.Domain.Services;
using Xunit;

namespace QaemExam.Domain.Tests;

public sealed class PersianExamDateTests
{
    [Fact]
    public void Format_PartialDate_RendersUnknownPartsAsDots()
    {
        var date = PersianExamDate.Format(new LetterheadSettings
        {
            ExamYear = 1405,
            ExamMonth = 8
        });

        Assert.Contains("۱۴۰۵/۰۸/....", date);
    }

    [Fact]
    public void Format_LegacyDate_PreservesExistingText()
    {
        var date = PersianExamDate.Format(new LetterheadSettings
        {
            ExamDate = "تاریخ اعلام خواهد شد"
        });

        Assert.Equal("تاریخ اعلام خواهد شد", date);
    }

    [Fact]
    public void DaysInMonth_ReturnsValidJalaliDayCount()
    {
        Assert.Equal(31, PersianExamDate.DaysInMonth(1405, 1));
        Assert.Equal(30, PersianExamDate.DaysInMonth(1405, 7));
        Assert.InRange(PersianExamDate.DaysInMonth(1405, 12), 29, 30);
    }
}
