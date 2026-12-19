// الشاشة 6: عبادتي — المواقيت المحسوبة على الجوال، والصلاة القادمة، وأذكار الوقت والورد.
import { View } from "react-native";
import { router } from "expo-router";
import { useTheme } from "../../theme/ThemeContext";
import { defaultCity, fmtCountdown, fmtHijri, fmtTime, nextPrayer, prayersFor } from "../../data/prayer";
import { Card, Icon, IconBtn, Row, Txt } from "../../ui/kit";
import type { IconName } from "../../ui/iconPaths";
import { Screen } from "../../ui/Screen";
import { useNow } from "../../ui/useNow";

const bells: Record<string, IconName> = { fajr: "bell", sunrise: "bellOff", dhuhr: "bell", asr: "bell", maghrib: "bell", isha: "vib" };

export default function Ibada() {
  const { t } = useTheme();
  const now = useNow();
  const list = prayersFor(now);
  const np = nextPrayer(now);
  const prevIdx = list.filter(p => p.key !== "sunrise" && p.time <= now).pop();
  const span = prevIdx ? np.time.getTime() - prevIdx.time.getTime() : 1;
  const pct = prevIdx ? (now.getTime() - prevIdx.time.getTime()) / span : 0;
  const hero = t.key === "sepia" ? "#8a5a1c" : t.key === "blue" ? "#2a74c9" : "#0078d4";
  const evening = now.getHours() >= 12;

  return (
    <Screen>
      <Row>
        <View style={{ flex: 1 }}>
          <Txt size={27} w={700} color={t.strong} style={{ lineHeight: 34 }}>عبادتي</Txt>
          <Txt size={12} muted>{defaultCity.name} · أم القرى</Txt>
        </View>
        <IconBtn name="more" onPress={() => router.push("/settings")} />
      </Row>

      <View style={{ borderRadius: 24, padding: 18, backgroundColor: hero, overflow: "hidden" }}>
        <Txt size={13} color="#ffffffd9">الصلاة القادمة</Txt>
        <Row><Txt size={30} w={700} color="#fff" style={{ flex: 1, lineHeight: 40 }}>{np.name}</Txt><Txt size={40} w={700} color="#fff" ltr style={{ lineHeight: 46 }}>{fmtCountdown(np.time.getTime() - now.getTime())}</Txt></Row>
        <Row><Txt size={13} color="#ffffffe6" style={{ flex: 1 }}>{fmtTime(np.time)}</Txt><Txt size={13} color="#ffffffe6">{fmtHijri(now)}</Txt></Row>
        <View style={{ marginTop: 12, height: 6, borderRadius: 3, backgroundColor: "#ffffff40", flexDirection: "row" }}>
          <View style={{ width: `${Math.round(pct * 100)}%`, height: "100%", borderRadius: 3, backgroundColor: "#fff" }} />
        </View>
      </View>

      <View>
        {list.map(p => {
          const nx = p.key === np.key, past = !nx && p.time <= now;
          return (
            <Row key={p.key} style={[{ paddingVertical: 11, paddingHorizontal: 2 }, nx && { backgroundColor: t.tint, borderRadius: 14, paddingHorizontal: 12, marginHorizontal: -10 }]}>
              <Txt size={15} w={past ? 400 : 500} color={past ? t.muted : t.strong} style={{ flex: 1 }}>{p.name}</Txt>
              <Txt size={15} w={past ? 400 : 600} color={past ? t.muted : t.strong}>{fmtTime(p.time)}</Txt>
              <Icon name={bells[p.key]} size={20} color={nx ? t.accent : t.muted} />
            </Row>
          );
        })}
      </View>

      <Row gap={10} style={{ alignItems: "stretch" }}>
        <Card style={{ flex: 1, padding: 12 }} onPress={() => router.push("/soon?f=adhkar")}>
          <Icon name="beads" color="#b7791f" />
          <Txt w={600} color={t.strong} style={{ marginTop: 6 }}>{evening ? "أذكار المساء" : "أذكار الصباح"}</Txt>
          <Txt size={12} muted>{evening ? "بعد العصر" : "بعد الفجر"}</Txt>
        </Card>
        <Card style={{ flex: 1, padding: 12 }} onPress={() => router.push("/soon?f=quran")}>
          <Icon name="book" color="#1a7f37" />
          <Txt w={600} color={t.strong} style={{ marginTop: 6 }}>وردي اليوم</Txt>
          <Txt size={12} muted>من مكانك في المصحف</Txt>
        </Card>
      </Row>
    </Screen>
  );
}
