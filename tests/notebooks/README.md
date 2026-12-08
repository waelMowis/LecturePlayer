# سيناريوهات الدفاتر

100 سيناريو على قارئ «مسار» الحقيقي (`src/LecturePlayer/Reader`) في Chrome عبر Playwright:
50 استخدامًا عاديًا (الكتابة بالقلم، الكتابة بلوحة المفاتيح، تحديد جملة ونقلها، الصور والشرح عليها، تحويل الخط إلى نص، الصفحات والمقاطع، التصدير)
و50 خطأً متعمدًا من المستخدم (ملفات غير صالحة، حذف ثم تراجع، لصق فارغ أو ضخم، أوامر في وقت غير مناسب…).

بدل WebView2 يوجد جسر وهمي في `harness.mjs`: الرسائل للبرنامج تُسجَّل، وطلب الحفظ يرجع رابطًا محليًا، و«حوّل إلى نص» يرد بنص جاهز (الاتصال الحقيقي بالذكاء الاصطناعي في «مسار» نفسه، ويفحصه `MainForm.NotebookChecks.cs`).

```
cd tests/notebooks
PLAYWRIGHT_SKIP_BROWSER_DOWNLOAD=1 npm install --no-save playwright
node scenarios.mjs            # الكل
node scenarios.mjs خ10        # سيناريو واحد (بالرقم أو جزء من الاسم)
```

يحتاج Chrome (`/usr/bin/google-chrome`) أو `CHROME_PATH`. ويعمل في GitHub Actions (build.yml ← notebooks).
