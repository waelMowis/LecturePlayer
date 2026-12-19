// الشاشة 2: الرئيسية — الصلاة القادمة، تابع من حيث توقفت، خطة اليوم، أزرار سريعة.
import { Pressable, View } from "react-native";
import { router } from "expo-router";
import { useTheme } from "../../theme/ThemeContext";
import { useLibrary } from "../../data/LibraryContext";
import { resumePoint, courseColor, courseInitials, fmtClock } from "../../data/library";
import { fmtCountdown, fmtGregorian, fmtHijri, fmtTime, greeting, nextPrayer, prayersFor, defaultCity } from "../../data/prayer";
import { demoEvents, occurrencesOn } from "../../data/calendar";
import { Bar, Btn, Card, Cover, Divided, Icon, IconBtn, Row, Strong, SyncBadge, Txt } from "../../ui/kit";
import type { IconName } from "../../ui/iconPaths";
import { Screen } from "../../ui/Screen";
import { useNow } from "../../ui/useNow";
import { agoLabel, lectureTitle, shortName } from "../../ui/format";

export default function Home() {
  const { t } = useTheme();
  const { lib, account, mode, busy, refresh } = useLibrary();
  const now = useNow();
  const first = (account?.name ?? (mode === "demo" ? "وائل" : "")).split(" ")[0];
  const np = nextPrayer(now);
  const five = prayersFor(now).filter(p => p.key !== "sunrise");
  const resume = lib ? resumePoint(lib) : null;
  const events = mode === "demo" ? demoEvents(now) : ((lib?.calendar as never) ?? []);
  const today = occurrencesOn(events, now).slice(0, 4);

  return (
    <Screen refreshing={busy} onRefresh={mode === "drive" ? refresh : undefined}>
      <Row>
        <View style={{ flex: 1 }}>
          <Txt size={12} muted>{fmtGregorian(now)} · {fmtHijri(now)}</Txt>
          <Txt size={27} w={700} color={t.strong} style={{ lineHeight: 34 }}>{greeting(now)}{first ? ` يا ${first}` : ""}</Txt>
        </View>
        <IconBtn name="search" onPress={() => router.push("/soon?f=search")} />
      </Row>

      <Card onPress={() => router.navigate("/ibada")}>
        <Row>
          <View style={{ flex: 1 }}>
            <Txt size={12} muted>الصلاة القادمة · {defaultCity.name}</Txt>
            <Strong size={18}>{np.name} {fmtTime(np.time)}</Strong>
          </View>
          <View style={{ alignItems: "flex-end" }}>
            <Txt w={700} size={30} color={t.strong} ltr style={{ lineHeight: 34 }}>{fmtCountdown(np.time.getTime() - now.getTime())}</Txt>
            <Txt size={12} muted>دقيقة متبقية</Txt>
          </View>
        </Row>
        <View style={{ flexDirection: "row", marginTop: 12 }}>
          {five.map(p => {
            const past = p.time <= now && p.key !== np.key, nx = p.key === np.key;
            return (
              <View key={p.key} style={{ flex: 1, alignItems: "center", paddingVertical: 6, borderRadius: 10, backgroundColor: nx ? t.tint : "transparent" }}>
                <Txt size={11.5} color={past ? t.muted : t.text}>{p.name}</Txt>
                <Txt size={13} w={past ? 500 : 600} color={past ? t.muted : t.strong}>{fmtTime(p.time, false)}</Txt>
              </View>
            );
          })}
        </View>
      </Card>

      {resume ? (
        <Card>
          <Row>
            <Strong size={15} style={{ flex: 1 }}>تابع من حيث توقفت</Strong>
            <SyncBadge label={agoLabel(resume.video.updatedUtc, now)} />
          </Row>
          <Row style={{ marginTop: 12 }}>
            <Cover label={courseInitials(resume.course.name)} color={courseColor(resume.course, lib!)} size={64} fontSize={17} />
            <View style={{ flex: 1 }}>
              <Strong lines={1} ltr>{lectureTitle(resume.video.title)}</Strong>
              <Txt size={12} muted lines={1}>{shortName(resume.course.name)} · توقفت عند {fmtClock(resume.video.lastPositionMs)} من {fmtClock(resume.video.durationMs)}</Txt>
              <View style={{ marginTop: 8 }}><Bar pct={(resume.video.lastPositionMs / Math.max(1, resume.video.durationMs)) * 100} /></View>
            </View>
          </Row>
          <Btn primary icon="play" title="كمّل المشاهدة" style={{ marginTop: 14 }} onPress={() => router.push(`/course/${resume.course.id}`)} />
        </Card>
      ) : (
        <Card><Strong>ابدأ أول محاضرة</Strong><Txt size={12} muted>اختر دورة من «دوراتي» وسنتذكر مكانك فيها.</Txt></Card>
      )}

      <Card style={{ paddingTop: 10, paddingBottom: 4 }}>
        <Row>
          <Strong size={15} style={{ flex: 1 }}>خطة اليوم</Strong>
          <Pressable onPress={() => router.navigate("/calendar")}><Txt size={12.5} w={500} color={t.accent}>التقويم</Txt></Pressable>
        </Row>
        {today.length ? (
          <Divided>
            {today.map(o => (
              <Row key={o.ev.id + o.day} style={{ paddingVertical: 10 }}>
                <View style={{ width: 10, height: 10, borderRadius: 5, backgroundColor: o.ev.color ?? t.accent }} />
                <Txt style={{ flex: 1, textDecorationLine: o.done ? "line-through" : "none" }} color={o.done ? t.muted : t.strong} lines={1}>{o.ev.title}</Txt>
                <Txt size={12} muted>{fmtTime(o.start)}</Txt>
                {o.done && <Icon name="check" size={18} stroke={2.4} color={t.success} />}
              </Row>
            ))}
          </Divided>
        ) : <Txt size={12.5} muted style={{ paddingVertical: 10 }}>لا مواعيد اليوم في «خطتي».</Txt>}
      </Card>

      <View style={{ flexDirection: "row", gap: 10 }}>
        {([["book", "المصحف", "#1a7f37", "quran"], ["beads", "الأذكار", "#b7791f", "adhkar"], ["target", "هدفي", "#8250df", "goal"], ["down", "التحميلات", "#c42b1c", "downloads"]] as [IconName, string, string, string][]).map(([i, n, c, f]) => (
          <Pressable key={n} onPress={() => router.push(`/soon?f=${f}`)} style={{ flex: 1, alignItems: "center", gap: 6, paddingTop: 12, paddingBottom: 10, borderRadius: 16, backgroundColor: t.surface, borderWidth: 1, borderColor: t.hair }}>
            <View style={{ width: 38, height: 38, borderRadius: 12, backgroundColor: c, alignItems: "center", justifyContent: "center" }}><Icon name={i} size={20} color="#fff" /></View>
            <Txt size={12} color={t.strong}>{n}</Txt>
          </Pressable>
        ))}
      </View>
    </Screen>
  );
}

