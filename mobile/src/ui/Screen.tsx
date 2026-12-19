import type { ReactNode } from "react";
import { RefreshControl, ScrollView, View } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import { useTheme } from "../theme/ThemeContext";

/** صفحة بهوامش التصميم (18 من الجانبين، 14 بين الأقسام) وسحب للتحديث. */
export function Screen({ children, scroll = true, refreshing, onRefresh, tabs = true }: {
  children: ReactNode; scroll?: boolean; refreshing?: boolean; onRefresh?: () => void; tabs?: boolean;
}) {
  const { t } = useTheme();
  const insets = useSafeAreaInsets();
  const pad = { paddingTop: insets.top + 4, paddingHorizontal: 18, paddingBottom: tabs ? 18 : insets.bottom + 18, gap: 14 };
  if (!scroll) return <View style={[{ flex: 1, backgroundColor: t.back }, pad]}>{children}</View>;
  return (
    <ScrollView style={{ flex: 1, backgroundColor: t.back }} contentContainerStyle={pad} showsVerticalScrollIndicator={false}
      refreshControl={onRefresh ? <RefreshControl refreshing={!!refreshing} onRefresh={onRefresh} tintColor={t.accent} colors={[t.accent]} /> : undefined}>
      {children}
    </ScrollView>
  );
}
