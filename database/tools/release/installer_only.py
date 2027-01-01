"""Build the online installer in release/github without rebuilding the mod."""
from pathlib import Path

import build_release as br


def publish():
    dest = Path(br.OUT) / "github"
    project = Path(br.REPO) / "installer" / "P5RAccessInstaller" / "P5RAccessInstaller.csproj"
    br.sh(br.DOTNET, "publish", str(project), "-c", "Release", "-o", str(dest),
          "--nologo", "-v", "minimal", "-p:NuGetAudit=false")
    exe = (dest / f"{br.NAME} Installer.exe").replace(dest / "Unseen-Desire-Installer.exe")
    print(exe)
    return dest


if __name__ == "__main__":
    publish()
