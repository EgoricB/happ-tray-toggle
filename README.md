# Happ Tray Toggle

[Русский](README.ru.md) · [All releases](https://github.com/EgoricB/happ-tray-toggle/releases)

| Platform | Download | Setup |
| --- | --- | --- |
| Windows 10/11 x64 | [EXE · 1.6.0](https://github.com/EgoricB/happ-tray-toggle/releases/download/v1.6.0/HappTray.exe) | [Windows](#windows) |
| macOS 13+ | [DMG · beta](https://github.com/EgoricB/happ-tray-toggle/releases/download/v1.6.0-beta.1/HappTray-macOS-Universal-1.6.0-beta1.dmg) | [macOS](macos/README.md) |
| Debian and Ubuntu | [DEB · beta](https://github.com/EgoricB/happ-tray-toggle/releases/download/v1.6.0-beta.1/HappTray-Linux-1.6.0-beta1.deb) | [Linux](linux/README.md) |

The macOS and Linux tests use synthetic profiles and a mock client. Compatibility with real Happ installations on these platforms still needs verification.

## Windows

Click the green icon next to the Windows clock to connect or disconnect Happ. Your selected server stays the same. The switch has no panel or menu.

![A click fills the green tray ring when Happ connects. The next click turns it back into a ring.](docs/demo.gif)

*The button shrinks slightly on click and a green ripple spreads outward. In the Windows tray the ripple stays within the icon.*

The ripple confirms the click. The ring fills when the switch detects a connection. Hover over the icon to check the current status.

## Getting started

You need 64-bit Windows 10 or 11, .NET Framework 4.8 and a configured copy of Happ. Developed with Happ **3.3.6 (591)** for Windows. This is an independent utility, unaffiliated with Happ.

1. Open Happ, select a server and leave the client running in the background.
2. Save [HappTray.exe](https://github.com/EgoricB/happ-tray-toggle/releases/latest/download/HappTray.exe) in a permanent folder and double-click it.
3. On first launch, answer **“Start the tray switch with Windows?”** The switch remembers either answer.

The switch appears in the tray. If Windows hides it, open the tray overflow and drag the icon next to the clock.

| Icon or action | Meaning |
| --- | --- |
| Solid green dot | The local Happ connection appears active. |
| Green ring | Disconnected or unconfirmed. Hover for details. |
| Left click | Toggle the current connection once. Rapid repeat clicks are ignored. |
| Shift + right click | Turn startup with Windows on or off. |
| Ctrl + right click | Exit the switch and leave Happ running. |

Starting the switch at sign-in leaves your VPN connection unchanged. To start Happ in the background too, enable **Autostart** and **Start minimized** in Happ's advanced settings.

**Updating.** Exit the switch with Ctrl + right click, replace the file in the same folder and run it. If startup is already enabled, the switch skips the prompt. Turn off startup before moving or deleting the file.

## How it works

The switch sends one `happ://toggle` command to an already running Happ client. It tries to keep a minimized or tray-hidden window in its previous state. If Happ is fully closed, start it first. Window handling depends on the client version, so a brief flash is possible.

The indicator checks for Happ's Xray process together with an active Happ tunnel adapter or a matching local system proxy. It cannot confirm your public IP, server reachability or which traffic is routed through the VPN. The switch does not read subscription files or contact a remote status service.

## Build and test

The download is unsigned. To build it yourself, open `Build.cmd` in the `src` folder. This produces `HappTray.exe` in the repository root using the .NET Framework x64 C# compiler. No NuGet packages are needed.

Open `Test.cmd` in the same folder to test startup preferences, mouse clicks, animation, icon changes and window restoration with an isolated mock client. Tests leave your VPN connection unchanged.

[MIT license](LICENSE)
