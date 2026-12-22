"""Integration test. Run only on an isolated bus via tests/test_session.py."""

from concurrent.futures import ThreadPoolExecutor
import os
import time

from gi.repository import Gio, GLib

from happtray.happ import (ITEM, ITEM_PATH, MENU, WATCHER, WATCHER_PATH, V,
                           call, daemon, get_property)
from happtray.tray import APP, PANEL, interface, private_bus
from happtray.__main__ import Controller

WATCH = interface(WATCHER, {"RegisteredStatusNotifierItems": "as"},
                  {"RegisterStatusNotifierItem": "s"})
CLIENT = interface(ITEM, {"Menu": "o"}, {"Activate": "ii"})
MENU_INFO = Gio.DBusNodeInfo.new_for_xml(f"""<node>
<interface name="{MENU}">
  <method name="AboutToShow"><arg type="i"/><arg type="b" direction="out"/></method>
  <method name="GetLayout"><arg type="i"/><arg type="i"/><arg type="as"/>
    <arg type="u" direction="out"/><arg type="(ia{{sv}}av)" direction="out"/></method>
  <method name="Event"><arg type="i"/><arg type="s"/><arg type="v"/><arg type="u"/></method>
</interface></node>""").interfaces[0]


def own(bus, name):
    assert daemon(bus, "RequestName", V("(su)", (name, 4)), "(u)") == 1


class Fixture:
    """Fake client. Rebuild IDs on each menu opening, with Show Window as a decoy."""

    def __init__(self):
        self.bus = private_bus()
        self.owner = self.bus.get_unique_name()
        self.icon = None
        self.events = []
        self.showing = True
        self.active = False
        self.revision = 8
        self.bus.register_object(WATCHER_PATH, WATCH, self.method, self.prop, None)
        self.bus.register_object(ITEM_PATH, CLIENT, self.method, self.prop, None)
        self.bus.register_object("/MenuBar", MENU_INFO, self.method, None, None)
        own(self.bus, WATCHER)

    def prop(self, bus, sender, path, iface, name):
        if name == "Menu":
            return V("o", "/MenuBar")
        items = [self.owner + ITEM_PATH] if self.showing else []
        if self.icon:
            items.append(self.icon + ITEM_PATH)
        return V("as", items)

    def method(self, bus, sender, path, iface, method, params, invocation):
        result = None
        args = params.unpack()
        if method == "RegisterStatusNotifierItem":
            assert args == (sender,)
            self.icon = sender
        elif method == "AboutToShow":
            self.revision += 1
            result = V("(b)", (False,))
        elif method == "GetLayout":
            assert args[:2] == (0, 1)
            label = "Отключиться" if self.active else "Подключиться"
            children = [V("(ia{sv}av)", (i, {"label": V("s", text)}, []))
                        for i, text in [(1, "Показать окно"), (self.revision, label), (3, "Выйти")]]
            result = V("(u(ia{sv}av))", (self.revision, (0, {}, children)))
        elif method == "Event" and args == (self.revision, "clicked", 0, 0):
            self.active = not self.active
            self.events.append("on" if self.active else "off")
        else:
            self.events.append(("unexpected", method, args))
        invocation.return_value(result)


def wait_until(check, timeout=5):
    end = time.monotonic() + timeout
    while time.monotonic() < end:
        if check():
            return
        time.sleep(.025)
    raise AssertionError(f"Timed out waiting for {check}")


def exercise(mock):
    bus = private_bus()

    def prop(name):
        return get_property(bus, APP, ITEM_PATH, APP, name)

    def activate():
        call(bus, mock.icon, ITEM_PATH, ITEM, "Activate", V("(ii)", (12, 12)), "()")

    def center_alpha():
        pix = get_property(bus, mock.icon, ITEM_PATH, ITEM, "IconPixmap")
        w, h, raw = pix[0]
        return raw[((h // 2) * w + w // 2) * 4]

    wait_until(lambda: mock.icon and "disconnected" in prop("Tooltip"))
    assert not prop("Connected") and center_alpha() == 0
    assert not get_property(bus, mock.icon, ITEM_PATH, ITEM, "ItemIsMenu")
    assert not mock.events
    activate()
    activate()
    wait_until(lambda: prop("Frame") > 0)
    wait_until(lambda: prop("Connected") and prop("Frame") == 0)
    assert center_alpha() == 255 and mock.events == ["on"]
    # The optional GNOME extension suppresses the standard tray until it leaves.
    old_icon = mock.icon
    own(bus, PANEL)
    wait_until(lambda: not daemon(bus, "NameHasOwner", V("(s)", (old_icon,)), "(b)"))
    time.sleep(1.3)
    call(bus, APP, ITEM_PATH, APP, "Toggle", None, "()")
    wait_until(lambda: not prop("Connected"))
    assert mock.events == ["on", "off"]
    daemon(bus, "ReleaseName", V("(s)", (PANEL,)), "(u)")
    wait_until(lambda: mock.icon != old_icon)
    mock.active = True
    wait_until(lambda: prop("Connected"))
    mock.showing = False
    wait_until(lambda: "Start Happ" in prop("Tooltip"))
    activate()
    time.sleep(.3)
    assert mock.events == ["on", "off"] and not prop("Connected")
    call(bus, APP, ITEM_PATH, APP, "Quit", None, "()")


def main():
    if os.environ.get("HAPP_TEST_ISOLATED") != "yes":
        raise RuntimeError("Run via unittest on a private test bus")
    mock = Fixture()
    controller = Controller(private_bus(), False)
    # This fixture is a Python process. Substitute only its identity, never
    # permit delivery to another bus owner. Production identity has unit tests.
    controller.client._client = lambda name: name if name == mock.owner else None
    with ThreadPoolExecutor(max_workers=1) as pool:
        future = pool.submit(exercise, mock)
        future.add_done_callback(lambda _: GLib.idle_add(controller.loop.quit))
        controller.run()
        future.result()


if __name__ == "__main__":
    main()
