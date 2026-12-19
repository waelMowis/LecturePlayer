// قطع الواجهة المشتركة: نفس مقاسات وألوان التصميم المعتمد (designs/mobile/common.css).
import { memo, type ReactNode } from "react";
import { Pressable, StyleSheet, Text, View, type StyleProp, type TextStyle, type ViewStyle } from "react-native";
import Svg, { Circle, SvgXml } from "react-native-svg";
import { useTheme } from "../theme/ThemeContext";
import { font, type Weight } from "../theme/fonts";
import { iconPaths, type IconName } from "./iconPaths";

// ------------------------------------------------------------------ أيقونة

export const Icon = memo(function Icon({ name, size = 22, stroke = 1.8, color }: { name: IconName; size?: number; stroke?: number; color?: string }) {
  const { t } = useTheme();
  const c = color ?? t.strong;
  const xml = `<svg width="${size}" height="${size}" viewBox="0 0 24 24" fill="none" stroke="${c}" stroke-width="${stroke}" stroke-linecap="round" stroke-linejoin="round">${iconPaths[name].replace(/currentColor/g, c)}</svg>`;
  return <SvgXml xml={xml} width={size} height={size} />;
});

// ------------------------------------------------------------------ نص

type TxtProps = {
  children?: ReactNode; size?: number; w?: Weight; color?: string; muted?: boolean; style?: StyleProp<TextStyle>;
  lines?: number; ltr?: boolean; center?: boolean;
};
export function Txt({ children, size = 14, w = 400, color, muted, style, lines, ltr, center }: TxtProps) {
  const { t } = useTheme();
  return (
    <Text
      numberOfLines={lines}
      style={[{
        fontFamily: font(w), fontSize: size, lineHeight: Math.round(size * 1.5),
        color: color ?? (muted ? t.muted : t.text),
        textAlign: center ? "center" : "auto",
        writingDirection: ltr ? "ltr" : "auto",
        fontVariant: ["tabular-nums"],
      }, style]}
    >{children}</Text>
  );
}
export const Strong = (p: TxtProps) => { const { t } = useTheme(); return <Txt w={600} color={t.strong} {...p} />; };
export const Muted = (p: TxtProps) => <Txt size={12} muted {...p} />;

// ------------------------------------------------------------------ تخطيط

export const Row = ({ children, gap = 12, style }: { children: ReactNode; gap?: number; style?: StyleProp<ViewStyle> }) =>
  <View style={[{ flexDirection: "row", alignItems: "center", gap }, style]}>{children}</View>;

export const Spacer = () => <View style={{ flex: 1 }} />;

export function Card({ children, style, onPress }: { children: ReactNode; style?: StyleProp<ViewStyle>; onPress?: () => void }) {
  const { t } = useTheme();
  const s: StyleProp<ViewStyle> = [{
    borderRadius: 20, backgroundColor: t.surface, borderWidth: StyleSheet.hairlineWidth * 2, borderColor: t.hair,
    paddingVertical: 14, paddingHorizontal: 16,
  }, !t.dark && shadow, style];
  return onPress ? <Pressable onPress={onPress} style={({ pressed }) => [s, pressed && { opacity: 0.85 }]}>{children}</Pressable> : <View style={s}>{children}</View>;
}
const shadow: ViewStyle = { shadowColor: "#000", shadowOpacity: 0.05, shadowRadius: 8, shadowOffset: { width: 0, height: 3 }, elevation: 1 };

/** قائمة بخط فاصل رفيع بين العناصر. */
export function Divided({ children }: { children: ReactNode[] }) {
  const { t } = useTheme();
  return <View>{children.filter(Boolean).map((c, i) => <View key={i} style={i ? { borderTopWidth: StyleSheet.hairlineWidth * 2, borderTopColor: t.hair } : null}>{c}</View>)}</View>;
}

// ------------------------------------------------------------------ أزرار

export function Btn({ title, icon, primary, onPress, style, flex }: { title: string; icon?: IconName; primary?: boolean; onPress?: () => void; style?: StyleProp<ViewStyle>; flex?: number }) {
  const { t } = useTheme();
  const fg = primary ? "#fff" : t.strong;
  return (
    <Pressable onPress={onPress} style={({ pressed }) => [{
      height: 44, borderRadius: 14, paddingHorizontal: 16, flexDirection: "row", alignItems: "center", justifyContent: "center", gap: 8,
      backgroundColor: primary ? t.accent : t.raise, opacity: pressed ? 0.85 : 1, flex,
    }, style]}>
      {icon && <Icon name={icon} size={18} color={fg} />}
      <Txt w={600} color={fg}>{title}</Txt>
    </Pressable>
  );
}

export function IconBtn({ name, onPress, color, size = 40 }: { name: IconName; onPress?: () => void; color?: string; size?: number }) {
  const { t } = useTheme();
  return (
    <Pressable onPress={onPress} hitSlop={6} style={({ pressed }) => ({
      width: size, height: size, borderRadius: 13, backgroundColor: t.surface, borderWidth: StyleSheet.hairlineWidth * 2, borderColor: t.hair,
      alignItems: "center", justifyContent: "center", opacity: pressed ? 0.7 : 1,
    })}>
      <Icon name={name} size={20} color={color} />
    </Pressable>
  );
}

export function Chip({ label, on, icon, onPress }: { label: string; on?: boolean; icon?: IconName; onPress?: () => void }) {
  const { t } = useTheme();
  const fg = on ? "#fff" : t.text;
  return (
    <Pressable onPress={onPress} style={{
      height: 32, borderRadius: 16, paddingHorizontal: 13, flexDirection: "row", alignItems: "center", gap: 6,
      backgroundColor: on ? t.accent : t.surface, borderWidth: on ? 0 : StyleSheet.hairlineWidth * 2, borderColor: t.hair,
    }}>
      {icon && <Icon name={icon} size={15} color={fg} />}
      <Txt size={12.5} color={fg} lines={1}>{label}</Txt>
    </Pressable>
  );
}

export function Pill({ label }: { label: string }) {
  const { t } = useTheme();
  return <View style={{ paddingHorizontal: 8, paddingVertical: 2, borderRadius: 10, backgroundColor: t.tint }}><Txt size={11} color={t.strong}>{label}</Txt></View>;
}

// ------------------------------------------------------------------ تقدّم

export function Bar({ pct, height = 6, color }: { pct: number; height?: number; color?: string }) {
  const { t } = useTheme();
  return (
    <View style={{ height, borderRadius: height / 2, backgroundColor: t.track, overflow: "hidden", flexDirection: "row" }}>
      <View style={{ width: `${Math.max(0, Math.min(100, pct))}%`, height: "100%", borderRadius: height / 2, backgroundColor: color ?? t.accent }} />
    </View>
  );
}

export function Ring({ pct, size, stroke, color, children }: { pct: number; size: number; stroke: number; color?: string; children?: ReactNode }) {
  const { t } = useTheme();
  const r = (size - stroke) / 2, c = 2 * Math.PI * r;
  return (
    <View style={{ width: size, height: size, alignItems: "center", justifyContent: "center" }}>
      <Svg width={size} height={size} style={{ position: "absolute", transform: [{ rotate: "-90deg" }, { scaleY: -1 }] }}>
        <Circle cx={size / 2} cy={size / 2} r={r} fill="none" stroke={t.track} strokeWidth={stroke} />
        <Circle cx={size / 2} cy={size / 2} r={r} fill="none" stroke={color ?? t.accent} strokeWidth={stroke} strokeLinecap="round" strokeDasharray={`${c * pct} ${c}`} />
      </Svg>
      {children}
    </View>
  );
}

/** غلاف الدورة: مربع ملوّن بحروف قصيرة. */
export function Cover({ label, color, size = 52, radius = 14, fontSize = 15 }: { label: string; color: string; size?: number; radius?: number; fontSize?: number }) {
  return (
    <View style={{ width: size, height: size, borderRadius: radius, backgroundColor: color, alignItems: "center", justifyContent: "center" }}>
      <Txt w={700} size={fontSize} color="#fff" ltr>{label}</Txt>
    </View>
  );
}

export function SyncBadge({ label }: { label: string }) {
  const { t } = useTheme();
  return <Row gap={6}><View style={{ width: 7, height: 7, borderRadius: 4, backgroundColor: t.success }} /><Txt size={11.5} color={t.success}>{label}</Txt></Row>;
}
