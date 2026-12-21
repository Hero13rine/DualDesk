"""Stage license files from a published app's dependency manifest, or check its ZIP."""
import json
import shutil
import sys
from pathlib import Path
from zipfile import ZipFile


def copy(source, target):
    if not source.is_file() or not source.stat().st_size:
        raise SystemExit(f"Missing or empty notice: {source}")
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, target)


def stage(directory, version, deps=None, cache=None):
    for name in ("LICENSE", "THIRD_PARTY_NOTICES.md"):
        copy(Path(name), directory / name)
    if deps is None:  # The 1.0 Mac app only bundles m1ddc.
        return

    libs = json.loads(deps.read_text())["libraries"]
    app = deps.name.split(".deps.json")[0]
    if f"{app}/{version}" not in libs:
        raise SystemExit(f"Version mismatch in {deps}")
    index = Path("THIRD_PARTY_NOTICES.md").read_text()
    notices = directory / "Notices"
    packs = [key[len("runtimepack."):] for key in libs if key.startswith("runtimepack.")]
    if not packs:
        raise SystemExit(f"Missing runtime dependencies in {deps}")
    for pack in packs:
        name, release = pack.split("/")
        if f"`{name}`" not in index:
            raise SystemExit(f"Review new runtime pack: {pack}")
        dest = notices / f"{name}-{release}"
        folder = cache / pack.lower()
        files = {p.name.lower(): p for p in folder.iterdir()}
        copy(files.get("license") or files.get("license.txt", folder / "LICENSE"), dest / "LICENSE.txt")
        third = "third-party-notices.txt"
        if name.startswith("Microsoft.NETCore.") or third in files:
            copy(files.get(third, folder / third), dest / "THIRD-PARTY-NOTICES.txt")

    packages = [key for key, item in libs.items() if item["type"] == "package"]
    for key in packages:
        if f"`{key}`" not in index:
            raise SystemExit(f"Review dependency and update THIRD_PARTY_NOTICES.md: {key}")
    if packages:  # All current non-runtime NuGet dependencies belong to Windows capture.
        for name in ("SharpGenTools-LICENSE", "Vortice.Windows-LICENSE", "Vortice.Mathematics-LICENSE",
                     "TurboJpeg-LICENSE", "TurboJpeg-NOTICES.md", "libjpeg-turbo-LICENSE.md", "README.ijg"):
            copy(Path("ThirdParty/Windows", name), notices / "ScreenCapture" / name)


def check(directory, archive):
    expected = {name: Path(name) for name in ("LICENSE", "THIRD_PARTY_NOTICES.md")}
    for path in (directory / "Notices").rglob("*"):
        if path.is_file():
            expected[path.relative_to(directory).as_posix()] = path
    if not (directory / "Notices").exists():  # The 1.0 Mac app bundles its notice internally.
        expected["DualDesk.app/Contents/Resources/m1ddc-LICENSE"] = Path("ThirdParty/m1ddc/LICENSE")
    if (directory / "DualDeskDevices.app").exists():
        expected["DualDeskDevices.app/Contents/Resources/m1ddc-LICENSE"] = Path("ThirdParty/m1ddc/LICENSE")
    with ZipFile(archive) as bundle:
        for name, source in expected.items():
            if name not in bundle.namelist() or bundle.read(name) != source.read_bytes():
                raise SystemExit(f"Missing or incorrect {name} in {archive}")


if __name__ == "__main__":
    if sys.argv[1] == "--check":
        check(Path(sys.argv[2]), Path(sys.argv[3]))
    else:
        stage(Path(sys.argv[1]), sys.argv[2], *map(Path, sys.argv[3:]))
