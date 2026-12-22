import os
import unittest
from unittest.mock import patch

from gi.repository import GLib

from happtray.happ import Action, Happ, Status, is_happ, parse_menu, split_service


def parse(*children):
    return parse_menu(":1.4", "/MenuBar", (0, {}, children))


def item(label="Connect", **props):
    return (5, dict(props, label=label), [])


class MenuReadTests(unittest.TestCase):
    def test_exact_localized_labels(self):
        for label in ("&Подключиться", "_Connect", "Подключить VPN", " Connect  vpn "):
            self.assertEqual(parse(item(label)).key, "off")
        for label in ("Отключиться", "_Disconnect", "Отключить", "Dis&connect VPN"):
            self.assertTrue(parse(item(label)).connected)

    def test_unsafe_targets_are_never_actions(self):
        for candidate in (item("Reconnect"), item("Показать окно"), item("Exit"),
                          item("Connect automatically"), item("Connecting…"),
                          item(visible=False), item(enabled=False),
                          item(**{"toggle-type": "checkmark"}),
                          item(**{"children-display": "submenu"}),
                          item(type="separator"), (3, {"label": "Connect"}, [item()])):
            self.assertIsNone(parse(candidate).action)
        self.assertIsNone(parse(item(), item("Disconnect")).action)
        self.assertEqual(parse(item("Connect", visible=False), item("Disconnect")).key, "on")

    def test_service_formats(self):
        self.assertEqual(split_service(":1.22/StatusNotifierItem"), (":1.22", "/StatusNotifierItem"))
        self.assertEqual(split_service("org.kde.StatusNotifierItem-400-2"),
                         ("org.kde.StatusNotifierItem-400-2", "/StatusNotifierItem"))
        for bad in ("", "Hello", ":1.43//wrong", ":1.43/../path", 1, None):
            self.assertIsNone(split_service(bad))

    def test_executable_identity(self):
        self.assertFalse(is_happ(os.getpid()))
        for name in ("Happ", "happ", ".Happ-wrapped", "happd", "HappTray", "fake-happ"):
            with patch("os.readlink", return_value="/opt/happ/bin/" + name):
                self.assertEqual(is_happ(os.getpid()), name in ("Happ", "happ", ".Happ-wrapped"))

    def test_owner_resolved_before_pid(self):
        with patch("happtray.happ.daemon", side_effect=[":1.7", 44]) as daemon:
            with patch("happtray.happ.is_happ", return_value=True) as check:
                self.assertEqual(Happ(None)._client("org.example.Test"), ":1.7")
                self.assertEqual(daemon.call_args.args[2].unpack(), (":1.7",))
                check.assert_called_once_with(44)

    def test_ignore_unrelated_clients_and_block_ambiguity(self):
        h = Happ(None)
        with patch("happtray.happ.get_property", return_value=[":1.1", ":1.2"]):
            with patch.object(h, "_client", return_value=None):
                self.assertEqual(h.poll().key, "missing")
            with patch.object(h, "_client", side_effect=[":1.1", ":1.2"]):
                self.assertEqual(h.poll().key, "ambiguous")

    def test_cancel_stale_click(self):
        h = Happ(None)
        previous = parse(item()).action
        for fresh in (Status("missing"), parse(item("Disconnect")),
                      Status("off", Action(":1.9", "/MenuBar", 5, False)),
                      Status("off", Action(":1.4", "/other", 5, False))):
            with patch.object(h, "poll", return_value=fresh), patch("happtray.happ.call") as send:
                self.assertFalse(h.click(previous)[1])
                send.assert_not_called()

    def test_fresh_id_and_no_retry_on_timeout(self):
        h = Happ(None)
        previous = parse(item()).action
        fresh = parse((42, {"label": "Connect"}, []))
        with patch.object(h, "poll", return_value=fresh), patch("happtray.happ.call") as send:
            send.side_effect = GLib.Error("timeout")
            self.assertEqual(h.click(previous), (Status("failed"), False))
            send.assert_called_once()
            self.assertEqual(send.call_args.args[5].unpack(), (42, "clicked", 0, 0))
