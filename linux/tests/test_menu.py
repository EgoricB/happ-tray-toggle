import os
from pathlib import Path
import socket
import tempfile
import unittest
from unittest.mock import Mock, patch

from gi.repository import Gio, GLib

from happtray.autostart import configure
from happtray.menu import INFO, MENU, Menu


class MenuTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        env = patch.dict(os.environ, XDG_CONFIG_HOME=tmp.name, HAPP_TRAY_LAUNCHER="")
        env.start()
        self.addCleanup(env.stop)
        # Exercise GDBus on private peers without using the desktop session.
        self.client, self.server = map(self.peer, socket.socketpair())
        self.addCleanup(self.client.close_sync, None)
        self.toggle, self.quit_app, self.error = Mock(), Mock(), Mock()

    def peer(self, sock):
        stream = Gio.Socket.new_from_fd(sock.detach()).connection_factory_create_connection()
        return Gio.DBusConnection.new_sync(stream, None, Gio.DBusConnectionFlags.NONE, None, None)

    def create(self, installed=False, ru=False):
        if installed:
            launcher = self.root / "happ-tray"
            launcher.touch(mode=0o755)
            os.environ["HAPP_TRAY_LAUNCHER"] = str(launcher)
        self.menu = Menu(self.server, self.toggle, self.quit_app, ru, self.error)
        self.addCleanup(self.menu.close)

    def call(self, name, *args):
        method = INFO.lookup_method(name)
        params = GLib.Variant("(" + "".join(a.signature for a in method.in_args) + ")", args)
        loop, pending = GLib.MainLoop(), []

        def finish(bus, result):
            pending.append(result)
            loop.quit()

        self.client.call(None, "/MenuBar", MENU, name, params, None,
                         Gio.DBusCallFlags.NONE, 1500, None, finish)
        loop.run()
        return self.client.call_finish(pending[0]).unpack()

    def event(self, i, name="clicked"):
        self.call("Event", i, name, GLib.Variant("i", 0), 0)

    def test_source_has_no_login_item_and_disabled_click_does_nothing(self):
        self.create()
        self.menu.update(False, False, "Happ not running")
        rev, (_, _, children) = self.call("GetLayout", 0, -1, [])
        self.assertEqual([i for i, _, _ in children], [1, 3])
        self.assertEqual(children[0][1]["label"], "Happ not running")
        self.assertFalse(children[0][1]["enabled"])
        self.event(1)
        self.event(2)
        self.toggle.assert_not_called()
        self.event(3)
        self.quit_app.assert_called_once_with()
        self.menu.update(False, True, "")
        self.menu.update(False, True, "")
        self.assertEqual(self.call("GetLayout", 0, 0, [])[0], rev + 1)
        self.assertEqual(self.call("GetLayout", 0, 0, [])[1][2], [])
        self.assertEqual(self.call("GetProperty", 1, "label"), ("Connect",))
        self.event(1, "hovered")
        self.toggle.assert_not_called()
        self.event(1)
        self.toggle.assert_called_once_with()
        self.menu.close()
        with self.assertRaises(GLib.Error):
            self.call("GetLayout", 0, 0, [])

    def test_installed_checkbox_and_external_changes(self):
        self.create(installed=True, ru=True)
        self.menu.update(True, True, "")
        self.assertEqual(self.call("GetGroupProperties", [1], ["label"]), ([(1, {"label": "Отключиться"})],))
        self.assertEqual(self.call("GetProperty", 2, "toggle-state"), (0,))
        self.event(2)
        self.assertTrue(configure("status"))
        self.assertEqual(self.call("GetProperty", 2, "toggle-state"), (1,))
        configure("off")
        self.assertEqual(self.call("AboutToShow", 0), (True,))
        self.assertEqual(self.call("GetProperty", 2, "toggle-state"), (0,))
        self.assertEqual(self.call("AboutToShowGroup", [0, 99]), ([], [99]))
        events = [(i, "clicked", GLib.Variant("i", 0), 0) for i in [1, 50]]
        self.assertEqual(self.call("EventGroup", events), ([50],))
        self.toggle.assert_called_once_with()
        self.error.assert_not_called()

    def test_autostart_conflict_reports_error(self):
        self.create(installed=True)
        target = self.root / "autostart/happ-tray.desktop"
        target.parent.mkdir()
        target.write_text("custom")
        self.event(2)
        self.error.assert_called_once()
        self.assertEqual(target.read_text(), "custom")
        self.assertEqual(self.call("GetProperty", 2, "enabled"), (False,))


if __name__ == "__main__":
    unittest.main()
