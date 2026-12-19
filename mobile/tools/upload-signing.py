"""بعد expo prebuild: يضيف توقيع «مفتاح الرفع» لـ Google Play إلى android/app/build.gradle.

نسخة release تُوقَّع بمفتاح الرفع فقط إذا كان MASAR_UPLOAD_STORE معرّفًا وقت البناء
(لبناء AAB للمتجر)، وإلا تبقى بمفتاح debug العام (لملف APK التجريبي، وبصمته مسجّلة
في عميل Android لمشروع Masar على Google Cloud).
الاستخدام: python3 tools/upload-signing.py android/app/build.gradle
"""
import sys

path = sys.argv[1]
src = open(path, encoding="utf-8").read()

UPLOAD = """        upload {
            storeFile System.getenv('MASAR_UPLOAD_STORE') ? file(System.getenv('MASAR_UPLOAD_STORE')) : null
            storePassword System.getenv('MASAR_UPLOAD_STORE_PASSWORD')
            keyAlias System.getenv('MASAR_UPLOAD_KEY_ALIAS')
            keyPassword System.getenv('MASAR_UPLOAD_KEY_PASSWORD')
        }
"""
anchor = "    signingConfigs {\n"
old_release = """        release {
            // Caution! In production, you need to generate your own keystore file.
            // see https://reactnative.dev/docs/signed-apk-android.
            signingConfig signingConfigs.debug"""
new_release = """        release {
            // مسار: مفتاح الرفع لنسخة المتجر عند توفّره، وإلا مفتاح debug للنسخة التجريبية
            signingConfig System.getenv('MASAR_UPLOAD_STORE') ? signingConfigs.upload : signingConfigs.debug"""

if "MASAR_UPLOAD_STORE" in src:
    sys.exit(0)
if src.count(anchor) != 1 or src.count(old_release) != 1:
    sys.exit("upload-signing: build.gradle template changed; update tools/upload-signing.py")
src = src.replace(anchor, anchor + UPLOAD).replace(old_release, new_release)
open(path, "w", encoding="utf-8").write(src)
print("upload-signing: patched", path)
