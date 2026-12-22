#!/usr/bin/python3
"""Install Happ Tray for this user, remove it or build a Debian package."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

sys.dont_write_bytecode = True
from happtray.autostart import desktop_entry, remove_for

HERE = Path(__file__).resolve().parent
VERSION = "1.6.0~beta1"
EXTENSION = "happ-tray@egoricb.github.io"
LAUNCHER = b"""#!/usr/bin/python3 -IB
import os
from pathlib import Path
import runpy
import sys

launcher = Path(__file__).resolve()
os.environ["HAPP_TRAY_LAUNCHER"] = str(launcher)
sys.path.insert(0, str(launcher.parents[1] / "lib/happ-tray"))
runpy.run_module("happtray", run_name="__main__")
"""


def payload(prefix, share):
    launcher = prefix / "bin/happ-tray"
    modules = prefix / "lib/happ-tray/happtray"
    files = {
        launcher: LAUNCHER,
        share / "applications/happ-tray.desktop": desktop_entry(launcher).encode(),
        share / "icons/hicolor/scalable/apps/happ-tray.svg": (HERE / "happ-tray.svg").read_bytes(),
        share / "doc/happ-tray/copyright": (HERE.parent / "LICENSE").read_bytes(),
    }
    for module in (HERE / "happtray").glob("*.py"):
        files[modules / module.name] = module.read_bytes()
    for name in ("extension.js", "metadata.json"):
        files[share / "gnome-shell/extensions" / EXTENSION / name] = (HERE / "gnome" / name).read_bytes()
    if modules / "__main__.py" not in files:
        raise FileNotFoundError("Missing happtray/__main__.py")
    return files


def write(path, data, mode=0o644):
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=path.parent) as tmp:
        staged = Path(tmp) / path.name
        staged.write_bytes(data)
        staged.chmod(mode)
        staged.replace(path)


def user_install(uninstall):
    prefix = Path.home() / ".local"
    share = Path(os.environ.get("XDG_DATA_HOME", ""))
    if not share.is_absolute():
        share = prefix / "share"
    launcher = prefix / "bin/happ-tray"
    manifest = prefix / "lib/happ-tray/installed.json"
    files = payload(prefix, share)
    if manifest.is_symlink():
        raise FileExistsError(f"Unexpected symlink at {manifest}")
    old = json.loads(manifest.read_text()) if manifest.exists() else {}
    if uninstall and not old:
        print("No per-user installation found.")
        return
    # Compare only expected destinations. Never use a manifest as a list of
    # arbitrary files to remove or overwrite.
    for path in files:
        if path.is_symlink() or (path.exists() and
                old.get(str(path)) != hashlib.sha256(path.read_bytes()).hexdigest()):
            raise FileExistsError(f"Unmanaged or locally modified file at {path}")
    if uninstall:
        remove_for(launcher)
        for path in files:
            path.unlink(missing_ok=True)
        manifest.unlink()
        for directory in (manifest.parent / "happtray", manifest.parent, share / "doc/happ-tray",
                          share / "gnome-shell/extensions" / EXTENSION):
            if directory.is_dir() and not any(directory.iterdir()):
                directory.rmdir()
        print("Removed the per-user installation.")
        return
    check = subprocess.run(["/usr/bin/python3", "-IB", "-c", "from gi.repository import Gio, GLib"])
    if check.returncode:
        raise SystemExit("Install PyGObject for the system Python (python3-gi on Debian/Ubuntu).")
    hashes = {}
    for path, data in files.items():
        write(path, data, 0o755 if path == launcher else 0o644)
        hashes[str(path)] = hashlib.sha256(data).hexdigest()
    write(manifest, json.dumps(hashes, sort_keys=True).encode())
    print(f"Installed {launcher}")
    print("GNOME Shell (optional): sign out and back in, then run")
    print(f"gnome-extensions enable {EXTENSION}")


def build_deb():
    dest = HERE / "dist" / f"happ-tray_{VERSION}_all.deb"
    dest.parent.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=dest.parent) as tmp:
        stage = Path(tmp) / "root"
        control = f"""Package: happ-tray
Version: {VERSION}
Architecture: all
Section: net
Priority: optional
Maintainer: EgoricB <180981321+EgoricB@users.noreply.github.com>
Homepage: https://github.com/EgoricB/happ-tray-toggle
Depends: python3 (>= 3.9), python3-gi, gir1.2-glib-2.0
Description: One-click tray switch for Happ
 Independent desktop indicator for a running Happ client.
 Requires a StatusNotifierItem-compatible desktop and a session bus.
"""
        write(stage / "DEBIAN/control", control.encode())
        for path, data in payload(Path("/usr"), Path("/usr/share")).items():
            write(stage / path.relative_to("/"), data, 0o755 if path == Path("/usr/bin/happ-tray") else 0o644)
        # A restrictive local umask must not produce root-only directories.
        for directory in [stage, *stage.rglob("*/")]:
            if directory.is_dir():
                directory.chmod(0o755)
        archive = Path(tmp) / dest.name
        subprocess.run(["dpkg-deb", "--root-owner-group", "-Zxz", "--build", stage, archive],
                       check=True, env={"SOURCE_DATE_EPOCH": "1767225600", **os.environ})
        archive.replace(dest)
    print(dest)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--uninstall", action="store_true", help="remove the per-user installation")
    mode.add_argument("--build-deb", action="store_true", help="build a .deb in linux/dist")
    args = parser.parse_args()
    try:
        if args.build_deb:
            build_deb()
        else:
            user_install(args.uninstall)
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        sys.exit(str(error))
