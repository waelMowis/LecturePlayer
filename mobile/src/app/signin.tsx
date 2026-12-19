// الشاشة 1: الدخول بحساب Google (نفس حساب الكمبيوتر)، أو التجربة بمكتبة تجريبية.
import { ActivityIndicator, Pressable, View } from "react-native";
import { Redirect } from "expo-router";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import { useTheme } from "../theme/ThemeContext";
import { useLibrary } from "../data/LibraryContext";
import { signInConfigured } from "../data/auth";
import { Icon, Row, Txt } from "../ui/kit";
import type { IconName } from "../ui/iconPaths";

const features: [IconName, string, string][] = [
  ["sync", "يكمّل من حيث توقفت", "على الكمبيوتر أو الجوال، نفس المكان بالثانية"],
  ["down", "حمّل وذاكر بدون إنترنت", "محاضرات Google Drive تتحمّل على الجوال"],
  ["moon", "الأذان والأذكار والورد", "تنبيه الأذان حتى والجوال مقفول"],
];

export default function SignIn() {
  const { t } = useTheme();
  const { mode, signIn, useDemo, busy, error } = useLibrary();
  const insets = useSafeAreaInsets();
  if (mode !== "none" && !busy) return <Redirect href="/" />;
  return (
    <View style={{ flex: 1, backgroundColor: t.back, alignItems: "center", paddingTop: insets.top + 30, paddingBottom: insets.bottom + 30, paddingHorizontal: 28 }}>
      <View style={{ width: 96, height: 96, borderRadius: 28, backgroundColor: t.accent, alignItems: "center", justifyContent: "center", marginTop: 34,
        shadowColor: t.accent, shadowOpacity: 0.35, shadowRadius: 30, shadowOffset: { width: 0, height: 10 }, elevation: 8 }}>
        <Txt w={700} size={54} color="#fff" style={{ lineHeight: 70 }}>م</Txt>
      </View>
      <Txt w={700} size={34} color={t.strong} style={{ marginTop: 18, lineHeight: 50 }}>مسار</Txt>
      <Txt size={15} muted center>دوراتك ومصحفك ومواقيتك… معك في كل مكان</Txt>

      <View style={{ marginTop: 34, width: "100%", gap: 12 }}>
        {features.map(([icon, title, sub]) => (
          <Row key={title} style={{ backgroundColor: t.surface, borderWidth: 1, borderColor: t.hair, borderRadius: 16, paddingVertical: 12, paddingHorizontal: 14 }}>
            <View style={{ width: 38, height: 38, borderRadius: 12, backgroundColor: t.tint, alignItems: "center", justifyContent: "center" }}>
              <Icon name={icon} color={t.accent} />
            </View>
            <View style={{ flex: 1 }}>
              <Txt w={600} color={t.strong}>{title}</Txt>
              <Txt size={12} muted>{sub}</Txt>
            </View>
          </Row>
        ))}
      </View>

      <View style={{ flex: 1 }} />
      {error && <Txt size={12.5} color={t.danger} center style={{ marginBottom: 10 }}>{error}</Txt>}
      <Pressable
        disabled={busy || !signInConfigured}
        onPress={signIn}
        style={({ pressed }) => ({ width: "100%", height: 54, borderRadius: 16, backgroundColor: t.strong, flexDirection: "row", alignItems: "center", justifyContent: "center", gap: 10,
          opacity: !signInConfigured ? 0.45 : pressed ? 0.85 : 1 })}>
        {busy ? <ActivityIndicator color={t.back} /> : (
          <>
            <View style={{ width: 26, height: 26, borderRadius: 13, backgroundColor: t.back, alignItems: "center", justifyContent: "center" }}>
              <Txt w={700} size={14} color={t.strong}>G</Txt>
            </View>
            <Txt w={600} size={15.5} color={t.back}>الدخول بحساب Google</Txt>
          </>
        )}
      </Pressable>
      <Txt size={12} muted style={{ marginTop: 10 }}>
        {signInConfigured ? "استخدم الحساب نفسه الذي على الكمبيوتر" : "الدخول بحساب Google يُفعَّل قريبًا في هذه النسخة التجريبية"}
      </Txt>
      <Pressable onPress={useDemo} hitSlop={8}><Txt size={13} w={500} color={t.accent} style={{ marginTop: 8 }}>جرّب بمكتبة تجريبية</Txt></Pressable>
      <Txt size={12} color={t.gold} style={{ marginTop: 10 }}>وقف لله تعالى · مجاني بالكامل</Txt>
    </View>
  );
}
