"""Developer tool: builds the watch app and face for EVERY supported device and packs them,
with the USB part-number -> device map, into desktop/watch-bundle.zip. The Windows app embeds
that zip, so end users never need the SDK. Run: python tools/build-watch-bundle.py"""
import json, os, re, subprocess, sys, zipfile
from concurrent.futures import ThreadPoolExecutor

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CIQ = os.path.join(os.environ["APPDATA"], "Garmin", "ConnectIQ")
SDK = open(os.path.join(CIQ, "current-sdk.cfg")).read().strip()
KEY = os.path.join(os.path.expanduser("~"), ".ciq", "developer_key.der")
OUT = os.path.join(ROOT, "desktop", "watch-build")
# project folder -> file name on the watch (GARMIN\APPS\<NAME>.PRG, settings in APPS\SETTINGS\<NAME>.SET)
PROJECTS = {"garmin": "AILIMITS", "face": "AILFACE"}


def products(proj):
    return re.findall(r'<iq:product id="([^"]+)"', open(os.path.join(ROOT, proj, "manifest.xml"), encoding="utf8").read())


def build(job):
    proj, dev = job
    out = os.path.join(OUT, proj, dev + ".prg")
    if os.path.exists(out):
        return job, True, ""
    r = subprocess.run([os.path.join(SDK, "bin", "monkeyc.bat"), "-d", dev, "-r", "-f",
                        os.path.join(ROOT, proj, "monkey.jungle"), "-o", out, "-y", KEY],
                       capture_output=True, text=True)
    for extra in (".prg.debug.xml", "-settings.json", "-complications.json"):
        try: os.remove(out[:-4] + extra)
        except OSError: pass
    return job, r.returncode == 0 and os.path.exists(out), (r.stdout + r.stderr)[-400:]


def main():
    jobs = [(p, d) for p in PROJECTS for d in products(p)]
    for p in PROJECTS: os.makedirs(os.path.join(OUT, p), exist_ok=True)
    failed = []
    with ThreadPoolExecutor(int(os.environ.get("JOBS", "4"))) as ex:
        for i, (job, ok, log) in enumerate(ex.map(build, jobs), 1):
            print(f"[{i}/{len(jobs)}] {job[0]}/{job[1]}: {'ok' if ok else 'FAILED'}", flush=True)
            if not ok: failed.append((job, log))

    devices, parts = {}, {}
    for dev in sorted({d for _, d in jobs}):
        c = json.load(open(os.path.join(CIQ, "Devices", dev, "compiler.json"), encoding="utf8"))
        devices[dev] = {"name": c.get("displayName", dev).replace("®", "").replace("™", ""),
                        "app": os.path.exists(os.path.join(OUT, "garmin", dev + ".prg")),
                        "face": os.path.exists(os.path.join(OUT, "face", dev + ".prg"))}
        for pn in c.get("partNumbers", []):
            parts[pn["number"].upper()] = dev

    z = os.path.join(ROOT, "desktop", "watch-bundle.zip")
    with zipfile.ZipFile(z, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as f:
        f.writestr("index.json", json.dumps({"files": PROJECTS, "devices": devices, "parts": parts}))
        for proj in PROJECTS:
            for dev in devices:
                p = os.path.join(OUT, proj, dev + ".prg")
                if os.path.exists(p): f.write(p, f"{proj}/{dev}.prg")
    print(f"\n{z}: {os.path.getsize(z) // 1024} KB, {len(devices)} devices, {len(parts)} part numbers")
    for job, log in failed: print("FAILED", job, log)
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
