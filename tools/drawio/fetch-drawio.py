# «المخططات» داخل «مسار» — تعمل بدون إنترنت.
#
# بيجهّز فولدر فيه نسخة مجمّدة من محرر المخططات مفتوح المصدر jgraph/drawio (ترخيص Apache 2.0):
#   - من المستودع الرسمي على GitHub، على وسم إصدار مثبّت، ونتأكد إن الـ commit هو نفسه (COMMIT).
#   - بناخد فولدر الواجهة (src/main/webapp) بس، ونشيل ملفات المصدر غير المضغوطة والخادم وخرائط الكود
#     واللغات غير العربية والإنجليزية (الواجهة عربية) — نفس الملفات اللي تشتغل بيها نسخة سطح المكتب.
#   - مابنغيّرش أي ملف من ملفاتها: الاسم والشعار مابيظهروش في «مسار» (اسمها «المخططات»)،
#     وإعدادات الواجهة (الخط، إخفاء الروابط) بتتبعت لها وقت التشغيل من صفحة Diagrams/diagrams.html.
#
# الاستخدام:  python tools/drawio/fetch-drawio.py <فولدر>
import os, shutil, subprocess, sys, tempfile
sys.stdout.reconfigure(encoding="utf-8", errors="replace")

REPO = "https://github.com/jgraph/drawio"
TAG = "v32.8.3"
COMMIT = "9d42d1cbb3b3043971f8fbebf5b2e932db154897"
STAMP = f"drawio={TAG};{COMMIT};v=1"

# بالنسبة لـ src/main/webapp
DROP_DIRS = {"js/diagramly", "js/grapheditor", "WEB-INF", "META-INF", "connect"}
DROP_FILES = {"js/integrate.min.js", "js/viewer.min.js", "js/viewer-static.min.js", "service-worker.js",
              "teams.html", "onedrive3.html", "vsdxImporter.html"}
KEEP_LANG = {"dia.txt", "dia_ar.txt"}


def git(*args, cwd=None):
    subprocess.run(["git", *args], cwd=cwd, check=True)


def wanted(rel):
    rel = rel.replace("\\", "/")
    if rel in DROP_FILES or rel.endswith(".map") or os.path.basename(rel).startswith("workbox-"):
        return False
    if any(rel == d or rel.startswith(d + "/") for d in DROP_DIRS):
        return False
    if rel.startswith("resources/dia") and rel.endswith(".txt") and os.path.basename(rel) not in KEEP_LANG:
        return False
    return True


def main():
    dest = os.path.abspath(sys.argv[1])
    sf = os.path.join(dest, ".masar-stamp")
    if os.path.exists(sf) and open(sf).read().strip() == STAMP and os.path.exists(os.path.join(dest, "index.html")):
        print("✓ المخططات جاهزة (" + STAMP + ")")
        return
    tmp = tempfile.mkdtemp(prefix="drawio-")
    try:
        src = os.path.join(tmp, "drawio")
        git("-c", "advice.detachedHead=false", "clone", "--quiet", "--depth", "1", "--branch", TAG, "--filter=blob:none", "--sparse", REPO, src)
        git("sparse-checkout", "set", "src/main/webapp", cwd=src)
        head = subprocess.run(["git", "rev-parse", "HEAD"], cwd=src, check=True, capture_output=True, text=True).stdout.strip()
        if head != COMMIT:
            raise RuntimeError(f"drawio {TAG}: الـ commit مختلف ({head})")
        web = os.path.join(src, "src", "main", "webapp")
        if os.path.exists(dest):
            shutil.rmtree(dest)
        n = size = 0
        for root, _dirs, files in os.walk(web):
            for f in files:
                full = os.path.join(root, f)
                rel = os.path.relpath(full, web).replace("\\", "/")
                if not wanted(rel):
                    continue
                out = os.path.join(dest, rel)
                os.makedirs(os.path.dirname(out), exist_ok=True)
                shutil.copyfile(full, out)
                n += 1
                size += os.path.getsize(out)
        shutil.copyfile(os.path.join(src, "LICENSE"), os.path.join(dest, "LICENSE.txt"))
        for must in ("index.html", "js/app.min.js", "resources/dia_ar.txt", "mxgraph/css/common.css"):
            if not os.path.exists(os.path.join(dest, must)):
                raise RuntimeError("ملف ناقص في المخططات: " + must)
        open(sf, "w").write(STAMP)
        print(f"✓ المخططات ({TAG}): {n} ملف، {size / 1048576:.1f} MB")
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


if __name__ == "__main__":
    main()
