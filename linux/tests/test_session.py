"""Test on a fresh isolated session bus. No real desktop or VPN required."""

import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


class IntegrationTests(unittest.TestCase):
    def test_session(self):
        root = Path(__file__).resolve().parents[1]
        with tempfile.TemporaryDirectory() as tmp:
            env = dict(os.environ, XDG_CONFIG_HOME=tmp, LANGUAGE="en", LC_ALL="C.UTF-8",
                       PYTHONPATH=str(root), HAPP_TEST_ISOLATED="yes")
            env.pop("DBUS_SESSION_BUS_ADDRESS", None)
            env.pop("HAPP_TRAY_LAUNCHER", None)
            cmd = ["dbus-run-session"]
            if env.get("HAPP_TEST_BUS_CONFIG"):
                cmd.append("--config-file=" + env["HAPP_TEST_BUS_CONFIG"])
            cmd.extend(["--", sys.executable, str(root / "tests/session.py")])
            subprocess.run(cmd, check=True, env=env, timeout=25)
