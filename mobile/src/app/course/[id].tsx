// الشاشة 4: صفحة الدورة — المحاضرات وحالة كل واحدة على الجوال.
import { Pressable, View } from "react-native";
import { router, useLocalSearchParams } from "expo-router";
import { useTheme } from "../../theme/ThemeContext";
import { useLibrary } from "../../data/LibraryContext";
import { allVideos, courseColor, courseInitials, courseProgress, fmtClock, fmtDuration, whereOf, type VideoItem } from "../../data/library";
import { Bar, Btn, Card, Cover, Divided, Icon, IconBtn, Pill, Row, Strong, Txt } from "../../ui/kit";
import { Screen } from "../../ui/Screen";
import { lectureTitle, shortName } from "../../ui/format";

type State = "done" | "cur" | "dl" | "cloud" | "pc";

export default function CoursePage() {
  const { t } = useTheme();
  const { id } = useLocalSearchParams<{ id: string }>();
  const { lib, isDownloaded } = useLibrary();
  const c = lib?.courses.find(x => x.id === id);
  if (!c) return <Screen tabs={false}><IconBtn name="back" onPress={() => router.back()} /><Txt muted>الدورة غير موجودة.</Txt></Screen>;

  const vids = allVideos(c);
  const p = courseProgress(c);
  const cur = vids.find(v => !v.watched && v.lastPositionMs > 0) ?? vids.find(v => !v.watched);
  const curNo = cur ? vids.indexOf(cur) + 1 : 0;
  const state = (v: VideoItem): State => v.watched ? "done" : v === cur && v.lastPositionMs > 0 ? "cur" : whereOf(v) === "pc" ? "pc" : whereOf(v) === "drive" && isDownloaded(v) ? "dl" : "cloud";
  const color = courseColor(c, lib!);

  return (
    <Screen tabs={false}>
      <Row>
        <IconBtn name="back" onPress={() => router.back()} />
        <Strong size={15} center style={{ flex: 1 }}>الدورة</Strong>
        <IconBtn name="more" onPress={() => router.push("/soon?f=course-menu")} />
      </Row>
      <Row gap={14}>
        <Cover label={courseInitials(c.name)} color={color} size={76} radius={18} fontSize={22} />
        <View style={{ flex: 1 }}>
          <Txt w={700} size={18} color={t.strong} style={{ lineHeight: 24 }}>{shortName(c.name)}</Txt>
          <Txt size={12} muted>{[c.instructor ?? c.name.split(/\s+[—–]\s+/)[1], `${p.total} محاضرة`, fmtDuration(p.totalMs)].filter(Boolean).join(" · ")}</Txt>
          <Row gap={8} style={{ marginTop: 6 }}><Pill label={`${p.pct}% تمت`} />{p.leftMs > 0 && <Pill label={`باقي ${fmtDuration(p.leftMs)}`} />}</Row>
        </View>
      </Row>
      <Row gap={10}>
        {cur && <Btn primary flex={1} icon="play" title={`كمّل المحاضرة ${String(curNo).padStart(2, "0")}`} onPress={() => router.push("/soon?f=player")} />}
        <Btn icon="down" title="حمّل الكل" onPress={() => router.push("/soon?f=downloads")} />
      </Row>
      <Card style={{ paddingVertical: 4, paddingHorizontal: 14 }}>
        <Divided>
          {vids.map((v, i) => <Lecture key={i} v={v} no={i + 1} s={state(v)} onPress={() => router.push("/soon?f=player")} />)}
        </Divided>
      </Card>
    </Screen>
  );
}

function Lecture({ v, no, s, onPress }: { v: VideoItem; no: number; s: State; onPress: () => void }) {
  const { t } = useTheme();
  const n = String(no).padStart(2, "0");
  const meta = s === "done" ? "تمت" : s === "cur" ? `توقفت عند ${fmtClock(v.lastPositionMs)} من ${fmtClock(v.durationMs)}`
    : s === "pc" ? "على الكمبيوتر فقط" : `${fmtDuration(v.durationMs)} · ${whereOf(v) === "drive" ? (s === "dl" ? "محمّلة" : "Drive") : "يوتيوب"}`;
  const badge = s === "done" ? { bg: t.success + "2e", fg: t.success } : s === "cur" ? { bg: t.accent, fg: "#fff" } : { bg: t.raise, fg: t.muted };
  return (
    <Pressable disabled={s === "pc"} onPress={onPress} style={({ pressed }) => ({ flexDirection: "row", alignItems: "center", gap: 12, paddingVertical: 11, opacity: s === "pc" ? 0.5 : pressed ? 0.7 : 1 })}>
      <View style={{ width: 32, height: 32, borderRadius: 10, backgroundColor: badge.bg, alignItems: "center", justifyContent: "center" }}>
        {s === "done" ? <Icon name="check" size={16} stroke={2.6} color={badge.fg} /> : s === "cur" ? <Icon name="play" size={14} color="#fff" /> : <Txt size={12} w={600} color={badge.fg}>{n}</Txt>}
      </View>
      <View style={{ flex: 1 }}>
        <Txt size={13.5} w={s === "cur" ? 600 : 400} color={t.strong} lines={1}>{lectureTitle(v.title)}</Txt>
        <Txt size={12} muted>{meta}</Txt>
        {s === "cur" && <View style={{ marginTop: 5 }}><Bar pct={(v.lastPositionMs / Math.max(1, v.durationMs)) * 100} height={4} /></View>}
      </View>
      {s === "dl" ? <Icon name="check" size={18} stroke={2.3} color={t.success} /> : s === "cloud" ? <Icon name="down" size={18} color={t.muted} /> : s === "pc" ? <Icon name="pc" size={18} color={t.muted} /> : null}
    </Pressable>
  );
}
