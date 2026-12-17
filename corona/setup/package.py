"""Build and test an offline installer from the verified bridge, core and pinned loader."""
import argparse
import hashlib
import io
import os
from pathlib import Path
import subprocess
import tempfile
from urllib.request import urlopen
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

ROOT = Path(__file__).resolve().parents[2]
SETUP = ROOT / "corona/setup"
BUILD = ROOT / "corona/build"
LOADER_SHA = "646e70e3881917b4927f22840c4a8918a0be89ad9061d85454dfd7d9ec20b502"
UPSTREAM_SHA = "efdeabd50b2bea417403ac63da9d5bba1db5a3d3d96c2b4cc989ed0d47dc200a"
URL = "https://github.com/TheeHorse/SAGE-Unlocked/releases/download/v1.9.5/SAGE-Unlocked.zip"
EXE = "红警3高帧与自动修理_一键安装.exe"
GUIDE = "安装说明.txt"


def digest(data):
    return hashlib.sha256(data).hexdigest()


def loader(local):
    if local:
        data = local.read_bytes()
    else:
        with urlopen(URL, timeout=60) as response:
            upstream = response.read(2**20)
        if digest(upstream) != UPSTREAM_SHA:
            raise ValueError("Unexpected SAGE Unlocked 1.9.5 archive")
        with ZipFile(io.BytesIO(upstream)) as z:
            data = z.read("SAGE-Unlocked/Red Alert 3/d3d9.dll")
    if digest(data) != LOADER_SHA:
        raise ValueError("Unexpected RA3 d3d9.dll")
    return data


def windows_text(text):
    return (text.replace("\r\n", "\n").rstrip() + "\n").replace("\n", "\r\n").encode("utf-8-sig")


def archive(files):
    stream = io.BytesIO()
    with ZipFile(stream, "w") as z:
        for name, data in files.items():
            if not data or ".." in name or name.startswith("/") or ":" in name:
                raise ValueError("Invalid member " + name)
            z.writestr(ZipInfo(name), data, compress_type=ZIP_DEFLATED)
    with ZipFile(stream) as z:
        if z.namelist() != list(files) or any(z.read(k) != v for k, v in files.items()):
            raise ValueError("Package verification failed")
    return stream.getvalue()


def sources():
    # Only include source files, never a local checkout, recordings or test builds.
    names = ["LICENSE", "README.md", "README.upstream.md", "docs/TECHNICAL.md",
             "dll/proxy.c", "dll/build.bat", "src/Unlocker.cs", "corona/Build.ps1", "corona/SAGEUnlocked.ini",
             "corona/AutoRepair.cs", "corona/AutoZoom.cs", "corona/RepairControl.cs",
             "corona/StartupZoom.cs", "corona/TraceHooks.cs", "corona/setup/GameLocator.cs",
             "corona/setup/InstallerEngine.cs", "corona/setup/ModSettings.cs", "corona/setup/Setup.cs",
             "corona/setup/Controls.cs", "corona/setup/Mark.cs",
             "corona/setup/setup.manifest", "corona/setup/package.py", "corona/setup/instructions.txt"]
    for name in ("BridgeSmoke.cs", "MockCore.cs", "InspectExtension.cs", "TimingFixture.cs",
                 "NativeRepairSmoke.cs", "InstallerTest.cs", "SettingsTest.cs", "verify_startup.py", "verify_repair.py",
                 "verify_timing.py"):
        names.append("corona/tests/" + name)
    return archive({n: (ROOT / n).read_bytes() for n in names})


def build(path, payload):
    csc = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework/v4.0.30319/csc.exe"
    compiler = [str(csc), "/nologo", "/optimize+", "/codepage:65001", "/langversion:5"]
    for name, data in payload.items():
        (path / name).write_bytes(data)
    subprocess.run(compiler + ["/out:Mark.exe", "/r:System.Drawing.dll", SETUP / "Mark.cs"], cwd=path, check=True)
    subprocess.run([path / "Mark.exe"], cwd=path, check=True)
    subprocess.run(compiler + ["/target:winexe", "/out:CoronaSetup.exe", "/win32icon:Corona.ico",
                               "/win32manifest:" + str(SETUP / "setup.manifest"),
                               "/r:System.Drawing.dll", "/r:System.Windows.Forms.dll", "/r:System.Core.dll"] +
                   ["/resource:" + n + "," + n for n in payload] +
                   [SETUP / n for n in ("Setup.cs", "Controls.cs", "ModSettings.cs", "GameLocator.cs",
                                        "InstallerEngine.cs")], cwd=path, check=True)
    subprocess.run(compiler + ["/out:InstallerTest.exe", ROOT / "corona/tests/InstallerTest.cs"], cwd=path, check=True)
    subprocess.run([path / "InstallerTest.exe"], cwd=path, check=True)
    subprocess.run(compiler + ["/out:SettingsTest.exe", "/r:System.Core.dll", "/r:System.Drawing.dll",
                               "/r:System.Windows.Forms.dll", ROOT / "corona/tests/SettingsTest.cs"], cwd=path, check=True)
    subprocess.run([path / "SettingsTest.exe"], cwd=path, check=True, timeout=45)
    return (path / "CoronaSetup.exe").read_bytes()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--loader", type=Path, help="Offline copy of SAGE Unlocked 1.9.5 RA3 d3d9.dll")
    parser.add_argument("--output", type=Path, default=ROOT / "SAGE-Unlocked-Corona.zip")
    args = parser.parse_args()
    payload = {
        "d3d9.dll": loader(args.loader),
        "CnCFpsUnlocker.dll": (BUILD / "SAGECorona.1.3.dll").read_bytes(),
        "CnCFpsUnlocker.original.dll": (BUILD / "CnCFpsUnlocker.dll").read_bytes(),
        "SAGEUnlocked.ini": (ROOT / "corona/SAGEUnlocked.ini").read_bytes(),
    }
    with tempfile.TemporaryDirectory(prefix="CoronaSetup-") as temp:
        exe = build(Path(temp), payload)
    members = {EXE: exe, GUIDE: windows_text((SETUP / "instructions.txt").read_text(encoding="utf-8-sig"))}
    members.update({"手动安装/" + k: v for k, v in payload.items()})
    members["开源资料/LICENSE.txt"] = (ROOT / "LICENSE").read_bytes()
    members["开源资料/源码与构建说明.zip"] = sources()
    members["开源资料/SHA256.txt"] = windows_text("\n".join(digest(data) + "  " + n for n, data in members.items()))
    package = archive(members)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_bytes(package)
    if args.output.read_bytes() != package:
        raise IOError("Saved ZIP differs from verified contents")
    print("PASS: verified one-click installer, manual payload, guide and sources", digest(package))
    if os.environ.get("GITHUB_OUTPUT"):
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
            print("digest=sha256:" + digest(package), file=output)


if __name__ == "__main__":
    main()
