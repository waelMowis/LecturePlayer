import { useEffect } from "react";
import { I18nManager, Platform, Text, View } from "react-native";
import { Stack } from "expo-router";
import { StatusBar } from "expo-status-bar";
import { useFonts } from "expo-font";
import * as SplashScreen from "expo-splash-screen";
import { SafeAreaInsetsContext, SafeAreaProvider } from "react-native-safe-area-context";
import { ThemeProvider, useTheme } from "../theme/ThemeContext";
import { fontFiles } from "../theme/fonts";
import { LibraryProvider } from "../data/LibraryContext";
import { DrawerProvider } from "../ui/Drawer";
import { shot } from "../ui/shot";

SplashScreen.preventAutoHideAsync().catch(() => {});
// التطبيق عربي: من اليمين لليسار دائمًا (والإعداد نفسه في app.json: expo-localization forcesRTL)
if (Platform.OS !== "web" && !I18nManager.isRTL) { I18nManager.allowRTL(true); I18nManager.forceRTL(true); }
if (Platform.OS === "web" && typeof document !== "undefined") { document.documentElement.dir = "rtl"; document.documentElement.lang = "ar"; }

// وضع التصوير: نفس مقاسات إطار الجوال في التصميم (شريط الحالة 50 والمؤشر السفلي)
const shotMetrics = shot.on ? { frame: { x: 0, y: 0, width: 390, height: 844 }, insets: { top: 50, bottom: 20, left: 0, right: 0 } } : undefined;

export default function RootLayout() {
  const [loaded] = useFonts(fontFiles);
  useEffect(() => { if (loaded) SplashScreen.hideAsync().catch(() => {}); }, [loaded]);
  if (!loaded) return null;
  return (
    <SafeAreaProvider initialMetrics={shotMetrics}>
      <ThemeProvider force={shot.theme}>
        <LibraryProvider demo={shot.demo}>
          <DrawerProvider initiallyOpen={shot.drawer}>
            {shot.on ? <SafeAreaInsetsContext.Provider value={shotMetrics!.insets}><Shell /><ShotChrome /></SafeAreaInsetsContext.Provider> : <Shell />}
          </DrawerProvider>
        </LibraryProvider>
      </ThemeProvider>
    </SafeAreaProvider>
  );
}

function Shell() {
  const { t } = useTheme();
  return (
    <View style={{ flex: 1, backgroundColor: t.back }}>
      <StatusBar style={t.dark ? "light" : "dark"} />
      <Stack screenOptions={{ headerShown: false, contentStyle: { backgroundColor: t.back }, animation: "slide_from_left" }} />
    </View>
  );
}

/** وضع التصوير: شريط حالة الجوال والمؤشر السفلي، كما في إطار التصميم. */
function ShotChrome() {
  const { t } = useTheme();
  return (
    <>
      <View pointerEvents="none" style={{ position: "absolute", top: 0, left: 0, right: 0, height: 50, flexDirection: "row", alignItems: "center", justifyContent: "space-between", paddingHorizontal: 30, paddingTop: 6, direction: "ltr" }}>
        <Text style={{ color: t.strong, fontSize: 15, fontWeight: "600" }}>1:47</Text>
        <View style={{ width: 120, height: 34, borderRadius: 20, backgroundColor: "#000", position: "absolute", left: 135, top: 10 }} />
        <Text style={{ color: t.strong, fontSize: 12, letterSpacing: 1 }}>▂▄▆█ ◔ ▭</Text>
      </View>
      <View pointerEvents="none" style={{ position: "absolute", bottom: 8, left: 128, width: 134, height: 5, borderRadius: 3, backgroundColor: t.strong, opacity: 0.85 }} />
    </>
  );
}
