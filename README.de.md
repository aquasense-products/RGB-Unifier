<div align="center">

<img src="docs/img/logo.png" width="96" alt="">

# RGB Unifier

**Ein Lichteffekt über deine Geräte, auch wenn sie von verschiedenen Marken sind.**<br>
Kostenlose Windows-App für Corsair, Logitech, Razer, SteelSeries und mehr.

[**⬇ Für Windows herunterladen**](https://github.com/aquasense-products/RGB-Unifier/releases/latest) · [Unterstützte Geräte](#unterstützte-geräte) · [Feedback](https://github.com/aquasense-products/RGB-Unifier/issues) · [English](README.md)

<a href="https://github.com/aquasense-products/RGB-Unifier/raw/main/docs/video/trailer-de.mp4"><img src="docs/img/trailer-de.webp" width="800" alt="Trailer: Tastatur, Maus, Headset und Ständer leuchten erst verschieden, dann in einem gemeinsamen Effekt"></a>

<sub>Ein Klick auf den Trailer lädt ihn mit Ton herunter (22 Sekunden, 3 MB).</sub>

</div>

## Warum?

Meine PC-Geräte liefen alle über unterschiedliche Treiber und Programme, und ich hatte keine Lust mehr, jedes einzeln zu steuern. RGB Unifier holt sie in ein Fenster. Du ordnest sie so an, wie sie auf dem Schreibtisch stehen, und die Effekte laufen in dieser Reihenfolge darüber.

<img src="docs/img/app-de.webp" alt="Hauptfenster mit Geräteliste, Vorschau und Effekt-Kacheln">

<sub>Beispielansicht mit ausgedachten Geräten.</sub>

## Was die App kann

- **43 Effekte**, von Polarlicht bis Feuerwerk, dazu ein Baukasten für eigene
- **Eigener Effekt pro Gerät:** Gerät anklicken und ihm einen eigenen Effekt geben, die anderen laufen weiter
- **Geräte bündeln:** Lüfter, RAM, Grafikkarte und Mainboard leuchten zusammen wie ein Gerät
- **Licht beim Tippen:** Tasten leuchten auf, schlagen Wellen oder sprühen Funken, über jedem Effekt
- **Musik und Bildschirm:** Das Licht folgt dem Ton oder zeigt die Farben des Monitors, den du auswählst
- **Discord-Anrufe und Mikrofon:** Wellen bei einem Anruf, rote Esc-Taste, solange du stumm bist
- **Programm-Profile:** Ein Spiel bekommt sein eigenes Licht, solange sein Fenster vorne ist
- **Automatik:** Profile nach Uhrzeit, nachts dunkler, Licht aus bei Pause, Favoriten abwechseln
- **Farbabgleich pro Gerät**, damit Weiß überall gleich aussieht
- **Tastenkürzel und Startbefehle** für Verknüpfungen und Stream Deck, zum Beispiel `--profil "Zocken"`

<details>
<summary><strong>Alles Weitere</strong></summary>

- Farben vom Albumcover oder aus einem Foto
- Akkustand neben der Uhr und eine Warnung, wenn er fast leer ist (Logitech und Corsair)
- Feststelltaste leuchtet bei Großschreibung, Shortcut-Helfer, Timer
- Helligkeit pro Gerät, beliebig viele Profile, Rückgängig mit Strg+Z
- Alle Einstellungen als Datei sichern, Effekte und Profile als Code teilen
- Weitere Startbefehle: `--licht um`, `--helligkeit 40`
- Deutsch und Englisch, acht Farbvorlagen oder eigene Farben
- Vom 1. Dezember bis 6. Januar schneit es in der Vorschau

</details>

## Unterstützte Geräte

Die meisten Marken lassen sich nur über ihre eigene Software steuern, sie muss also im Hintergrund laufen. Ich kann nicht jede Marke selbst testen, deshalb steht hier, was geprüft ist.

| | Marke oder Gerät | Was du brauchst | Was geprüft ist |
|---|---|---|---|
| 🟢 | **Corsair** | iCUE mit „SDK aktivieren“ | Meine K65 RGB Mini, Virtuoso MAX, Virtuoso SE, ST100 RGB |
| 🟢 | **Logitech** | G Hub | Meine PRO X2 RAPID und G502 X PLUS, beide direkt gesteuert |
| 🟢 | **Roccat Kone Aimo 16K** | Nichts, Swarm muss geschlossen sein | Meine eigene Maus |
| 🟢 | **MSI-Grafikkarten** mit eigenem Licht (GAMING X, GAMING TRIO und SUPRIM ab RTX 40) | Nichts. Springt das Licht ständig um, in MSI Center „Mystic Light“ ausschalten | Meine RTX 4080 SUPRIM X. Andere Modelle sind nicht getestet |
| 🟢 | **NZXT-Lüfter und LED-Leisten** | Nichts. NZXT CAM darf laufen, wenn RGB Unifier zuerst startet | Meine Kraken Z und mein RGB & Fan Controller. Andere Modelle sind nicht getestet |
| 🔵 | **Razer** | Synapse mit „Chroma Connect“ | Basilisk v3, von einem Nutzer gemeldet |
| 🔵 | **SteelSeries** | SteelSeries GG | Apex Pro, von einem Nutzer gemeldet |
| 🟠 | **ASUS** | Armoury Crate | Noch nicht bestätigt |
| 🟠 | **ASUS ROG direkt** (Mainboards, Strix-Tastaturen) | Nichts, Armoury Crate muss geschlossen sein | Ein Versuch, ab Werk aus. [Tester gesucht](https://github.com/aquasense-products/RGB-Unifier/issues/8) |
| 🟠 | **Skyloong GK61 / SK61** mit Kabel | Nichts | Kaum getestet |
| 🟠 | **ISY IGM 5000** | Nichts | Noch an keiner echten Maus getestet |
| 🟠 | **Novation Launchpad** | Bisher nicht geprüft | Nicht getestet |
| 🟠 | **HyperX, Turtle Beach, Gigabyte, Wooting, Cooler Master, andere MSI-Geräte …** | [OpenRGB](https://openrgb.org) mit gestartetem SDK-Server | Hängt davon ab, ob OpenRGB dein Modell kennt |

🟢 läuft an meinen eigenen Geräten · 🔵 bei einem Nutzer im Einsatz · 🟠 neu oder nicht bestätigt

Bei bewegten Effekten nimmt eine MSI-Karte ihren eigenen, passenden Effekt in deinen Farben und läuft deshalb nicht ganz im Gleichtakt mit den anderen Geräten. Bei NZXT steuert RGB Unifier nur das Licht; Pumpe, Drehzahl und Display bleiben bei CAM.

## Installation

1. **RGB.Unifier.exe** aus der [neuesten Version](https://github.com/aquasense-products/RGB-Unifier/releases/latest) laden. Du brauchst Windows 11 oder Windows 10 ab Version 2004, jeweils 64 Bit.
2. Starten. Windows warnt dabei wahrscheinlich, weil die App nicht signiert ist; ein Zertifikat kostet Geld. Wenn du die Datei von dieser Seite hast und ihr vertraust: „Weitere Informationen“, dann „Trotzdem ausführen“.
3. **Installieren** wählen. Adminrechte braucht es nicht. Du kannst sie auch ohne Installation starten.

Neue Versionen meldet die App selbst. Es gibt kein Konto und keine Statistik: Sie fragt nur bei GitHub nach Updates, und das kannst du abschalten. Tastendrücke nutzt sie nur fürs Licht und speichert sie nicht.

Bitte nicht zusammen mit SignalRGB oder ähnlichen Programmen laufen lassen, sie stören sich gegenseitig.

## Feedback

Etwas leuchtet nicht, oder du hast eine Idee? In der App unter „Einstellungen“ → „Feedback“ oder hier als [Issue](https://github.com/aquasense-products/RGB-Unifier/issues). Einträge sind öffentlich.
Bei „Problem“ lässt sich ein Fehlercode (`RGBF1-…`) mitschicken: der Fehlerbericht ohne Namen, Ordner und Adressen. Lesen: Code kopieren und `tools/Fehlercode-lesen.ps1` starten.

## Selbst bauen

Voraussetzung: .NET 8 SDK (Windows).

```powershell
# Ordner-Version
dotnet publish -c Release -o publish

# Freunde-Version (eine Datei, Treiber-DLLs eingebettet)
dotnet publish -c Release -p:PublishSingleFile=true -p:SelfContained=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o dist/Freunde
```

Für die fertige Freunde-Version muss `update-schluessel.pem` im Projekt liegen, sonst bricht das Bauen ab (Probierversion ohne Schlüssel: `-p:Probe=true -p:Version=1.12.0.1`).

**Updates unterschreiben:** Ab 1.12.1 nimmt die App nur Updates mit gültiger Unterschrift an. Jedes Release braucht deshalb neben der exe die Datei `RGB-Unifier.sig`.

```powershell
# einmalig: Schlüsselpaar anlegen (fragt nach einem Passwort)
dotnet run --project tools/Signieren -- neu <geheimer Ordner außerhalb des Projekts> update-schluessel.pem

# bei jedem Release, mit der Versionsnummer aus dem Release-Namen
dotnet run --project tools/Signieren -- unterschreiben <geheimer Ordner> update-schluessel.pem "dist/Freunde/RGB Unifier.exe" 1.12.2
```

Der geheime Schlüssel gehört nie ins Projekt. Geht er verloren, nehmen installierte Apps keine Updates mehr an.

Die Treiber-DLLs der Hersteller liegen nicht in diesem Projekt:

- **Logitech** (nötig für die Freunde-Version): [LED SDK 9.00](https://www.logitechg.com/sdk/LED_SDK_9.00.zip) bei Logitech laden und
  `LED/Lib/LogitechLedEnginesWrapper/x64/LogitechLedEnginesWrapper.dll` nach `native/x64/` kopieren. Sie wird in die App eingebaut.
- **Corsair:** nichts zu tun. Die App lädt die Datei auf Knopfdruck direkt bei Corsair (`CorsairDriver.cs`).
- **Microsoft Visual C++ 2013:** braucht der Logitech-Treiber. Fehlt es in Windows, verweist die App auf Microsofts Download.

Texte: Deutsch steht im Code (`Loc.T("…")`), Englisch in `English.cs`.

Technik: C# / .NET 8 WPF, [RGB.NET](https://github.com/DarthAffe/RGB.NET), HidSharp, NAudio. Alle Bausteine und ihre Lizenzen: [Lizenzen.txt](Lizenzen.txt) (in der App unter Einstellungen › Allgemein › „Verwendete Software“).
USB-Protokoll der GK61: [GK6X von pixeltris](https://github.com/pixeltris/GK6X) (MIT) für `1EA7:0907`, Beschreibung aus [gk61-macos von ikabeee](https://github.com/ikabeee/gk61-macos) für `32E3:00F7` (nur eigenes Licht, keine Live-Effekte).
ISY IGM 5000 (`258A:002E`): ebenfalls nur eigenes Licht, Ablauf aus dem Hersteller-Programm abgelesen, noch nicht an einer echten Maus getestet (siehe `IsyMouse.cs`).

Das Projekt hat noch keine Lizenz: Du darfst den Code lesen, aber nicht einfach weiterverwenden.

<sub>RGB Unifier ist ein privates Projekt und hat keine Verbindung zu den genannten Herstellern.</sub>
