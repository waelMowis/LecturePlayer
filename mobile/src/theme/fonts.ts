// خط «مسار» Readex Pro بأوزانه الأربعة (أندرويد لا يختار الوزن من ملف واحد، فلكل وزن اسم).
export const fontFiles = {
  "ReadexPro-Regular": require("../../assets/fonts/ReadexPro-Regular.ttf"),
  "ReadexPro-Medium": require("../../assets/fonts/ReadexPro-Medium.ttf"),
  "ReadexPro-SemiBold": require("../../assets/fonts/ReadexPro-SemiBold.ttf"),
  "ReadexPro-Bold": require("../../assets/fonts/ReadexPro-Bold.ttf"),
};

export type Weight = 400 | 500 | 600 | 700;
export function font(w: Weight = 400): string {
  return w >= 700 ? "ReadexPro-Bold" : w >= 600 ? "ReadexPro-SemiBold" : w >= 500 ? "ReadexPro-Medium" : "ReadexPro-Regular";
}
