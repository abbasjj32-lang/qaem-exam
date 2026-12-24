# راهنمای تحویل توسعه هوش مصنوعی — QaemExam

این فایل مرجع ادامه کار برای هر عامل هوش مصنوعی یا برنامه‌نویس بعدی است. هدف جلوگیری از شروع مجدد، حذف تغییرات قبلی، دوباره‌کاری و ادعای تکمیل بدون تست است.

## Snapshot فعال توسعه — ۲۴ دسامبر ۲۰۲۶

- Repository: `abbasjj32-lang/qaem-exam`
- Branch: `feature/professional-exam-authoring-suite`
- PR: [#11](https://github.com/abbasjj32-lang/qaem-exam/pull/11)؛ باز و Draft؛ base = `feature/activation-license-and-bottom-editor-dock`؛ `main` تغییر نکرده است.
- Current tested head: `81850afa3f3b75bcd87c94e20bca5bb35e4fda37`.
- Latest successful CI: [run 51488581703]( https://github.com/abbasjj32-lang/qaem-exam/actions/runs/51488581703 ) — ۳۲/۳۲ unit tests، WPF build، publish win-x64، WPF/DOCX/PDF smoke tests و Inno Setup compile همگی موفق.
- Installer artifact: [QaemExam-Setup]( https://github.com/abbasjj32-lang/qaem-exam/actions/runs/51488581703/artifacts/17727214661 )، ۴۶٬۷۴۲٬۲۴۳ بایت؛ SHA-256 آرشیو ZIP: `49f87c3c73fa556ee348779dadd48f32b4c1efcdb37ae1aa365d3d3147f7ddca`؛ انقضا: 2027-01-23.
- Activation/install step در CI به دلیل نبودن Secret `QAEM_TEST_SERIAL` Skip شده؛ مرحلهٔ ساخت Setup موفق است اما نصب/فعال‌سازی واقعی هنوز اثبات نشده است.
- Version candidate: `0.3.0-beta.2`. No public release has been created; installer is unsigned (no Authenticode certificate configured).

### Latest product work
- Ministry crest is now in a framed top-row center cell of a two-row, three-column letterhead; student, school and exam details share the second row.
- The Q.s brand icon is embedded as the application icon and explicitly referenced for Start Menu, desktop shortcut, Setup and uninstaller. Desktop shortcut task is selected by default for a fresh install.
- Paper themes now vary header fill/text, section fill/text, letterhead fill, question row fill/alternate fill, border color/style and crest size.
- New-question workflow asks for a type through a card-based picker. MCQ supports unlimited subquestions (الف/ب/پ...) and 2–4 options each with independent single/multiple answer keys; true/false has independent statements; matching has two editable columns with line or pair-number response modes. Structured content is rendered in live paper preview, DOCX and PDF.
- Main commands are grouped under file/edit/question/insert/page-layout/view/help menus with icon glyphs and tooltips.

## مرجع مخزن و شاخه

- Repository: `abbasjj32-lang/qaem-exam`
- شاخه توسعه جاری: `feature/professional-exam-authoring-suite`
- آخرین commit کد که CI کامل آن موفق شده: `81850afa3f3b75bcd87c94e20bca5bb35e4fda37`. پیش از هر تغییر، head واقعی شاخه را دوباره از GitHub بخوان.
- شاخه مبنا: `feature/activation-license-and-bottom-editor-dock`
- آخرین CI موفق: [Windows build, test and smoke check]( https://github.com/abbasjj32-lang/qaem-exam/actions/runs/51488581703 )

## وضعیت تست آخرین commit کد

آخرین CI کامل موفق روی head فعلی: [run 51488581703]( https://github.com/abbasjj32-lang/qaem-exam/actions/runs/51488581703 ).



اجرای CI ویندوز برای آخرین commit با موفقیت پایان یافت:

- ۳۲ تست واحد موفق (۰ شکست، ۰ ردشده)
- Restore و Build برنامه WPF در Windows
- انتشار self-contained برای win-x64
- Smoke test راه‌اندازی WPF، راست‌به‌چپ و نشان سربرگ
- Smoke test تولید DOCX قابل ویرایش و جاسازی تصاویر
- Smoke test تولید PDF
- ساخت نصب‌کننده Inno Setup با آیکون Q.s
- مرحله نصب/فعال‌سازی واقعی به‌دلیل نبود Secret `QAEM_TEST_SERIAL` Skip شده است؛ موفقیت build، جایگزین این آزمون نیست.

این نتایج فقط وضعیت commit فوق را ثابت می‌کنند؛ تغییر بعدی باید CI جدید داشته باشد.

## قابلیت‌های موجود در شاخه

- برنامه دسکتاپ بومی C# / WPF روی .NET 10، آفلاین‌محور و RTL
- مدل سند آزمون و تنظیمات صفحه A4
- ویرایش متن غنی WPF و پیش‌نمایش
- سؤال‌های چندنوعی، گزینه‌های تصویری، تصاویر و محتوای ساختاریافته
- ذخیره خودکار و کتابخانه داخلی آزمون
- خروجی Word و PDF
- کلید پاسخ با حذف ردیف‌های بدون پاسخ
- محاسبه جمع واقعی بارم سؤال‌ها در پیش‌نمایش و DOCX
- اعتبارسنجی بارم در گام‌های ۰٫۲۵ و غیرمنفی
- شناسه پایدار سؤال و شماره‌گذاری پیوسته با نگهداری ارتباط پاسخ‌ها
- Undo/Redo در حافظه با Ctrl+Z و Ctrl+Y
- تاریخچه پایدار نسخه‌ها در LocalAppData با SHA-256، حذف نسخه‌های تکراری، نگهداری پیش‌فرض ۵۰ نسخه و بازیابی غیرمخرب
- خواندن فقط‌خواندنی بانک سؤال `.qbank`، جست‌وجو و افزودن تکی/گروهی
- تبدیل بخشی از محتوای غنی QBank به FlowDocument و عناصر بومی DOCX

## تصمیم‌های قطعی محصول

- خروجی قابل تحویل آزمون فقط Word (`.docx`) و PDF است.
- `.qexam` فقط قالب داخلی ذخیره‌سازی و بازیابی برنامه است؛ در UI به‌عنوان فرمت خروجی کاربر ارائه نشود.
- ورودی اختصاصی بانک سؤال `.qbank` با شناسه `qaim.qbank` و نسخه ۱ است.
- بانک سؤال در آزمون‌ساز فقط‌خواندنی است و سؤال واردشده نسخه مستقل می‌شود.
- فایل بانک سؤال بارم ندارد؛ سؤال واردشده با بارم صفر می‌آید.
- هیچ جدول آزمون نباید بین دو صفحه شکسته شود. در صورت کمبود فضا، ابتدا کاهش کنترل‌شده فونت/فاصله و در صورت نیاز انتقال کامل سؤال و جدول انجام شود.
- تصویر و محتوای سؤال باید داخل همان سلول بماند؛ فضای سلول با تصمیم دستی طراح قابل افزایش است.
- تنظیمات اولیه فاصله و ظاهر باید مرتب و حرفه‌ای باشد.
- سبک آزمون بر قالب‌بندی تصادفی محتوای paste شده اولویت دارد.
- هیچ قابلیت ناتمام نباید در رابط به‌صورت کامل/فعال معرفی شود.

## کارهای بعدی با اولویت

1. ساخت و اعتبارسنجی دو JSON Schema رسمی برای `.qbank` و افزودن نمونه‌های مرجع معتبر/نامعتبر.
2. تست QBank بزرگ، فایل خراب، دارایی مفقود، SVG و payloadهای مرزی.
3. تکمیل ویرایشگر جدول داخل سلول سؤال: ساخت، افزودن/حذف ردیف و ستون، ادغام/تقسیم، تنظیم مستقل مرزها، پس‌زمینه و تغییر اندازه.
4. تکمیل جابه‌جایی آزاد تصویر داخل همان سلول، دستگیره‌های resize، حفظ نسبت تصویر و کنترل هم‌پوشانی.
5. تکمیل رندر فرمول ریاضی واقعی در پیش‌نمایش، DOCX و PDF.
6. صفحه‌بندی دقیق: نگه‌داشتن جدول کامل در یک صفحه، انتقال کامل سؤال/جدول و بررسی محدوده چاپ.
7. بررسی نهایی آزمون با گزارش خطا و انتقال مستقیم به محل مشکل.
8. پیش‌نمایش همه صفحات A4 با بازگشت از عنصر به ویرایشگر.
9. غلط‌یاب فارسی/عربی/انگلیسی و جست‌وجو/جایگزینی سراسری.
10. بهبود PDF متنی/قابل جست‌وجو و تطبیق دقیق DOCX با پیش‌نمایش.
11. تست دستی روی دستگاه واقعی و چند چاپگر/نمایشگر.
12. تکمیل امنیت فعال‌سازی تجاری، کلیدهای یکتا و امضای مجوز.

## قواعد کار برای عامل بعدی

- قبل از تغییر، شاخه و آخرین commit را بخوان و با وضعیت واقعی GitHub تطبیق بده.
- هیچ‌وقت از `main` یا شاخه قدیمی به‌صورت حدسی شروع نکن؛ از شاخه جاری و commit واقعی ادامه بده.
- قبل از جایگزینی فایل، محتوای فعلی و SHA آن را دریافت کن.
- تغییرات را کوچک، قابل بازبینی و دارای تست انجام بده.
- تغییرات نامرتبط یا فایل‌های تولیدی را وارد commit نکن.
- برای هر قابلیت، تست مثبت، تست منفی و در صورت امکان smoke test UI اضافه کن.
- پس از هر تغییر کد، Windows CI را اجرا و نتیجه واقعی آن را بررسی کن.
- اگر CI شکست خورد، علت را از log استخراج و اصلاح کن؛ شکست را به‌عنوان موفقیت گزارش نکن.
- پس از هر نوبت، همین فایل را با branch، commit، تغییرات، تست‌ها، خطاها و گام بعدی به‌روزرسانی کن.
- مالک در ۲۲ دسامبر ۲۰۲۶ صراحتاً ادامه توسعه، ادغام این تحویل در main و انتشار یک پیش‌انتشار بتا در Releases را مجاز کرده است. این مجوز فقط برای همین تحویل است و نباید به نسخه‌های بعدی یا تغییرات محصول دیگر تعمیم داده شود.
- هیچ سریال، رمز، کلید خصوصی یا secret را در source، workflow، README یا گزارش commit قرار نده.

## امنیت مخزن و CI

- Workflow باید سریال تست را فقط از GitHub Secret با نام `QAEM_TEST_SERIAL` بخواند.
- اگر Secret تنظیم نشده باشد، آزمون نصب/فعال‌سازی باید با warning صریح skip شود؛ skip موفقیت تست نیست.
- تاریخچه Git شامل سریال اولیه آزمایش بوده است؛ آن را افشاشده فرض کن و پیش از توزیع سریال را تعویض کن.
- در زمان بررسی آخرین وضعیت، GitHub API مخزن را public گزارش کرده است. مالک باید پیش از نگهداری اطلاعات محرمانه/توزیع عمومی، visibility را آگاهانه بازبینی و در صورت نیاز Private کند.
- هیچ secret یا سریال واقعی را در پاسخ‌های کاربر یا فایل‌های عمومی بازنشر نکن.

## آخرین تغییرات این تحویل

- جمع نمرات نمایش داده‌شده در پیش‌نمایش و DOCX از مجموع واقعی بارم سؤال‌ها محاسبه می‌شود، نه از سقف نمره آزمون.
- ردیف‌های بدون پاسخ در کلید پاسخ چاپ نمی‌شوند.
- پس از افزودن دستی سؤال، شماره‌گذاری پیوسته بازسازی می‌شود؛ پس از حذف نیز شماره‌ها و ارتباط کلید پاسخ بازسازی می‌شوند.
- شرط smoke test DOCX با عنوان واقعی بخش کلید پاسخ («کلید پاسخ») هماهنگ شد.


## آخرین وضعیت تحویل بتای ویندوز ۰٫۲٫۰ — ۲۲ دسامبر ۲۰۲۶

- مخزن: `abbasjj32-lang/qaem-exam`؛ شاخه تجمیعی: `feature/rich-table-editor`.
- commit دارای Windows CI موفق پیش از تغییرات مستندات جاری: `6a8e9bd4eff7685d2c508a008d1feb8c460c4af9`.
- گزارش CI: [run 51085992936](https://github.com/abbasjj32-lang/qaem-exam/actions/runs/51085992936).
- در این run، ۳۲ تست واحد، restore/build/publish ویندوز، WPF startup/RTL/logo، DOCX، PDF، ساخت Inno Setup و upload artifact موفق بودند.
- اجرای فعال‌سازی به‌دلیل نبود Secret خصوصی QAEM_TEST_SERIAL skip شده است؛ این مرحله موفق تلقی نمی‌شود. workflow و متن release notes اکنون این وضعیت را صریحاً اعلام می‌کنند و برای beta اجازه ساخت می‌دهند.
- خطای DOCX مربوط به Enum.Parse روی BorderValues در نسخه Open XML با استفاده مستقیم از W.BorderValues.Triple اصلاح شد؛ smoke test اکنون عبور کرده و سلول‌های دارای مرزهای مستقل/ادغام‌شده بررسی می‌شوند.
- ابزار جدول اکنون درج، افزودن/حذف ردیف و ستون، ادغام/تفکیک، قالب‌بندی پس‌زمینه، تراز، فاصله داخلی، preset و border مستقل دارد. تغییر ساختاری جدول نامنظم/ادغام‌شده عمداً محدود است.
- خروجی Word، جدول‌های قالب‌بندی‌شده را به ساختار native منتقل می‌کند؛ MathML/LaTeX native و SVG vector هنوز کامل نیستند. PDF فعلی تصویرمحور است.
- artifact آخرین CI با نام `QaemExam-Setup` و شناسه `17557368659` در run فوق بارگذاری شده است؛ retention محدود CI جایگزین Release asset دائمی نیست.

## نتیجه تحویل و استقرار بتای ۰٫۲٫۰ — انجام‌شده در ۲۲ دسامبر ۲۰۲۶

- PR شماره ۶ با موفقیت به `main` ادغام شد؛ commit تجمیعی `ba6bda131ea929df580480a848b1b093ba4d323a` است.
- شاخه `release/0.2.0-beta.1` ساخته شد و GitHub Release پیش‌انتشار `v0.2.0-beta.1` همراه نصب‌کننده Windows x64 منتشر شد: https://github.com/abbasjj32-lang/qaem-exam/releases/tag/v0.2.0-beta.1
- نصب‌کننده مستقیم: https://github.com/abbasjj32-lang/qaem-exam/releases/download/v0.2.0-beta.1/QaemExam-Setup.exe
- اندازه asset برابر 46,902,577 بایت و SHA-256 برابر `0fb892fed08237bfd5374e04a4d475ac99ef6dd2f952e5336303ed74717e4c3e` است.
- CI روی main موفق: https://github.com/abbasjj32-lang/qaem-exam/actions/runs/51087964581
- CI انتشار و بارگذاری Release موفق: https://github.com/abbasjj32-lang/qaem-exam/actions/runs/51088131028
- ۳۲ تست واحد موفق و smoke testهای WPF startup/RTL/logo، DOCX، PDF، Inno Setup و artifact upload موفق شدند.
- Secret خصوصی `QAEM_TEST_SERIAL` تنظیم نشده بود؛ آزمون نصب/فعال‌سازی skip شده و در release notes به‌صورت `NOT RUN` ثبت شده است. این یک نتیجه موفق محسوب نمی‌شود.
- این نسخه فقط بتای پیش‌انتشار است؛ انتشار پایدار تجاری نیازمند کلیدهای مجوز امضاشده و یکتا، آزمون فعال‌سازی واقعی، تکمیل فرمول native/SVG/PDF متن‌محور و تست دستی دستگاه/چاپگر است.

## آخرین تحویل بازطراحی فارسی و ویرایش برگه — ۲۳ دسامبر ۲۰۲۶

- Repository: `abbasjj32-lang/qaem-exam`
- Branch: `feature/word-like-paper-editor-fa-rtl`
- آخرین commit کد با CI کامل موفق: `aa546136027b761669e8142c48c579b3b484d2a1`
- Windows CI: https://github.com/abbasjj32-lang/qaem-exam/actions/runs/51374303681
- PR پایه بازطراحی قبلی: https://github.com/abbasjj32-lang/qaem-exam/pull/8

### تغییرات این تحویل

- محیط کار اصلی حول برگه ساخته شده است. هر سؤال RichTextBox مستقل خودش را در ردیف همان برگه دارد؛ کاربر متن را در سایدبار وارد نمی‌کند.
- بارم، پاسخ، گزینه‌های تصویری و عنوان بخش روی همان برگه/کارت سؤال قابل تغییرند. ستون بارم در ویرایشگر عمودی وسط‌چین شده است.
- فیلدهای سربرگ از پنل جانبی به سه ستون قابل ویرایش دانش‌آموز، اداره/مدرسه و اطلاعات آزمون در بالای برگه منتقل شده‌اند. لوگوی وزارت فقط در ستون مرکزی است.
- منوی ابزار خلوت‌تر شده و ابزارهای پیشرفته تصویر/جدول در Expander گروه‌بندی شده‌اند. فرمان‌های نمایش آزمون و پاسخ‌نامه در پنل پیش‌نمایش چاپ قرار دارند.
- ورودی‌ها و تب‌ها از استایل‌های فارسی RTL استفاده می‌کنند؛ پیام‌های داخل برنامه RTL شده و منوی راست‌کلیک فارسی به کنترل‌های ثابت و پویای متن متصل می‌شود.
- Q.s نشان برنامه است؛ `logo.png` / نشان آموزش‌وپرورش فقط در سربرگ آزمون استفاده می‌شود. ICO برنامه، آیکون exe و Setup/shortcut/uninstaller به Q.s متصل‌اند. زبان نصب‌کننده عمداً تغییر نکرده است.
- یک تست smoke برای مهاجرت متن اصلی/زیرسؤال/گزینه به محتوای غنی، تایپ درجا، تغییر بارم/پاسخ، round-trip بسته XAML و جلوگیری از تکرار متن در خروجی اضافه شده است.

### نتیجه CI

- ۳۲ تست واحد: موفق
- Restore / Build WPF / Publish self-contained win-x64: موفق
- Smoke test WPF startup و RTL و حضور نشان وزارت در سلول مرکزی سربرگ: موفق
- Smoke test ویرایش درون‌برگه و نگهداری متن غنی: موفق
- DOCX و PDF: موفق
- ساخت Inno Setup و upload artifact: موفق
- آزمون machine-bound activation: **اجرا نشد**؛ Secret `QAEM_TEST_SERIAL` تنظیم نشده و workflow با هشدار آن را skip کرده است.

### موارد بعدی — هنوز تکمیل نشده

1. Equation Editor ساختاریافته با خروجی MathML/OMML بومی و قابل ویرایش در Word.
2. ابزار ترسیم برداری و دستگیره‌های ویرایش شکل/هندسه/نمودار، با حفظ ساختار و خروجی مناسب DOCX/PDF.
3. یکپارچه‌سازی کامل ادیتور و صفحه‌بندی چندصفحه‌ای؛ زبانه ویرایش برگه در حال حاضر ویرایش را روی کارت‌های سؤال فراهم می‌کند، اما زبانه پیش‌نمایش چاپ یک نمایش مستقل و فقط‌خواندنی است.
4. PDF متن‌محور و قابل جست‌وجو و بررسی همسانی دقیق PDF/DOCX با صفحه‌بندی.
5. آزمون دستی روی Windows واقعی مالک، DPIهای مختلف و چاپگر واقعی.
6. فعال‌سازی واقعی CI پس از تنظیم Secret خصوصی؛ skip موفقیت آزمون نیست.

از حذف قابلیت‌های فعلی یا ادغام مستقیم این شاخه در `main` خودداری کن. تغییرات بعدی را با تست و PR قابل بازبینی ادامه بده.


## تحویل بازطراحی حرفه‌ای — ۲۴ دسامبر ۲۰۲۶

Repository: `abbasjj32-lang/qaem-exam`  
Branch: `feature/professional-exam-authoring-suite`  
Base branch: `feature/activation-license-and-bottom-editor-dock`  
Candidate version: `0.3.0-beta.2`

### معماری/ظاهر
- لوگوی ریشه `logo.png` برای نرم‌افزار و ICO یکپارچه Windows/Setup/Uninstaller استفاده می‌شود؛ نشان وزارت فقط برای سربرگ سند است.
- سربرگ در WPF/PDF و Word دارای ردیف بالایی مستقل برای نشان مرکزی و ردیف پایینی برای مشخصات طرفین و مدرسه است.
- Appearance در مدل ExamDocument ذخیره می‌شود و palette، border color/style/width، Ministry logo size، hidden columns و compact question rows را در بر می‌گیرد.
- ویرایشگر پایین دارای شش گروه است؛ منوها، میانبرها و کتابخانه سؤال مستقل نیز اضافه شده‌اند.
- سؤال‌های چندگزینه‌ای امکان چند پاسخ، انتخاب کلید صحیح، تعداد گزینه ۲ تا ۸ و خروجی علامت‌زدنی دارند. درست/نادرست پاسخ ساختاریافته دارد؛ وصل‌کردنی، جای خالی و پاسخ کوتاه/تشریحی دستیار خودشان را دارند.
- کتابخانه محلی JSON و بسته قابل انتقال `.qslibrary` دارد. ورودی portable ناشناس به XAML/WPF package خام اعتماد نمی‌شود؛ محتوای ساختاریافته QBank با Renderer محدودشده بازسازی می‌شود، و در غیر این صورت rich package حذف و prompt/parts/options حفظ می‌شود.

### CI و خروجی
- آخرین CI سبز برای نامزد `0.3.0-beta.2`: https://github.com/abbasjj32-lang/qaem-exam/actions/runs/51480100508
- Artifact نصب‌کننده در Actions: https://github.com/abbasjj32-lang/qaem-exam/actions/runs/51480100508/artifacts/17725230762
- آن اجرا: ۳۲ تست واحد، WPF build/publish/startup، RTL، DOCX، PDF، Inno Setup و Artifact upload موفق.
- آزمون activation واقعی به‌دلیل نبود Secret خصوصی `QAEM_TEST_SERIAL` اجرا نشده است؛ موفقیت compile/CI به‌معنای آزمون نصب، machine binding، copied-path rejection یا uninstall واقعی نیست.
- Artifact در Actions موقتی است و امضای دیجیتال ندارد؛ برای release تجاری باید با گواهی Authenticode امضا و نصب/حذف روی Windows واقعی بررسی شود.

### موارد باقی‌مانده
1. Equation editor ساختاریافته با OMML native و قابل ویرایش.
2. canvas چندصفحه‌ای واحد، موقعیت‌دهی آزاد عناصر با snap/grid/align guides.
3. Vector editor برای شکل‌ها/نمودارها.
4. PDF متن‌محور و searchable با کنترل همسانی صفحه‌بندی.
5. فعال‌سازی واقعی CI با Secret تست و آزمون دستی روی سیستم Windows و چاپگر واقعی.
6. Authenticode signing و بازبینی تعارض/به‌روزرسانی با نسخه‌های قدیمی پیش از توزیع تجاری.

تغییرات در PR Draft باقی می‌ماند. نسخه‌های قدیمی Releases از طریق ابزار متصل این مرحله حذف نشده‌اند؛ از ساخت نسخه جدید نمی‌توان نتیجه گرفت assetهای قدیمی پاک شده‌اند.
