"""Happ Tray Toggle for the user's graphical Linux session."""

import argparse
from concurrent.futures import ThreadPoolExecutor
import signal
import sys
import time
import traceback

from gi.repository import Gio, GLib

from . import __version__, autostart
from .happ import Happ, ITEM_PATH, Status, call
from .icons import FRAME_COUNT, FRAME_MS
from .tray import APP, Desktop

MESSAGES = {
    "checking": ("Checking Happ…", "Проверяю состояние Happ…"),
    "on": ("Happ connected · Click to disconnect", "Happ подключён · Нажмите для отключения"),
    "off": ("Happ disconnected · Click to connect", "Happ отключён · Нажмите для подключения"),
    "missing": ("Start Happ and enable its tray icon", "Запустите Happ и включите его значок в трее"),
    "ambiguous": ("Several Happ controls found", "Найдено несколько переключателей Happ"),
    "busy": ("Happ is busy", "Happ занят"),
    "no_tray": ("No system tray detected", "Системный трей недоступен"),
    "unsupported": ("No Connect or Disconnect action in Happ's tray menu",
                    "В меню Happ не найден пункт подключения или отключения"),
    "unavailable": ("Cannot read the Happ tray menu", "Меню Happ недоступно"),
    "waiting": ("Waiting for Happ…", "Жду подтверждения от Happ…"),
    "failed": ("Could not confirm the change in Happ", "Не удалось подтвердить переключение в Happ"),
    "already": ("Happ Tray is already running", "Переключатель Happ уже запущен"),
}


class Controller:
    """Serialize queries and clicks off the UI thread. Only Happ sets the state."""

    def __init__(self, bus, ru):
        self.ru = ru
        self.loop = GLib.MainLoop()
        self.client = Happ(bus)
        self.worker = ThreadPoolExecutor(max_workers=1)
        self.display = Desktop(bus, self.toggle, self.loop.quit, ru, self.notice)
        self.status = Status("checking")
        self.tasks = 0
        self.waiting = None
        self.deadline = self.cooldown = self.next_poll = 0
        self.message = ""
        self.message_until = 0
        self.frame = 0
        self.accepted = 0

    def draw(self):
        key = "waiting" if self.waiting is not None else self.status.key
        hint = self.message or MESSAGES[key][self.ru]
        enabled = self.status.action is not None and self.waiting is None
        self.display.update(self.status.connected, self.frame, hint, enabled)

    def notice(self, message):
        self.message = message
        self.message_until = time.monotonic() + 4
        self.draw()

    def animate(self):
        elapsed_ms = (time.monotonic() - self.accepted) * 1000
        frame = 1 + int(elapsed_ms / FRAME_MS)
        self.frame = frame if frame <= FRAME_COUNT else 0
        self.draw()
        return self.frame > 0

    def submit(self, func, *args):
        self.tasks += 1
        future = self.worker.submit(func, *args)
        future.add_done_callback(lambda completed: GLib.idle_add(self.finish, completed, bool(args)))

    def finish(self, future, click):
        self.tasks -= 1
        try:
            result = future.result()
        except Exception:
            traceback.print_exc()
            result = (Status("failed"), False) if click else Status("unavailable")
        now = time.monotonic()
        if click:
            self.status, sent = result
            if sent:
                self.deadline = now + 8
                self.next_poll = now + .1
            else:
                self.waiting = None
                if self.status.key == "failed":
                    self.notice(MESSAGES["failed"][self.ru])
                self.next_poll = now + .75
        else:
            self.status = result
            if self.waiting is not None and not self.tasks:
                if self.status.action and self.status.connected != self.waiting:
                    self.waiting = None
                elif self.status.key in ("missing", "no_tray") or now >= self.deadline:
                    self.waiting = None
                    self.notice(MESSAGES["failed"][self.ru])
            self.next_poll = now + (.35 if self.waiting is not None else 2)
        self.draw()
        return False

    def toggle(self):
        now = time.monotonic()
        if self.waiting is not None or now < self.cooldown:
            return
        if not self.status.action:
            self.next_poll = 0
            return
        self.cooldown = now + 1.25
        self.waiting = self.status.connected
        self.message = ""
        self.accepted = now
        self.animate()
        GLib.timeout_add(FRAME_MS, self.animate)
        self.submit(self.client.click, self.status.action)

    def tick(self):
        now = time.monotonic()
        if self.message and now >= self.message_until:
            self.message = ""
            self.draw()
        if self.tasks == 0 and now >= self.next_poll:
            self.submit(self.client.poll)
        return True

    def run(self):
        if not self.display.start():
            print(MESSAGES["already"][self.ru])
            return
        try:
            for sig in (signal.SIGINT, signal.SIGTERM):
                GLib.unix_signal_add(GLib.PRIORITY_DEFAULT, sig, self.loop.quit)
            self.draw()
            self.tick()
            GLib.timeout_add(200, self.tick)
            self.loop.run()
        finally:
            self.display.close()
            self.worker.shutdown(wait=True, cancel_futures=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--version", action="version", version=__version__)
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--status", action="store_true", help="read Happ's tray status once")
    group.add_argument("--quit", action="store_true", help="stop the switch and leave Happ running")
    group.add_argument("--autostart", choices=("on", "off", "status"), help="manage login startup")
    args = parser.parse_args()
    ru = GLib.get_language_names()[0].lower().startswith("ru")
    try:
        if args.autostart:
            print("on" if autostart.configure(args.autostart) else "off")
            return 0
        bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
        if args.status:
            status = Happ(bus).poll()
            print(MESSAGES[status.key][ru].split(" · ")[0])
            return 0 if status.action else 1
        if args.quit:
            call(bus, APP, ITEM_PATH, APP, "Quit", None, "()")
        else:
            Controller(bus, ru).run()
    except (GLib.Error, OSError, ValueError) as exc:
        print(f"Happ Tray: {exc}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
