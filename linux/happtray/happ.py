"""Read and invoke the existing Happ tray menu. Never start or activate a client."""

from dataclasses import dataclass
import os
from pathlib import Path
from typing import Optional

from gi.repository import Gio, GLib

DBUS = "org.freedesktop.DBus"
PROPERTIES = DBUS + ".Properties"
WATCHER = "org.kde.StatusNotifierWatcher"
WATCHER_PATH = "/StatusNotifierWatcher"
ITEM = "org.kde.StatusNotifierItem"
ITEM_PATH = "/StatusNotifierItem"
MENU = "com.canonical.dbusmenu"
V = GLib.Variant


def call(bus, name, path, interface, method, args, reply, timeout=1000):
    result = bus.call_sync(name, path, interface, method, args,
                           GLib.VariantType.new(reply),
                           Gio.DBusCallFlags.NO_AUTO_START, timeout, None)
    return result.unpack()


def daemon(bus, method, args, reply):
    return call(bus, DBUS, "/org/freedesktop/DBus", DBUS, method, args, reply)[0]


def get_property(bus, name, path, interface, key):
    return call(bus, name, path, PROPERTIES, "Get", V("(ss)", (interface, key)), "(v)")[0]


@dataclass(frozen=True)
class Action:
    owner: str
    path: str
    item_id: int
    connected: bool


@dataclass(frozen=True)
class Status:
    key: str
    action: Optional[Action] = None

    @property
    def connected(self):
        return self.action is not None and self.action.connected


# Match entire labels only, never a partial match like "Reconnect" or
# "Connect automatically". Both Qt and DBusMenu may add mnemonic markers.
LABELS = {
    "подключиться": False, "подключить": False, "подключить vpn": False,
    "отключиться": True, "отключить": True, "отключить vpn": True,
    "connect": False, "connect vpn": False,
    "disconnect": True, "disconnect vpn": True,
}


def parse_menu(owner, path, root):
    found = []
    for item_id, props, children in root[2]:
        if (item_id <= 0 or children or props.get("children-display") or
                props.get("type", "standard") != "standard" or
                props.get("toggle-type") or not props.get("visible", True)):
            continue
        label = props.get("label", "")
        if not isinstance(label, str):
            continue
        label = " ".join(label.replace("&", "").replace("_", "").casefold().split())
        if label in LABELS:
            found.append((item_id, LABELS[label], props.get("enabled", True)))
    if len(found) != 1:
        return Status("ambiguous" if found else "unsupported")
    item_id, connected, enabled = found[0]
    if not enabled:
        return Status("busy")
    return Status("on" if connected else "off", Action(owner, path, item_id, connected))


def is_happ(pid):
    """Use bus credentials and /proc, never a tray item's self-reported title."""
    try:
        proc = Path("/proc") / str(pid)
        exe = Path(os.readlink(proc / "exe"))
        return (proc.stat().st_uid == os.getuid() and
                exe.name.casefold() in {"happ", ".happ-wrapped"})
    except OSError:
        return False


def split_service(entry):
    # Watchers return either a well-known name or a unique name plus object path.
    if not isinstance(entry, str):
        return None
    name, sep, suffix = entry.partition("/")
    path = "/" + suffix if sep else ITEM_PATH
    if Gio.dbus_is_name(name) and GLib.Variant.is_object_path(path):
        return name, path
    return None


class Happ:
    def __init__(self, bus):
        self.bus = bus

    def _client(self, name):
        owner = name if name.startswith(":") else daemon(
            self.bus, "GetNameOwner", V("(s)", (name,)), "(s)")
        pid = daemon(self.bus, "GetConnectionUnixProcessID", V("(s)", (owner,)), "(u)")
        return owner if is_happ(pid) else None

    def _read(self, owner, tray_path):
        path = get_property(self.bus, owner, tray_path, ITEM, "Menu")
        if (not isinstance(path, str) or not GLib.Variant.is_object_path(path)
                or path in ("/", "/NO_DBUSMENU")):
            return Status("unsupported")
        # Qt can rebuild its menu on aboutToShow, even when it returns false.
        # This is a menu refresh request, not Activate or ShowWindow.
        try:
            call(self.bus, owner, path, MENU, "AboutToShow", V("(i)", (0,)), "(b)")
        except GLib.Error as exc:
            if not exc.matches(Gio.dbus_error_quark(), Gio.DBusError.UNKNOWN_METHOD):
                raise
        props = ["label", "enabled", "visible", "type", "children-display", "toggle-type"]
        _, root = call(self.bus, owner, path, MENU, "GetLayout",
                       V("(iias)", (0, 1, props)), "(u(ia{sv}av))")
        return parse_menu(owner, path, root)

    def poll(self):
        try:
            entries = get_property(self.bus, WATCHER, WATCHER_PATH,
                                   WATCHER, "RegisteredStatusNotifierItems")
        except GLib.Error:
            return Status("no_tray")
        clients = set()
        for entry in entries if isinstance(entries, list) else ():
            service = split_service(entry)
            if not service:
                continue
            name, path = service
            try:
                owner = self._client(name)
            except GLib.Error:  # an unrelated tray icon just closed
                continue
            if owner:
                clients.add((owner, path))
        if not clients:
            return Status("missing")
        if len(clients) != 1:
            return Status("ambiguous")
        try:
            return self._read(*clients.pop())
        except GLib.Error:
            return Status("unavailable")

    def click(self, expected):
        # Menu IDs may be recycled. Resolve a fresh label and pin its unique
        # bus owner, so a restart or an external toggle cancels the old click.
        fresh = self.poll()
        action = fresh.action
        if not action or not expected:
            return fresh, False
        if ((action.owner, action.path, action.connected) !=
                (expected.owner, expected.path, expected.connected)):
            return fresh, False
        try:
            call(self.bus, action.owner, action.path, MENU, "Event",
                 V("(isvu)", (action.item_id, "clicked", V("i", 0), 0)), "()")
        except GLib.Error:
            # Even a timeout can mean the click was received. Never replay it.
            return Status("failed"), False
        return fresh, True
