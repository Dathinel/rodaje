"""Genera paquetes locales reproducibles de los ejemplos de Plano con Python 3.9+."""

import argparse
import hashlib
import json
import re
import wave
from io import BytesIO
from pathlib import Path
from zipfile import ZipFile, ZipInfo


ROOT = Path(__file__).resolve().parent
FORMATS = {
    "text-style": "rodaje.textstyle",
    "safe-zones": "rodaje.safezones",
    "export-preset": "rodaje.exportpreset",
}


def read(path):
    if path.is_symlink() or not path.is_file():
        raise ValueError(f"Se esperaba un archivo local en {path}")
    # read_text normaliza los finales de línea de Git en Windows.
    data = path.read_text(encoding="utf-8")
    return json.loads(data), data.encode("utf-8")


def build(folder):
    if folder.is_symlink() or (folder / "elementos").is_symlink():
        raise ValueError(f"Se esperaba una carpeta local en {folder}")
    manifest, raw = read(folder / "paquete.json")
    version = manifest["version"]
    if manifest["id"] != folder.name or not re.fullmatch(r"\d+\.\d+\.\d+", version):
        raise ValueError(f"Revisa el identificador y la versión de {folder}")
    files = {"paquete.json": raw}
    for item in manifest["items"]:
        key = item["id"]
        extension = "wav" if item["kind"] == "sound" else "json"
        filename = f"elementos/{key}.{extension}"
        if not re.fullmatch(r"[a-z0-9-]+", key) or filename != item["file"] or filename in files:
            raise ValueError(f"Revisa el archivo de {key}")
        if extension == "wav":
            path = folder / filename
            if path.is_symlink() or not path.is_file():
                raise ValueError(f"Se esperaba un WAV local en {path}")
            data = path.read_bytes()
            with wave.open(BytesIO(data), "rb") as wav:
                if wav.getframerate() != 48000 or wav.getsampwidth() != 2 or wav.getnchannels() not in (1, 2):
                    raise ValueError(f"Formato de audio inesperado en {path}")
            files[filename] = data
            continue
        preset, files[filename] = read(folder / filename)
        if (preset["format"], preset["id"], preset["name"]) != (FORMATS[item["kind"]], key, item["name"]):
            raise ValueError(f"El manifiesto y {filename} difieren")

    buffer = BytesIO()
    with ZipFile(buffer, "w") as archive:
        for name, data in sorted(files.items()):
            # ZIP sin compresión, fecha fija y atributos comunes en todos los sistemas.
            info = ZipInfo(name, (1980, 1, 1, 0, 0, 0))
            info.create_system = 0
            info.external_attr = 0x20
            archive.writestr(info, data)
    return f"{folder.name}-{version}.paquete", buffer.getvalue()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("destino", type=Path, help="Carpeta para los .paquete y SHA256SUMS.txt")
    destination = parser.parse_args().destino
    packages = [build(folder) for folder in sorted(ROOT.glob("plano-*")) if folder.is_dir()]
    if not packages:
        parser.error("No se encontraron los ejemplos de Plano.")
    destination.mkdir(parents=True, exist_ok=True)
    sums = []
    for name, data in packages:
        (destination / name).write_bytes(data)
        sums.append(f"{hashlib.sha256(data).hexdigest()}  {name}\n")
    (destination / "SHA256SUMS.txt").write_bytes("".join(sums).encode("ascii"))
    print("".join(sums), end="")


if __name__ == "__main__":
    main()
