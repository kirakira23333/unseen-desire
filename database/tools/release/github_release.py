"""Run after build.ps1 with the clean upstream release directory and release notes as arguments."""
import json
from pathlib import Path
import shutil
import sys
import tempfile
import urllib.request
import zipfile

import build_release as br


def build(upstream, notes):
    output = Path(br.OUT)
    built = output / "本地成品"
    version = json.loads((built / "ModConfig.json").read_text("utf-8-sig"))["ModVersion"]
    dest = output / "github" / f"v{version}"
    dest.mkdir(parents=True, exist_ok=True)
    project = Path(br.REPO) / "installer" / "P5RAccessInstaller"
    pub = output / "github-installer"
    br.sh(br.DOTNET, "publish", str(project / "P5RAccessInstaller.csproj"), "-c", "Release",
          "-o", str(pub), "--nologo", "-v", "minimal", "-p:NuGetAudit=false")
    shutil.copyfile(pub / "Unseen Desire Installer.exe", dest / "Unseen-Desire-Installer.exe")

    url = f"https://api.github.com/repos/Reloaded-Project/Reloaded-II/releases/tags/{br.RELOADED_VERSION}"
    with urllib.request.urlopen(url, timeout=30) as response:
        reloaded = next(a for a in json.load(response)["assets"] if a["browser_download_url"] == br.RELOADED_URL)

    with tempfile.TemporaryDirectory(dir=output) as tmp:
        mods = Path(tmp) / "Mods"
        br.copy_tree(upstream / "Mods", mods)
        mod = mods / br.MOD_ID
        (mod / "sounds.pak").unlink(missing_ok=True)
        for sound in (Path(br.REPO) / "database" / "sounds").glob("*.wav"):
            shutil.copyfile(sound, mod / sound.name)
        br.copy_tree(built, mod)
        (mod / "README.txt").write_text(br.render_readme(version), encoding="utf-8")
        versions = {p.parent.name: json.loads(p.read_text("utf-8-sig"))["ModVersion"]
                    for p in mods.glob("*/ModConfig.json")}
        package = dest / "Unseen-Desire-Mod.zip"
        files = []
        with zipfile.ZipFile(package, "w", zipfile.ZIP_DEFLATED) as archive:
            for path in sorted(mods.rglob("*")):
                if not path.is_file():
                    continue
                name = path.relative_to(tmp).as_posix()
                archive.write(path, name)
                files.append({"path": name, "size": path.stat().st_size, "sha256": br.sha256(path)})
        manifest = {"version": version, "notes": notes, "packageSize": package.stat().st_size,
                    "reloadedUrl": br.RELOADED_URL, "reloadedVersion": br.RELOADED_VERSION,
                    "reloadedSha256": reloaded["digest"].removeprefix("sha256:"), "mods": versions, "files": files}
        (dest / "manifest.json").write_text(json.dumps(manifest, ensure_ascii=False), encoding="utf-8")
        print(f"{dest} ({len(files)} files, {len(versions)} mods)")


if __name__ == "__main__":
    build(Path(sys.argv[1]), sys.argv[2])
