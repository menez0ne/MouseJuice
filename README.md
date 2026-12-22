# MouseJuice

**Your wireless mouse's battery level, at a glance, in the Windows taskbar.**

![MouseJuice icon in its different states](docs/icons.png)

MouseJuice is a single small program that puts a mouse-shaped icon in the notification area. The icon fills up with the charge and changes color, so you know when to plug in without opening the manufacturer's software.

## Features

- **Lightweight:** one executable of about 23 KB, with nothing to install. It uses about 26 MB of memory and reads the battery every 2 minutes.
- **Clear at a glance:** green, orange at 30% or less, red at 15% or less, blue while charging, gray when the mouse is not responding.
- **Exact percentage:** hover over the icon.
- **Low battery warning:** a notification at 15%.
- **Light and dark taskbar:** the icon adapts to the Windows theme.
- **Start with Windows:** optional, off by default, in the right-click menu.
- **Independent:** Logitech G HUB does not need to be running.

The app's menu and messages are currently in Italian.

## Supported mice

| Mouse | Status |
|---|---|
| Logitech G Pro X Superlight 2 (Lightspeed receiver) | Battery reading tested |
| Other Logitech wireless mice that use HID++ 2.0 | Expected to work, not tested yet |
| Bluetooth mice whose battery level Windows reports | Expected to work, not tested yet |
| Razer, SteelSeries, Corsair and others with a USB receiver | Not supported yet |

Tried it with another mouse? Please [open an issue](https://github.com/menez0ne/MouseJuice/issues) with the model and what you saw.

## Getting started

You need 64-bit Windows with .NET Framework 4, which is included in Windows 10 and 11.

1. Download or clone this repository.
2. Run `build.cmd`. It uses the C# compiler that ships with .NET Framework, so you do not need Visual Studio or an SDK.
3. Start `MouseJuice.exe`.

If you do not see the icon, click the `^` arrow next to the clock and drag it onto the taskbar. Click the icon to refresh the reading, or right-click it for the menu.

## Troubleshooting

If your mouse is not found, run this from a Command Prompt in the MouseJuice folder:

```bat
MouseJuice.exe --stato > status.txt
```

`status.txt` lists the mice that were found and how each one was read. It is useful to include in an issue.

## How it works

- **Logitech:** MouseJuice asks the mouse directly over HID++ 2.0, through the receiver, the cable or Bluetooth.
- **Bluetooth:** it reads the battery level that Windows already keeps for the device.

All the code is in [`MouseJuice.cs`](MouseJuice.cs). To add a brand, implement `IBatteryProvider` and add it to `Batteries.Providers`.

## Disclaimer

MouseJuice is an independent project and is not affiliated with Logitech or any other manufacturer. Product names belong to their respective owners.
