using QaemExam.Domain.Models;
namespace QaemExam.Application.Samples;
public static class SampleExamFactory
{
    public static ExamDocument CreateGeographySample()
    {
        var exam = new ExamDocument {
            Title = "آزمون پایانی جغرافیای عمومی و استان‌شناسی خوزستان",
            TotalMarks = 20,
            Letterhead = new LetterheadSettings {
                SchoolName = "هنرستان بزرگسالان غیر دولتی ساعی",
                ProvinceOffice = "اداره کل آموزش و پرورش استان خوزستان",
                DistrictOffice = "اداره آموزش و پرورش ناحیه ۱ اهواز",
                ExamTitle = "آزمون پایانی جغرافیا",
                GradeAndTerm = "پایه دهم - نیمسال اول",
                Duration = "۶۰ دقیقه",
                ExamDate = "......./......./۱۴۰۵"
            }
        };
        exam.Sections.Add(new QuestionSection { Title = "بخش اول: سؤالات چهارگزینه‌ای", Questions = [
            new() { Number=1, Kind=QuestionKind.MultipleChoice, Prompt="کدام گزینه از عوامل طبیعی مؤثر بر پراکندگی جمعیت است؟", Marks=2, Options=["آب و هوا","زبان","نوع حکومت","صنعت"] },
            new() { Number=2, Kind=QuestionKind.MultipleChoice, Prompt="رودخانه کارون از کدام شهر عبور می‌کند؟", Marks=2 }
        ]});
        exam.Sections.Add(new QuestionSection { Title = "بخش دوم: پاسخ کوتاه", Questions = [
            new() { Number=3, Kind=QuestionKind.ShortAnswer, Prompt="دو عامل مؤثر بر شکل‌گیری سکونتگاه‌ها را نام ببرید.", Marks=4 },
            new() { Number=4, Kind=QuestionKind.Essay, Prompt="اهمیت موقعیت جغرافیایی استان خوزستان را توضیح دهید.", Marks=12 }
        ]});
        exam.AnswerKey.AddRange([
            new() { QuestionNumber=1, Answer="گزینه الف: آب و هوا", Marks=2 },
            new() { QuestionNumber=2, Answer="اهواز", Marks=2 },
            new() { QuestionNumber=3, Answer="آب، خاک حاصلخیز، امنیت و راه‌های ارتباطی (دو مورد)", Marks=4 },
            new() { QuestionNumber=4, Answer="پاسخ تشریحی بر اساس معیارهای تصحیح دبیر", Marks=12 }
        ]);
        return exam;
    }
}
