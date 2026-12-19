// القائمة الجانبية الكاملة (الشكل 11 المعتمد): تفتح من اليمين بزر «المزيد» أو بالسحب من حافة الشاشة.
import { createContext, useCallback, useContext, useEffect, useRef, useState, type ReactNode } from "react";
import { Animated, Easing, Pressable, ScrollView, StyleSheet, View } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import { router } from "expo-router";
import { useTheme } from "../theme/ThemeContext";
import { useLibrary } from "../data/LibraryContext";
import { nextPrayer, fmtTime } from "../data/prayer";
import { Icon, Row, SyncBadge, Txt } from "./kit";
import type { IconName } from "./iconPaths";
import { syncLabel } from "./format";
import { allVideos, isActive, type CourseLibrary } from "../data/library";

/** أرقام القائمة من المكتبة نفسها: دورات جارية، محاضرات أكملتها هذا الأسبوع، وكل ما أكملته. */
function stats(lib: CourseLibrary | null, now: Date): [string, string][] {
  const vids = lib ? lib.courses.flatMap(allVideos) : [];
  const week = now.getTime() - 7 * 86400000;
  const doneWeek = vids.filter(v => v.watched && Date.parse((v.watchedUtc ?? v.updatedUtc) as string) > week).length;
  return [
    [String(lib?.courses.filter(isActive).length ?? 0), "دورات جارية"],
    [String(doneWeek), "محاضرات الأسبوع"],
    [String(vids.filter(v => v.watched).length), "محاضرة تمت"],
  ];
}

interface DrawerCtx { open: () => void; close: () => void }
const Ctx = createContext<DrawerCtx>({ open: () => {}, close: () => {} });
export const useDrawer = () => useContext(Ctx);

const WIDTH = 318;

export function DrawerProvider({ children, initiallyOpen, active = "courses" }: { children: ReactNode; initiallyOpen?: boolean; active?: string }) {
  const [visible, setVisible] = useState(!!initiallyOpen);
  const x = useRef(new Animated.Value(initiallyOpen ? 1 : 0)).current;
  const open = useCallback(() => {
    setVisible(true);
    Animated.timing(x, { toValue: 1, duration: 220, easing: Easing.out(Easing.cubic), useNativeDriver: true }).start();
  }, [x]);
  const close = useCallback(() => {
    Animated.timing(x, { toValue: 0, duration: 180, easing: Easing.in(Easing.cubic), useNativeDriver: true }).start(() => setVisible(false));
  }, [x]);
  return (
    <Ctx.Provider value={{ open, close }}>
      {children}
      {visible && <DrawerPanel x={x} close={close} active={active} />}
    </Ctx.Provider>
  );
}

type Item = { icon: IconName; label: string; note?: string; badge?: string; route?: string; key: string };

function DrawerPanel({ x, close, active }: { x: Animated.Value; close: () => void; active: string }) {
  const { t } = useTheme();
  const { account, mode, lib, syncedAt } = useLibrary();
  const insets = useSafeAreaInsets();
  const [now, setNow] = useState(new Date());
  useEffect(() => { const id = setInterval(() => setNow(new Date()), 30000); return () => clearInterval(id); }, []);
  const np = nextPrayer(now);
  const name = account?.name ?? (mode === "demo" ? "وائل محمد" : "ضيف");
  const go = (route?: string) => { close(); if (route) router.navigate(route as never); };

  const groups: { title: string; items: Item[] }[] = [
    { title: "عبادتي", items: [
      { key: "ibada", icon: "ibada", label: "المواقيت والأذان", note: `${np.name} ${fmtTime(np.time, false)}`, route: "/ibada" },
      { key: "quran", icon: "book", label: "المصحف", route: "/soon?f=quran" },
      { key: "adhkar", icon: "beads", label: "الأذكار", badge: now.getHours() >= 15 ? "المساء" : "الصباح", route: "/soon?f=adhkar" },
      { key: "hifz", icon: "star", label: "خطة الحفظ", route: "/soon?f=hifz" },
      { key: "qibla", icon: "compass", label: "القبلة", route: "/soon?f=qibla" },
    ] },
    { title: "التعلّم", items: [
      { key: "courses", icon: "courses", label: "دوراتي", note: String(lib?.courses.length ?? 0), route: "/courses" },
      { key: "notes", icon: "notebook", label: "ملاحظاتي", route: "/soon?f=notes" },
      { key: "focus", icon: "timer", label: "وضع التركيز", route: "/soon?f=focus" },
      { key: "goal", icon: "chart", label: "هدفي وإحصائياتي", route: "/soon?f=goal" },
      { key: "downloads", icon: "down", label: "التحميلات", route: "/soon?f=downloads" },
    ] },
  ];

  const tx = x.interpolate({ inputRange: [0, 1], outputRange: [WIDTH + 40, 0] });
  return (
    <View style={StyleSheet.absoluteFill}>
      <Animated.View style={[StyleSheet.absoluteFill, { backgroundColor: "rgba(0,0,0,.5)", opacity: x }]}>
        <Pressable style={StyleSheet.absoluteFill} onPress={close} accessibilityLabel="إغلاق القائمة" />
      </Animated.View>
      <Animated.View style={{
        position: "absolute", top: 0, bottom: 0, right: 0, width: WIDTH, transform: [{ translateX: tx }],
        backgroundColor: t.dark ? t.back : t.panel, paddingTop: insets.top + 6, paddingBottom: insets.bottom + 12,
        shadowColor: "#000", shadowOpacity: 0.35, shadowRadius: 40, elevation: 16,
      }}>
        <ScrollView contentContainerStyle={{ flexGrow: 1 }} showsVerticalScrollIndicator={false}>
          <Row style={{ paddingHorizontal: 20, paddingBottom: 14 }}>
            <View style={{ width: 52, height: 52, borderRadius: 26, backgroundColor: t.accent, alignItems: "center", justifyContent: "center" }}>
              <Txt w={700} size={20} color="#fff">{name.slice(0, 1)}</Txt>
            </View>
            <View style={{ flex: 1 }}>
              <Txt w={600} size={16} color={t.strong} lines={1}>{name}</Txt>
              <SyncBadge label={mode === "demo" ? "مكتبة تجريبية" : syncLabel(syncedAt, now)} />
            </View>
          </Row>
          <View style={{ flexDirection: "row", marginHorizontal: 16, marginBottom: 10, borderRadius: 14, borderWidth: 1, borderColor: t.hair }}>
            {stats(lib, now).map(([v, k], i) => (
              <View key={k} style={{ flex: 1, alignItems: "center", paddingVertical: 7, borderStartWidth: i ? 1 : 0, borderStartColor: t.hair }}>
                <Txt w={600} size={15} color={t.strong}>{v}</Txt>
                <Txt size={10.5} muted>{k}</Txt>
              </View>
            ))}
          </View>
          {groups.map(g => (
            <View key={g.title} style={{ paddingHorizontal: 12, paddingTop: 8 }}>
              <Txt size={11} w={600} muted style={{ paddingHorizontal: 10, paddingVertical: 4 }}>{g.title}</Txt>
              {g.items.map(it => <DrawerItem key={it.key} it={it} on={it.key === active} onPress={() => go(it.route)} />)}
            </View>
          ))}
          <View style={{ flex: 1 }} />
          <View style={{ paddingHorizontal: 12, paddingTop: 8 }}>
            <DrawerItem it={{ key: "settings", icon: "gear", label: "الإعدادات", route: "/settings" }} onPress={() => go("/settings")} />
            <DrawerItem it={{ key: "help", icon: "help", label: "المساعدة والتواصل" }} onPress={() => go("/soon?f=help")} />
          </View>
        </ScrollView>
      </Animated.View>
    </View>
  );
}

function DrawerItem({ it, on, onPress }: { it: Item; on?: boolean; onPress: () => void }) {
  const { t } = useTheme();
  return (
    <Pressable onPress={onPress} style={({ pressed }) => ({
      flexDirection: "row", alignItems: "center", gap: 12, height: 42, paddingHorizontal: 10, borderRadius: 12,
      backgroundColor: on ? t.tint : pressed ? t.hair : "transparent",
    })}>
      <Icon name={it.icon} size={20} color={on ? t.accent : t.muted} />
      <Txt size={14} w={on ? 600 : 400} color={t.strong} style={{ flex: 1 }}>{it.label}</Txt>
      {it.badge ? <View style={{ paddingHorizontal: 8, paddingVertical: 1, borderRadius: 9, backgroundColor: t.accent }}><Txt size={11} color="#fff">{it.badge}</Txt></View>
        : it.note ? <Txt size={11} muted>{it.note}</Txt> : null}
    </Pressable>
  );
}
