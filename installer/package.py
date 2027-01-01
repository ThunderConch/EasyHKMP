"""Builds EasyHKMP and packages multi-OS zips plus 1-Click single-file installers:
  - installer/EasyHKMP-Installer.exe      (Windows 10/11, net472 self-contained)
  - installer/EasyHKMP-Installer.command  (macOS self-extracting single file)
  - installer/EasyHKMP-Installer.sh       (Linux / Steam Deck self-extracting single file)
  - installer/EasyHKMP.zip                (classic multi-OS zip)
  - installer/EasyHKMP-manual.zip         (manual copy zip)

Usage:
  python installer/package.py REFERENCES_1.5.12620 [--dotnet PATH]
  python installer/package.py REFERENCES_1.5.78 REFERENCES_1.5.12620 [--dotnet PATH]
"""
import argparse
import hashlib
import io
import os
import pathlib
import shutil
import subprocess
import sys
import time
import zipfile

root = pathlib.Path(__file__).resolve().parent.parent

parser = argparse.ArgumentParser(description="Package EasyHKMP zips and 1-Click OS installers.")
parser.add_argument("refs", nargs="+", help="1 path (1.5.12620) or 2 paths (1.5.78 then 1.5.12620)")
parser.add_argument("--dotnet", default="dotnet", help="Path to dotnet executable")
args = parser.parse_args()

if len(args.refs) == 1:
    builds = {"HKMP-1.5.12620": ("1.5.12620", args.refs[0])}
elif len(args.refs) == 2:
    # The folder of 1.5.78 keeps its name, because the updater of 3.0.0-easy2 looks for it
    builds = {"HKMP": ("1.5.78", args.refs[0]), "HKMP-1.5.12620": ("1.5.12620", args.refs[1])}
else:
    sys.exit(__doc__)

dotnet = args.dotnet
files = {
    "Install.bat": root / "installer" / "Install.bat",
    "README.txt": root / "installer" / "README.txt",
    "files/install.ps1": root / "installer" / "install.ps1",
    "install-linux.sh": root / "installer" / "install-linux.sh",
    "install-mac.sh": root / "installer" / "install-mac.sh",
    "EasyHKMP-Linux.desktop": root / "installer" / "EasyHKMP-Linux.desktop",
}
manual_folders = {"HKMP": "Hollow Knight 1.5.78.11833", "HKMP-1.5.12620": "Hollow Knight 1.5.12620"}
manual = {"README.txt": root / "installer" / "README-manual.txt"}

# Ensure Linux/macOS scripts have strict LF line endings
linux = {name: path for name, path in files.items() if path.suffix in (".sh", ".desktop")}
for path in linux.values():
    raw = path.read_bytes()
    if b"\r" in raw:
        path.write_bytes(raw.replace(b"\r\n", b"\n"))

checksum_lines = ["# EasyHKMP mod payload checksums v1 (RELPATH\tSIZE\tSHA256)"]
for folder, (version, references) in builds.items():
    references = pathlib.Path(references).resolve()
    if (references / "TeamCherry.TK2D.dll").exists() != (version == "1.5.12620"):
        sys.exit(f"Not packaged: {references} is not from version {version}.")

    build = root / "HKMP" / "bin" / version
    (build / "HKMP.dll").unlink(missing_ok=True)
    hkmp_assets = root / "HKMP" / "obj" / "project.assets.json"
    build_cmd = [
        dotnet, "build", str(root / "HKMP" / "HKMP.csproj"), "-c", "Release", "-v", "q", "-nologo", "--no-incremental",
        f"-p:References={references}", f"-p:OutputDirectory={build}"
    ]
    if hkmp_assets.exists():
        build_cmd.append("--no-restore")
    result = subprocess.run(build_cmd)
    if result.returncode != 0:
        sys.exit(f"Not packaged: the build for {version} failed.")

    mod = {
        "HKMP.dll": build / "HKMP.dll",
        "BouncyCastle.Cryptography.dll": build / "BouncyCastle.Cryptography.dll",
        "LICENSE.txt": root / "LICENSE",
        "FORK_CHANGES.md": root / "FORK_CHANGES.md",
        "BouncyCastle-LICENSE.md": root / "installer" / "BouncyCastle-LICENSE.md",
    }
    for req_dll in ("HKMP.dll", "BouncyCastle.Cryptography.dll"):
        dll_path = mod[req_dll]
        if not dll_path.exists():
            sys.exit(f"Not packaged: {dll_path} is missing.")
        raw_dll = dll_path.read_bytes()
        sha_hex = hashlib.sha256(raw_dll).hexdigest()
        checksum_lines.append(f"{folder}/{req_dll}\t{len(raw_dll)}\t{sha_hex}")
    files |= {f"files/{folder}/{name}": path for name, path in mod.items()}
    manual |= {f"{manual_folders[folder]}/Mods/HKMP/{name}": path for name, path in mod.items()}

checksums_file = root / "installer" / "OneClickInstaller" / "obj" / "checksums.tsv"
checksums_file.parent.mkdir(parents=True, exist_ok=True)
checksums_file.write_bytes(("\n".join(checksum_lines) + "\n").encode("utf-8"))
files["files/checksums.tsv"] = checksums_file
manual["checksums.tsv"] = checksums_file

for path in (files | manual).values():
    if not path.exists():
        sys.exit(f"Not packaged: {path} is missing.")

def write_zip_entries(zf: zipfile.ZipFile, entry_map: dict[str, pathlib.Path]):
    for name, path in entry_map.items():
        if name not in linux:
            zf.write(path, name)
            continue
        script = zipfile.ZipInfo(name, date_time=time.localtime(path.stat().st_mtime)[:6])
        script.create_system = 3
        script.external_attr = 0o100755 << 16
        script.compress_type = zipfile.ZIP_DEFLATED
        zf.writestr(script, path.read_bytes())

installer_dir = root / "installer"
with zipfile.ZipFile(installer_dir / "EasyHKMP.zip", "w", zipfile.ZIP_DEFLATED) as package:
    write_zip_entries(package, files)
with zipfile.ZipFile(installer_dir / "EasyHKMP-manual.zip", "w", zipfile.ZIP_DEFLATED) as package:
    write_zip_entries(package, manual)

# ---- 1. Windows 1-Click Installer (EasyHKMP-Installer.exe) ----
win_payload_files = {k: v for k, v in files.items() if k.startswith("files/")}
win_payload_zip = installer_dir / "OneClickInstaller" / "obj" / "payload.zip"
win_payload_zip.parent.mkdir(parents=True, exist_ok=True)
with zipfile.ZipFile(win_payload_zip, "w", zipfile.ZIP_DEFLATED) as wz:
    for name, path in win_payload_files.items():
        wz.write(path, name)

win_proj = installer_dir / "OneClickInstaller" / "OneClickInstaller.csproj"
win_assets = installer_dir / "OneClickInstaller" / "obj" / "project.assets.json"
win_cmd = [
    dotnet, "build", str(win_proj), "-c", "Release", "-v", "q", "-nologo",
    f"-p:PayloadZip={win_payload_zip}"
]
if win_assets.exists():
    win_cmd.append("--no-restore")
win_build = subprocess.run(win_cmd)
if win_build.returncode != 0:
    sys.exit("Not packaged: OneClickInstaller build failed.")

win_exe_src = installer_dir / "OneClickInstaller" / "bin" / "Release" / "net472" / "EasyHKMP-Installer.exe"
win_exe_dst = installer_dir / "EasyHKMP-Installer.exe"
shutil.copy2(win_exe_src, win_exe_dst)

# ---- 2. macOS (.command) & Linux (.sh) Self-Extracting 1-Click Installers ----
def make_self_extracting(out_path: pathlib.Path, script_name: str, pause_on_exit: bool, relaunch_tty: bool = False):
    payload_buf = io.BytesIO()
    unix_entries = {k: v for k, v in files.items() if k == script_name or (k.startswith("files/") and not k.endswith(".ps1"))}
    with zipfile.ZipFile(payload_buf, "w", zipfile.ZIP_DEFLATED) as uz:
        write_zip_entries(uz, unix_entries)

    # On Linux/Steam Deck, GUI double-click runs without a TTY (with DISPLAY or WAYLAND_DISPLAY set).
    # Re-launch THIS self-extracting script inside a terminal BEFORE creating/cleaning TMPDIR_SETUP so
    # daemonized terminal launchers never trigger trap cleanup EXIT and delete the payload prematurely.
    # Terminal list and flags mirror install-linux.sh:open_terminal() so no fallback race can occur.
    tty_relaunch_block = (
        'if [ ! -t 0 ] && [ ! -t 1 ] && [ -n "${DISPLAY:-}${WAYLAND_DISPLAY:-}" ] && [ -z "${EASYHKMP_IN_TERM:-}" ]; then\n'
        '  SELF="$(readlink -f "$0" 2>/dev/null || realpath "$0" 2>/dev/null || echo "$0")"\n'
        '  export EASYHKMP_IN_TERM=1\n'
        '  for term in konsole gnome-terminal ptyxis kgx xfce4-terminal mate-terminal kitty foot alacritty x-terminal-emulator xterm; do\n'
        '    if command -v "$term" >/dev/null 2>&1; then\n'
        '      case "$term" in\n'
        '        gnome-terminal|ptyxis|kgx) exec "$term" -- bash "$SELF" "$@" ;;\n'
        '        xfce4-terminal|mate-terminal) exec "$term" -x bash "$SELF" "$@" ;;\n'
        '        kitty|foot) exec "$term" bash "$SELF" "$@" ;;\n'
        '        *) exec "$term" -e bash "$SELF" "$@" ;;\n'
        '      esac\n'
        '    fi\n'
        '  done\n'
        'fi\n'
        if relaunch_tty else ""
    )

    pause_block = (
        '\necho ""\nread -r -p "Press Enter to close... / 창을 닫으려면 Enter를 누르세요... " _ || true\n'
        if pause_on_exit else "\n"
    )
    header = (
        "#!/usr/bin/env bash\n"
        "set -e\n"
        f"{tty_relaunch_block}"
        'TMPDIR_SETUP="$(mktemp -d /tmp/EasyHKMP-Setup-XXXXXX)"\n'
        'cleanup() { rm -rf -- "$TMPDIR_SETUP"; }\n'
        "trap cleanup EXIT\n"
        'ARCHIVE_LINE="$(awk \'/^__ARCHIVE__$/{print NR + 1; exit 0;}\' "$0")"\n'
        'tail -n "+$ARCHIVE_LINE" "$0" > "$TMPDIR_SETUP/payload.zip"\n'
        'if command -v unzip >/dev/null 2>&1; then\n'
        '  unzip -qo "$TMPDIR_SETUP/payload.zip" -d "$TMPDIR_SETUP"\n'
        'elif command -v bsdtar >/dev/null 2>&1; then\n'
        '  bsdtar -xf "$TMPDIR_SETUP/payload.zip" -C "$TMPDIR_SETUP"\n'
        'elif command -v python3 >/dev/null 2>&1; then\n'
        '  python3 -I -m zipfile -e "$TMPDIR_SETUP/payload.zip" "$TMPDIR_SETUP"\n'
        'else\n'
        '  echo "Error: unzip, bsdtar, or python3 is required to extract EasyHKMP." >&2\n'
        '  exit 1\n'
        'fi\n'
        f'chmod +x "$TMPDIR_SETUP/{script_name}"\n'
        "set +e\n"
        f'bash "$TMPDIR_SETUP/{script_name}" "$@"\n'
        "RC=$?\n"
        f"{pause_block}"
        "exit $RC\n"
        "__ARCHIVE__\n"
    ).encode("utf-8")

    out_path.write_bytes(header + payload_buf.getvalue())
    try:
        os.chmod(out_path, 0o755)
    except OSError:
        pass

make_self_extracting(installer_dir / "EasyHKMP-Installer.command", "install-mac.sh", pause_on_exit=True, relaunch_tty=False)
make_self_extracting(installer_dir / "EasyHKMP-Installer.sh", "install-linux.sh", pause_on_exit=True, relaunch_tty=True)

for artifact in [
    installer_dir / "EasyHKMP-Installer.exe",
    installer_dir / "EasyHKMP-Installer.command",
    installer_dir / "EasyHKMP-Installer.sh",
    installer_dir / "EasyHKMP.zip",
    installer_dir / "EasyHKMP-manual.zip",
]:
    print(f"PACKAGED: {artifact.name} ({artifact.stat().st_size:,} bytes)")
