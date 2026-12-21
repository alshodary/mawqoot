# Mawqoot

**The next prayer, always on your Windows 11 taskbar.**

A small live widget counts down to the next prayer under a sky that follows the real time of day and the weather outside. Free, without ads, accounts or tracking.

<p align="center"><img src="docs/panel.png" width="420" alt="The Mawqoot widget on the taskbar, with the panel of today's prayer times open below it"></p>

## What you get

| On the taskbar | What it means |
|---|---|
| <img src="docs/widget-next.png" width="180" alt="Widget with a sunset sky counting down to Maghrib"> | The next prayer and the time left |
| <img src="docs/widget-soon.png" width="180" alt="Golden widget with about five minutes left"> | Gold: the prayer is near |
| <img src="docs/widget-now.png" width="180" alt="Green widget that says Now"> | Green: it is time to pray |

**Every time has its own sky, with the forecast for that hour**

<img src="docs/weather.png" width="840" alt="Four prayer cards: Fajr in snow, Dhuhr in the sun, Maghrib in the rain and Isha in a thunderstorm">

- All five prayers, Jumu'ah, sunrise, Islamic midnight and the thirds of the night
- Reminders before each prayer, with snooze and dismiss
- The calculation method of your country, chosen for you, with Standard or Hanafi Asr
- Hijri date, other days, and other cities in their own local time
- Works offline. Only the weather needs the internet

## Install

You need **Windows 11** on a 64-bit PC. Choose one:

| | Download | Then |
|---|---|---|
| **Zip** | [Mawqoot-portable.zip](https://github.com/alshodary/mawqoot/releases/latest/download/Mawqoot-portable.zip) | Right-click it, choose **Extract All**, put the folder somewhere permanent, and open **mawqoot.exe** in it. |

**Start Mawqoot on Windows startup:**
After running mawqoot.exe, right click on the widget and open **Settings**, then turn on **Start with Windows** yourself, and turn it off and on again if you move the folder.

**Windows may say "Windows protected your PC".** The downloads are not signed yet, so Windows does not know who made them. Only download Mawqoot from this page. To continue, choose **More info**, then **Run anyway**. A Microsoft Store version without this message is in the works ان شاء الله.

## First steps

1. On the welcome page, choose **Use my location** or search for your city, then finish. The widget appears on the taskbar.
2. **Click the widget** to see all times of the day. Scroll or click a time to open it, and click the bell on a card to change its alert.
3. **Right-click the widget** for Settings, or to quit Mawqoot.

<img src="docs/menu.png" width="300" alt="The right-click menu with Settings and Quit">

| I want to… | Do this |
|---|---|
| Match my mosque | Settings > **Calculation method**, or add minutes to each prayer |
| Use Hanafi Asr | Settings > **Asr** |
| Correct the Hijri date | Settings > **Hijri date**, up to two days either way |
| Move the widget | Settings > **Position on the taskbar** |
| Hear alerts during Do Not Disturb | Settings > **Alert me during Do Not Disturb** |
| See another day or city | Click the date, or **Another city**, in the panel |
| Start Mawqoot on Startup automatically | Settings > **Start with Windows** |

<img src="docs/settings.png" width="620" alt="The Settings page, in the style of Windows 11 settings">

## Problems?

- **The widget is missing:** Start Mawqoot again with **mawqoot.exe** from the zip folder. If the taskbar has no room, choose another position in Settings.
- **The widget is gone, and Mawqoot says it moved next to the clock:** When the taskbar is too full for the widget, Mawqoot shows the time left as a small icon next to the clock instead, and the widget comes back when there is room. Windows hides new icons there at first: select **^** next to the clock to find it, or turn on Windows Settings > Personalization > Taskbar > Other system tray icons > **Mawqoot** to always show it.
- **The widget is not where I chose:** *Far left* and *Next to the Start button* need centered taskbar icons: Windows Settings > Personalization > Taskbar > Taskbar behaviors.
- **The times differ from my mosque:** Mosques often round or add minutes. Choose the method your mosque uses, then correct the rest with the minutes in Settings.
- **It does not start with Windows:** First check Mawqoot Settings > Start with Windows is turned on. If that does not solve the problem check Windows Settings > Apps > Startup.
- **Remove it:** Zip: turn off **Start with Windows** in Settings, quit Mawqoot, and delete the folder and `%LOCALAPPDATA%\mawqoot`.

Still stuck, or have an idea? Write to [contact@ithqanonline.com](mailto:contact@ithqanonline.com) or [open an issue](https://github.com/alshodary/mawqoot/issues).

## Privacy

Times are calculated on your PC. The weather is asked for the nearest city on a list, never for your exact location. Read the [privacy policy](PRIVACY.md) and the [terms](TERMS.md).

## For developers

WinUI 3 on .NET 10. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download), turn on **Developer Mode** in Windows Settings, and run:

```powershell
git clone https://github.com/alshodary/mawqoot.git
cd mawqoot
dotnet run
```

All texts are in [Strings/en-US/Resources.resw](Strings/en-US/Resources.resw), so a translation only needs a copy of that file. Settings > **Developer mode** adds a Debug window to try other times, places and weather.

### Make a release

Needs [Inno Setup](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`). Raise the version in `installer.iss`, `Package.appxmanifest` and `mawqoot.csproj` first.

```powershell
Remove-Item publish -Recurse -ErrorAction Ignore
dotnet publish -c Release -p:Platform=x64 -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true --self-contained -p:DebugType=none -p:TrimmerRemoveSymbols=true -o publish
iscc installer.iss
Compress-Archive publish\* release\Mawqoot-portable.zip -Force
```

Then attach both files in `release` to a new GitHub release, with these exact names.

## Credits

City data from [GeoNames](https://www.geonames.org) and weather from [Open-Meteo](https://open-meteo.com), both CC BY 4.0. Taskbar hosting by Deskband11Lib. Time zones by [NodaTime](https://nodatime.org). Fonts: Jost and Reem Kufi, SIL Open Font License.
