# Happ Tray Toggle

[Русский](README.ru.md) · [Download HappTray.exe](https://github.com/EgoricB/happ-tray-toggle/releases/latest/download/HappTray.exe) · [Release notes](https://github.com/EgoricB/happ-tray-toggle/releases)

Click the green icon next to the Windows clock to connect or disconnect Happ. Your selected server stays the same. The switch has no panel or menu.

![A click fills the green tray ring when Happ connects. The next click turns it back into a ring.](docs/demo.gif)

*Illustration using the actual tray icons. Hover over the icon in Windows for the current status.*

## Getting started

You need 64-bit Windows 10 or 11, .NET Framework 4.8 and a configured copy of Happ. Developed with Happ **3.3.6 (591)** for Windows. This is an independent utility, unaffiliated with Happ.

1. Open Happ, select a server and leave the client running in the background.
2. Save [HappTray.exe](https://github.com/EgoricB/happ-tray-toggle/releases/latest/download/HappTray.exe) in a permanent folder and run it. The executable is unsigned. You can also build it from source.
3. Click the green icon once. If Windows hides it, open the tray overflow and drag the icon next to the clock.

| Icon or action | Meaning |
| --- | --- |
| Solid green dot | The local Happ connection appears active. |
| Green ring | Disconnected or unconfirmed. Hover for details. |
| Left click | Toggle the current connection once. Rapid repeat clicks are ignored. |
| Ctrl + right click | Exit the switch and leave Happ running. |

## Start with Windows

In Happ's advanced settings, enable **Autostart** and **Start minimized**. To start the tray switch at sign-in too, run the following command in PowerShell from the folder containing the executable.

```powershell
.\HappTray.exe /install
```

This registers the current executable in the current user's `Run` key under `HappTrayWidget`. Starting the switch sends no VPN command. To remove its startup entry, run `.\HappTray.exe /uninstall` from the same folder. Exit with Ctrl + right click before moving or deleting the file.

## How it works

The switch sends one `happ://toggle` command to an already running Happ client. It tries to keep a minimized or tray-hidden window in its previous state. If Happ is fully closed, start it first. Window handling depends on the client version, so a brief flash is possible.

The indicator checks for Happ's Xray process together with an active Happ tunnel adapter or a matching local system proxy. It cannot confirm your public IP, server reachability or which traffic is routed through the VPN. The switch does not read subscription files or contact a remote status service.

## Build and test

From the repository root on Windows, run these commands in PowerShell. The scripts use the .NET Framework x64 C# compiler and require no NuGet packages.

```powershell
.\src\Build.cmd
.\src\Test.cmd
```

The build produces `HappTray.exe` in the repository root. Tests use an isolated mock client to exercise mouse events, indicator changes, repeat clicks and window restoration without toggling a real VPN.

[MIT license](LICENSE)
