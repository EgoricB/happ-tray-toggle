# Happ Tray Toggle for Linux · beta

[Русский](README.ru.md) · [Windows](../README.md) · [Download source](https://github.com/EgoricB/happ-tray-toggle/archive/refs/heads/main.zip)

Click the green ring to toggle the server selected in Happ. A ripple acknowledges the click. The ring fills when Happ offers **Disconnect** in its tray menu. An empty ring means disconnected or unconfirmed. Hover for details.

Leave **Happ running** with its tray icon enabled. The switch invokes an action in the existing menu via the session bus. It never launches Happ, requests its main window or opens a `happ://` link. You can move Happ's own icon to the tray overflow.

**Compatibility has been tested with a mock client.** The real Happ desktop client and graphical shells still need verification. If the menu is missing or its actions are unfamiliar, the switch stays inactive.

## Installation

Configure [Happ for Linux](https://github.com/Happ-proxy/happ-desktop/releases/latest), select a server and leave Happ in the background. Choose one installation method.

### Debian or Ubuntu package

Download the [DEB from the beta release](https://github.com/EgoricB/happ-tray-toggle/releases/download/v1.6.0-beta.1/HappTray-Linux-1.6.0-beta1.deb). From the directory containing the unsigned package, run

```sh
sudo apt install ./HappTray-Linux-1.6.0-beta1.deb
happ-tray
```

You can launch **Happ Tray Toggle** from your application menu. To build the package yourself, run `/usr/bin/python3 linux/install.py --build-deb` in the repository root. This requires `dpkg-deb` and places the package in `linux/dist/happ-tray_1.6.0~beta1_all.deb`. Use that filename in the install command for a local build.

### Per-user installation

The switch uses system Python 3.9+ with PyGObject and Gio. On Debian or Ubuntu install `python3-gi` and `gir1.2-glib-2.0`. On Fedora use `python3-gobject` and on Arch use `python-gobject`. From the extracted repository root, run without sudo

```sh
/usr/bin/python3 linux/install.py
~/.local/bin/happ-tray
```

Use the full path if `~/.local/bin` is missing from PATH. Keep the source for uninstallation.

## Desktop setup

- **KDE Plasma**. Start the switch and pin it in System Tray settings if needed. Left click toggles the connection. Right click for startup options or to quit the switch.
- **GNOME**. Enable [AppIndicator and KStatusNotifierItem Support](https://extensions.gnome.org/extension/615/appindicator-support/) or another compatible tray provider so Happ can expose its menu. Restart Happ if you enabled tray support after launching it. A primary click may open a menu depending on the host. For one-click switching on GNOME Shell 45–50, both installers include an optional extension. Sign out and back in, then run the command below. Keep the AppIndicator provider enabled.

```sh
gnome-extensions enable happ-tray@egoricb.github.io
```

The GNOME button replaces the switch's standard tray icon while the helper runs. Happ's own icon remains separate.

## Commands

| Command | Result |
| --- | --- |
| `happ-tray --status` | Report the detected Happ state without toggling |
| `happ-tray --autostart on` | Start the switch on login |
| `happ-tray --autostart off` | Disable login startup |
| `happ-tray --autostart status` | Report the startup setting |
| `happ-tray --quit` | Exit the helper and leave Happ running |

Startup is off by default. If clicks do nothing, run `happ-tray --status`. Check that one copy of Happ is running, its tray icon has a **Connect** or **Disconnect** action, and it uses English or Russian. Check the tray provider if the tray is unavailable. Run both programs as the same user inside a graphical login session.

## How it works

The switch checks each registered item's bus owner and executable, then reads the top-level `com.canonical.dbusmenu` layout of Happ. It checks the owner, action and availability again before sending a click. It cancels ambiguous or stale clicks and ignores rapid repeats. The switch does not read subscriptions or check public IP addresses. The indicator reflects client state and cannot verify server reachability.

## Tests and removal

From the repository root, run `cd linux` and then `/usr/bin/python3 -m unittest discover -s tests -v`. The integration test uses `dbus-run-session` with a mock tray and client on an isolated bus. It leaves real VPN connections alone.

If enabled, disable the GNOME extension with `gnome-extensions disable happ-tray@egoricb.github.io`. Disable autostart and quit the switch before removing it. Run `sudo apt remove happ-tray` for the package or `/usr/bin/python3 linux/install.py --uninstall` from the repository root for a per-user installation.

[MIT license](../LICENSE)
