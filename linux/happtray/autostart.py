"""User-scoped XDG autostart. Never change Happ's own login settings."""

import os
from pathlib import Path
from tempfile import TemporaryDirectory

_MARKER = "X-HappTray-Managed=true"


def desktop_entry(launcher: Path) -> str:
    """Quote Exec first as an argument and then as a desktop entry string."""
    path = str(launcher)
    if not launcher.is_absolute() or any(ord(c) < 32 for c in path):
        raise ValueError("Invalid launcher path")
    escaped = "".join(("\\" + c if c in '\\"$`' else c) for c in path)
    arg = escaped.replace("\\", "\\\\").replace("%", "%%")
    plain = path.replace("\\", "\\\\")
    return f"""[Desktop Entry]
Type=Application
Name=Happ Tray Toggle
Name[ru]=Переключатель Happ
Comment=Switch the Happ VPN connection from the system tray
Comment[ru]=Включайте и выключайте VPN в Happ из системного трея
Icon=happ-tray
TryExec={plain}
Exec="{arg}"
Terminal=false
StartupNotify=false
Categories=Network;
{_MARKER}
"""


def _path() -> Path:
    base = Path(os.environ.get("XDG_CONFIG_HOME", ""))
    if not base.is_absolute():
        base = Path.home() / ".config"
    return base / "autostart/happ-tray.desktop"


def installed():
    launcher = Path(os.environ.get("HAPP_TRAY_LAUNCHER", ""))
    return launcher.is_absolute() and launcher.is_file() and os.access(launcher, os.X_OK)


def configure(action: str) -> bool:
    """Return whether our login entry is enabled after 'on', 'off' or 'status'."""
    if action not in ("on", "off", "status"):
        raise ValueError("Expected on, off or status")
    target = _path()
    if target.is_symlink() or (target.exists() and not target.is_file()):
        raise FileExistsError(f"Unexpected autostart entry at {target}")
    exists = target.exists()
    current = target.read_text(encoding="utf-8").splitlines() if exists else []
    if exists and _MARKER not in current:
        raise FileExistsError(f"Unmanaged autostart entry at {target}")
    if action == "status":
        return bool(current) and not {"Hidden=true", "X-GNOME-Autostart-enabled=false"}.intersection(current)
    if action == "off":
        if current:
            target.unlink()
        return False

    if not installed():
        raise FileNotFoundError("Run the installed happ-tray command to enable autostart")
    entry = desktop_entry(Path(os.environ["HAPP_TRAY_LAUNCHER"]))
    target.parent.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(dir=target.parent) as tmp:
        staged = Path(tmp) / target.name
        staged.write_text(entry, encoding="utf-8")
        if exists:
            staged.replace(target)
        else:
            os.link(staged, target)
    return True


def remove_for(launcher: Path) -> None:
    """Keep the other installation's user setting when both builds exist."""
    target = _path()
    if target.is_file() and not target.is_symlink():
        lines = target.read_text(encoding="utf-8").splitlines()
        key = "TryExec=" + str(launcher).replace("\\", "\\\\")
        if _MARKER in lines and key in lines:
            configure("off")
