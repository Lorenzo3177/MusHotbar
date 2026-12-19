"""Collect notices from the exact runtime and libraries in the published bundle."""
import json
from pathlib import Path
import sys
import xml.etree.ElementTree as ET

sys.stdout.reconfigure(encoding="utf-8")
assets = json.loads(Path("obj/project.assets.json").read_text())
cache = Path(next(iter(assets["packageFolders"])))
libraries = json.loads((Path(sys.argv[1]) / "MusHotbar.deps.json").read_text())["libraries"]
for name, meta in sorted(libraries.items()):
    if meta["type"] not in ("package", "runtimepack"):
        continue
    directory = cache / name.lower().removeprefix("runtimepack.")
    if not directory.exists():
        continue
    print(name)
    spec = ET.parse(next(directory.glob("*.nuspec")))
    for field in ("copyright", "authors", "license", "projectUrl"):
        value = spec.findtext(".//{*}" + field)
        if value:
            print(value)
    print()
    for path in directory.iterdir():
        if path.name.lower() in ("license.txt", "third-party-notices.txt", "license"):
            print(path.read_text(encoding="utf-8-sig"))
print("MIT license terms for the MIT components above:")
print(Path("/usr/share/common-licenses/Expat").read_text() if Path("/usr/share/common-licenses/Expat").exists()
      else Path("packaging/MIT.txt").read_text())
