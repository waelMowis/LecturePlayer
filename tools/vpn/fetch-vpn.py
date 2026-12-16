# الـVPN المدمج في متصفح «مواقعي»: محرّكان مفتوحا المصدر كما هما، بإصدار وبصمة SHA-256 مثبّتين:
#   - usque (MIT): عميل Cloudflare WARP بوضع MASQUE، يعمل بروكسي SOCKS5 محليًا بلا صلاحيات مدير ولا برنامج على الجهاز.
#   - Tor (BSD-3، حزمة Tor Expert Bundle الرسمية): الاحتياطي، ولاختيار دولة الخروج. نأخذ tor.exe وملف geoip فقط.
#
# الاستخدام:  python tools/vpn/fetch-vpn.py <فولدر>      ← <فولدر>\usque.exe و<فولدر>\tor\tor.exe و<فولدر>\tor\geoip
import hashlib, io, os, shutil, sys, tarfile, urllib.request, zipfile
sys.stdout.reconfigure(encoding="utf-8", errors="replace")

USQUE_TAG = "v5.0.0"
USQUE_URL = "https://github.com/Diniboy1123/usque/releases/download/v5.0.0/usque_5.0.0_windows_amd64.zip"
USQUE_SHA256 = "0d0f9d9083386a3e73922839d9ade8bcdd1347d12534a5b944e1850865484dd3"
TOR_VER = "16.0.4"
TOR_URL = f"https://dist.torproject.org/torbrowser/{TOR_VER}/tor-expert-bundle-windows-x86_64-{TOR_VER}.tar.gz"
TOR_SHA256 = "a604c095282582fb7a466a47c945715f0ea148cbe8bbfe71a070970c702dbbd9"
STAMP = f"usque={USQUE_TAG};{USQUE_SHA256};tor={TOR_VER};{TOR_SHA256};v=1"


def get(url, sha, name):
    data = None
    for attempt in range(3):
        try:
            with urllib.request.urlopen(url, timeout=180) as r:
                data = r.read()
            break
        except Exception as ex:
            print(f"{name}: محاولة {attempt + 1}: {ex}")
    if data is None:
        raise RuntimeError(f"تعذّر تنزيل {name}: {url}")
    got = hashlib.sha256(data).hexdigest()
    if got != sha:
        raise RuntimeError(f"{name} لا يطابق بصمته المثبّتة (المنتظر {sha}، الموجود {got})")
    return data


def main():
    dest = os.path.abspath(sys.argv[1])
    sf = os.path.join(dest, ".masar-stamp")
    if os.path.exists(sf) and open(sf).read().strip() == STAMP and os.path.exists(os.path.join(dest, "usque.exe")) and os.path.exists(os.path.join(dest, "tor", "tor.exe")):
        print("✓ الـVPN المدمج جاهز (" + STAMP + ")")
        return
    usq = get(USQUE_URL, USQUE_SHA256, "usque")
    tor = get(TOR_URL, TOR_SHA256, "Tor")
    if os.path.exists(dest):
        shutil.rmtree(dest)
    os.makedirs(os.path.join(dest, "tor"))
    with zipfile.ZipFile(io.BytesIO(usq)) as z:
        open(os.path.join(dest, "usque.exe"), "wb").write(z.read("usque.exe"))
        open(os.path.join(dest, "usque-LICENSE.md"), "wb").write(z.read("LICENSE.md"))
    want = {"tor/tor.exe": "tor.exe", "data/geoip": "geoip", "data/geoip6": "geoip6"}
    found = set()
    with tarfile.open(fileobj=io.BytesIO(tor), mode="r:gz") as t:
        for m in t.getmembers():
            n = m.name.replace("\\", "/").lstrip("./")
            if n in want and m.isfile():
                open(os.path.join(dest, "tor", want[n]), "wb").write(t.extractfile(m).read())
                found.add(n)
    missing = set(want) - found
    if missing:
        raise RuntimeError("ملفات ناقصة في حزمة Tor: " + ", ".join(sorted(missing)))
    open(sf, "w").write(STAMP)
    print(f"✓ الـVPN المدمج: usque {USQUE_TAG} وTor {TOR_VER} مطابقان لبصمتيهما")


if __name__ == "__main__":
    main()
