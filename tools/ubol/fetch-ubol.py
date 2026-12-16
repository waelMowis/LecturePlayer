# مانع الإعلانات في متصفح «مواقعي» — uBlock Origin Lite (إضافة MV3 مفتوحة المصدر، GPLv3، Raymond Hill).
#
# بيجهّز فولدر فيه الإضافة كما هي (نسخة Edge من الإصدار الرسمي على GitHub)، بوسم إصدار مثبّت وبصمة SHA-256 مثبّتة:
#   - مابنغيّرش أي ملف فيها؛ «مسار» يحمّلها في ملف المتصفح «sites» وقت التشغيل (AddBrowserExtensionAsync).
#   - تحديث القوائم = رفع TAG وSHA256 هنا (الإضافة نفسها تحمل قواعد الحجب داخلها).
#
# الاستخدام:  python tools/ubol/fetch-ubol.py <فولدر>
import hashlib, io, os, shutil, sys, urllib.request, zipfile
sys.stdout.reconfigure(encoding="utf-8", errors="replace")

TAG = "2026.1214.1444"
ASSET = f"uBOLite_{TAG}.edge.zip"
URL = f"https://github.com/uBlockOrigin/uBOL-home/releases/download/{TAG}/{ASSET}"
SHA256 = "f7a048e07853a3e6604454f90ac7a2c9d81f6141a17795c46b9df02581a0bd02"
STAMP = f"ubol={TAG};{SHA256};v=1"


def main():
    dest = os.path.abspath(sys.argv[1])
    sf = os.path.join(dest, ".masar-stamp")
    if os.path.exists(sf) and open(sf).read().strip() == STAMP and os.path.exists(os.path.join(dest, "manifest.json")):
        print("✓ مانع الإعلانات جاهز (" + STAMP + ")")
        return
    data = None
    for attempt in range(3):
        try:
            with urllib.request.urlopen(URL, timeout=120) as r:
                data = r.read()
            break
        except Exception as ex:
            print(f"محاولة {attempt + 1}: {ex}")
    if data is None:
        raise RuntimeError("تعذّر تنزيل uBlock Origin Lite: " + URL)
    got = hashlib.sha256(data).hexdigest()
    if got != SHA256:
        raise RuntimeError(f"uBlock Origin Lite لا يطابق بصمته المثبّتة (المنتظر {SHA256}، الموجود {got})")
    if os.path.exists(dest):
        shutil.rmtree(dest)
    os.makedirs(dest)
    with zipfile.ZipFile(io.BytesIO(data)) as z:
        for n in z.namelist():
            if n.startswith("/") or ".." in n.replace("\\", "/").split("/"):
                raise RuntimeError("مسار غير آمن داخل الملف: " + n)
        z.extractall(dest)
    for must in ("manifest.json", "LICENSE.txt", "js/background.js", "easylist.json"):
        if not os.path.exists(os.path.join(dest, must)):
            raise RuntimeError("ملف ناقص في مانع الإعلانات: " + must)
    open(sf, "w").write(STAMP)
    print(f"✓ مانع الإعلانات uBlock Origin Lite ({TAG}) مطابق لبصمته")


if __name__ == "__main__":
    main()
