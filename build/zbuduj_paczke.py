"""Buduje paczke: python build/zbuduj_paczke.py --wersja 0.9.0-beta --exe <LocalizationTool.exe> --tpk <classdata.tpk>

LocalizationTool.exe i classdata.tpk pochodza z repozytorium "instalator" (jego wydania albo wlasnej kompilacji).
"""
import argparse, datetime, hashlib, shutil, zipfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
FOLDER = "Spolszczenie Heart of the Forest"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--wersja", required=True)
    ap.add_argument("--exe", required=True, type=Path)
    ap.add_argument("--tpk", required=True, type=Path)
    a = ap.parse_args()
    dist = REPO / "dist"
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
    print(z.name, f"{z.stat().st_size/1048576:.1f} MB", h)


if __name__ == "__main__":
    main()
