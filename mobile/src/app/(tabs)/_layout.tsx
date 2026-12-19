import { Redirect } from "expo-router";
import { Tabs } from "expo-router/js-tabs";
import { useLibrary } from "../../data/LibraryContext";
import { TabBar } from "../../ui/TabBar";
import { useTheme } from "../../theme/ThemeContext";

export default function TabsLayout() {
  const { mode } = useLibrary();
  const { t } = useTheme();
  if (mode === "none") return <Redirect href="/signin" />;
  return (
    <Tabs tabBar={p => <TabBar {...p} />} screenOptions={{ headerShown: false, sceneStyle: { backgroundColor: t.back } }}>
      <Tabs.Screen name="index" />
      <Tabs.Screen name="courses" />
      <Tabs.Screen name="ibada" />
      <Tabs.Screen name="calendar" />
    </Tabs>
  );
}
