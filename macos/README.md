# Happ Tray Toggle for macOS · beta

[Русский](README.ru.md) · [Windows](../README.md) · [Linux](../linux/README.md) · [Download source](https://github.com/EgoricB/happ-tray-toggle/archive/refs/heads/main.zip)

Click the green ring in the menu bar to connect the selected VPN profile. Click again to disconnect. The switch has no window or Dock icon. It uses the macOS VPN service without opening Happ or invoking a URL handler.

Requires **macOS 13 or later**, Intel or Apple silicon, and a Happ installation with a system VPN profile that macOS can control. Proxy-only clients and private tunnels that do not register such a profile are unsupported. Compatibility with the real Happ client still needs verification.

## Install on your Mac

1. Connect once in [Happ](https://apps.apple.com/app/id6504287215) and check that its VPN profile appears in System Settings.
2. Download the [universal DMG for Intel and Apple silicon](https://github.com/EgoricB/happ-tray-toggle/releases/download/v1.6.0-beta.1/HappTray-macOS-Universal-1.6.0-beta1.dmg), open the disk image and drag **Happ Tray Toggle** to Applications.
3. Launch the switch. If you have multiple profiles, right-click the menu bar icon to select one. Launching the switch leaves your connection unchanged.

This beta uses an ad hoc signature and has no Apple Developer ID signature or notarization. If macOS blocks the downloaded app, you can build it locally.

### Build from source

1. Extract the [source archive](https://github.com/EgoricB/happ-tray-toggle/archive/refs/heads/main.zip) and open **macos/Install.command** from Finder. If needed, the installer offers to start Apple's Command Line Tools installer. Once the tools are installed, run the command again. The icon generator needs Python 3.
2. Open **Happ Tray Toggle** in your home Applications folder (`~/Applications`). Launching the switch leaves your VPN unchanged.

You can also run `sh macos/Install.command` in the repository root. The installer builds locally and uses an ad hoc signature. The build has no Apple Developer ID signature or notarization. No VPN subscriptions or servers are included.

## Controls

| Action or icon | Result |
| --- | --- |
| Green ring | Disconnected, changing state or unconfirmed. Hover for details. |
| Green dot | macOS reports the selected profile as connected. |
| Click | Request one connection change. Rapid clicks are ignored. |
| Right-click or Control-click | Select a profile, manage launch at login or quit the switch. |

The ripple acknowledges the click. The fill reflects the reported status. Reduce Motion disables the animation. Login startup is opt-in. Quitting the switch leaves your connection unchanged.

If there is no unique match, right-click and choose **VPN profile**. The list includes other enabled system VPNs. Select your Happ profile. The first six characters of the service ID help distinguish duplicate names. Selection alone does not connect. Continue to choose your server in Happ.

## If the ring stays empty

Run `/usr/sbin/scutil --nc list` on your Mac. The switch uses enabled entries with an asterisk and a `[VPN…]` type. If the profile is missing, connect in Happ and check again. If macOS refuses to start the profile, hover to see the error. The switch never falls back to launching the client.

The switch remembers a manually chosen service ID. Reselect the profile if that service is removed. Before dispatching a click it checks the ID, name, provider and state again. It does not check server reachability or your public IP.

## Build, test and remove

From the repository root on macOS, run

```sh
sh macos/build.sh
```

The universal app and ZIP appear in `macos/dist/`. To exercise the portable logic using synthetic services without touching real VPNs, run

```sh
cc -std=gnu11 -Wall -Wextra -Werror macos/Profiles.c macos/tests/ProfileTests.c -o test-profiles
./test-profiles
```

To remove the switch, turn off launch at login, quit the switch and move **Happ Tray Toggle** from your home Applications folder to the Trash.

[MIT license](../LICENSE)
