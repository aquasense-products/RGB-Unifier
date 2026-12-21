# RGB Unifier

Eine Windows-App, die die RGB-Beleuchtung aller Marken gemeinsam steuert – statt vieler Hersteller-Programme.

- **Marken:** Corsair (iCUE), Logitech (G Hub), Razer (Synapse), SteelSeries (GG), ASUS (Armoury Crate / Aura),
  Novation, Roccat Kone Aimo 16K (direkt per USB) und über den OpenRGB-SDK-Server viele weitere (HyperX, Turtle Beach, NZXT …)
- **22 Effekte**, u. a. Bildschirm-Spiegelung, Musik, Tastenbeleuchtung, CPU-Last
- **Extras:** Wellen bei Discord-Anrufen, Mikro-stumm-Anzeige, Shortcut-Helfer, Programm-Profile (nur fürs Fenster, das gerade vorne ist), Timer, Nachtdimmen
- **Nutzungsprofile:** oben in der Leiste, beliebig viele, frei benennbar
- **Hilfe bei Problemen:** Testbild und Fehlerbericht direkt in der App

## Herunterladen

Unter **Releases** liegt die fertige Freunde-Version: `RGB Unifier.exe` (eine Datei, .NET muss nicht installiert sein).
Starten → „Installieren“. Updates: neue exe starten → „Aktualisieren“. Mehr in [`dist/Freunde/Lies mich.txt`](dist/Freunde/Lies%20mich.txt).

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
