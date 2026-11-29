#!/usr/bin/env python3
"""
«دليل مسار X.pdf» من Help/Guide.html — بخط Readex Pro وتنسيق الطباعة (غلاف، محتويات، كل جزء في صفحة، أرقام صفحات).

    python tools/guide/guide-pdf.py 4.3.101 "out/دليل مسار 4.3.101.pdf"

يحتاج Google Chrome أو Microsoft Edge (الطباعة بدون واجهة).
"""
import datetime, os, shutil, subprocess, sys, tempfile, pathlib

def main():
    if len(sys.argv) != 3:
        print(__doc__); sys.exit(2)
    version, out = sys.argv[1], os.path.abspath(sys.argv[2])
    help_dir = pathlib.Path(__file__).resolve().parents[2] / "src" / "LecturePlayer" / "Help"
    html = (help_dir / "Guide.html").read_text(encoding="utf-8")
    html = html.replace("{{VERSION}}", version).replace("{{YEAR}}", str(datetime.date.today().year))
    browser = next((b for b in ("google-chrome", "chromium", "chromium-browser", "msedge",
                                r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                                r"C:\Program Files\Google\Chrome\Application\chrome.exe")
                    if shutil.which(b) or os.path.exists(b)), None)
    if browser is None:
        sys.exit("Chrome/Edge غير موجود")
    with tempfile.TemporaryDirectory() as tmp:
        page = pathlib.Path(tmp) / "guide.html"
        page.write_text(html, encoding="utf-8")
        shutil.copy(help_dir / "ReadexPro.ttf", tmp)
        os.makedirs(os.path.dirname(out) or ".", exist_ok=True)
        subprocess.run([browser, "--headless=new", "--no-sandbox", "--disable-gpu", "--no-pdf-header-footer",
                        "--virtual-time-budget=8000", f"--print-to-pdf={out}", page.as_uri() + "?print=1"],
                       check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=180)
    print(out, os.path.getsize(out))

if __name__ == "__main__":
    main()
