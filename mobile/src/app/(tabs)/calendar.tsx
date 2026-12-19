// الشاشة 9: التقويم — ميلادي مع الهجري تحت كل يوم، والجمعة والسبت بالأحمر، ومواعيد اليوم المختار من «خطتي».
import { useMemo, useState } from "react";
import { Pressable, View } from "react-native";
import { useTheme } from "../../theme/ThemeContext";
import { useLibrary } from "../../data/LibraryContext";
import { demoEvents, occurrencesOn, type CalendarEvent } from "../../data/calendar";
import { fmtGregorian, fmtTime, hijri } from "../../data/prayer";
import { Card, Chip, Divided, Icon, Row, Strong, Txt } from "../../ui/kit";
import { Screen } from "../../ui/Screen";
import { useNow } from "../../ui/useNow";

const gMonths = ["يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو", "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"];
const hMonths = ["محرم", "صفر", "ربيع الأول", "ربيع الآخر", "جمادى الأولى", "جمادى الآخرة", "رجب", "شعبان", "رمضان", "شوال", "ذو القعدة", "ذو الحجة"];
const wd = ["سبت", "أحد", "اثنين", "ثلاثاء", "أربعاء", "خميس", "جمعة"];

export default function Calendar() {
  const { t } = useTheme();
  const { lib, mode } = useLibrary();
  const now = useNow(60000);
  const [sel, setSel] = useState(now);
  const events: CalendarEvent[] = useMemo(() => (mode === "demo" ? demoEvents(now) : ((lib?.calendar as CalendarEvent[] | undefined) ?? [])), [mode, lib]); // eslint-disable-line react-hooks/exhaustive-deps

  const y = sel.getFullYear(), m = sel.getMonth();
  const first = new Date(y, m, 1), off = (first.getDay() + 1) % 7;   // السبت أول الأسبوع
  const cells = Array.from({ length: Math.ceil((off + new Date(y, m + 1, 0).getDate()) / 7) * 7 }, (_, k) => new Date(y, m, 1 - off + k));
  const h1 = hijri(first), h2 = hijri(new Date(y, m + 1, 0));
  const hLabel = h1.month === h2.month ? `${hMonths[h1.month - 1]} ${h1.year}` : `${hMonths[h1.month - 1]} – ${hMonths[h2.month - 1]} ${h2.year}`;
  const same = (a: Date, b: Date) => a.toDateString() === b.toDateString();
  const dayList = occurrencesOn(events, sel);

  return (
    <Screen>
      <Row>
        <View style={{ flex: 1 }}>
          <Txt size={27} w={700} color={t.strong} style={{ lineHeight: 34 }}>{gMonths[m]} {y}</Txt>
          <Txt size={12} muted>{hLabel}</Txt>
        </View>
        <Chip label="Google" icon="sync" />
      </Row>

      <View>
        <View style={{ flexDirection: "row" }}>
          {wd.map((d, i) => <Txt key={d} size={11} center color={i === 0 || i === 6 ? t.weekend : t.muted} style={{ flex: 1, paddingBottom: 4 }}>{d}</Txt>)}
        </View>
        {Array.from({ length: cells.length / 7 }, (_, r) => (
          <View key={r} style={{ flexDirection: "row", marginBottom: 2 }}>
            {cells.slice(r * 7, r * 7 + 7).map((d, i) => {
              const inM = d.getMonth() === m, today = same(d, now), picked = same(d, sel) && !today;
              const we = i === 0 || i === 6;
              const dots = occurrencesOn(events, d).slice(0, 3);
              const fg = today ? "#fff" : we ? t.weekend : t.strong;
              return (
                <Pressable key={i} onPress={() => setSel(d)} style={{ flex: 1, height: 46, borderRadius: 12, alignItems: "center", justifyContent: "center",
                  backgroundColor: today ? t.accent : picked ? t.tint : "transparent", opacity: inM ? 1 : 0.35 }}>
                  <Txt size={14.5} w={500} color={fg} style={{ lineHeight: 17 }}>{d.getDate()}</Txt>
                  <Txt size={9.5} color={today ? "#fff" : t.muted} style={{ lineHeight: 12 }}>{hijri(d).day}</Txt>
                  {dots.length > 0 && <View style={{ position: "absolute", bottom: 3, flexDirection: "row", gap: 2 }}>
                    {dots.map((o, k) => <View key={k} style={{ width: 4, height: 4, borderRadius: 2, backgroundColor: today ? "#fff" : o.ev.color ?? t.accent }} />)}
                  </View>}
                </Pressable>
              );
            })}
          </View>
        ))}
      </View>

      <Card style={{ paddingVertical: 6, paddingHorizontal: 14 }}>
        <Row style={{ paddingTop: 6, paddingBottom: 2 }}><Strong size={15} style={{ flex: 1 }}>{fmtGregorian(sel)}</Strong><Txt size={12} muted>{dayList.length ? `${dayList.length} مواعيد` : "لا مواعيد"}</Txt></Row>
        <Divided>
          {dayList.map(o => (
            <Row key={o.ev.id + o.day} style={{ paddingVertical: 10 }}>
              <Txt size={12} muted style={{ width: 58 }}>{o.ev.allDay ? "طوال اليوم" : fmtTime(o.start)}</Txt>
              <View style={{ width: 4, height: 36, borderRadius: 2, backgroundColor: o.ev.color ?? t.accent }} />
              <View style={{ flex: 1 }}>
                <Txt color={o.done ? t.muted : t.strong} style={{ textDecorationLine: o.done ? "line-through" : "none" }} lines={1}>{o.ev.title}</Txt>
                <Txt size={12} muted>{o.done ? "تمت" : o.ev.remind ? `تذكير قبل ${o.ev.remind} د` : ""}</Txt>
              </View>
              {o.done && <Icon name="check" size={18} stroke={2.4} color={t.success} />}
            </Row>
          ))}
        </Divided>
      </Card>
    </Screen>
  );
}
