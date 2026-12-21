using QaemExam.Domain.Services;
using Xunit;
namespace QaemExam.Domain.Tests;
public class PersianDigitsTests
{
    [Fact] public void ConvertsLatinAndArabicDigits() => Assert.Equal("۱۲۳۴۵۶",PersianDigits.ToPersian("123٤٥٦"));
    [Fact] public void ParsesPersianMark() { Assert.True(PersianDigits.TryParseMark("۱۲/۵",out var mark)); Assert.Equal(12.5m,mark); }
}
