"""Buduje paczke: python build/zbuduj_paczke.py --wersja 0.9.0-beta

Kompiluje wlasny instalator z src/Instalator (wymaga .NET SDK 8+) i sklada ZIP w dist/.
"""
import argparse, datetime, hashlib, shutil, subprocess, zipfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
FOLDER = "Spolszczenie Heart of the Forest"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--wersja", required=True)
    a = ap.parse_args()
    dist = REPO / "dist"
    exe_dir = dist / "_exe"
    shutil.rmtree(exe_dir, ignore_errors=True)
    subprocess.run(["dotnet", "publish", str(REPO / "src/Instalator/Instalator.csproj"), "-c", "Release", "-r", "win-x64",
                    "--self-contained", "true", "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true",
                    "-p:DebugType=None", "-o", str(exe_dir), "-v", "q", "--nologo"], check=True)
    a.exe = exe_dir / "Instalator.exe"
    a.tpk = REPO / "lib/classdata.tpk"
    pkg = dist / FOLDER
    if pkg.exists():
        shutil.rmtree(pkg)
    dane = pkg / "dane"
    (dane / ".tools/uabea").mkdir(parents=True)
    (dane / "translation_work/werewolf").mkdir(parents=True)
    shutil.copy2(a.exe, pkg / "Zainstaluj spolszczenie.exe")
    for f in ("CZYTAJ MNIE.txt", "LICENCJE.txt", "Odinstaluj spolszczenie.bat"):
        shutil.copy2(REPO / "zasoby" / f, pkg / f)
    shutil.copy2(a.tpk, dane / ".tools/uabea/classdata.tpk")
    shutil.copy2(REPO / "tlumaczenie/latka.json", dane / "translation_work/werewolf/latka.json")
    (dane / "wersja.txt").write_text(f"Spolszczenie {a.wersja} ({datetime.date.today().isoformat()})", encoding="utf-8")
    z = dist / f"Spolszczenie-Heart-of-the-Forest-{a.wersja}.zip"
    with zipfile.ZipFile(z, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        for p in sorted(pkg.rglob("*")):
            arc = p.relative_to(dist).as_posix()
            zf.writestr(arc + "/", "") if p.is_dir() else zf.write(p, arc)
    h = hashlib.sha256(z.read_bytes()).hexdigest()
    (dist / "SHA256SUMS.txt").write_text(f"{h}  {z.name}\n", encoding="utf-8")
    shutil.rmtree(exe_dir, ignore_errors=True)
    print(z.name, f"{z.stat().st_size/1048576:.1f} MB", h)


if __name__ == "__main__":
    main()
