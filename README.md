<div align="center">

<img src="docs/img/logo.png" width="96" alt="">

# RGB Unifier

**One light effect across your devices, even if they come from different brands.**<br>
Free Windows app for Corsair, Logitech, Razer, SteelSeries and more.

[**⬇ Download for Windows**](https://github.com/aquasense-products/RGB-Unifier/releases/latest) · [Supported devices](#supported-devices) · [Feedback](https://github.com/aquasense-products/RGB-Unifier/issues) · [Deutsch](README.de.md)

<a href="https://github.com/aquasense-products/RGB-Unifier/raw/main/docs/video/trailer-en.mp4"><img src="docs/img/trailer-en.webp" width="800" alt="Trailer: keyboard, mouse, headset and stand first glow in different colors, then in one shared effect"></a>

<sub>Click the trailer to download it with sound (22 seconds, 3 MB).</sub>

</div>

## Why?

My PC devices all ran on different drivers and programs, and I was tired of controlling every one of them separately. RGB Unifier puts them into one window. You arrange them the way they stand on your desk, and the effects run across them in that order.

<img src="docs/img/app-en.webp" alt="Main window with device list, preview and effect tiles">

<sub>Example view with made-up devices.</sub>

## What it does

- **43 effects**, from northern lights to fireworks, plus a builder for your own
- **Own effect per device:** click a device and give it its own effect, the others keep running
- **Bundled devices:** fans, RAM, graphics card and mainboard light up together like one device
- **Light while typing:** keys light up, send out waves or throw sparks on top of any effect
- **Music and screen:** the lights follow your sound or show the colors of the monitor you choose
- **Discord calls and microphone:** waves when someone calls, red Esc key while you are muted
- **App profiles:** a game gets its own lighting while its window is in front
- **Automatic:** profiles by time of day, dimmer at night, lights off when you are away, rotating favorites
- **Color balance per device**, so white looks the same everywhere
- **Hotkeys and start commands** for shortcuts and Stream Deck, for example `--profile "Gaming"`

<details>
<summary><strong>Everything else</strong></summary>

- Colors from the album cover or from a photo
- Battery level next to the clock and a warning when it is almost empty (Logitech and Corsair)
- Caps Lock key lights up while caps are on, shortcut helper, timer
- Brightness per device, any number of profiles, undo with Ctrl+Z
- Back up all settings to a file, share effects and profiles as a code
- More start commands: `--light toggle`, `--brightness 40`
- English and German, eight color themes or your own colors
- From December 1 to January 6 it snows in the preview

</details>

## Supported devices

Most brands can only be controlled through their own software, so it has to be running in the background. I cannot test every brand myself, so this table says what has been checked.

| | Brand or device | What you need | What has been checked |
|---|---|---|---|
| 🟢 | **Corsair** | iCUE with “Enable SDK” on | My own K65 RGB Mini, Virtuoso MAX, Virtuoso SE, ST100 RGB |
| 🟢 | **Logitech** | G Hub | My own PRO X2 RAPID and G502 X PLUS, both controlled directly |
| 🟢 | **Roccat Kone Aimo 16K** | Nothing, Swarm must be closed | My own mouse |
| 🟢 | **MSI graphics cards** with their own lighting (GAMING X, GAMING TRIO and SUPRIM, RTX 40 and newer) | Nothing. If the light keeps jumping, turn off “Mystic Light” in MSI Center | My own RTX 4080 SUPRIM X. Other models are untested |
| 🟢 | **NZXT fans and LED strips** | Nothing. NZXT CAM can keep running if RGB Unifier starts first | My own Kraken Z and RGB & Fan Controller. Other models are untested |
| 🔵 | **Razer** | Synapse with “Chroma Connect” | Basilisk v3, reported by a user |
| 🔵 | **SteelSeries** | SteelSeries GG | Apex Pro, reported by a user |
| 🟠 | **ASUS** | Armoury Crate | Not confirmed yet |
| 🟠 | **ASUS ROG directly** (motherboards, Strix keyboards) | Nothing, Armoury Crate must be closed | Experimental and off by default. [Testers wanted](https://github.com/aquasense-products/RGB-Unifier/issues/8) |
| 🟠 | **Skyloong GK61 / SK61**, wired | Nothing | Barely tested |
| 🟠 | **ISY IGM 5000** | Nothing | Not tested on a real mouse yet |
| 🟠 | **Novation Launchpad** | Not checked yet | Not tested |
| 🟠 | **HyperX, Turtle Beach, Gigabyte, Wooting, Cooler Master, other MSI devices …** | [OpenRGB](https://openrgb.org) with its SDK server started | Depends on whether OpenRGB supports your model |

🟢 works on my own devices · 🔵 in use by one user · 🟠 new or not confirmed

With moving effects, an MSI card uses its own matching effect in your colors, so it does not run exactly in step with the other devices. For NZXT, RGB Unifier only controls the lights; pump, fan speed and display stay with CAM.

## Installation

1. Download **RGB.Unifier.exe** from the [latest release](https://github.com/aquasense-products/RGB-Unifier/releases/latest). You need 64-bit Windows 11, or Windows 10 version 2004 or later.
2. Start it. Windows will probably warn you because the app is not signed; a certificate costs money. If you downloaded the file from this page and trust it, click “More info”, then “Run anyway”.
3. Choose **Install**. It needs no admin rights. You can also start it without installing.

The app tells you about new versions. It has no account and no tracking: it asks GitHub for updates, and you can turn that off. Key presses are used only for the lights and are never stored.

Please do not run it next to SignalRGB or similar programs. They would get in each other’s way.

## Feedback

Something does not light up, or you have an idea? Use “Settings” → “Feedback” in the app or open an [issue](https://github.com/aquasense-products/RGB-Unifier/issues). Posts are public.

## Build it yourself

You need the .NET 8 SDK on Windows.

```powershell
dotnet publish -c Release -o publish
```

The manufacturers’ driver DLLs are not part of this repository. The [German README](README.de.md#selbst-bauen) explains where they come from and how to build the single-file version.

Built with C#, .NET 8 WPF, [RGB.NET](https://github.com/DarthAffe/RGB.NET), HidSharp and NAudio. All components and their licenses: [Lizenzen.txt](Lizenzen.txt). The project itself has no license yet, so you can read the code but not simply reuse it.

<sub>RGB Unifier is a private project and is not affiliated with any of the manufacturers mentioned.</sub>
