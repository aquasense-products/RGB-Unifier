# RGB Unifier

*[English](#english) · Deutsch*

Eine Windows-App, die die RGB-Beleuchtung aller Marken gemeinsam steuert – statt vieler Hersteller-Programme.

- **Eigener Effekt pro Gerät:** Gerät in der Vorschau anklicken und ihm einen eigenen Effekt geben, die anderen laufen weiter wie gewohnt
- **Tastatur auf dem Mauspad:** in der Vorschau auf das Pad ziehen (oder auf ein Mauspad ohne Licht legen)
- **Marken:** Corsair (iCUE), Logitech (G Hub), Razer (Synapse), SteelSeries (GG), ASUS (Armoury Crate / Aura),
  Novation, Logitech G502 X PLUS, Roccat Kone Aimo 16K, Skyloong GK61/SK61 mit Kabel und ISY IGM 5000 (alle direkt per USB, GK61 und ISY neu und noch wenig getestet) und über den OpenRGB-SDK-Server viele weitere (HyperX, Turtle Beach, NZXT …)
- **43 Effekte**, u. a. Polarlicht, Feuerwerk, Matrix, Bildschirm-Spiegelung, Musik, Tastenbeleuchtung – und ein Baukasten für eigene
- **Musik ohne Anrufe:** Die Musik-Effekte hören auf Wunsch nur Musik-Programme oder alles außer Discord, Teams & Co.
- **Musik, wo du willst:** ein Bild über alle Geräte, auf jedem Gerät der ganze Effekt oder nur auf einem einzigen
- **Sprache:** Deutsch oder Englisch, umschaltbar unter „Einstellungen“ → „Allgemein“
- **Aussehen:** 8 Farbvorlagen oder eigene Farben, Geräte als Symbole oder klassisch
- **Favoriten und Rückgängig:** Lieblings-Effekte per Stern nach vorne holen, Strg+Z nimmt die letzte Änderung zurück
- **Favoriten abwechseln:** Lieblings-Effekte laufen der Reihe nach oder gemischt; **Farben aus einem Bild** für eigene Effekte
- **Licht beim Tippen** über jedem Effekt: Tasten leuchten auf, schlagen Wellen oder sprühen Funken
- **Farbabgleich pro Gerät**, damit Weiß überall gleich aussieht; Musik-Effekte auf Wunsch in den **Farben vom Albumcover**; die Spiegelung kann jeden Monitor nehmen
- **Startbefehle** für Verknüpfungen und Stream Deck: `--profil "Zocken"`, `--licht um`, `--helligkeit 40`
- **ASUS ROG ohne Armoury Crate** (Versuch, ab Werk aus): Mainboards und Strix-Tastaturen direkt per USB, noch nicht an echten Geräten getestet
- **Helligkeit pro Gerät**, zusätzlich zur allgemeinen
- **Tastenkürzel** frei wählbar, mit kurzer Einblendung; **Profile nach Uhrzeit**
- **Sichern und Teilen:** alle Einstellungen als Datei, eigene Effekte und Profile als Code für Freunde
- **Extras:** Wellen bei Discord-Anrufen, Mikro-stumm-Anzeige, Shortcut-Helfer, Programm-Profile mit eigenen Einstellungen (nur fürs Fenster, das gerade vorne ist), Ruhemodus, Timer, Nachtdimmen
- **Nutzungsprofile:** oben in der Leiste, beliebig viele, frei benennbar
- **Weihnachten:** vom 1. Dezember bis 6. Januar schneit es in der Vorschau, mit Baum, Geschenken zum Anklicken und Schneemann; dazu der Effekt „Weihnachten“ für alle Geräte
- **Hilfe bei Problemen:** Testbild und Fehlerbericht direkt in der App

## Herunterladen

Unter **Releases** liegt die fertige Freunde-Version: `RGB Unifier.exe` (eine Datei, .NET muss nicht installiert sein).
Starten → „Installieren“. Ab Version 1.7 meldet die App neue Versionen selbst: oben auf „Update“ klicken. Von älteren Versionen aus: neue exe starten → „Aktualisieren“. Mehr in [`dist/Freunde/Lies mich.txt`](dist/Freunde/Lies%20mich.txt).

## Feedback

In der App unter „Einstellungen“ → „Feedback“ oder hier unter [Issues](https://github.com/aquasense-products/RGB-Unifier/issues) (Titel beginnt mit `[Feedback]`).
Die Einträge sind öffentlich, zum Abschicken braucht man ein GitHub-Konto.
Bei „Problem“ lässt sich ein Fehlercode (`RGBF1-…`) mitschicken: der Fehlerbericht ohne Namen, Ordner und Adressen. Lesen: Code kopieren und `tools/Fehlercode-lesen.ps1` starten.

## Selbst bauen

Voraussetzung: .NET 8 SDK (Windows).

```powershell
# Ordner-Version
dotnet publish -c Release -o publish

# Freunde-Version (eine Datei, Treiber-DLLs eingebettet)
dotnet publish -c Release -p:PublishSingleFile=true -p:SelfContained=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o dist/Freunde
```

Die Treiber-DLLs der Hersteller liegen nicht in diesem Projekt:

- **Logitech** (nötig für die Freunde-Version): [LED SDK 9.00](https://www.logitechg.com/sdk/LED_SDK_9.00.zip) bei Logitech laden und
  `LED/Lib/LogitechLedEnginesWrapper/x64/LogitechLedEnginesWrapper.dll` nach `native/x64/` kopieren. Sie wird in die App eingebaut.
- **Corsair:** nichts zu tun. Die App lädt die Datei auf Knopfdruck direkt bei Corsair (`CorsairDriver.cs`).
- **Microsoft Visual C++ 2013:** braucht der Logitech-Treiber. Fehlt es in Windows, verweist die App auf Microsofts Download.

Texte: Deutsch steht im Code (`Loc.T("…")`), Englisch in `English.cs`.

Technik: C# / .NET 8 WPF, [RGB.NET](https://github.com/DarthAffe/RGB.NET), HidSharp, NAudio. Alle Bausteine und ihre Lizenzen: [Lizenzen.txt](Lizenzen.txt) (in der App unter Einstellungen › Allgemein › „Verwendete Software“).
USB-Protokoll der GK61: [GK6X von pixeltris](https://github.com/pixeltris/GK6X) (MIT) für `1EA7:0907`, Beschreibung aus [gk61-macos von ikabeee](https://github.com/ikabeee/gk61-macos) für `32E3:00F7` (nur eigenes Licht, keine Live-Effekte).
ISY IGM 5000 (`258A:002E`): ebenfalls nur eigenes Licht, Ablauf aus dem Hersteller-Programm abgelesen, noch nicht an einer echten Maus getestet (siehe `IsyMouse.cs`).

---

## English

A Windows app that controls the RGB lighting of all brands together, instead of one program per manufacturer.

- **Brands:** Corsair (iCUE), Logitech (G Hub), Razer (Synapse), SteelSeries (GG), ASUS (Armoury Crate / Aura), Novation, Logitech G502 X PLUS, Roccat Kone Aimo 16K, wired Skyloong GK61/SK61 and ISY IGM 5000 (directly over USB; GK61 and ISY are new and little tested), plus many more through the OpenRGB SDK server
- **43 effects** including northern lights, fireworks, screen mirroring, music and key lighting, and a builder for your own
- **Own effect per device:** click a device in the preview and give it its own effect, the others keep running as before
- **Keyboard on the mouse pad:** drag it onto the pad in the preview (or put it on a mouse pad without lights)
- **Extras:** waves on Discord calls, microphone-muted indicator, shortcut helper, app profiles, idle mode, timer, night dimming
- **Favorites and undo:** star your favorite effects, Ctrl+Z takes back the last change
- **Rotate favorites:** play your favorite effects in turn or shuffled; take the **colors from an image** for your own effects
- **Light while typing** on top of any effect: keys light up, send waves or spray sparks
- **Color balance per device** so white looks the same everywhere; music effects can use the **album cover colors**; screen mirroring works with any monitor
- **Start commands** for shortcuts and Stream Deck: `--profile "Gaming"`, `--light toggle`, `--brightness 40`
- **ASUS ROG without Armoury Crate** (experimental, off by default): motherboards and Strix keyboards directly over USB, not yet tested on real devices
- **Brightness per device**, custom **hotkeys** with a short on-screen message, **profiles by time of day**
- **Christmas:** from December 1 to January 6 it snows in the preview, with a tree, presents to click and a snowman; plus the “Christmas” effect for all devices
- **Back up and share:** all settings as a file, your own effects and profiles as a code for friends
- **Language:** English or German. The app follows your Windows language; change it under “Settings” → “General”

**Download:** get `RGB Unifier.exe` from [Releases](https://github.com/aquasense-products/RGB-Unifier/releases/latest), start it and choose “Install”. More in [`dist/Freunde/Read me.txt`](dist/Freunde/Read%20me.txt).

**Feedback:** in the app under “Settings” → “Feedback”, or here under [Issues](https://github.com/aquasense-products/RGB-Unifier/issues) (title starts with `[Feedback]`).

Third-party components and their licenses: [Lizenzen.txt](Lizenzen.txt) (in the app: Settings › General › “Third-party software”).
