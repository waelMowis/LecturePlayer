// شاشات المراحل القادمة: تظهر بدل الصفحة حتى تُبنى، وتقول متى تصل.
import { View } from "react-native";
import { router, useLocalSearchParams } from "expo-router";
import { useTheme } from "../theme/ThemeContext";
import { Btn, Icon, IconBtn, Row, Txt } from "../ui/kit";
import type { IconName } from "../ui/iconPaths";
import { Screen } from "../ui/Screen";

const what: Record<string, [IconName, string, number]> = {
  player: ["play", "المشغّل", 2], downloads: ["down", "التحميلات", 2], notes: ["notebook", "ملاحظاتي", 2], search: ["search", "البحث الشامل", 5],
  adhkar: ["beads", "الأذكار", 3], hifz: ["star", "خطة الحفظ", 3], qibla: ["compass", "القبلة", 3], quran: ["book", "المصحف", 4],
  focus: ["timer", "وضع التركيز", 5], goal: ["chart", "هدفي وإحصائياتي", 5], help: ["help", "المساعدة والتواصل", 5], "course-menu": ["more", "خيارات الدورة", 2],
};

export default function Soon() {
  const { t } = useTheme();
  const { f } = useLocalSearchParams<{ f: string }>();
  const [icon, name, phase] = what[f ?? ""] ?? ["more", "هذه الشاشة", 2];
  return (
    <Screen tabs={false} scroll={false}>
      <Row><IconBtn name="back" onPress={() => router.back()} /></Row>
      <View style={{ flex: 1, alignItems: "center", justifyContent: "center", gap: 12, paddingBottom: 60 }}>
        <View style={{ width: 84, height: 84, borderRadius: 26, backgroundColor: t.tint, alignItems: "center", justifyContent: "center" }}><Icon name={icon} size={40} color={t.accent} /></View>
        <Txt size={22} w={700} color={t.strong}>{name}</Txt>
        <Txt muted center>تصل في المرحلة {phase} من بناء التطبيق، بنفس التصميم المعتمد.</Txt>
        <Btn title="رجوع" onPress={() => router.back()} style={{ marginTop: 10, minWidth: 140 }} />
      </View>
    </Screen>
  );
}
