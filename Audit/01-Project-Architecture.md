# 01 — الخريطة المعمارية لمشروع «مسار»

- **خط الأساس:** الفرع `master`، الإيداع `a457546` (الإصدار المنشور 4.3.107). آخر بناء CI على هذا الإيداع: ناجح (تشغيل `46315053385`، 13 دقيقة 28 ثانية، يشمل البناء وفحص التشغيل الآلي).
- **طريقة العمل:** كل رقم في هذا التقرير مستخرج بأمر من الكود نفسه (عدّ ملفات، `grep`، قراءة مباشرة)، ومعه الملف والسطر. ما لم أستطع التحقق منه مكتوب في القسم الأخير.
- **المرشّحات:** القسم 9 يسرد ملاحظات ظهرت أثناء الاكتشاف. هي **مرشّحات للفحص** في مراحلها، وليست أخطاء مثبتة بعد.

## 1. حجم المشروع

| البند | القيمة |
|---|---|
| ملف الحل | `LecturePlayer.sln` — مشروع واحد: `src/LecturePlayer/LecturePlayer.csproj` |
| الإطار | `net10.0-windows10.0.19041.0`، WinForms، `PerMonitorV2`، `win-x64` |
| ملفات C# | 187 ملفًا، 54,878 سطرًا |
| التوزيع | الجذر 91 ملفًا (32,054 سطرًا) · `Data` 49 ملفًا (12,019) · `UI` 47 ملفًا (10,805) |
| تعريفات الأنواع | 317 class · 111 record · 4 struct · 19 enum (335 اسمًا فريدًا) |
| الدوال (تقريب بتعبير نمطي) | نحو 2,466 |
| `MainForm` | صنف واحد `partial` موزّع على 87 ملفًا، 30,595 سطرًا (منها 26 ملف `*Checks.cs` = 5,503 أسطر فحص) |
| حقول `MainForm` الخاصة | 343 حقلًا، منها 46 علمًا منطقيًا `bool` |
| واجهة القارئ (JavaScript) | 44 ملف js؛ كود «مسار» نفسه في `Reader/*.js` نحو 0.6 ميجابايت (أكبرها `ink.js` 77KB، `sci.js` 53KB، `reader.js` 49KB، `board.js` 41KB) |
| دليل الاستخدام | `Help/Guide.html` — 233KB، 133 عنوانًا |
| مشروع اختبارات مستقل | **لا يوجد.** الاختبارات كلها داخل الملف التنفيذي نفسه (`--smoke-test`) |

## 2. البنية والمسؤوليات

المشروع ثلاث طبقات فعلية، بلا مشاريع منفصلة ولا حقن اعتماديات:

- **`Data/` (49 ملفًا):** النماذج (`Models.cs` 1,013 سطرًا: `VideoItem`, `LectureGroup`, `Course`, `Topic`, `Place`, `CourseLibrary`, `WorkTab`, `StudySession`, `ClassGroup`, `ReceivedLesson`, `AppSettings`…)، التخزين (`Storage.cs`)، الدمج بين الأجهزة (`LibrarySync.cs`)، المتابعة (`FolderLink.cs`)، المنصات (`Udemy.cs`, `Moodle.cs`, `Classera.cs`, `YtDlp*.cs`, `PlaylistSync.cs`)، نوشن (`NotionClient.cs`, `NotionSync.cs`)، الكتب (`Books.cs`, `BookSources.cs`, `BookText.cs`, `InkStore.cs`, `ShelfShare.cs`)، التسجيل (`Recorder.cs`, `AudioRecorder.cs`)، الذكاء الاصطناعي (`ClaudeClient.cs`, `AiTasks.cs`, `Transcriber.cs`, `Transcript.cs`)، البث (`LiveSources.cs`, `StreamProxy.cs`)، والخدمات العامة (`ProcessRunner.cs`, `UpdateChecker.cs`, `SingleInstance.cs`, `UrlProtocol.cs`, `CrashReport.cs`, `Log.cs`, `Perf.cs`, `UndoStack.cs`).
- **`UI/` (47 ملفًا):** عناصر مرسومة يدويًا (`Theme.cs`, `Modern.cs`, `FormKit.cs`, `Inputs.cs`, `TabStrip.cs`, `SeekBar.cs`, `ActionTile.cs`)، النوافذ (`SettingsDialog`, `StatsForm`, `LiveForm`, `DownloadForm`, `AddFolderForm`…)، وحاويات WebView2 (`ReaderPane.cs`, `UdemyPane.cs`, `ClasseraForm.cs`, `PlatformCaptureForm.cs`, `BookFetchForm.cs`, `SciWebForm.cs`)، وعرض PowerPoint (`PowerPointShow.cs`, `PresentationPane.cs`).
- **`MainForm.*.cs` (61 ملف تشغيل + 26 ملف فحص):** كل منطق الأعمال وكل الواجهة الرئيسية في صنف واحد. أكبر الأجزاء: `Library.cs` 1,916 · `MainForm.cs` 1,588 · `Books.cs` 1,509 · `Study.cs` 1,018 · `Lesson.cs` 883 · `Playback.cs` 788 · `Teacher.cs` 773 · `Online.cs` 727.

**الحكم المعماري:** `MainForm` صنف متضخم (God Object): 30,595 سطرًا و343 حقلًا، ومنطق الأعمال متداخل مع الواجهة. التقسيم إلى ملفات `partial` ينظّم القراءة لكنه لا يعزل الحالة: أي دالة تصل إلى أي حقل. هذا مصدر الخطر الأول لتناقض الحالات، وسيُفحص في المرحلتين 8 و10.

## 3. نقاط الدخول

`Program.Main` (`Program.cs`):

| المدخل | السلوك | السطر |
|---|---|---|
| `--focus-block` / `--focus-unblock` | يشغّل البرنامج نفسه مرفوع الصلاحيات (UAC) ليعدّل ملف `hosts`، ثم يخرج | 11–12، و`Data/Phase4.cs:223` |
| `--smoke-test` | فحص التشغيل الآلي (يُستعمل في CI) | 18 |
| ملف `.lpl` | يفتح المكتبة | 32–33 |
| ملفات وسائط | تُرسل إلى النسخة المفتوحة عبر Named Pipe، أو تُفتح | 34–35، 49 |
| `moodlemobile://…` | رجوع تسجيل الدخول من المتصفح، يُرسل للنسخة المفتوحة | 38، 41–47 |
| تشغيل ثانٍ بلا ملفات | يُحضر النسخة المفتوحة للأمام | 53 |

نقاط دخول أخرى أثناء التشغيل: السحب والإفلات (`MainForm.External.cs`)، الحافظة، بروتوكول URL المسجّل في `HKCU` (`Data/UrlProtocol.cs:29–55`)، رسائل WebView2 (`UI/ReaderPane.cs:99`, `UI/UdemyPane.cs:86`)، وقناة النسخة الواحدة (`Data/SingleInstance.cs:36,60` — اسم القناة مربوط برقم جلسة ويندوز، السطر 17).

## 4. المؤقتات والعمل الدوري

المحرك الرئيسي مؤقت واجهة واحد: `_uiTimer` كل 250 مللي ثانية (`MainForm.cs:51,172`) ينادي `OnUiTick`، وبداخله بوابات زمنية `Due(ref …, ms)`:

| العمل | الفترة | الموضع |
|---|---|---|
| حفظ موضع التشغيل | 5 ث | `Playback.cs:686` (وUdemy: `Udemy.cs:165`) |
| حفظ المكتبة عند وجود تعديل | 10 ث | `Playback.cs:714` |
| حفظ بسبب الموضع فقط | 60 ث | `Playback.cs:715` |
| دمج تعديلات جهاز آخر | 30 ث (120 ث على البطارية) | `Playback.cs:716` |
| متابعة المجلدات | 120 ث (600 ث على البطارية) | `Playback.cs:709` |
| إصلاح الروابط | 1 ث | `Playback.cs:706` |
| قياس الموارد | 10 ث | `Playback.cs:707` |
| حالة الطاقة | 30 ث | `Playback.cs:773` |
| انتظار مكتبة غير متاحة | 2 ث | `Playback.cs:669` |
| عدّاد المذاكرة | 1 ث / 10 ث / 60 ث | `Tracking.cs:79,81,82` |
| مزامنة نوشن / سحب | 180 ث / 600 ث | `Notion.cs:199,201` |
| استطلاع Udemy | 450 مللي ثانية | `Udemy.cs:138` |
| النسخة المشروحة | 2 ث | `Annotated.cs:74` |
| حفظ الشرح على القرص | 15 ث | `Ink.cs:112` |
| حالة وضع التركيز | 1 ث | `Bold.cs:278` |

مؤقتات مستقلة: شبكة أمان التجميد 4 ث (`Transitions.cs:87`)، حفظ التبويبات 1.5 ث (`Tabs.cs:153`)، حفظ الشرح 2 ث (`Ink.cs:68`)، مؤقت الحصة 30 ث (`Teacher.cs:87`)، مراقبة مجلد التنزيلات كل 2 ث على خيط `System.Threading.Timer` (`Data/DownloadsWatcher.cs:33`) بمهلة 15 دقيقة (`BookLinks.cs:200`)، مؤقت التسجيل 250 مللي ثانية (`Recording.cs:255`).

**ملاحظة:** الدليل يذكر «الحفظ كل 10 ثوانٍ» و«المتابعة كل دقيقتين»، وهما مطابقان للكود على التيار الكهربائي؛ على البطارية المتابعة 10 دقائق والدمج دقيقتان.

## 5. الخيوط والمهام الخلفية

- خيوط صريحة في كود التشغيل: 3 — مراقب الأداء (`Data/Perf.cs:69`)، قارئ الصوت (`Data/AudioRecorder.cs:231`)، مستمع النسخة الواحدة (`Data/SingleInstance.cs:54`).
- `Task.Run` في كود التشغيل: 19 موضعًا (تصدير الحصص، مشاركة الرفوف، مسح المجلدات، بصمة التحديث، إيقاف VLC، وكيل البث، مراقب التنزيلات، تجميع أردوينو…).
- مهام بلا انتظار (`_ = …`): 68 موضعًا؛ أكثرها في `Notion.cs` (7)، `Live.cs` (6)، `ReaderPane.cs` (4)، `Online.cs` (4).
- `async void`: 18 دالة، منها `OnFormClosing` (`MainForm.cs:1520`) و`OpenBook` (`Books.cs:1185`) و`UdemyPane.Poll` (`UI/UdemyPane.cs:126`).
- انتظار متزامن على مهام (`.Wait()` / `.Result` / `GetResult`): 59 موضعًا (جزء منها في ملفات الفحص).
- `lock`: 48 موضعًا · `CancellationToken`: 189 ذكرًا.
- اشتراكات أحداث `+=`: 627 مقابل `-=`: 21.
- `catch`: 620، منها **233 فارغة** (`catch { }`).

## 6. العمليات الخارجية والشبكة

**عمليات خارجية (ملفات تنفيذية منفصلة):**

| الأداة | من أين تُشغَّل | المصدر |
|---|---|---|
| FFmpeg | `Data/Recorder.cs:101,201`، `Data/AudioRecorder.cs:221`، وعبر `ProcessRunner` | يُنزَّل عند أول استعمال (ليس داخل المثبّت) |
| yt-dlp | `Data/YtDlp.cs:474,598` | يُنزَّل وقت بناء المثبّت من `releases/latest` |
| Deno | مع yt-dlp | يُنزَّل وقت البناء من `releases/latest` |
| whisper.cpp (`whisper-cli.exe`) | `Data/Transcriber.cs` | رابط مثبّت على الإصدار `b5454` |
| arduino-cli 1.6.0 | `Data/Arduino.cs` | سكربت `tools/arduino/fetch-arduino.ps1` |
| `ipconfig /flushdns` | `Data/Phase4.cs:285` (وضع التركيز) | نظام |
| `explorer.exe` | 7 مواضع | نظام |
| المثبّت الجديد | `MainForm.Update.cs:249` | GitHub Releases بعد مطابقة SHA-256 |
| البرنامج نفسه `runas` | `MainForm.Bold.cs:258` | لتعديل `hosts` |
| PowerPoint (COM) | `UI/PowerPointShow.cs` | مثبّت على الجهاز |

الغلاف الموحّد `Data/ProcessRunner.cs` (86 سطرًا) موجود، لكن `Recorder`, `AudioRecorder`, `YtDlp` ينشئون `ProcessStartInfo` مباشرة أيضًا.

**الشبكة:** `HttpClient` مذكور 32 مرة. الوجهات الفعلية في كود التشغيل: `api.github.com` و`github.com` (التحديث والأدوات)، `www.youtube.com`، `www.udemy.com`، `maharatech.gov.eg` ومواقع Moodle، `svaapi.classera.com` و`elearning.classera.com`، `api.notion.com`، `api.anthropic.com`، خوادم Radio Browser (`all/de1/de2/nl1/at1.api.radio-browser.info`)، `huggingface.co` (نماذج whisper)، Google Drive/Docs، Dropbox، OneDrive (`api.onedrive.com`, `1drv.ms`)، `pubchem.ncbi.nlm.nih.gov`، ويكيميديا، PhyloPic.

**خوادم محلية:** وكيل بث على `127.0.0.1` بمنفذ عشوائي (`Data/StreamProxy.cs:67`). لا يوجد `HttpListener`.

**WebView2:** ست حاويات — القارئ (`ReaderPane`)، Udemy (`UdemyPane` + `UdemyWeb` بملف تعريف مستقل)، Classera، التقاط المنصات، جلب الكتب (مع `DownloadStarting`)، مواقع المحاكاة (`SciWebForm` بقائمة سماح). لا يوجد `AddHostObjectToScript` في أي مكان؛ التواصل برسائل `WebMessage` و`ExecuteScriptAsync` (37 موضعًا).

## 7. الاعتماديات وإصداراتها

| المكوّن | الإصدار في المشروع | ملاحظة |
|---|---|---|
| LibVLCSharp.WinForms | `3.*` | **عائم** |
| VideoLAN.LibVLC.Windows | `3.*` | **عائم** |
| Microsoft.Web.WebView2 | `1.*` | **عائم** |
| NAudio.Wasapi | 2.2.1 | مثبّت |
| PDF.js | ملفات `pdf.min.js` / `pdf.worker.min.js` / `pdf_viewer.js` | رقم الإصدار لم يُستخرج من الملف المصغّر |
| pdf-lib | 1.17.1 | حسب `THIRD-PARTY-NOTICES.txt:94` |
| epub.js | `epub.min.js` | رقم الإصدار لم يُستخرج |
| JSZip | 3.10.2 | من رأس الملف |
| perfect-freehand | 1.2.3 | |
| avr8js 0.21.1 · wokwi-elements 1.9.2 · Blockly 13.5.0 | | محاكي أردوينو |
| scratch-gui 4.1.7 · React 16.14.0 | | تُنزَّل وقت البناء |
| MathJax · MathLive · JSXGraph · 3Dmol · Matter | `Reader/lib/sci/` | الإصدارات لم تُراجع بعد |
| yt-dlp · Deno | `latest` وقت البناء | **غير مثبّتة وبلا مطابقة بصمة** |
| whisper.cpp | `b5454` | مثبّت بالرابط، بلا مطابقة بصمة |

مكوّنات الدليل الاثنا عشر كلها مستعملة فعلًا. وتوجد اعتماديات غير مذكورة في قائمة المهمة: NAudio، pdf-lib، perfect-freehand، arduino-cli، avr8js، wokwi، Blockly، Scratch، React، MathJax، MathLive، JSXGraph، 3Dmol، Matter، وPowerPoint عبر COM.

## 8. التخزين ومصدر الحقيقة

| البيانات | مصدر الحقيقة | الموضع |
|---|---|---|
| المكتبة (دورات، كتب، جلسات، حصص، تبويبات) | ملف `.lpl` واحد (JSON) لكل مكتبة، ونسخته في الذاكرة `_library` | `Storage.SaveLibrary` (`Data/Storage.cs:249`) |
| الإعدادات والمفاتيح | `settings.json` في مجلد البيانات | `Data/Storage.cs:110,329` |
| الشرح والرسم | ملف JSON لكل كتاب بجوار المكتبة، ومعه مجلد `versions` | `Data/InkStore.cs:17,20,179` |
| النصوص المستخرجة | ملف `.vtt` لكل فيديو بجوار المكتبة | `Data/Transcript.cs:192,202` |
| النسخ الاحتياطية | `backups/<الاسم + بصمة المسار>` في مجلد البيانات | `Data/Storage.cs:283` |
| مكتبة الحصص | ملف `.lpl` مستقل (`TeachingLibraryPath`) | `MainForm.Teaching.cs` |
| الحصص المستلمة | مجلد لكل حصة تحت `المستندات\مسار\حصص`، والقائمة في `settings.json` | `MainForm.LessonOpen.cs` |
| مجلد البيانات | `Data` بجوار البرنامج (محمول) أو مجلد المستخدم | `Data/Storage.cs:22–34` |

- **الكتابة:** `WriteAtomic` تكتب ملفًا مؤقتًا باسم الجهاز ثم `File.Move(overwrite)` (`Data/Storage.cs:336–343`).
- **الأسرار:** مفتاح Claude ورمز Notion محميان بـDPAPI عبر `CryptProtectData` (`Data/ClaudeClient.cs:158–206`، `Data/Models.cs:798–803, 925–935`). `ProtectedData` من .NET غير مستعمل؛ الحماية بنداء مباشر للنظام.
- **تعدد مصادر الحقيقة (مرشّح):** التبويبات محفوظة في المكتبة (`TabsState`) وفي الجلسة (`StudySession.Tabs` / `Items`)؛ وقائمة «حصص فتحتها» في `settings.json` بينما الحصة نفسها في مجلدها؛ وحصص المعلم تُقرأ من نسخة مخبأة `TeachingView` عند العمل من مكتبة أخرى.

## 9. مرشّحات للفحص في المراحل التالية

هذه ملاحظات من الاكتشاف فقط. لا تُعدّ أخطاء إلا بعد إثباتها في مرحلتها.

| # | الملاحظة | الدليل | المرحلة |
|---|---|---|---|
| C-01 | `WriteAtomic` لا تُفرغ الملف المؤقت إلى القرص قبل الاستبدال؛ عند انقطاع الكهرباء قد يُستبدل ملف سليم بملف ناقص | `Data/Storage.cs:341–342` | 4 |
| C-02 | تشغيل ثانٍ بملف `.lpl` لا يُمنع: شرط النسخة الواحدة يستثني حالة وجود ملف مكتبة، فقد تعمل نسختان على المكتبة نفسها | `Program.cs:53` | 4 |
| C-03 | 233 `catch` فارغة قد تخفي أعطالًا حقيقية | عدّ آلي | 10 |
| C-04 | 18 دالة `async void`؛ الاستثناء فيها يصل إلى معالج الواجهة العام | القسم 5 | 10 |
| C-05 | 627 اشتراك حدث مقابل 21 إلغاء | عدّ آلي | 10 |
| C-06 | إصدارات NuGet عائمة (`3.*`, `1.*`): بناءان من الكود نفسه قد يختلفان | `LecturePlayer.csproj` | 9 |
| C-07 | yt-dlp وDeno وwhisper تُنزَّل وقت البناء بلا مطابقة بصمة | `LecturePlayer.csproj` (هدف `LpBundleTools`) | 9 |
| C-08 | وضع التركيز يعدّل ملف `hosts` بصلاحيات مرفوعة؛ المدخلات تمرّ من سطر الأوامر | `Program.cs:11`، `Data/Phase4.cs:223` | 9 |
| C-09 | كود الفحص (`SmokeTest.cs`, `TestHttpServer.cs`, 26 ملف `*Checks.cs`) مُجمَّع داخل ملف الإنتاج | بنية المشروع | 10 |
| C-10 | `NewWindowRequested` في أربع حاويات يوجّه أي رابط إلى الحاوية نفسها بلا تحقق من المصدر | `UI/UdemyPane.cs:103`، `BookFetchForm.cs:58`، `ClasseraForm.cs:77`، `PlatformCaptureForm.cs:69` | 9 |
| C-11 | ثلاث طرق مختلفة لتشغيل العمليات الخارجية بدل غلاف واحد | القسم 6 | 9، 10 |
| C-12 | وكيل البث المحلي يقبل اتصالات على `127.0.0.1` | `Data/StreamProxy.cs:67,197` | 9 |
| C-13 | `MainForm` بـ343 حقلًا و46 علمًا منطقيًا: خطر تناقض الحالات | القسم 1 | 8، 10 |
| C-14 | المتابعة والدمج يتباطآن على البطارية، والدليل يذكر الفترات الثابتة فقط | القسم 4 | 14 |

## 10. بنية الاختبار الحالية

- 34 مجموعة فحص (`Run…Checks`) تعمل داخل البرنامج بـ`--smoke-test` على نافذة حقيقية في GitHub Actions (`.github/workflows/build.yml:46–55`)، وأي استثناء يُسقط البناء.
- 74 ملف وسائط حقيقيًا في `tests/formats` (h264، hevc، av1، theora، wmv، flv، mpeg2، وصوتيات).
- فحص لغوي للنصوص (`tools/lint/msa_lint.py`) وفحص قصّ النصوص (`MainForm.ClipAudit.cs`).
- **لا توجد** اختبارات وحدة مستقلة، ولا قياس تغطية، ولا اختبارات خصائص أو Fuzz.

## 11. ما تعذّر في هذه المرحلة

| البند | السبب |
|---|---|
| البناء والتشغيل محليًا | مصدر NuGet محجوب في بيئة العمل؛ البناء والتشغيل عبر GitHub Actions فقط |
| الإصدارات الفعلية لحزم NuGet العائمة | تحتاج `project.assets.json` من بناء؛ ستُستخرج من CI في المرحلة 9 |
| أرقام إصدارات PDF.js وepub.js ومكتبات `sci` | الملفات مصغّرة؛ ستُستخرج في المرحلة 9 |
| خريطة العلاقات بين الدوال (من ينادي من) لكل الـ2,466 دالة | لم تُبنَ آليًا؛ تُتتبَّع لكل نظام في مرحلته |
| عدّ الدوال | تقريبي بتعبير نمطي، لا بمحلّل لغة |

## 12. إثبات انتهاء المرحلة

- كل بنود المرحلة الأولى في المهمة مغطاة بقسم: الملفات والمجلدات (1، 2)، الكلاسات والخدمات (2)، نقاط الدخول (3)، الأحداث (5)، المهام الخلفية (5)، المؤقتات (4)، غير المتزامن (5)، القراءة والكتابة (8)، العمليات الخارجية (6)، الإنترنت (6)، الحفظ التلقائي (4، 8)، المزامنة (4، 8)، النسخ الاحتياطي (8)، الاعتماديات (7)، مصدر الحقيقة (8).
- بنود «إدارة الذاكرة» و«إدارة حالات التشغيل» و«إدارة التبويبات» موصوفة هنا على مستوى الخريطة فقط (الأعداد والمواضع)، وتحليلها التفصيلي في المراحل 2 و8 و10.

## 13. الجولة الرابعة: القراءة اكتملت

بعد هذه الخريطة قُرئ الكود كله سطرًا سطرًا: كود البرنامج (C# و JavaScript)، وملفات الفحص، وملفات البناء والنشر.
الجدول بالأعداد وما نتج عن القراءة (65 مشكلة) في `23-Round4-Code-Reading.md`.
