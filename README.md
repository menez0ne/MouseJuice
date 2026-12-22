# MouseJuice

A tiny Windows tray icon that shows the battery level of your wireless mouse.

The icon is a small mouse that fills up with the charge: green, orange at 30% or less, red at 15% or less, blue while charging, gray when the mouse does not answer. Hover over it for the exact percentage. The app's menu and messages are in Italian.

## Supported mice

| Mouse | How it is read | Status |
|---|---|---|
| Logitech G Pro X Superlight 2 (Lightspeed receiver) | HID++ 2.0 | Battery reading tested |
| Other Logitech wireless mice using HID++ 2.0 | HID++ 2.0 | Should work, not tested |
| Bluetooth mice whose battery Windows already reports | Windows device properties | Should work, not tested |
| Razer, SteelSeries, Corsair and others with a USB receiver | | Not supported yet |

G HUB is not required.

## Build

Run `build.cmd`. It uses the C# compiler included with Windows (.NET Framework 4), so there is nothing to install. Then start `MouseJuice.exe`.

To check what is detected, run this from a command prompt:

    MouseJuice.exe --stato > status.txt

## Adding a brand

Implement `IBatteryProvider` in `MouseJuice.cs` and add it to `Batteries.Providers`.
