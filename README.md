# SEVideo

Einfacher Videoeditor für Windows, im Aufbau an VEGAS angelehnt.

### [⬇ SEVideo herunterladen](https://github.com/stele99/SE-VideoEdit/releases/latest/download/SEVideo-Setup.exe)

Für Windows 10 und 11 (64 Bit). Herunterladen, starten, fertig – ohne Administratorrechte. Alle Versionen stehen unter [Releases](https://github.com/stele99/SE-VideoEdit/releases).

> Das Programm ist nicht digital signiert. Meldet sich Windows mit „Der Computer wurde durch Windows geschützt“, auf **Weitere Informationen** und dann **Trotzdem ausführen** klicken.

![SEVideo](docs/sevideo.png)

## Was es kann
- **Schneiden** auf mehreren Video- und Tonspuren: trennen, trimmen, gruppieren, überblenden, Zeitlupe
- **Bild:** Zuschneiden und Drehen mit Keyframes, Farbe, Effekte, Kamerafahrt, Chroma-Key
- **Text:** Titel, Untertitel (SRT), Bauchbinde, Abspann
- **Auto-Schnitt:** macht aus vielen Aufnahmen einen Film; Highlights lassen sich verschieben und selbst setzen
- **Auto-Sound:** gleicht die Lautstärke an und senkt die Musik ab, wenn gesprochen wird
- **Rendern** als MP4 oder MP3, mit Anzeige der voraussichtlichen Dateigröße

Die Auswertung für Auto-Schnitt und Auto-Sound läuft vollständig auf dem eigenen PC. Die Originaldateien werden beim Schneiden nie verändert.

Bedienung und Tastenkürzel: **[Anleitung](docs/ANLEITUNG.md)** oder F1 im Programm.

## Selbst bauen
Benötigt das .NET 10 SDK.
```
dotnet run --project src/SEVideo
dotnet test tests/SEVideo.Tests
```

## Lizenz
[GPL-3.0](LICENSE). Verwendete Software: [THIRD-PARTY.md](THIRD-PARTY.md).
