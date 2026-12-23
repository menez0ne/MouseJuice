# MouseJuice

**Your wireless mouse's battery level, at a glance, in the Windows taskbar.**

![MouseJuice icon in its different states](docs/icons.png)

MouseJuice is a single small program that puts a mouse-shaped icon in the notification area. The icon fills up with the charge and changes color, so you know when to plug in without opening the manufacturer's software.

## Features

- **Lightweight:** one executable of about 38 KB, with nothing to install. It uses about 26 MB of memory and reads the battery every 2 minutes.
- **Clear at a glance:** green, orange at 30% or less, red at 15% or less, blue while charging, gray when the mouse has stopped responding. A sleeping mouse keeps its last reading.
- **Exact percentage:** hover over the icon.
- **Low battery warning:** a notification at 15%.
- **Light and dark taskbar:** the icon adapts to the Windows theme.
- **Start with Windows:** optional, off by default, in the right-click menu.
- **Independent:** No mouse proprietary software is needed.

The app is in English by default. Italian is available from the right-click menu, under **Language**.

## Supported mice

| Mouse | Status |
|---|---|
| Logitech G Pro X Superlight 2 (Lightspeed receiver) | Battery reading tested |
| Other Logitech wireless mice that use HID++ 2.0 | Expected to work, not tested yet |
| Bluetooth mice whose battery level Windows reports | Expected to work, not tested yet |
| Razer: 40 models, including Viper, DeathAdder, Basilisk, Naga, Cobra, Orochi and Pro Click | Not tested yet |
| SteelSeries: Aerox 3, 5 and 9 Wireless, Prime and Prime Mini Wireless, Rival 3 Wireless (also Gen 2), Rival 650 | Not tested yet |
| Corsair: Dark Core RGB (also SE, Pro and Pro SE), Ironclaw Wireless (also SE), Harpoon Wireless, M65 RGB Ultra Wireless, M75 Wireless | Not tested yet |

"Not tested yet" means the support was written from other open source projects and checked with simulated mice only, not with the real ones. The exact Razer models are listed in [`OtherBrands.cs`](OtherBrands.cs). Some models report only a few battery steps, shown with a `~` before the percentage.

MouseJuice only asks the mouse for its charge. It never changes mouse settings.

Tried it with another mouse? Please [open an issue](https://github.com/menez0ne/MouseJuice/issues) with the model and what you saw.

## Getting started

You need 64-bit Windows with .NET Framework 4, which is included in Windows 10 and 11.

1. [Download MouseJuice.exe](https://github.com/menez0ne/MouseJuice/raw/main/MouseJuice.exe).
2. Put it in a folder where you want to keep it, then open it. There is no installer.

The file is not digitally signed, so Windows may show a warning the first time you open it. If you prefer, you can build it yourself.

If you do not see the icon, click the `^` arrow next to the clock and drag it onto the taskbar. Click the icon to refresh the reading, or right-click it for the menu.

## Build from source

Clone the repository and run `build.cmd`. It creates `MouseJuice.exe` with the C# compiler that ships with .NET Framework, so you do not need Visual Studio or an SDK.

## Troubleshooting

If your mouse is not found, run this from a Command Prompt in the MouseJuice folder:

```bat
MouseJuice.exe --status > status.txt
```

`status.txt` lists the mice that were found and how each one was read. It is useful to include in an issue.

## How it works

- **Logitech:** MouseJuice asks the mouse directly over HID++ 2.0, through the receiver, the cable or Bluetooth.
- **Bluetooth:** it reads the battery level that Windows already keeps for the device.

- **Razer, SteelSeries and Corsair:** it sends each brand's own battery request through the receiver or the cable.

The app and Logitech support are in [`MouseJuice.cs`](MouseJuice.cs), the other brands in [`OtherBrands.cs`](OtherBrands.cs). To add a brand, implement `IBatteryProvider` and add it to `Batteries.Providers`. Run `test.cmd` to check the protocols with simulated mice.

## Credits

Razer, SteelSeries and Corsair support is based on the work of [OpenRazer](https://github.com/openrazer/openrazer), [razer-battery-report](https://github.com/xzeldon/razer-battery-report), [rivalcfg](https://github.com/flozz/rivalcfg), [ckb-next](https://github.com/ckb-next/ckb-next) and [OpenRGB](https://gitlab.com/CalcProgrammer1/OpenRGB). See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## License

MouseJuice is free software under the [GNU General Public License, version 2](LICENSE). It comes with no warranty.

## Disclaimer

MouseJuice is an independent project and is not affiliated with Logitech or any other manufacturer. Product names belong to their respective owners.
