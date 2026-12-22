using System.Text.Json;
using System.Text.Json.Serialization;

namespace LecturePlayer.Data;

/// <summary>فيديو واحد داخل محاضرة.</summary>
public sealed class VideoItem
{
    /// <summary>المسار الكامل للملف.</summary>
    public string Path { get; set; } = "";

    /// <summary>المسار نسبةً لمكان ملف القائمة (عشان لو نقلت فولدر الكورس كله مع ملف القائمة يفضل شغال).</summary>
    public string? RelativePath { get; set; }

    public string Title { get; set; } = "";

    /// <summary>مدة الفيديو بالمللي ثانية (0 = لسه متعرفتش).</summary>
    public long DurationMs { get; set; }

    /// <summary>آخر مكان وقفت عنده.</summary>
    public long LastPositionMs { get; set; }

    public bool Watched { get; set; }

    /// <summary>
    /// متى تغيّرت «شوهد» آخر مرة (بتعليمها أو بإلغائها). الدمج بين الأجهزة يأخذ «شوهد» من الأحدث في هذا الختم وحده،
    /// لا من آخر تعديل للموضع: فتح الفيديو دقيقة على جهاز لم يصله التحديث لا يُرجع فيديو مكتملًا «غير مشاهَد».
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? WatchedUtc { get; set; }

    /// <summary>يعلّم الفيديو مشاهَدًا أو يلغي ذلك، ويختم وقت التغيير (للدمج).</summary>
    public void SetWatched(bool watched)
    {
        if (Watched == watched && WatchedUtc != null) return;
        Watched = watched;
        WatchedUtc = Stamp.Next(WatchedUtc ?? DateTime.MinValue);
    }

    /// <summary>ملاحظاتك على الفيديو ده.</summary>
    public string? Notes { get; set; }

    /// <summary>علامات مرجعية جوه الفيديو (B).</summary>
    public List<Bookmark> Bookmarks { get; set; } = new();

    /// <summary>ملف PDF للنشاط (مورد Moodle مثلًا) — بيتفتح في قارئ الكتب بدل المتصفح.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FileUrl { get; set; }

    /// <summary>
    /// معرّف الملف نفسه في Google Drive (محاضرة شاركها المحاضر مثلًا)، يُربط من «محاضرات من Google Drive…».
    /// جهاز عليه Google Drive يشغّل الملف من مساره كالعادة، وجهاز بلا Drive يشغّله من Drive مباشرة بحساب «مسار».
    /// </summary>
    /// «""» = فُكّ ربطه عمدًا (يصل الفك إلى الأجهزة الأخرى، ولا تعيد نسخة قديمة الربط).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DriveId { get; set; }

    /// <summary>مربوط فعلًا بملف في Google Drive.</summary>
    [JsonIgnore] public bool HasDrive => !string.IsNullOrEmpty(DriveId);

    /// <summary>
    /// آخر مرة حالة الفيديو اتغيرت (مكان الاستكمال، المشاهدة، الملاحظات، العلامات).
    /// بيستخدم في الدمج بين الأجهزة: الأحدث يكسب.
    /// </summary>
    public DateTime UpdatedUtc { get; set; }

    /// <summary>ختم لا يرجع إلى الوراء: تعديل محلي بعد حالة مختومة بوقت متقدم (ساعة جهاز آخر خاطئة) يبقى الأحدث.</summary>
    public void Touch() => UpdatedUtc = Stamp.Next(UpdatedUtc);

    /// <summary>حقول كتبها إصدار أحدث من «مسار»: تُحفظ كما هي ولا تسقط عند الحفظ.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>فيديو من النت (يوتيوب وغيره): Path فيه الرابط.</summary>
    [JsonIgnore] public bool IsOnline => MediaFiles.IsUrl(Path);
    /// <summary>درس يوديمي: بيتشغل جوه صفحة يوديمي (محمي) — مايتنزلش ومايتقراش بـ yt-dlp.</summary>
    [JsonIgnore] public bool IsUdemy => Udemy.IsLecture(Path);
    /// <summary>فيديو نت ينفع يتنزل/يتقري بـ yt-dlp (يوتيوب وغيره، مش يوديمي).</summary>
    [JsonIgnore] public bool IsDownloadable => IsOnline && !IsWebLesson && !IsBrowserPage;
    /// <summary>درس بيتشغل بصفحة المنصة جوه مساحة الفيديو (يوديمي، كلاسيرا).</summary>
    [JsonIgnore] public bool IsWebLesson => IsUdemy || IsClassera;
    /// <summary>
    /// درس من منصة أُزيل دعمها من «مسار» (المرجع «itl-node:…» من إصدارات سابقة): يبقى في المكتبة بتقدّمه،
    /// ويُفتح بصفحته في متصفحك.
    /// </summary>
    [JsonIgnore] public bool IsLegacyPage => SourceRef?.StartsWith(LegacyPageRef, StringComparison.Ordinal) == true;
    internal const string LegacyPageRef = "itl-node:";
    /// <summary>عنصر يُفتح بصفحته في متصفحك (نشاط Moodle أو درس منصة أُزيل دعمها) — ليس فيديو يُشغَّل هنا.</summary>
    [JsonIgnore] public bool IsBrowserPage => IsMoodlePage || IsLegacyPage;
    /// <summary>عنصر من منصة الإبداع (كلاسيرا): فيديو أو ملف أو موقع أو اختبار — يُفتح بصفحته جوه «مسار» فيُحسب على المنصة.</summary>
    [JsonIgnore] public bool IsClassera => Classera.IsItem(Path);
    /// <summary>حالة العنصر على المنصة (نوعه، أو محاولات الاختبار ودرجته) — تظهر في التلميح.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PlatformInfo { get; set; }
    /// <summary>صفحة نشاط على موقع Moodle (اختبار/استبيان/ملف…) — بتتفتح في متصفحك (اللي إنت داخل بيه).</summary>
    [JsonIgnore] public bool IsMoodlePage => Moodle.IsActivity(Path);
    /// <summary>العنصر ده جاي منين على المنصة («moodle-cm:123») عشان التحديث يلاقيه حتى لو اتغير رابطه.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? SourceRef { get; set; }

    private string? _localPath;

    /// <summary>
    /// المسار الفعلي على الجهاز ده. ممكن يختلف عن Path لو الكورس متحط في مكان تاني
    /// على جهاز تاني (Path بيفضل زي ما هو عشان الجهاز التاني).
    /// </summary>
    [JsonIgnore]
    public string LocalPath
    {
        get => _localPath ?? Path;
        set => _localPath = string.Equals(value, Path, StringComparison.OrdinalIgnoreCase) ? null : value;
    }

    /// <summary>نوشن: مربع ☐ الفيديو ده جوه صفحة محاضرته (بيتعلّم ✓ لما يتشاف).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NotionBlockId { get; set; }

    /// <summary>فيديو جديد اتجاب في تحديث قائمة يوتيوب ولسه متفتحش.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsNew { get; set; }

    public static VideoItem FromUrl(OnlineEntry e) => new()
    {
        Path = e.Url,
        Title = e.Title,
        DurationMs = e.DurationMs
    };

    public static VideoItem FromFile(string path) => new()
    {
        Path = System.IO.Path.GetFullPath(path),
        Title = System.IO.Path.GetFileNameWithoutExtension(path)
    };
}

/// <summary>علامة مرجعية في ثانية معينة، ومعاها ملاحظة اختيارية.</summary>
public sealed class Bookmark
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public long TimeMs { get; set; }
    public string Note { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    /// <summary>المراجعة المتباعدة: ميعاد المراجعة الجاية (null = مش في المراجعة أو اتثبتت).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ReviewDueUtc { get; set; }

    /// <summary>مرحلة المراجعة (0..5). 5 = اتثبتت.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ReviewStage { get; set; }
}

public enum CourseStatus { Active, Planned, Paused, Done }

public enum LiveKind { Radio, Tv }

/// <summary>
/// «🌐 مواقعي»: موقع محفوظ (طلب المستخدم 2026-12-16). يظهر في المكتبة باسمه الظاهر، والرابط يبقى رابطًا يُفتح منه الموقع.
/// يُحفظ في ملف المكتبة فيتزامن بين الأجهزة (الأحدث يكسب، والمحذوف لا يعود).
/// </summary>
public sealed class SiteLink
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>اسم الموقع (يُجلب من عنوان الصفحة عند الإضافة، ويمكن تعديله).</summary>
    public string Name { get; set; } = "";
    /// <summary>الاسم الظاهر في المكتبة والقوائم والتبويب (اختياري: فارغ = اسم الموقع).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Title { get; set; }
    public string Url { get; set; } = "";
    /// <summary>مجموعته (موضوعه)، أو null = «بلا مجموعة».</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GroupId { get; set; }
    public bool Favorite { get; set; }
    /// <summary>ترتيبه داخل مجموعته (بالسحب)؛ 0 = حسب ترتيب الإضافة.</summary>
    public int Order { get; set; }
    /// <summary>رابط أيقونة الموقع (تُحفظ صورتها على الجهاز مرة واحدة).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; set; }
    public DateTime InfoUpdatedUtc { get; set; }
    public void TouchInfo() => InfoUpdatedUtc = Stamp.Next(InfoUpdatedUtc);
    /// <summary>ما يراه المستخدم: الاسم الظاهر، وإلا اسم الموقع، وإلا اسم النطاق.</summary>
    [JsonIgnore] public string DisplayName => !string.IsNullOrWhiteSpace(Title) ? Title!.Trim() : !string.IsNullOrWhiteSpace(Name) ? Name.Trim() : SiteTools.HostOf(Url);
}

/// <summary>مصدر مفضلات استُورد منه (متصفح بملفه الشخصي، أو ملف HTML) وما اختير منه، لتحديثه لاحقًا.</summary>
public sealed class SiteImportMemory
{
    public string SourceId { get; set; } = "";
    public string Browser { get; set; } = "";
    public string Profile { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Path { get; set; } = "";
    /// <summary>مسارات المجلدات التي أُلغي اختيارها (/جذر/مجلد…).</summary>
    public List<string> Off { get; set; } = new();
    public bool Keep { get; set; } = true;
    /// <summary>روابط آخر استيراد أو تحديث: ما اختفى منها من المتصفح يُحذف، وما ليس منها جديد.</summary>
    public List<string> Urls { get; set; } = new();
    public DateTime LastUtc { get; set; }
}

/// <summary>استثناء موقع من مانع الإعلانات (يتزامن).</summary>
public sealed class AdAllowEntry
{
    public bool Allow { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

/// <summary>مجموعة (موضوع) في «مواقعي»: اسم ولون وترتيب.</summary>
public sealed class SiteGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    /// <summary>لون المجموعة (#rrggbb).</summary>
    public string Color { get; set; } = "#2f7de1";
    /// <summary>المجموعة الأم (مجموعات متداخلة مثل مجلدات المفضلات)، أو null = في الأعلى.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ParentId { get; set; }
    public int Order { get; set; }
    public DateTime InfoUpdatedUtc { get; set; }
    public void TouchInfo() => InfoUpdatedUtc = Stamp.Next(InfoUpdatedUtc);
}


/// <summary>
/// محطة راديو أو قناة تليفزيون بث مباشر (المفضلة، والقنوات اللي المستخدم ضافها بنفسه).
/// بتتحفظ في ملف المكتبة فبتتزامن بين الأجهزة، ومالهاش «اتشاف» ولا تقدم.
/// </summary>
public sealed class LiveChannel
{
    /// <summary>محطات Radio Browser: «rb:» + رقم المحطة، عشان نفس المحطة ماتتكررش من جهازين.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    [JsonConverter(typeof(JsonStringEnumConverter<LiveKind>))]
    public LiveKind Kind { get; set; } = LiveKind.Radio;
    /// <summary>البلد أو المجموعة (من ملف M3U).</summary>
    public string? Group { get; set; }
    public string? Tags { get; set; }
    public string? Logo { get; set; }
    /// <summary>رقم المحطة في Radio Browser (لو جاية من الدليل).</summary>
    public string? StationUuid { get; set; }
    /// <summary>
    /// ترويسة Referer يطلبها خادم البث (من سطر #EXTVLCOPT:http-referrer في ملفات M3U)، مثل قنوات rotana.net
    /// التي لا تبث إلا لطلب يبدو قادمًا من موقعها.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Referrer { get; set; }
    /// <summary>ترويسة User-Agent يطلبها خادم البث (#EXTVLCOPT:http-user-agent).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UserAgent { get; set; }
    public bool Favorite { get; set; }
    /// <summary>مجموعة القناة داخل المفضلة (قرآن، أخبار…)، أو بلا مجموعة.</summary>
    public string? FavGroup { get; set; }
    /// <summary>ترتيبها في المفضلة (بالسحب)؛ 0 = حسب ترتيب الإضافة.</summary>
    public int FavOrder { get; set; }
    public DateTime InfoUpdatedUtc { get; set; }
    public void TouchInfo() => InfoUpdatedUtc = Stamp.Next(InfoUpdatedUtc);
}

/// <summary>مرفق في محاضرة: ملف على الجهاز أو رابط.</summary>
public sealed class Attachment
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";

    /// <summary>مسار ملف أو رابط http.</summary>
    public string Target { get; set; } = "";

    /// <summary>مسار نسبي لملف القائمة (لو الملف جنبها).</summary>
    public string? RelativePath { get; set; }

    [JsonIgnore] public bool IsLink => MediaFiles.IsUrl(Target);

    /// <summary>ملف المرفق في Google Drive (PDF شاركه المحاضر): على جهاز بلا الملف يُنزَّل من Drive ويُفتح.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DriveId { get; set; }
}

/// <summary>مجموعة = محاضرة فيها كذا فيديو.</summary>
public sealed class LectureGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public bool Expanded { get; set; } = true;
    public List<VideoItem> Videos { get; set; } = new();
    /// <summary>الفولدر اللي المحاضرة جاية منه (لو تبع فولدر مربوط).</summary>
    public string? SourceFolder { get; set; }

    /// <summary>فيديوهات حذفتها من محاضرة مربوطة بقائمة تشغيل: لا يعيدها التحديث التلقائي.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? IgnoredUrls { get; set; }
    /// <summary>آخر إعادة تسمية (للدمج بين الأجهزة: الاسم الأحدث يفوز). فارغ في ما سُمّي قبل 4.3.108.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public DateTime NameUpdatedUtc { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>رابط قائمة التشغيل على يوتيوب اللي المحاضرة دي جاية منها (عشان نجيب الجديد).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceUrl { get; set; }
    /// <summary>القسم جاي من يوديمي («udemy-chapter:رقم») — مش قائمة يوتيوب.</summary>
    [JsonIgnore] public bool IsUdemySection => SourceUrl?.StartsWith("udemy-chapter:", StringComparison.Ordinal) == true;
    /// <summary>مربوط بقائمة تشغيل (يوتيوب…) بتتحدّث بـ yt-dlp.</summary>
    /// <summary>قسم من كورس Moodle («moodle-section:رقم»).</summary>
    [JsonIgnore] public bool IsMoodleSection => SourceUrl?.StartsWith("moodle-section:", StringComparison.Ordinal) == true;
    [JsonIgnore] public bool IsPlaylist => !string.IsNullOrWhiteSpace(SourceUrl) && !IsUdemySection && !IsMoodleSection && !IsLegacyPageSection && !IsClasseraSection;
    [JsonIgnore] public bool IsClasseraSection => SourceUrl?.StartsWith("cls-lesson:", StringComparison.Ordinal) == true;
    /// <summary>قسم من منصة أُزيل دعمها («itl-module:…» من إصدارات سابقة): ليس قائمة تشغيل، ولا يُجلب جديده.</summary>
    [JsonIgnore] public bool IsLegacyPageSection => SourceUrl?.StartsWith("itl-module:", StringComparison.Ordinal) == true;

    /// <summary>آخر مرة اتجاب فيها الجديد من القائمة.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? LastSyncedUtc { get; set; }

    [JsonIgnore] public int NewCount => Videos.Count(v => v.IsNew);

    /// <summary>مرفقات المحاضرة: PDF، سلايدات، كود، روابط.</summary>
    public List<Attachment> Attachments { get; set; } = new();

    /// <summary>آخر تعديل للمرفقات (للدمج بين الأجهزة).</summary>
    public DateTime InfoUpdatedUtc { get; set; }

    [JsonIgnore] public int WatchedCount => Videos.Count(v => v.Watched);
    [JsonIgnore] public long TotalDurationMs => Videos.Sum(v => v.DurationMs);
    [JsonIgnore] public bool IsCompleted => Videos.Count > 0 && Videos.All(v => v.Watched);

    /// <summary>نوشن: صف المحاضرة في قاعدة «المحاضرات» بتاعة موضوعها.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NotionPageId { get; set; }
    /// <summary>نوشن: القاعدة (data source) اللي الصف فيها — لو الكورس اتنقل لموضوع تاني بنعرف إن الصف القديم مش بتاعه.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NotionDsId { get; set; }
    /// <summary>نوشن: صندوق «من مسار» اللي فيه الملاحظات والملخص جوه صفحة المحاضرة (بيتبدّل لو اتبعت تاني).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NotionNotesBlockId { get; set; }
    /// <summary>خطة المحاضرة من نوشن (الموعد، الحضور، المهام).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LecturePlan? Plan { get; set; }
}

/// <summary>خطة المحاضرة (بتاعتك في نوشن): الموعد والحضور ومربعات المهام.</summary>
public sealed class LecturePlan
{
    /// <summary>الموعد (تاريخ بس).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? Date { get; set; }
    /// <summary>«حضرت» / «غبت» / null.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Attendance { get; set; }
    public bool Task { get; set; }
    public bool Search { get; set; }
    public bool Summary { get; set; }
    /// <summary>آخر تعديل (من هنا أو من نوشن) — للدمج بين الأجهزة.</summary>
    public DateTime UpdatedUtc { get; set; }

    [JsonIgnore] public bool IsEmpty => Date == null && Attendance == null && !Task && !Search && !Summary;
    public LecturePlan Clone() => (LecturePlan)MemberwiseClone();
    public bool SameAs(LecturePlan? o) => o != null && Date == o.Date && Attendance == o.Attendance && Task == o.Task && Search == o.Search && Summary == o.Summary;
}

/// <summary>
/// ربط موضوع بنوشن (قديم: نوشن أُزيل من البرنامج في 4.3.138). المعرّفات تبقى في ملف المكتبة مخفية ولا تُستعمل،
/// حتى لا يضيع شيء عند الدمج مع جهاز عليه إصدار أقدم. لا شيء يُحذف من نوشن.
/// الشكل 2: محاضرات كل كورس في قاعدة جوه صفحة الكورس. الشكل 1 (القديم): قاعدة محاضرات واحدة لكل الموضوع.
/// </summary>
public sealed class NotionTopicLink
{
    public int Layout { get; set; } = 1;
    public string PageId { get; set; } = "";
    public string CoursesDbId { get; set; } = "";
    public string CoursesDsId { get; set; } = "";
    public string LecturesDbId { get; set; } = "";
    public string LecturesDsId { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LogDbId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LogDsId { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    /// <summary>آخر مرة الخطة اتسحبت من نوشن.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? PlanPulledUtc { get; set; }
}

/// <summary>
/// موضوع = تفريعة رئيسية فوق الكورسات (مثلًا «C#» أو «قواعد البيانات»).
/// الكورسات نفسها في <see cref="CourseLibrary.Courses"/>، وكل كورس بيشاور على موضوعه بـ <see cref="Course.TopicId"/>.
/// </summary>
public sealed class Topic
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    /// <summary>أيقونة مخصصة (مفتاح من <c>IconGlyphs</c>)؛ null = أيقونة النوع العادية.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IconKey { get; set; }
    /// <summary>لون مخصص «#RRGGBB» للأيقونة والاسم؛ null = اللون العادي.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ColorHex { get; set; }

    public bool Expanded { get; set; } = true;

    /// <summary>خط فاصل فوق الموضوع في الشجرة (عشان تقسّم الموضوعات مجموعات).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SeparatorBefore { get; set; }
    /// <summary>عنوان الفاصل (زي «الشغل»، «الدراسة») — بيظهر كصف عنوان فوق الموضوع؛ فاضي = خط بس.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SeparatorTitle { get; set; }
    [JsonIgnore] public bool HasTitledSeparator => SeparatorBefore && !string.IsNullOrWhiteSpace(SeparatorTitle);

    /// <summary>قديم (4.1.30): بيتنقل لـ <see cref="CourseLibrary.Links"/> وقت الفتح.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceFolder { get; set; }

    /// <summary>الموضوع مربوط بقاعدة نوشن (اتعملت من «أنشئ قاعدة نوشن»).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NotionTopicLink? Notion { get; set; }

    /// <summary>آخر تعديل للاسم (للدمج بين الأجهزة).</summary>
    public DateTime InfoUpdatedUtc { get; set; }
    public void TouchInfo() => InfoUpdatedUtc = Stamp.Next(InfoUpdatedUtc);
}

/// <summary>
/// مصدر (Place) = الجهة اللي الكورسات جاية منها جوه الموضوع (منصة، أكاديمية، قناة، مدرّس).
/// الهيكل: موضوع ← مكان ← كورس ← محاضرة ← فيديو. المكان اختياري: الكورس ممكن يبقى تحت الموضوع على طول.
/// الكورس بيفضل شايل <see cref="Course.TopicId"/> بتاع موضوعه، وفوقه <see cref="Course.PlaceId"/>؛
/// عشان كده أي نسخة قديمة تفتح القائمة تشوف الكورسات تحت مواضيعها عادي.
/// </summary>
public sealed class Place
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    /// <summary>أيقونة مخصصة (مفتاح من <c>IconGlyphs</c>)؛ null = أيقونة النوع العادية.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IconKey { get; set; }
    /// <summary>لون مخصص «#RRGGBB» للأيقونة والاسم؛ null = اللون العادي.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ColorHex { get; set; }

    /// <summary>الموضوع اللي المكان جواه (null = برا أي موضوع).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TopicId { get; set; }
    public bool Expanded { get; set; } = true;

    /// <summary>
    /// المصدر الأكبر لو ده مصدر فرعي (مثلًا منصة ← مدرّس). مستويين بس: المصدر الفرعي مايبقاش جواه مصادر.
    /// النسخ القديمة بتتجاهله فالمصدر الفرعي بيظهر عندها جنب الأكبر.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ParentId { get; set; }

    /// <summary>قديم (4.1.31): بيتنقل لـ <see cref="CourseLibrary.Links"/> وقت الفتح.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? SourceFolders { get; set; }

    /// <summary>آخر تعديل للاسم/الموضوع/الفولدرات (للدمج بين الأجهزة).</summary>
    public DateTime InfoUpdatedUtc { get; set; }
    public void TouchInfo() => InfoUpdatedUtc = Stamp.Next(InfoUpdatedUtc);
}

/// <summary>
/// فولدر متابَع (غالبًا على Google Drive): البرنامج بيقراه كل دقيقتين ويضيف الجديد لوحده.
/// مكانه في المكتبة (الموضوع/المصدر) هو اللي الكورسات الجديدة بتتحط فيه.
/// </summary>
public sealed class LinkedFolder
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Path { get; set; } = "";
    /// <summary>true = الفولدر كله كورس واحد؛ false = كل فولدر جواه كورس لوحده.</summary>
    public bool SingleCourse { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TopicId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlaceId { get; set; }
    /// <summary>كورسات/محاضرات/فيديوهات من الفولدر ده المستخدم مسحها من المكتبة: المزامنة مش بترجّعها.</summary>
    public List<string> Ignored { get; set; } = new();
    public DateTime InfoUpdatedUtc { get; set; }
    public void TouchInfo() => InfoUpdatedUtc = Stamp.Next(InfoUpdatedUtc);
}

/// <summary>كورس = مجموعة محاضرات.</summary>
public sealed class Course
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
    /// <summary>آخر إعادة تسمية (للدمج بين الأجهزة: الاسم الأحدث يفوز). فارغ في ما سُمّي قبل 4.3.108.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public DateTime NameUpdatedUtc { get; set; }
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    /// <summary>أيقونة مخصصة (مفتاح من <c>IconGlyphs</c>)؛ null = أيقونة النوع العادية.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IconKey { get; set; }
    /// <summary>لون مخصص «#RRGGBB» للأيقونة والاسم؛ null = اللون العادي.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ColorHex { get; set; }

    public bool Expanded { get; set; } = true;
    public List<LectureGroup> Groups { get; set; } = new();

    /// <summary>سرعة التشغيل الخاصة بالكورس ده (null = السرعة العامة).</summary>
    public float? Rate { get; set; }

    /// <summary>مؤثر الصوت الخاص بالدورة (معرّف من FxPresets أو «مؤثراتي»؛ null = المؤثر العام).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AudioPreset { get; set; }

    /// <summary>الموضوع اللي الكورس تحته (null = برا أي موضوع).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TopicId { get; set; }

    /// <summary>المكان اللي الكورس تحته جوه موضوعه (null = تحت الموضوع على طول).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlaceId { get; set; }
    /// <summary>الفولدر اللي الكورس جاي منه (لو تبع فولدر مربوط).</summary>
    public string? SourceFolder { get; set; }

    // ---------- بيانات الكورس (المرحلة 2) ----------
    [JsonConverter(typeof(JsonStringEnumConverter<CourseStatus>))]
    public CourseStatus Status { get; set; } = CourseStatus.Active;

    /// <summary>الأولوية: 0 عادية، 1 مهمة، 2 عاجلة.</summary>
    public int Priority { get; set; }
    public List<string> Tags { get; set; } = new();
    public string? Instructor { get; set; }
    /// <summary>رقم الكورس على يوديمي (كورس مستورد من حسابي) — للتحديث ومزامنة التقدّم.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? UdemyId { get; set; }
    public string? SourceUrl { get; set; }

    /// <summary>الهدف من الكورس (بيظهر في الشاشة الرئيسية).</summary>
    public string? Goal { get; set; }

    /// <summary>عايز تخلصه إمتى (تاريخ بس، من غير وقت).</summary>
    public DateTime? Deadline { get; set; }

    /// <summary>أيام المذاكرة للكورس ده (فاضية = كل الأيام).</summary>
    public List<DayOfWeek> StudyDays { get; set; } = new();

    /// <summary>نوشن: صف الكورس في قاعدة «الكورسات» بتاعة موضوعه.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NotionPageId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NotionDsId { get; set; }
    /// <summary>نوشن: قاعدة «المحاضرات» اللي جوه صفحة الكورس.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NotionLecturesDbId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NotionLecturesDsId { get; set; }

    /// <summary>آخر تعديل لبيانات الكورس (للدمج بين الأجهزة).</summary>
    public DateTime InfoUpdatedUtc { get; set; }
    public void TouchInfo() => InfoUpdatedUtc = Stamp.Next(InfoUpdatedUtc);

    [JsonIgnore] public long RemainingMs => AllVideos.Where(v => !v.Watched).Sum(v => Math.Max(0, v.DurationMs - v.LastPositionMs));

    public bool IsStudyDay(DayOfWeek d) => StudyDays.Count == 0 || StudyDays.Contains(d);

    [JsonIgnore] public IEnumerable<VideoItem> AllVideos => Groups.SelectMany(g => g.Videos);

    /// <summary>آخر نشاط في الكورس (لشاشة «كمّل اللي بدأته»).</summary>
    [JsonIgnore] public DateTime LastActivityUtc => AllVideos.Select(v => v.UpdatedUtc).DefaultIfEmpty().Max();
    [JsonIgnore] public int VideoCount => Groups.Sum(g => g.Videos.Count);
    [JsonIgnore] public int WatchedCount => Groups.Sum(g => g.WatchedCount);
    [JsonIgnore] public long TotalDurationMs => Groups.Sum(g => g.TotalDurationMs);
    [JsonIgnore] public bool IsCompleted => VideoCount > 0 && WatchedCount == VideoCount;
}

/// <summary>ملف القائمة (.lpl): مكتبة فيها كذا كورس، وكل كورس فيه محاضرات.</summary>
public sealed class CourseLibrary
{
    public int Version { get; set; } = 2;
    public string Name { get; set; } = "مكتبتي";
    /// <summary>مكتبة حصة مستلَمة من ملف (رقم الحصة عند المعلم، أو «lesson»): تُغلق مع الحصة ويعود البرنامج إلى مكتبتك.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LessonOf { get; set; }

    /// <summary>آخر تبويبات مفتوحة (من أي جهاز): تعود عند فتح المكتبة هنا أو على جهاز آخر.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LibraryWorkspace? Workspace { get; set; }

    /// <summary>
    /// ما حُذف من المكتبة (مفتاح العنصر ← وقت الحذف): يُحفظ في الملف ليتزامن الحذف بين الأجهزة ولا يعود المحذوف.
    /// </summary>
    public Dictionary<string, DateTime> Deleted { get; set; } = new();
    /// <summary>ما أُعيد بعد حذفه (بالتراجع): يتغلب على علامة حذف أقدم منه عند الأجهزة الأخرى.</summary>
    public Dictionary<string, DateTime> Kept { get; set; } = new();
    /// <summary>حقول كتبها إصدار أحدث من «مسار»: تُحفظ كما هي ولا تسقط عند الحفظ.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>المواضيع بالترتيب (التفريعة الرئيسية).</summary>
    public List<Topic> Topics { get; set; } = new();
    /// <summary>الأماكن بالترتيب (كل مكان بيشاور على موضوعه).</summary>
    public List<Place> Places { get; set; } = new();
    /// <summary>الفولدرات المتابَعة (الجديد فيها بيتضاف لوحده).</summary>
    public List<LinkedFolder> Links { get; set; } = new();
    public List<Course> Courses { get; set; } = new();

    /// <summary>البث المباشر: المفضلة والقنوات المضافة.</summary>
    public List<LiveChannel> Live { get; set; } = new();

    /// <summary>«🌐 مواقعي»: المواقع المحفوظة ومجموعاتها (تتزامن مع المكتبة).</summary>
    public List<SiteLink> Sites { get; set; } = new();
    public List<SiteGroup> SiteGroups { get; set; } = new();
    /// <summary>مواقع أوقف المستخدم فيها مانع الإعلانات (النطاق ← الحالة ووقتها). الأحدث يغلب لكل نطاق عند الدمج؛ الإلغاء يبقى سجلًا بـ Allow=false.</summary>
    public Dictionary<string, AdAllowEntry> AdAllow { get; set; } = new();
    /// <summary>إذن ولي الأمر للـVPN (null = لم يُضبط على أي جهاز). الأحدث يغلب عند الدمج.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public BrowserGuard? Guard { get; set; }

    /// <summary>«الكتب»: الرفوف بالترتيب (كل رف ممكن يبقى جوه رف تاني).</summary>
    public List<Shelf> Shelves { get; set; } = new();
    /// <summary>«الكتب»: الكتب بالترتيب (كل كتاب بيشاور على رفّه).</summary>
    public List<Book> Books { get; set; } = new();
    /// <summary>آخر كتاب اتفتح (للشاشة الرئيسية: «كمّل القراية»).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LastBookId { get; set; }

    /// <summary>
    /// موجودة بس عشان نقرا ملفات النسخة الأولى (اللي كانت محاضرات من غير كورسات).
    /// بتتحول لكورس واحد وقت التحميل، ومش بتتكتب تاني.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<LectureGroup>? Groups { get; set; }

    public string? LastGroupId { get; set; }
    public string? LastVideoPath { get; set; }

    /// <summary>جلسات المذاكرة / الحصص: مجموعة تبويبات محفوظة باسم (تتزامن مع المكتبة).</summary>
    public List<StudySession> Sessions { get; set; } = new();
    /// <summary>للمعلم: المجموعات أو الصفوف وجدولها.</summary>
    public List<ClassGroup> Classes { get; set; } = new();
    /// <summary>تقويم «خطتي»: المواعيد التي أضافها المستخدم (تتزامن مع المكتبة).</summary>
    public List<CalendarEvent> Calendar { get; set; } = new();
    /// <summary>مزامنة «خطتي» مع تقويم Google (null = لم تُفعَّل على أي جهاز).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public GoogleCalendarState? GoogleCalendar { get; set; }
    /// <summary>إعدادات المؤثرات الصوتية المشتركة بين أجهزة الحساب (الأحدث يغلب عند الدمج).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public LecturePlayer.Data.AudioFx.SharedAudioFx? AudioFx { get; set; }

    // ---------------- الكتب ----------------

    /// <summary>الرف الأكبر (null لو رف أساسي أو الأكبر اتمسح).</summary>
    public Shelf? ParentOf(Shelf s) => s.ParentId == null ? null : Shelves.FirstOrDefault(x => x.Id == s.ParentId && x != s);
    public IEnumerable<Shelf> ShelvesIn(Shelf? s) => s == null ? Shelves.Where(x => ParentOf(x) == null) : Shelves.Where(x => x != s && ParentOf(x) == s);
    /// <summary>رف الكتاب (null = برا الرفوف أو الرف اتمسح).</summary>
    public Shelf? ShelfOf(Book b) => b.ShelfId == null ? null : Shelves.FirstOrDefault(x => x.Id == b.ShelfId);
    public IEnumerable<Book> BooksOn(Shelf? s) => s == null ? Books.Where(b => ShelfOf(b) == null) : Books.Where(b => b.ShelfId == s.Id);
    /// <summary>الرف وكل الرفوف اللي جواه.</summary>
    public IEnumerable<Shelf> ShelfTree(Shelf s)
    {
        var seen = new HashSet<string>();
        var stack = new Stack<Shelf>();
        stack.Push(s);
        while (stack.Count > 0)
        {
            var x = stack.Pop();
            if (!seen.Add(x.Id)) continue;
            yield return x;
            foreach (var c in ShelvesIn(x)) stack.Push(c);
        }
    }
    public IEnumerable<Book> AllBooksUnder(Shelf s)
    {
        var ids = ShelfTree(s).Select(x => x.Id).ToHashSet();
        return Books.Where(b => b.ShelfId != null && ids.Contains(b.ShelfId));
    }
    /// <summary>ينفع الرف ده يتحط جوه التاني؟ (مش جوه نفسه ولا جوه رف من اللي تحته)</summary>
    public bool CanNest(Shelf child, Shelf? parent) => parent == null || !ShelfTree(child).Contains(parent);

    [JsonIgnore] public IEnumerable<LectureGroup> AllGroups => Courses.SelectMany(c => c.Groups);
    [JsonIgnore] public IEnumerable<VideoItem> AllVideos => AllGroups.SelectMany(g => g.Videos);

    public LectureGroup? FindGroupOf(VideoItem video) => AllGroups.FirstOrDefault(g => g.Videos.Contains(video));
    public Course? FindCourseOf(LectureGroup group) => Courses.FirstOrDefault(c => c.Groups.Contains(group));
    public Course? FindCourseOf(VideoItem video) => Courses.FirstOrDefault(c => c.Groups.Any(g => g.Videos.Contains(video)));

    /// <summary>موضوع الكورس (null لو برا أي موضوع أو الموضوع اتمسح).</summary>
    public Topic? TopicOf(Course c) => c.TopicId == null ? null : Topics.FirstOrDefault(t => t.Id == c.TopicId);

    /// <summary>كورسات الموضوع بترتيبها في القايمة (null = الكورسات اللي برا أي موضوع).</summary>
    public IEnumerable<Course> CoursesOf(Topic? t) =>
        t == null ? Courses.Where(c => TopicOf(c) == null) : Courses.Where(c => c.TopicId == t.Id);

    /// <summary>
    /// مكان الكورس، بس لو المكان موجود وفي نفس موضوع الكورس.
    /// (لو حد نقل الكورس لموضوع تاني من نسخة قديمة، الكورس يرجع تحت موضوعه على طول.)
    /// </summary>
    public Place? PlaceOf(Course c)
    {
        if (c.PlaceId == null) return null;
        var p = Places.FirstOrDefault(x => x.Id == c.PlaceId);
        return p != null && p.TopicId == TopicOf(c)?.Id ? p : null;
    }

    public Topic? TopicOf(Place p) => p.TopicId == null ? null : Topics.FirstOrDefault(t => t.Id == p.TopicId);

    /// <summary>أماكن الموضوع بترتيبها (null = الأماكن اللي برا أي موضوع).</summary>
    public IEnumerable<Place> PlacesOf(Topic? t) =>
        t == null ? Places.Where(p => TopicOf(p) == null) : Places.Where(p => p.TopicId == t.Id);

    /// <summary>
    /// المصدر الأكبر بتاع المصدر الفرعي (null لو مصدر أساسي، أو لو الأكبر اتمسح أو في موضوع تاني،
    /// أو لو الأكبر نفسه فرعي — مستويين بس).
    /// </summary>
    public Place? ParentOf(Place p)
    {
        if (p.ParentId == null || p.ParentId == p.Id) return null;
        var parent = Places.FirstOrDefault(x => x.Id == p.ParentId);
        if (parent == null || parent.TopicId != p.TopicId || parent.ParentId != null && Places.Any(x => x.Id == parent.ParentId)) return null;
        return parent;
    }

    /// <summary>المصادر الأساسية في الموضوع (اللي مش جوه مصدر تاني).</summary>
    public IEnumerable<Place> TopPlacesOf(Topic? t) => PlacesOf(t).Where(p => ParentOf(p) == null);

    /// <summary>مصادر الموضوع بالترتيب اللي بتظهر بيه: كل مصدر أساسي وبعده الفرعية بتاعته (Depth = 1).</summary>
    public IEnumerable<(Place Place, int Depth)> OrderedPlacesOf(Topic? t)
    {
        foreach (var p in TopPlacesOf(t))
        {
            yield return (p, 0);
            foreach (var c in ChildrenOf(p)) yield return (c, 1);
        }
    }

    /// <summary>المصادر الفرعية جوه المصدر.</summary>
    public IEnumerable<Place> ChildrenOf(Place p) => Places.Where(x => x != p && ParentOf(x) == p);

    /// <summary>كورسات المكان بترتيبها (اللي فيه على طول، من غير المصادر الفرعية).</summary>
    public IEnumerable<Course> CoursesInPlace(Place p) => Courses.Where(c => c.PlaceId == p.Id && PlaceOf(c) == p);

    /// <summary>كل كورسات المصدر: اللي فيه على طول واللي في مصادره الفرعية.</summary>
    public IEnumerable<Course> AllCoursesUnder(Place p)
    {
        var ids = new HashSet<string>(ChildrenOf(p).Select(x => x.Id).Append(p.Id));
        return Courses.Where(c => c.PlaceId != null && ids.Contains(c.PlaceId) && PlaceOf(c) != null);
    }

    /// <summary>ينفع المصدر ده يتحط جوه المصدر ده؟ (مستويين بس، ومش جوه نفسه)</summary>
    public bool CanNest(Place child, Place parent) =>
        child != parent && ParentOf(parent) == null && !ChildrenOf(child).Any();

    /// <summary>يحط المصدر جوه مصدر تاني (أو يطلّعه منه لو null). بياخد موضوع الأكبر، وكورساته معاه.</summary>
    public void NestPlace(Place child, Place? parent)
    {
        if (parent != null && !CanNest(child, parent)) throw new InvalidOperationException("مستويان فقط من المصادر");
        if (parent != null && parent.TopicId != child.TopicId) MovePlace(child, TopicOf(parent));
        child.ParentId = parent?.Id;
        child.TouchInfo();
    }

    /// <summary>كورسات الموضوع اللي مش جوه أي مكان (بتظهر تحت الموضوع على طول).</summary>
    public IEnumerable<Course> DirectCoursesOf(Topic? t) => CoursesOf(t).Where(c => PlaceOf(c) == null);

    /// <summary>
    /// يحط الكورس في مكان (أو يطلعه منه لو null). الكورس بياخد موضوع المكان.
    /// </summary>
    public void MoveCourse(Course c, Topic? topic, Place? place)
    {
        c.TopicId = place != null ? place.TopicId : topic?.Id;
        c.PlaceId = place?.Id;
        c.TouchInfo();
    }

    /// <summary>ينقل المصدر لموضوع تاني، بمصادره الفرعية وكل الكورسات. بيبقى مصدر أساسي هناك.</summary>
    public void MovePlace(Place p, Topic? topic)
    {
        var family = ChildrenOf(p).Append(p).ToList();
        var courses = family.SelectMany(CoursesInPlace).ToList();
        if (ParentOf(p) != null) p.ParentId = null;
        foreach (var x in family) { x.TopicId = topic?.Id; x.TouchInfo(); }
        foreach (var c in courses) { c.TopicId = topic?.Id; c.TouchInfo(); }
    }

    /// <summary>
    /// يمسح المصدر: كورساته بتروح للمصدر الأكبر (لو فرعي) أو تحت الموضوع على طول،
    /// ومصادره الفرعية بتبقى مصادر أساسية.
    /// </summary>
    /// <param name="touch">
    /// false عند تطبيق حذف جاء من جهاز آخر في الدمج: تنتقل الكورسات بلا ختم جديد،
    /// فإن كان الجهاز الآخر نقلها إلى مكان جديد (وهو أحدث) يكسب نقله في الدمج بعدها.
    /// بالختم كان النقل الآلي إلى المكان الأب «أحدث» من نقل المستخدم فيكسبه ويعود إلى الجهاز الآخر.
    /// </param>
    public void RemovePlace(Place p, bool touch = true)
    {
        var parent = ParentOf(p);
        foreach (var c in Courses.Where(c => c.PlaceId == p.Id)) { c.PlaceId = parent?.Id; if (touch) c.TouchInfo(); }
        foreach (var child in ChildrenOf(p).ToList()) { child.ParentId = null; if (touch) child.TouchInfo(); }
        Places.Remove(p);
    }

    /// <summary>الموضوع والمصدر اللي الفولدر المتابَع بيحط فيهم كورساته الجديدة.</summary>
    public (Topic? Topic, Place? Place) TargetOf(LinkedFolder l)
    {
        var p = l.PlaceId == null ? null : Places.FirstOrDefault(x => x.Id == l.PlaceId);
        if (p != null) return (TopicOf(p), p);
        return (l.TopicId == null ? null : Topics.FirstOrDefault(t => t.Id == l.TopicId), null);
    }

    /// <summary>الفولدر المتابَع اللي الكورس جاي منه (null لو مش من فولدر متابَع).</summary>
    public LinkedFolder? LinkOf(Course c)
    {
        if (string.IsNullOrWhiteSpace(c.SourceFolder)) return null;
        string cp = FolderLink.Norm(c.SourceFolder);
        return Links.FirstOrDefault(l => { string lp = FolderLink.Norm(l.Path); return cp == lp || cp.StartsWith(lp + "\\") || cp.StartsWith(lp + "/"); });
    }

    /// <summary>
    /// ترقية: نسخ 4.1.30/4.1.31 كانت بتحفظ الفولدر المربوط على الموضوع أو المكان؛ دلوقتي كلهم في <see cref="Links"/>.
    /// </summary>
    public void MigrateLinks()
    {
        foreach (var t in Topics.Where(t => !string.IsNullOrWhiteSpace(t.SourceFolder)))
        {
            if (!Links.Any(l => FolderLink.Norm(l.Path) == FolderLink.Norm(t.SourceFolder!)))
                Links.Add(new LinkedFolder { Path = t.SourceFolder!, TopicId = t.Id, InfoUpdatedUtc = t.InfoUpdatedUtc });
            t.SourceFolder = null;
        }
        foreach (var p in Places)
        {
            foreach (string f in (p.SourceFolders ?? new()).Where(f => !string.IsNullOrWhiteSpace(f)))
                if (!Links.Any(l => FolderLink.Norm(l.Path) == FolderLink.Norm(f)))
                    Links.Add(new LinkedFolder { Path = f, TopicId = p.TopicId, PlaceId = p.Id, InfoUpdatedUtc = p.InfoUpdatedUtc });
            p.SourceFolders = null;
        }
    }

    /// <summary>المسار المقروء: «الموضوع › المصدر › الكورس».</summary>
    public string PathOf(Course c)
    {
        var parts = new List<string>();
        if (TopicOf(c) is { } t) parts.Add(t.Name);
        if (PlaceOf(c) is { } p)
        {
            if (ParentOf(p) is { } pp) parts.Add(pp.Name);
            parts.Add(p.Name);
        }
        parts.Add(c.Name);
        return string.Join(" › ", parts);
    }

    [JsonIgnore] public int GroupCount => Courses.Sum(c => c.Groups.Count);
    [JsonIgnore] public int VideoCount => Courses.Sum(c => c.VideoCount);
    [JsonIgnore] public int WatchedCount => Courses.Sum(c => c.WatchedCount);
    [JsonIgnore] public long TotalDurationMs => Courses.Sum(c => c.TotalDurationMs);
}

/// <summary>إعدادات البرنامج نفسه (مش الكورس).</summary>
/// <summary>تبويب مفتوح: دورة (والفيديو الحالي فيها) أو كتاب/سبورة/عرض.</summary>
public sealed class WorkTab
{
    public const string CourseKind = "course", BookKind = "book", LiveKind = "live";
    public string Kind { get; set; } = CourseKind;
    /// <summary>رقم الدورة أو الكتاب.</summary>
    public string Ref { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? GroupId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ItemPath { get; set; }
    /// <summary>الموضع داخل الجلسة (الصفحة أو الشريحة) — لكل مجموعة موضعها.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Page { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? PositionMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Title { get; set; }
    /// <summary>بث مباشر: «radio» أو «tv» (والرابط في ItemPath).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Stream { get; set; }

    public bool Same(WorkTab o) => Kind == o.Kind && Ref == o.Ref;
    /// <summary>نفس العنصر في محتويات الحصة: الكتاب بنفسه، والفيديو بملفه (دورة واحدة فيها فيديوهات كثيرة).</summary>
    public bool SameItem(WorkTab o) => Same(o) && (Kind != CourseKind || string.Equals(ItemPath, o.ItemPath, StringComparison.OrdinalIgnoreCase));
    public WorkTab Copy() => (WorkTab)MemberwiseClone();
}

/// <summary>التبويبات المفتوحة لمكتبة على هذا الجهاز.</summary>
public sealed class TabsState
{
    public List<WorkTab> Tabs { get; set; } = new();
    public int Active { get; set; } = -1;
    /// <summary>آخر تغيير على هذا الجهاز (للمقارنة بمساحة العمل الآتية من جهاز آخر).</summary>
    public DateTime UpdatedUtc { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? SessionId { get; set; }
}

/// <summary>
/// «كمّل من مكان ما وقفت»: آخر تبويبات مفتوحة في هذه المكتبة، محفوظة في المكتبة نفسها فتنتقل مع المزامنة إلى أجهزتك الأخرى.
/// المواضع (صفحة الكتاب، وثانية الفيديو) في الكتب والفيديوهات نفسها، والمحفوظ هنا القائمة والتبويب النشط والجهاز والوقت. الأحدث يكسب.
/// </summary>
public sealed class LibraryWorkspace
{
    public List<WorkTab> Tabs { get; set; } = new();
    public int Active { get; set; } = -1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? SessionId { get; set; }
    public string Device { get; set; } = "";
    public DateTime UpdatedUtc { get; set; }
}

/// <summary>جلسة مذاكرة (أو حصة للمعلم): تبويبات محفوظة باسم بمواضعها، وخطة وواجب.</summary>
public sealed class StudySession
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ClassId { get; set; }
    public List<WorkTab> Tabs { get; set; } = new();
    /// <summary>مواضع البداية (عند إنشاء الحصة) — أول حصة لفصل آخر بنفس الملفات تبدأ منها.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<WorkTab>? StartTabs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Plan { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Homework { get; set; }
    /// <summary>التسجيلات التي صُوّرت أثناء الجلسة (مسارات الفيديو) — تُصدَّر بالفصول.</summary>
    public List<string> Recordings { get; set; } = new();
    /// <summary>«شرح حصة»: حزمة جاهزة (سبورة ودفتر وعروض وكتب وفيديوهات) وقائمة محتويات ثابتة.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Lesson { get; set; }
    /// <summary>محتويات الحصة: كل ما فُتح أو أُضيف أثناءها — يبقى حتى لو أُغلق تبويبه (ويُصدَّر كله).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<WorkTab>? Items { get; set; }
    /// <summary>سبورة الحصة الأساسية، ودفترها ومقطعها فيه (مقطع جديد لكل حصة في دفتر الفصل).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? BoardId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? NotebookId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? NotebookSection { get; set; }
    /// <summary>محاضرة الحصة داخل دورة «حصصي»: فيديوهات المعلم وروابط يوتيوب وتسجيلات الشاشة.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? GroupId { get; set; }
    /// <summary>رف الحصة: «حصصي ← المجموعة ← الحصة» — فيه سبوراتها وعروضها وكتبها التي أُضيفت لها.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ShelfId { get; set; }
    /// <summary>حصة مستلَمة من ملف: رقمها عند المعلم (لإعادة الفتح: تحديث أو نسخة جديدة).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? LessonId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ImportedFrom { get; set; }
    public bool Done { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastOpenedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>حصة مستلَمة من ملف: مكتبتها على هذا الجهاز.</summary>
public sealed class ReceivedLesson
{
    public string Name { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? LessonId { get; set; }
    public string Path { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? From { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Homework { get; set; }
    /// <summary>وقت تصدير الملف عند المعلم: الملف نفسه مرة ثانية يفتح هذه النسخة بلا سؤال، والأحدث يُسأل عنه.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Created { get; set; }
    /// <summary>مجموعة الحصة عند المعلم (للتمييز بين حصتين بالاسم نفسه).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Class { get; set; }
    public DateTime OpenedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>موعد أسبوعي لمجموعة: اليوم (0 = الأحد) والساعة والمدة.</summary>
public sealed class ClassSlot
{
    public int Day { get; set; }
    public string Start { get; set; } = "08:00";
    public int Minutes { get; set; } = 45;

    public TimeSpan StartTime => TimeSpan.TryParse(Start, System.Globalization.CultureInfo.InvariantCulture, out var t) ? t : TimeSpan.Zero;
}

/// <summary>للمعلم: مجموعة أو صف، وجدوله الأسبوعي، وحصته الحالية (وفيها موضعه في كل ملف).</summary>
public sealed class ClassGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public List<ClassSlot> Schedule { get; set; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? CurrentSessionId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Note { get; set; }
    /// <summary>دفتر الفصل: مقطع جديد فيه لكل «شرح حصة».</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? NotebookId { get; set; }
    /// <summary>رف المجموعة داخل «حصصي»: فيه دفترها ورفوف حصصها.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ShelfId { get; set; }
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>حساب Google المسجَّل في «مسار» على هذا الجهاز (المزامنة عبر Drive الخاص بالمستخدم).</summary>
public sealed class GoogleAccountInfo
{
    public string Subject { get; set; } = "";
    public string Email { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>رمز التجديد مشفّرًا بحساب ويندوز (DPAPI): لا يُقرأ على جهاز آخر.</summary>
    public string RefreshTokenProtected { get; set; } = "";
    /// <summary>دخل بكود من الهاتف (معرّف الشاشات المشتركة).</summary>
    public bool Device { get; set; }
    /// <summary>جهاز مشترك (شاشة فصل، معمل): الخروج يمسح ملفات الحساب من الجهاز، ويخرج تلقائيًا عند الإغلاق أو بعد مدة بلا استخدام.</summary>
    public bool SharedDevice { get; set; }
    public DateTime SignedInUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastSyncUtc { get; set; }
    /// <summary>جهاز مشترك: خروج تلقائي (إغلاق أو بلا استخدام) تعذّر فيه رفع آخر التغييرات — لم يُمسح شيء، ويكتمل الخروج عند أول رفع ناجح.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool PendingSignOut { get; set; }
    /// <summary>هذا الجهاز يزامن «خطتي» مع تقويم Google (مُنحت صلاحية التقويم).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool CalendarSync { get; set; }
    /// <summary>رمز هذا الجهاز يحمل صلاحية التقويم (لـ«خطتي» أو لتنبيه الصلاة على البريد).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool CalendarScope { get; set; }
    public DateTime? CalendarSyncedUtc { get; set; }
    /// <summary>الجهاز المشترك: رمز التجديد في الذاكرة فقط، لا يُكتب على القرص (إن انطفأ الجهاز ضاع الرمز معه، فلا يدخل به أحد بعده).</summary>
    [JsonIgnore] public string? MemoryToken { get; set; }
    [JsonIgnore]
    public string RefreshToken
    {
        get => SharedDevice ? MemoryToken ?? "" : SecretStore.Unprotect(RefreshTokenProtected);
        set { if (SharedDevice) { MemoryToken = value; RefreshTokenProtected = ""; } else RefreshTokenProtected = SecretStore.Protect(value); }
    }
}

public sealed class AppSettings
{
    /// <summary>حساب Google المسجَّل (null = لا حساب).</summary>
    public GoogleAccountInfo? Account { get; set; }
    /// <summary>جهاز مشترك خرج منه حساب: جلسات المنصات (يوديمي وغيرها) في المتصفح الداخلي تُمسح عند التشغيل التالي.</summary>
    public bool WipeWebViewOnStart { get; set; }

    /// <summary>«التنظيف والمساحة»: تنظيف الملفات المؤقتة تلقائيًا كل أسبوع عند فتح البرنامج.</summary>
    public bool CleanupAuto { get; set; }
    /// <summary>آخر تنظيف (يدوي أو تلقائي).</summary>
    public DateTime? CleanupLastUtc { get; set; }
    /// <summary>مجموع ما وفّره التنظيف حتى الآن (بايت).</summary>
    public long CleanupFreedTotal { get; set; }

    /// <summary>«أسعار الصرف»: العملة المفضلة التي تُحسب بها القائمة (null = عملة بلد المستخدم من Windows).</summary>
    public string? CurrencyBase { get; set; }
    /// <summary>العملات المثبّتة بالنجمة أعلى القائمة، بترتيب إضافتها.</summary>
    public List<string> CurrencyPins { get; set; } = new() { "USD", "EUR", "GBP", "SAR", "EGP", "AED", "KWD" };
    /// <summary>آخر تحويل: من عملة، وإلى عملة، والمبلغ.</summary>
    public string? CurrencyFrom { get; set; }
    public string? CurrencyTo { get; set; }
    public string CurrencyAmount { get; set; } = "1";

    /// <summary>التبويبات المفتوحة لكل مكتبة (المفتاح = مسار ملف المكتبة).</summary>
    public Dictionary<string, TabsState> OpenTabs { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// ثيم البرنامج: auto (حسب ويندوز) / dark / light / blue / sepia. null = لسه ما اتحددش:
    /// بيتحدد عند أول تشغيل (تثبيت جديد = auto، نسخة قديمة = dark).
    /// </summary>
    public string? Theme { get; set; }
    /// <summary>اتعرض تنبيه «فيه ثيمات جديدة» (مرة واحدة لمستخدمي النسخ القديمة).</summary>
    public bool ThemeHintShown { get; set; }

    /// <summary>خط فاصل بين كل الموضوعات في الشجرة.</summary>
    public bool TopicSeparators { get; set; }
    /// <summary>الصفحة بتتحسب «اتقرت» لو فضلت قدامك الثواني دي.</summary>
    public int ReadSeconds { get; set; } = 10;
    /// <summary>هدف القراية اليومي بالصفحات (0 = من غير هدف).</summary>
    public int DailyPagesGoal { get; set; }
    /// <summary>لون صفحات القارئ: normal / night / sepia.</summary>
    public string ReaderTheme { get; set; } = "normal";
    /// <summary>أدوات الشرح: ألوان كل قلم ومقاسه، آخر الألوان، الأختام و«ملصقاتي» (JSON بيكتبه القارئ).</summary>
    public string? InkPrefs { get; set; }
    // 4.3.138: نوشن أُزيل من البرنامج. مفتاحه المشفّر وصفحته وإعداد التحديث كانت هنا: لم تعد تُقرأ، وتسقط من ملف الإعدادات عند أول حفظ.

    /// <summary>جودة دروس المنصات (يوديمي، كلاسيرا…): أعلى جودة لحد الرقم ده (9999 = أعلى المتاح، 0 = سيبها للموقع).</summary>
    public int WebQualityCap { get; set; } = 9999;
    /// <summary>اللوحة الجانبية: library (الكورسات) أو books (الكتب).</summary>
    public string SideView { get; set; } = "library";

    public string? LastLibraryPath { get; set; }
    public List<string> RecentFiles { get; set; } = new();
    /// <summary>مكتبات رفض المستخدم جمعها في مجلد واحد (لا يُعرض عليه ذلك ثانية تلقائيًا).</summary>
    public List<string> PackageDeclined { get; set; } = new();

    /// <summary>
    /// لما البرنامج يفتح: false (الافتراضي) = يفتح فاضي وتختار المكتبة من «مكتباتك» أو «فتح مكتبة»؛ true = يفتح آخر مكتبة على طول.
    /// </summary>
    public bool OpenLastLibraryOnStart { get; set; }
    /// <summary>زر الإغلاق (×) يُبقي «مسار» يعمل بجوار الساعة: الأذان ونافذته والتذكير تعمل والنافذة مغلقة. «خروج» من أيقونته يغلقه فعلًا.</summary>
    public bool CloseToTray { get; set; } = true;
    /// <summary>ظهرت رسالة «مسار ما زال يعمل بجوار الساعة» أول مرة.</summary>
    public bool TrayHintShown { get; set; }
    /// <summary>درجة الحرارة في الرئيسية وأعلى الشريط (لمدينة المواقيت).</summary>
    public bool ShowWeather { get; set; } = true;
    /// <summary>آخر قراءة للطقس: تظهر فور الفتح، وبلا إنترنت حتى 3 ساعات.</summary>
    public WeatherNow? Weather { get; set; }
    /// <summary>داخل بحساب Google على جهاز شخصي: البرنامج يفتح على آخر مكتبة (وتبويباتها) ولو كان الخيار السابق معطّلًا.</summary>
    public bool OpenLastWhenSignedIn { get; set; } = true;

    /// <summary>«عبادتي»: المدينة وطريقة الحساب والتذكير (على هذا الجهاز).</summary>
    public IbadaSettings Ibada { get; set; } = new();

    /// <summary>
    /// المكتبة اللي كانت مفتوحة لما البرنامج قفل عشان يثبّت تحديث: بتتفتح مرة واحدة بعد التحديث
    /// (المثبّت بيشغّل البرنامج من غير ملف). null = مفيش.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReopenAfterUpdate { get; set; }
    public DateTime ReopenAfterUpdateUtc { get; set; }

    /// <summary>الصوت من 0 لـ 200 (أكتر من 100 = تضخيم).</summary>
    public int Volume { get; set; } = 80;

    /// <summary>توحيد مستوى الصوت (فلتر normvol في VLC) — بيتطبق بعد إعادة التشغيل.</summary>
    public bool NormalizeAudio { get; set; }

    /// <summary>الصوت والمؤثرات والميكسر (منذ 4.3.149 بدل normvol).</summary>
    public LecturePlayer.Data.AudioFx.AudioFxSettings AudioFx { get; set; } = new();

    /// <summary>
    /// فك الفيديو بكارت الشاشة (d3d11va). مطفأ افتراضيًا منذ 4.3.137: مع بعض كروت الشاشة تتشوّه الصورة
    /// (مربعات وتلطيخ) عند الإيقاف المؤقت أو القفز أو أخذ لقطة. الفك بالمعالج أثبت، والتكلفة صغيرة لفيديوهات المحاضرات.
    /// </summary>
    public bool HardwareDecoding { get; set; }

    public bool AlwaysOnTop { get; set; }
    /// <summary>الوقت تحت الفيديو: true = المدة كلها، false = الباقي.</summary>
    public bool TimeShowsTotal { get; set; }

    /// <summary>
    /// تحويل مسارات خاص بالجهاز ده: لو الكورس على الجهاز ده في مكان غير المكتوب في القائمة
    /// (مثلًا D:\Courses على اللابتوب و E:\Study على جهاز الشغل).
    /// </summary>
    public List<PathMapping> PathMappings { get; set; } = new();

    /// <summary>فيديوهات يوتيوب المتنزلة على الجهاز ده: الرابط ← الملف.</summary>
    public Dictionary<string, string> OfflineFiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>فيديوهات يوتيوب لم تعد في قائمتها (حُذفت أو صارت خاصة) عند آخر تحديث — مفتاح PlaylistSync.Key. حذف نسختها المنزّلة نهائي.</summary>
    public HashSet<string> GoneOnline { get; set; } = new(StringComparer.Ordinal);

    // ---------- التنزيل من يوتيوب ----------
    /// <summary>آخر اختيارات في شاشة التنزيل (بتتفتكر للمرة الجاية).</summary>
    public DownloadKind DownloadKind { get; set; } = DownloadKind.Mp4;
    public int DownloadMaxHeight { get; set; } = 720;
    public int DownloadMp3Kbps { get; set; } = 192;
    public bool DownloadEmbedCover { get; set; } = true;
    public bool DownloadChapters { get; set; } = true;
    public bool DownloadSubtitles { get; set; }
    /// <summary>فولدر الحفظ (فاضي = Downloads\مسار).</summary>
    public string DownloadFolder { get; set; } = "";
    /// <summary>آخر فولدر اتحفظ فيه «حفظ في مكتبة جديدة».</summary>
    public string ExportFolder { get; set; } = "";
    /// <summary>آخر مجلد حُفظ فيه ملف حصة عند «إنهاء الحصة».</summary>
    public string LessonSaveFolder { get; set; } = "";
    /// <summary>«حصص فتحتها»: الحصص المستلَمة من ملفات (كل حصة في مكتبتها) — تُفتح مرة أخرى من غير الملف المضغوط.</summary>
    public List<ReceivedLesson> ReceivedLessons { get; set; } = new();
    /// <summary>المكتبة التي يعود إليها البرنامج عند إغلاق حصة مستلَمة أو إنهاء حصة في «مكتبة الحصص».</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? LessonReturnLibrary { get; set; }
    /// <summary>كام تنزيل مع بعض (1 أو 2) — يوتيوب بيبطّأ اللي بينزّل كتير مع بعض.</summary>
    public int DownloadParallel { get; set; } = 1;
    /// <summary>تنبيه الحقوق اتعرض مرة.</summary>
    public bool DownloadNoticeShown { get; set; }
    /// <summary>تنزيلات ماخلصتش (بتكمّل في التشغيل الجاي من مكان ماوقفت).</summary>
    public List<PendingDownload> PendingDownloads { get; set; } = new();

    /// <summary>صورة معاينة لما تقف بالماوس على شريط التقديم (محتاجة ffmpeg).</summary>
    public bool SeekPreview { get; set; } = true;

    /// <summary>مستودع GitHub للتحديثات (owner/repo) — فاضي = مفيش تحقق.</summary>
    public string UpdateRepo { get; set; } = "";
    public bool CheckUpdates { get; set; } = true;
    /// <summary>إصدار المستخدم قال «تخطّاه» (مايتعرضش تاني لوحده).</summary>
    public string SkippedUpdate { get; set; } = "";
    /// <summary>آخر إصدار اشتغل على الجهاز ده (عشان نقول «اتحدّث ✓» بعد التحديث).</summary>
    public string LastRunVersion { get; set; } = "";
    /// <summary>
    /// الوضع المتقدم: كل الأدوات (الذكاء الاصطناعي، معمل الكود، التركيز، الإحصائيات…).
    /// null = لسه ماتحددش (أول تشغيل بعد التحديث): المستخدم الجديد بيبدأ بسيط، والقديم متقدم.
    /// </summary>
    public bool? AdvancedMode { get; set; }
    /// <summary>الجولة التعريفية اتعرضت قبل كده.</summary>
    public bool TourShown { get; set; }
    public float Rate { get; set; } = 1f;
    public bool AutoPlayNext { get; set; } = true;
    /// <summary>التكرار بعد ما الفيديو يخلص: 0 = من غير، 1 = الفيديو ده، 2 = المحاضرة كلها (من أولها تاني).</summary>
    public int RepeatMode { get; set; }
    public bool ContinueToNextGroup { get; set; } = false;
    public bool ResumePosition { get; set; } = true;

    /// <summary>أعلى جودة لفيديوهات النت (0 = أعلى حاجة متاحة).</summary>
    public int OnlineMaxHeight { get; set; } = 1080;
    /// <summary>كوكيز متصفح لـ yt-dlp (firefox / chrome / edge / brave / opera)، فاضي = من غير. على الجهاز ده بس.</summary>
    public string OnlineCookiesBrowser { get; set; } = "";

    /// <summary>لو الرابط فيه فيديو وقائمة تشغيل مع بعض: هات القائمة كلها.</summary>
    public bool WholePlaylist { get; set; } = true;
    /// <summary>آخر أماكن الإضافة من «بحث في يوتيوب» (g:/c:/p:/t:معرّف، أو lib).</summary>
    public List<string> YtRecent { get; set; } = new();
    /// <summary>«إخفاء ›» في قائمة القنوات: البث القادم يبدأ والقائمة مخفية (F6 أو «بث» يُظهرها).</summary>
    public bool LivePanelHidden { get; set; }
    /// <summary>قنوات فشل تشغيلها (المعرّف ← وقت الفشل): علامة ⚠ في القائمة وPageDown يتخطاها، لمدة يوم أو حتى تعمل.</summary>
    public Dictionary<string, DateTime> LiveBroken { get; set; } = new();
    /// <summary>آخر القنوات التي شُغّلت (الأحدث أولًا، 15 بحد أقصى): تبويب «🕘 الأخيرة» في قائمة القنوات. على هذا الجهاز فقط.</summary>
    public List<LiveChannel> LiveRecent { get; set; } = new();
    /// <summary>«🌐 مواقعي»: آخر المواقع المفتوحة (المعرّفات، الأحدث أولًا، 15 بحد أقصى). على هذا الجهاز فقط.</summary>
    public List<string> SitesRecent { get; set; } = new();
    /// <summary>تبويب لوحة «مواقعي» الأخير: fav أو recent أو all.</summary>
    public string SitesTab { get; set; } = "";
    /// <summary>المجموعات المطوية في لوحة «مواقعي» (على هذا الجهاز).</summary>
    public List<string> SitesCollapsed { get; set; } = new();
    /// <summary>تبويبات المواقع المفتوحة: تعود عند فتح البرنامج المرة القادمة (على هذا الجهاز).</summary>
    public List<SiteTabState> SiteTabs { get; set; } = new();
    /// <summary>مانع الإعلانات في متصفح المواقع (uBlock Origin Lite) مفعّل. الاستثناءات لكل موقع في المكتبة (تتزامن).</summary>
    public bool SitesAdBlock { get; set; } = true;
    /// <summary>VPN للمواقع فقط: off، أو builtin (المدمج: WARP وTor، <see cref="VpnEngine"/>)، أو custom (<see cref="SitesProxy"/>).
    /// القيمة القديمة warp (برنامج WARP على الجهاز، من 4.3.176) تبقى تعمل كما هي.</summary>
    public string SitesVpn { get; set; } = "off";
    /// <summary>دولة الـVPN المدمج: فارغ = الأسرع (WARP)، أو رمز دولة (Tor).</summary>
    public string SitesVpnCountry { get; set; } = "";
    /// <summary>منفذ البروكسي المحلي للـVPN المدمج (127.0.0.1 فقط).</summary>
    public int SitesVpnPort { get; set; } = 40801;
    /// <summary>وافق المستخدم على شروط خدمة Cloudflare WARP (يُطلب مرة قبل أول تشغيل).</summary>
    public bool SitesVpnConsent { get; set; }
    /// <summary>زر VPN ظاهر في شريط المتصفح وفي الصفحة الجديدة وهو متوقف. مخفي افتراضيًا (ملاحظات المستخدمين 2026-12-18):
    /// يظهر حين يفعّله المستخدم من «إعدادات المتصفح»، أو ما دام الـVPN مختارًا.</summary>
    public bool SitesVpnButton { get; set; }
    /// <summary>مصادر المفضلات التي استُورد منها (على هذا الجهاز): لتحديثها لاحقًا بآخر ما في المتصفح.</summary>
    public List<SiteImportMemory> SitesImports { get; set; } = new();
    /// <summary>بروكسي المستخدم للمواقع: http://مضيف:منفذ أو socks5://مضيف:منفذ (اسم المستخدم وكلمة المرور تُطلب عند أول اتصال).</summary>
    public string SitesProxy { get; set; } = "";
    /// <summary>منفذ البروكسي المحلي لبرنامج WARP (40000 افتراضيًا عنده).</summary>
    public int SitesWarpPort { get; set; } = 40000;
    /// <summary>DNS آمن (DNS عبر HTTPS) لمتصفح المواقع.</summary>
    public bool SitesSecureDns { get; set; } = true;
    /// <summary>إذن ولي الأمر للـVPN على هذا الجهاز (نسخة منه في المكتبة تصل لأجهزة الحساب).</summary>
    public BrowserGuard Guard { get; set; } = new();
    /// <summary>بعد خمس محاولات رمز خاطئة: لا محاولة قبل هذا الوقت.</summary>
    public DateTime? GuardLockUntilUtc { get; set; }
    /// <summary>نُقلت جلسات الدخول من ملف «sites» القديم (داخل بيئة البرنامج المشتركة) إلى بيئة المواقع المستقلة.</summary>
    public bool SitesProfileMoved { get; set; }

    // ---------- تتبع المذاكرة (المرحلة 2) ----------
    /// <summary>هدف المذاكرة اليومي بالدقايق.</summary>
    public int DailyGoalMinutes { get; set; } = 60;


    /// <summary>تقويم «خطتي»: آخر عرض (dayGridMonth أو timeGridWeek أو timeGridDay أو listWeek)، وإخفاء المكتبة الجانبية.</summary>
    public string? CalendarView { get; set; }
    public bool CalendarSideHidden { get; set; }

    /// <summary>آخر إصدار بنى فيه البرنامج فهرس إضافات VLC بنفسه لأن الفتح كان بطيئًا (مرة لكل إصدار).</summary>
    public string? VlcCacheBuiltFor { get; set; }

    /// <summary>تذكير يومي لو مخلصتش الهدف (وقت محلي "HH:mm"، فاضي = مفيش).</summary>
    public string ReminderTime { get; set; } = "21:00";
    public bool RemindersEnabled { get; set; } = true;
    public int PomodoroWorkMinutes { get; set; } = 25;
    public int PomodoroBreakMinutes { get; set; } = 5;

    /// <summary>وقف الفيديو تلقائيًا لما وقت البريك ييجي.</summary>
    public bool PomodoroPausesVideo { get; set; } = true;

    /// <summary>فلتر الكورسات في القايمة: all / active / planned / paused / done / tag:اسم.</summary>
    public string CourseFilter { get; set; } = "all";

    // ---------- الذكاء الاصطناعي (المرحلة 3) ----------
    /// <summary>مفتاح Claude متشفّر بحساب الويندوز (DPAPI). الإعدادات دي خاصة بالجهاز ومش بتتزامن.</summary>
    public string ClaudeApiKeyProtected { get; set; } = "";

    /// <summary>حسابات Moodle (مهارة تك…) على الجهاز ده — التوكن متشفّر بحساب الويندوز ومابيتزامنش.</summary>
    public List<MoodleAccount> MoodleAccounts { get; set; } = new();
    public string? MoodleLastSite { get; set; }

    [JsonIgnore]
    public string ClaudeApiKey
    {
        get => SecretStore.Unprotect(ClaudeApiKeyProtected);
        set => ClaudeApiKeyProtected = SecretStore.Protect(value?.Trim());
    }

    /// <summary>موديل Claude (اسم قديم، بيفضل عشان الإعدادات الموجودة).</summary>
    public string AiModel { get; set; } = ClaudeClient.DefaultModel;

    /// <summary>المزوّد المختار: claude / openai / gemini / openrouter / ollama / custom.</summary>
    public string AiProvider { get; set; } = AiProviders.ClaudeId;

    /// <summary>مفاتيح باقي المزوّدين، كل واحد متشفّر بـ DPAPI زي مفتاح Claude.</summary>
    public Dictionary<string, string> AiKeysProtected { get; set; } = new();
    /// <summary>الموديل المختار لكل مزوّد غير Claude.</summary>
    public Dictionary<string, string> AiModels { get; set; } = new();
    /// <summary>عنوان الخادم لما المستخدم يغيّره (Ollama على جهاز تاني، أو خادم مخصص).</summary>
    public Dictionary<string, string> AiBaseUrls { get; set; } = new();

    public string GetAiKey(string provider) =>
        provider == AiProviders.ClaudeId ? ClaudeApiKey
        : AiKeysProtected.TryGetValue(provider, out var v) ? SecretStore.Unprotect(v) : "";

    public void SetAiKey(string provider, string? key)
    {
        if (provider == AiProviders.ClaudeId) { ClaudeApiKey = key ?? ""; return; }
        if (string.IsNullOrWhiteSpace(key)) AiKeysProtected.Remove(provider);
        else AiKeysProtected[provider] = SecretStore.Protect(key.Trim());
    }

    public string GetAiModel(string provider) =>
        provider == AiProviders.ClaudeId ? AiModel
        : AiModels.TryGetValue(provider, out var m) && !string.IsNullOrWhiteSpace(m) ? m
        : AiProviders.Find(provider).DefaultModel;

    public void SetAiModel(string provider, string? model)
    {
        string m = string.IsNullOrWhiteSpace(model) ? AiProviders.Find(provider).DefaultModel : model.Trim();
        if (provider == AiProviders.ClaudeId) AiModel = m;
        else AiModels[provider] = m;
    }

    public string GetAiBaseUrl(string provider) =>
        AiBaseUrls.TryGetValue(provider, out var u) && !string.IsNullOrWhiteSpace(u) ? u : AiProviders.Find(provider).BaseUrl;

    public void SetAiBaseUrl(string provider, string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Trim() == AiProviders.Find(provider).BaseUrl) AiBaseUrls.Remove(provider);
        else AiBaseUrls[provider] = url.Trim();
    }

    /// <summary>حد التوكنز في الشهر (0 = من غير حد).</summary>
    public long AiMonthlyTokenCap { get; set; } = 2_000_000;
    public string AiUsageMonth { get; set; } = "";
    public long AiUsageTokens { get; set; }

    /// <summary>موديل whisper للتفريغ على الجهاز: base / small / medium.</summary>
    public string WhisperModel { get; set; } = "small";

    /// <summary>لغة التفريغ: auto / ar / en.</summary>
    public string TranscriptLanguage { get; set; } = "auto";

    /// <summary>اعرض النص كترجمة على الفيديو لما يكون موجود.</summary>
    public bool ShowTranscriptAsSubtitle { get; set; }

    // ---------- أفكار جريئة (المرحلة 4) ----------
    /// <summary>تخطي فترات السكوت تلقائيًا (فيديوهات على الجهاز، محتاج ffmpeg).</summary>
    public bool SkipSilence { get; set; }

    /// <summary>إجمالي الوقت اللي اتوفر من تخطي السكوت (ثواني).</summary>
    public long SilenceSavedSeconds { get; set; }

    /// <summary>وضع التركيز: احجب المواقع دي (محتاج صلاحية مسؤول مرة عند البداية ومرة عند النهاية).</summary>
    public bool FocusBlockSites { get; set; }
    public List<string> FocusSites { get; set; } = FocusBlocker.DefaultSites.ToList();
    public int FocusMinutes { get; set; } = 50;

    /// <summary>اعرض «اللي فات» لما ترجع لكورس بعد عدد الأيام دي (0 = لأ).</summary>
    public int RecapAfterDays { get; set; } = 3;

    /// <summary>فلتر الموضوع في الشاشة الرئيسية (فاضي = كل المواضيع، "-" = من غير موضوع).</summary>
    public string HomeTopicFilter { get; set; } = "";

    /// <summary>فلتر الموضوع في شاشة الإحصائيات.</summary>
    public string StatsTopicFilter { get; set; } = "";

    /// <summary>تحديث قوائم يوتيوب تلقائيًا (جلب الفيديوهات الجديدة) كل كام ساعة.</summary>
    public bool AutoSyncPlaylists { get; set; } = true;
    public int PlaylistSyncHours { get; set; } = 12;

    public int SidePanelWidth { get; set; } = 400;
    public bool SidePanelVisible { get; set; } = true;
    /// <summary>لوحة العلامات والملاحظات مفتوحة؟ (مقفولة افتراضيًا عشان الشجرة تاخد المساحة)</summary>
    public bool NotesExpanded { get; set; }

    public int WindowX { get; set; }
    public int WindowY { get; set; }
    public int WindowWidth { get; set; }
    public int WindowHeight { get; set; }
    public bool Maximized { get; set; }
}

/// <summary>تنزيل محفوظ عشان يكمّل بعد قفل البرنامج.</summary>
public sealed class PendingDownload
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public DownloadKind Kind { get; set; }
    public int MaxHeight { get; set; }
    public int Mp3Kbps { get; set; } = 192;
    public bool EmbedCover { get; set; } = true;
    public bool EmbedChapters { get; set; } = true;
    public bool Subtitles { get; set; }
    public string OutDir { get; set; } = "";
    public string Template { get; set; } = "";
    /// <summary>رابط فيديو المكتبة (لو التنزيل «جوه المكتبة»): الملف بيتربط بيه.</summary>
    public string? LibraryUrl { get; set; }
    public long EstimatedBytes { get; set; }
}

public sealed class PathMapping
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";
}

/// <summary>أختام التعديل للدمج بين الأجهزة.</summary>
/// <summary>تبويب موقع مفتوح (يُحفظ ليعود عند الفتح التالي).</summary>
public sealed class SiteTabState
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string? SiteId { get; set; }
}

public static class Stamp
{
    /// <summary>الوقت الحالي، أو بعد الختم السابق بلحظة إن كان السابق في المستقبل: الختم لا يرجع إلى الوراء.</summary>
    public static DateTime Next(DateTime previous)
    {
        var now = DateTime.UtcNow;
        return previous >= now ? previous.AddTicks(1) : now;
    }
}
