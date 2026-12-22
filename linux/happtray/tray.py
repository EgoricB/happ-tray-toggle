"""Desktop integration. The GNOME panel and the tray share a single controller."""

from functools import lru_cache
import sys

from gi.repository import Gio, GLib

from .happ import ITEM, ITEM_PATH, PROPERTIES, WATCHER, WATCHER_PATH, V, daemon
from .icons import pixmaps
from .menu import Menu

APP = "io.github.EgoricB.HappTray"
PANEL = APP + ".GnomePanel"
TITLE = "Happ Tray Toggle"


def interface(name, properties, methods, signals=()):
    xml = [f'<node><interface name="{name}">']
    for key, signature in properties.items():
        xml.append(f'<property name="{key}" access="read" type="{signature}"/>')
    for key, signature in methods.items():
        xml.append(f'<method name="{key}">')
        xml.extend(f'<arg type="{arg}" direction="in"/>' for arg in signature)
        xml.append('</method>')
    xml.extend(f'<signal name="{key}"/>' for key in signals)
    xml.append('</interface></node>')
    return Gio.DBusNodeInfo.new_for_xml("".join(xml)).interfaces[0]


CONTROL = interface(APP, {"Connected": "b", "Frame": "u", "Tooltip": "s"},
                    {"Toggle": "", "Quit": ""})
SNI = interface(ITEM, {
    "Category": "s", "Id": "s", "Title": "s", "Status": "s", "WindowId": "i",
    "IconName": "s", "IconPixmap": "a(iiay)", "IconThemePath": "s",
    "OverlayIconName": "s", "OverlayIconPixmap": "a(iiay)",
    "AttentionIconName": "s", "AttentionIconPixmap": "a(iiay)",
    "AttentionMovieName": "s", "ToolTip": "(sa(iiay)ss)", "ItemIsMenu": "b",
    "Menu": "o",
}, {"Activate": "ii", "SecondaryActivate": "ii", "ContextMenu": "ii", "Scroll": "is"},
    ("NewIcon", "NewToolTip", "NewMenu", "NewTitle"))


@lru_cache(maxsize=32)
def icon_variant(connected, frame):
    # Avoid boxing each individual pixel byte on every animation tick.
    return V.new_array(GLib.VariantType.new("(iiay)"), [
        V.new_tuple(V.new_int32(w), V.new_int32(h), V.new_from_bytes(
            GLib.VariantType.new("ay"), GLib.Bytes.new(raw), True))
        for w, h, raw in pixmaps(connected, frame)
    ])


def private_bus():
    address = Gio.dbus_address_get_for_bus_sync(Gio.BusType.SESSION, None)
    flags = (Gio.DBusConnectionFlags.AUTHENTICATION_CLIENT |
             Gio.DBusConnectionFlags.MESSAGE_BUS_CONNECTION)
    return Gio.DBusConnection.new_for_address_sync(address, flags, None, None)


class Desktop:
    def __init__(self, bus, toggle, quit_app, ru, error):
        self.bus = bus
        self.toggle = toggle
        self.quit_app = quit_app
        self.ru = ru
        self.error = error
        self.control = {"Connected": V("b", False), "Frame": V("u", 0), "Tooltip": V("s", TITLE)}
        self.item = {
            "Category": V("s", "ApplicationStatus"), "Id": V("s", "happ-tray"),
            "Title": V("s", TITLE), "Status": V("s", "Active"), "WindowId": V("i", 0),
            "IconName": V("s", ""), "IconPixmap": icon_variant(False, 0),
            "IconThemePath": V("s", ""), "OverlayIconName": V("s", ""),
            "OverlayIconPixmap": V("a(iiay)", []), "AttentionIconName": V("s", ""),
            "AttentionIconPixmap": V("a(iiay)", []), "AttentionMovieName": V("s", ""),
            "ToolTip": V("(sa(iiay)ss)", ("", [], TITLE, "")),
            "ItemIsMenu": V("b", False), "Menu": V("o", "/MenuBar"),
        }
        self.menu_state = (False, False, TITLE)
        self.sni_bus = self.menu = None
        self.watcher = False
        self.panel = None
        self.retry = 0
        self.watches = []

    def start(self):
        self.bus.register_object(ITEM_PATH, CONTROL, self._method,
                                 lambda *args: self.control[args[-1]], None)
        # DBUS_NAME_FLAG_DO_NOT_QUEUE. A second launcher never toggles the VPN.
        if daemon(self.bus, "RequestName", V("(su)", (APP, 4)), "(u)") != 1:
            return False
        for name in (PANEL, WATCHER):
            self.watches.append(Gio.bus_watch_name_on_connection(
                self.bus, name, Gio.BusNameWatcherFlags.NONE, self._presence, self._presence))
        return True

    def _presence(self, bus, name, owner=None):
        if name == WATCHER:
            self.watcher = bool(owner)
        else:
            self.panel = bool(owner)
        if self.panel is not None:
            self._sync()

    def _sync(self):
        if not self.watcher or self.panel:
            self._detach()
        elif not self.sni_bus and not self.retry:
            # Drop this separate connection when GNOME takes over, so the
            # watcher also removes our entry. No second button, even on restart.
            try:
                self.sni_bus = private_bus()
                self.sni_bus.register_object(ITEM_PATH, SNI, self._method,
                                             lambda *args: self.item[args[-1]], None)
                self.menu = Menu(self.sni_bus, self.toggle, self.quit_app, self.ru, self.error)
                self.menu.update(*self.menu_state)
                self.sni_bus.call(WATCHER, WATCHER_PATH, WATCHER,
                                  "RegisterStatusNotifierItem",
                                  V("(s)", (self.sni_bus.get_unique_name(),)),
                                  None, Gio.DBusCallFlags.NO_AUTO_START, 3000, None,
                                  self._registered)
            except GLib.Error as exc:
                self._retry(exc)
        return False

    def _registered(self, bus, result):
        try:
            bus.call_finish(result)
        except GLib.Error as exc:
            if bus == self.sni_bus:
                self._retry(exc)

    def _retry(self, exc):
        print(f"Tray registration failed: {exc.message}", file=sys.stderr)
        self._detach()
        def retry():
            self.retry = 0
            return self._sync()
        self.retry = GLib.timeout_add_seconds(4, retry)

    def _detach(self):
        if self.retry:
            GLib.source_remove(self.retry)
            self.retry = 0
        if self.menu:
            self.menu.close()
            self.menu = None
        if self.sni_bus:
            self.sni_bus.close(None, None)
            self.sni_bus = None

    def close(self):
        for watch in self.watches:
            Gio.bus_unwatch_name(watch)
        self._detach()

    def _method(self, bus, sender, path, interface_name, method, params, invocation):
        invocation.return_value(None)
        if method in ("Activate", "SecondaryActivate", "Toggle"):
            self.toggle()
        elif method == "Quit":
            GLib.idle_add(self.quit_app)

    def update(self, connected, frame, tooltip, available):
        values = {"Connected": V("b", connected), "Frame": V("u", frame),
                  "Tooltip": V("s", tooltip)}
        delta = {key: value for key, value in values.items() if not value.equal(self.control[key])}
        self.control = values
        if delta:
            self.bus.emit_signal(None, ITEM_PATH, PROPERTIES, "PropertiesChanged",
                                 V("(sa{sv}as)", (APP, delta, [])))
        if "Connected" in delta or "Frame" in delta:
            self.item["IconPixmap"] = icon_variant(connected, frame)
            if self.sni_bus:
                self.sni_bus.emit_signal(None, ITEM_PATH, ITEM, "NewIcon", None)
        if "Tooltip" in delta:
            self.item["ToolTip"] = V("(sa(iiay)ss)", ("", [], TITLE, tooltip))
            if self.sni_bus:
                self.sni_bus.emit_signal(None, ITEM_PATH, ITEM, "NewToolTip", None)
        if self.menu_state != (connected, available, tooltip):
            self.menu_state = (connected, available, tooltip)
            if self.menu:
                self.menu.update(*self.menu_state)
