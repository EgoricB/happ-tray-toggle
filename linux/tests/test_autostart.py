import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from gi.repository import GLib

from happtray.autostart import configure, desktop_entry, remove_for


class LoginEntryTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.launcher = self.root / 'user path "$`\\% тест' / "happ-tray"
        self.launcher.parent.mkdir()
        self.launcher.touch(mode=0o755)
        self.target = self.root / "xdg/autostart/happ-tray.desktop"
        env = patch.dict(os.environ, HOME=str(self.root), XDG_CONFIG_HOME=str(self.root / "xdg"),
                         HAPP_TRAY_LAUNCHER=str(self.launcher))
        env.start()
        self.addCleanup(env.stop)

    def test_opt_in_and_idempotence(self):
        self.assertFalse(configure("status"))
        self.assertFalse(self.target.exists())
        for _ in range(2):
            self.assertTrue(configure("on"))
            self.assertTrue(configure("status"))
            self.assertTrue(self.target.is_file())
        for _ in range(2):
            self.assertFalse(configure("off"))
            self.assertFalse(configure("status"))
            self.assertFalse(self.target.exists())

    def test_exec_quoting(self):
        configure("on")
        key = GLib.KeyFile()
        key.load_from_file(str(self.target), GLib.KeyFileFlags.NONE)
        cmdline = key.get_string("Desktop Entry", "Exec").replace("%%", "%")
        self.assertEqual(GLib.shell_parse_argv(cmdline)[1], [str(self.launcher)])
        self.assertEqual(key.get_string("Desktop Entry", "TryExec"), str(self.launcher))
        with self.assertRaises(ValueError):
            desktop_entry(Path("/tmp/bad\nExec=oops"))

    def test_uninstall_preserves_other_installation(self):
        configure("on")
        remove_for(Path("/usr/bin/happ-tray"))
        self.assertTrue(configure("status"))
        remove_for(self.launcher)
        self.assertFalse(configure("status"))

    def test_relative_xdg_home_ignored(self):
        with patch.dict(os.environ, XDG_CONFIG_HOME="relative"):
            configure("on")
            self.assertTrue((self.root / ".config/autostart/happ-tray.desktop").is_file())

    def test_foreign_file_and_symlink(self):
        self.target.parent.mkdir(parents=True)
        self.target.write_text("custom")
        for action in ("on", "off"):
            with self.assertRaises(FileExistsError):
                configure(action)
        self.assertEqual(self.target.read_text(), "custom")
        self.target.unlink()
        self.target.symlink_to(self.launcher)
        for action in ("on", "off"):
            with self.assertRaises(FileExistsError):
                configure(action)
        self.assertEqual(self.launcher.read_bytes(), b"")

    def test_missing_launcher(self):
        self.launcher.unlink()
        with self.assertRaises(FileNotFoundError):
            configure("on")
        self.assertFalse(self.target.exists())


if __name__ == "__main__":
    unittest.main()
