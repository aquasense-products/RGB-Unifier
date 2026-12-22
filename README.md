# RGB Unifier

Eine Windows-App, die die RGB-Beleuchtung aller Marken gemeinsam steuert – statt vieler Hersteller-Programme.

- **Marken:** Corsair (iCUE), Logitech (G Hub), Razer (Synapse), SteelSeries (GG), ASUS (Armoury Crate / Aura),
  Novation, Roccat Kone Aimo 16K, Skyloong GK61/SK61 mit Kabel und ISY IGM 5000 (alle direkt per USB, GK61 und ISY neu und noch wenig getestet) und über den OpenRGB-SDK-Server viele weitere (HyperX, Turtle Beach, NZXT …)
- **42 Effekte**, u. a. Polarlicht, Feuerwerk, Matrix, Bildschirm-Spiegelung, Musik, Tastenbeleuchtung – und ein Baukasten für eigene
- **Musik ohne Anrufe:** Die Musik-Effekte hören auf Wunsch nur Musik-Programme oder alles außer Discord, Teams & Co.
- **Musik, wo du willst:** ein Bild über alle Geräte, auf jedem Gerät der ganze Effekt oder nur auf einem einzigen
- **Aussehen:** 8 Farbvorlagen oder eigene Farben, Geräte als Symbole oder klassisch
- **Extras:** Wellen bei Discord-Anrufen, Mikro-stumm-Anzeige, Shortcut-Helfer, Programm-Profile mit eigenen Einstellungen (nur fürs Fenster, das gerade vorne ist), Ruhemodus, Timer, Nachtdimmen
- **Nutzungsprofile:** oben in der Leiste, beliebig viele, frei benennbar
- **Hilfe bei Problemen:** Testbild und Fehlerbericht direkt in der App

## Herunterladen

Unter **Releases** liegt die fertige Freunde-Version: `RGB Unifier.exe` (eine Datei, .NET muss nicht installiert sein).
Starten → „Installieren“. Ab Version 1.7 meldet die App neue Versionen selbst: oben auf „Update“ klicken. Von älteren Versionen aus: neue exe starten → „Aktualisieren“. Mehr in [`dist/Freunde/Lies mich.txt`](dist/Freunde/Lies%20mich.txt).

## Feedback

In der App unter „Einstellungen“ → „Feedback“ oder hier unter [Issues](https://github.com/aquasense-products/RGB-Unifier/issues) (Titel beginnt mit `[Feedback]`).
Die Einträge sind öffentlich, zum Abschicken braucht man ein GitHub-Konto.

## Selbst bauen

Voraussetzung: .NET 8 SDK (Windows).

```powershell
# Ordner-Version
dotnet publish -c Release -o publish

# Freunde-Version (eine Datei, Treiber-DLLs eingebettet)
dotnet publish -c Release -p:PublishSingleFile=true -p:SelfContained=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o dist/Freunde
```

`native/x64` enthält die Treiber-DLLs der Hersteller (iCUE SDK, Logitech LED SDK) und die Microsoft-Visual-C++-Laufzeit,
die diese Treiber brauchen (wird nur geladen, wenn sie in Windows fehlt).

Technik: C# / .NET 8 WPF, [RGB.NET](https://github.com/DarthAffe/RGB.NET), HidSharp, NAudio.
USB-Protokoll der GK61: [GK6X von pixeltris](https://github.com/pixeltris/GK6X) (MIT) für `1EA7:0907`, Beschreibung aus [gk61-macos von ikabeee](https://github.com/ikabeee/gk61-macos) für `32E3:00F7` (nur eigenes Licht, keine Live-Effekte).
ISY IGM 5000 (`258A:002E`): ebenfalls nur eigenes Licht, Ablauf aus dem Hersteller-Programm abgelesen, noch nicht an einer echten Maus getestet (siehe `IsyMouse.cs`).
