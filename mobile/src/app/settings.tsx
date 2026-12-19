// الإعدادات (جزء المرحلة 1): المظهر بالأنماط الأربعة + تلقائي، والحساب والتزامن.
import { Pressable, View } from "react-native";
import { router } from "expo-router";
import { useTheme, type ThemeChoice } from "../theme/ThemeContext";
import { palettes, themeOrder } from "../theme/palettes";
import { useLibrary } from "../data/LibraryContext";
import { Card, IconBtn, Row, Strong, SyncBadge, Txt } from "../ui/kit";
import { Screen } from "../ui/Screen";
import { syncLabel } from "../ui/format";

export default function Settings() {
  const { t, choice, setChoice } = useTheme();
  const { account, mode, syncedAt, refresh, signOut, busy, error } = useLibrary();
  const opts: { key: ThemeChoice; name: string }[] = [{ key: "auto", name: "تلقائي" }, ...themeOrder.map(k => ({ key: k, name: palettes[k].name }))];
  return (
    <Screen tabs={false}>
      <Row><IconBtn name="back" onPress={() => router.back()} /><Txt size={27} w={700} color={t.strong} style={{ flex: 1, lineHeight: 34 }}>الإعدادات</Txt></Row>
      <Card>
        <Strong size={15} style={{ marginBottom: 10 }}>المظهر</Strong>
        <View style={{ flexDirection: "row", gap: 8 }}>
          {opts.map(o => {
            const p = o.key === "auto" ? null : palettes[o.key];
            const on = choice === o.key;
            return (
              <Pressable key={o.key} onPress={() => setChoice(o.key)} style={{ flex: 1, alignItems: "center", gap: 4 }}>
                <View style={{ width: "100%", height: 64, borderRadius: 12, overflow: "hidden", backgroundColor: p?.back ?? "#f7f8fa",
                  borderWidth: on ? 2.5 : 1, borderColor: on ? t.accent : t.hair }}>
                  {p ? (<>
                    <View style={{ position: "absolute", top: 12, right: 8, width: "50%", height: 6, borderRadius: 3, backgroundColor: p.accent }} />
                    <View style={{ position: "absolute", top: 26, right: 8, left: 8, height: 6, borderRadius: 3, backgroundColor: p.border }} />
                    <View style={{ position: "absolute", top: 38, right: 8, width: "60%", height: 6, borderRadius: 3, backgroundColor: p.border }} />
                  </>) : <View style={{ position: "absolute", top: 0, bottom: 0, left: 0, width: "50%", backgroundColor: "#1b1b1d" }} />}
                </View>
                <Txt size={11}>{o.name}</Txt>
              </Pressable>
            );
          })}
        </View>
      </Card>
      <Card>
        <Row>
          <View style={{ width: 40, height: 40, borderRadius: 20, backgroundColor: t.accent, alignItems: "center", justifyContent: "center" }}>
            <Txt w={700} color="#fff">{(account?.name ?? "م").slice(0, 1)}</Txt>
          </View>
          <View style={{ flex: 1 }}>
            <Txt w={600} color={t.strong}>{mode === "demo" ? "مكتبة تجريبية" : account?.email ?? "حساب Google"}</Txt>
            {mode === "drive" ? <SyncBadge label={syncLabel(syncedAt)} /> : <Txt size={12} muted>لم تربط حسابك بعد</Txt>}
          </View>
          {mode === "drive" && <Pressable disabled={busy} onPress={refresh}><Txt size={12.5} w={500} color={t.accent}>{busy ? "جارٍ…" : "زامن الآن"}</Txt></Pressable>}
        </Row>
        {error && <Txt size={12} color={t.danger} style={{ marginTop: 8 }}>{error}</Txt>}
        <Pressable onPress={async () => { await signOut(); router.replace("/signin"); }} style={{ marginTop: 12 }}>
          <Txt size={13} color={t.danger}>{mode === "demo" ? "الخروج من المكتبة التجريبية" : "تسجيل الخروج"}</Txt>
        </Pressable>
      </Card>
      <Txt size={12} muted center>مسار للجوال · نسخة تجريبية 0.1 · وقف لله تعالى</Txt>
    </Screen>
  );
}
