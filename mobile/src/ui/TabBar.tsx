// الشريط السفلي: الرئيسية، دوراتي، عبادتي، التقويم، المزيد (المزيد يفتح القائمة الجانبية).
import { Pressable, View } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import type { BottomTabBarProps } from "expo-router/js-tabs";
import { useTheme } from "../theme/ThemeContext";
import { Icon, Txt } from "./kit";
import type { IconName } from "./iconPaths";
import { useDrawer } from "./Drawer";

const tabs: { route: string; icon: IconName; label: string }[] = [
  { route: "index", icon: "home", label: "الرئيسية" },
  { route: "courses", icon: "courses", label: "دوراتي" },
  { route: "ibada", icon: "ibada", label: "عبادتي" },
  { route: "calendar", icon: "cal", label: "التقويم" },
];

export function TabBar({ state, navigateToTab }: BottomTabBarProps) {
  const { t } = useTheme();
  const insets = useSafeAreaInsets();
  const drawer = useDrawer();
  const current = state.routes[state.index]?.name;
  const items = [...tabs.map(x => ({ ...x, on: x.route === current, press: () => { const r = state.routes.find(rt => rt.name === x.route); if (r) navigateToTab(r.key); } })),
    { route: "more", icon: "more" as IconName, label: "المزيد", on: false, press: drawer.open }];
  return (
    <View style={{
      flexDirection: "row", paddingTop: 8, paddingHorizontal: 6, paddingBottom: Math.max(insets.bottom, 10) + 6,
      borderTopWidth: 1, borderTopColor: t.hair, backgroundColor: t.tabBack,
    }}>
      {items.map(it => (
        <Pressable key={it.route} onPress={it.press} style={{ flex: 1, alignItems: "center", gap: 3 }} accessibilityRole="tab" accessibilityState={{ selected: it.on }}>
          <Icon name={it.icon} size={24} stroke={it.on ? 2.1 : 1.7} color={it.on ? t.accent : t.muted} />
          <Txt size={11} w={it.on ? 600 : 400} color={it.on ? t.accent : t.muted}>{it.label}</Txt>
        </Pressable>
      ))}
    </View>
  );
}
