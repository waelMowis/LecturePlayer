// الشاشة 3: دوراتي — كل دورات المكتبة مع التصفية وحالة كل دورة على الجوال.
import { useMemo, useState } from "react";
import { Pressable, ScrollView, View } from "react-native";
import { router } from "expo-router";
import { useTheme } from "../../theme/ThemeContext";
import { useLibrary } from "../../data/LibraryContext";
import { courseColor, courseInitials, courseProgress, courseWhere, isActive, isDone, sortedCourses, type Course } from "../../data/library";
import { Bar, Chip, Cover, Divided, Icon, IconBtn, Row, Txt } from "../../ui/kit";
import { Screen } from "../../ui/Screen";

type Filter = "active" | "all" | "dl" | "done" | `topic:${string}`;

export default function Courses() {
  const { t } = useTheme();
  const { lib, isDownloaded, busy, refresh, mode } = useLibrary();
  const [filter, setFilter] = useState<Filter>("active");
  const all = useMemo(() => (lib ? sortedCourses(lib) : []), [lib]);
  const usedTopics = lib ? lib.topics.filter(tp => all.some(c => c.topicId === tp.id)) : [];
  const shown = all.filter(c =>
    filter === "all" ? true :
    filter === "active" ? isActive(c) :
    filter === "done" ? isDone(c) :
    filter === "dl" ? courseWhere(c, isDownloaded) === "dl" :
    c.topicId === filter.slice(6));

  return (
    <Screen refreshing={busy} onRefresh={mode === "drive" ? refresh : undefined}>
      <Row>
        <Txt size={27} w={700} color={t.strong} style={{ flex: 1, lineHeight: 34 }}>دوراتي</Txt>
        <IconBtn name="search" onPress={() => router.push("/soon?f=search")} />
        <IconBtn name="down" onPress={() => router.push("/soon?f=downloads")} />
      </Row>
      <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={{ gap: 8 }} style={{ marginHorizontal: -18 }}>
        <View style={{ width: 10 }} />
        <Chip label="الجارية" on={filter === "active"} onPress={() => setFilter("active")} />
        <Chip label={`الكل ${all.length}`} on={filter === "all"} onPress={() => setFilter("all")} />
        <Chip label="المحمّلة" on={filter === "dl"} onPress={() => setFilter("dl")} />
        <Chip label="المكتملة" on={filter === "done"} onPress={() => setFilter("done")} />
        {usedTopics.map(tp => <Chip key={tp.id} label={tp.name} on={filter === `topic:${tp.id}`} onPress={() => setFilter(`topic:${tp.id}`)} />)}
        <View style={{ width: 10 }} />
      </ScrollView>

      {shown.length ? (
        <Divided>{shown.map(c => <CourseRow key={c.id} c={c} />)}</Divided>
      ) : (
        <Txt muted center style={{ paddingVertical: 30 }}>لا دورات هنا.</Txt>
      )}

      <Row gap={14}>
        <Row gap={5}><Icon name="check" size={14} stroke={2.4} color={t.success} /><Txt size={12} color={t.success}>محمّلة</Txt></Row>
        <Row gap={5}><Icon name="cloud" size={14} color={t.muted} /><Txt size={12} muted>تُشغَّل أونلاين</Txt></Row>
        <Row gap={5}><Icon name="pc" size={14} color={t.muted} /><Txt size={12} muted>على الكمبيوتر فقط</Txt></Row>
      </Row>
    </Screen>
  );
}

function CourseRow({ c }: { c: Course }) {
  const { t } = useTheme();
  const { lib, isDownloaded } = useLibrary();
  const p = courseProgress(c);
  const where = courseWhere(c, isDownloaded);
  const meta = p.pct === 100 ? `${p.done} من ${p.total} · مكتملة ✓` : p.done === 0 && !c.groups.some(g => g.videos.some(v => v.lastPositionMs > 0)) ? `${p.done} من ${p.total} · لم تبدأ` : `${p.done} من ${p.total} · ${p.pct}%`;
  return (
    <Pressable onPress={() => router.push(`/course/${c.id}`)} style={({ pressed }) => ({ flexDirection: "row", alignItems: "center", gap: 12, paddingVertical: 12, opacity: pressed ? 0.7 : 1 })}>
      <Cover label={courseInitials(c.name)} color={courseColor(c, lib ?? undefined)} />
      <View style={{ flex: 1 }}>
        <Txt w={600} color={t.strong} lines={1}>{c.name}</Txt>
        <Txt size={12} muted>{meta}</Txt>
        <View style={{ marginTop: 6 }}><Bar pct={p.pct} height={5} color={p.pct === 100 ? t.success : undefined} /></View>
      </View>
      <View style={{ width: 26, alignItems: "center" }}>
        {where === "dl" ? <Icon name="check" size={20} stroke={2.3} color={t.success} /> : <Icon name={where === "pc" ? "pc" : "cloud"} size={20} color={t.muted} />}
      </View>
    </Pressable>
  );
}
