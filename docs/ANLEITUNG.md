# SEVideo – Anleitung

## Schnellstart
1. Dateien aus dem Explorer-Bereich oder aus Windows auf die Timeline ziehen (oder Strg+I). Das Projekt übernimmt Größe und Bildrate des ersten Videos.
2. Cursor setzen, **S** drücken zum Trennen, Teile mit **Entf** löschen.
3. **Strg+R** rendert als MP4 oder MP3. Der Dialog zeigt zur durchschnittlichen Bitrate gleich die voraussichtliche Dateigröße.

## Bedienung
| Aktion | So geht's |
|---|---|
| Wiedergabe / Pause | Leertaste |
| Clip trennen | S |
| Mehrere Clips auswählen | ersten anklicken, letzten mit Umschalt+Klick; einzelne mit Strg+Klick, oder Rahmen aufziehen |
| Eingabefeld verlassen | Enter oder Esc, oder daneben klicken: danach gelten Leertaste und Kürzel wieder für die Timeline |
| Clips gruppieren, auch über mehrere Spuren | mit Strg+Klick oder Rahmen auswählen, dann G |
| Gruppe lösen; danach Ton vom Bild trennen | U |
| Einzelnen Clip einer Gruppe anfassen | Alt+Klick |
| Neue Spur beim Verschieben | Clip über die oberste Videospur bzw. unter die letzte Audiospur ziehen |
| Datei ansehen | Im Explorer oder in den Projektmedien einmal klicken: Vorschau mit Positionsbalken, Leertaste spielt ab, Esc führt zurück zum Projekt. Bei mehreren markierten Dateien ist die zuletzt angeklickte zu sehen. Doppelklick, Ziehen oder **Einfügen** legt die Datei auf die Timeline |
| Dateien löschen | Im Explorer markieren, dann Entf oder Rechtsklick. Auf Festplatten in den Papierkorb, auf Netzlaufwerken endgültig; vorher kommt immer eine Rückfrage |
| Letzter Ordner | Der Explorer beginnt dort, wo du zuletzt warst. Strg+S merkt den Ordner auch im Projekt, beim Öffnen steht er wieder da |
| Auto-Sound | Musik auf eine Tonspur legen, dann Knopf **Auto-Sound** oder Strg+L: gleicht alle Clips an, hebt Sprache an, lässt die Musik gleichmäßig durchlaufen (bei Sprache nur wenig leiser) und führt sie bis zum Filmende. Setzt Lautstärke, Lautstärkepunkte und die Regler der Tonspuren neu, Strg+Z nimmt alles zurück |
| Tasten | Wirken immer dort, wo zuletzt geklickt wurde: In der Dateiliste löscht Entf Dateien, auf der Timeline Clips, in den Projektmedien nimmt es Unbenutztes aus dem Projekt |
| Auto-Schnitt für bestimmte Dateien | Im Explorer mit Strg/Umschalt mehrere Videos markieren, dann **Auto-Schnitt**, Strg+K oder Rechtsklick |
| Automatisch schneiden | Strg+K oder Knopf **Auto-Schnitt**: Videos oder Ordner wählen, Länge angeben, Fokus im Filmstreifen setzen (Klick), verschieben (Ziehen) oder entfernen (Rechtsklick) |
| Titel / Untertitel | T / Umschalt+T, oder Knopf **Text** (dort auch Bauchbinde, Abspann, Farbfläche) |
| Untertiteldatei (SRT) | Datei → Untertitel importieren / exportieren, oder auf die Timeline ziehen |
| Bild oder Text verschieben, vergrößern, drehen | Clip auswählen, dann direkt im Vorschaubild ziehen |
| Kamerafahrt | „Clip & Effekte“ → Kamerafahrt; Anfang und Ende im Vorschaubild anpassen |
| Zeitlupe / Zeitraffer | rechte Clipkante mit Strg ziehen, oder „Clip & Effekte“ → Tempo |
| Standbild | Rechtsklick auf den Clip → Standbild am Cursor einfügen |
| Art des Übergangs | „Clip & Effekte“ → Übergang hinein (beim hinteren Clip) |
| Lautstärkepunkte | Doppelklick auf die blaue Linie; Rechtsklick auf den Punkt entfernt ihn |
| Marker / dorthin springen | M / Strg+Pfeiltasten |
| Duplizieren | D |
| Effekte übertragen | Strg+Umschalt+C, dann Strg+Umschalt+V |
| Vorschau als Vollbild | F11 |
| Ein-/Ausblenden | blauen Punkt oben an der Clipecke ziehen |
| Überblendung | Clips übereinanderschieben oder X |
| Lautstärke je Clip | blaue Linie im Tonclip ziehen |
| Haften / Lassen | Knöpfe unter der Timeline oder F8; Umschalt kehrt es kurz um |
| Nachrücken | spätere Clips wandern beim Verschieben, Trimmen, Löschen mit |
| Löschen und Lücke schließen | Umschalt+Entf |
| Zuschneiden, drehen, spiegeln | Symbol unten rechts im Clip. Die Vorschau im Hauptfenster zeigt jede Änderung sofort |
| Zoom oder Drehung im Clip (Keyframes) | Im Zuschneiden-Fenster **Keyframe setzen**, Cursor auf der Zeitleiste weiterziehen, Rahmen ändern: Die Bewegung dazwischen läuft von selbst. Rauten ziehen verschiebt sie, Rechtsklick entfernt sie |
| Schalter und Export-Ordner | Haften, Nachrücken, Gruppen, Schleife und der letzte Export-Ordner bleiben bis zum nächsten Start gemerkt |
| Chroma-Key | Knopf **Key** im Spurkopf (ganze Spur) oder „Clip & Effekte“ (einzelner Clip) |
| Bereich markieren | I und O, oder oben im Lineal ziehen |
| Zoom / Scrollen | Mausrad / Umschalt+Mausrad |
| Alle Kürzel | F1 |

Projektdateien (`.sevideo`) verweisen auf die Originaldateien und verändern sie nie.
Änderungen werden automatisch gesichert: etwa 2 Sekunden nach der letzten Änderung, bei pausenlosem Arbeiten spätestens alle 10 Sekunden. Nach einem Absturz bietet SEVideo diesen Stand beim nächsten Start an. Deine Projektdatei wird dabei nie von selbst überschrieben.

## Automatisch schneiden

Die Auswertung läuft vollständig auf diesem PC; es werden keine Daten verschickt. Bewertet werden Schärfe, Helligkeit, Wackeln, Bewegung, Szenenwechsel, Gesichter (YuNet) sowie Sprache, Lachen und Applaus (YAMNet). Momente vom selben Tag oder kurz nacheinander zählen als ein Ereignis, damit der Film abwechslungsreich bleibt. Für die Reihenfolge zählt zuerst das Datum im Dateinamen, dann das in der Datei. Das Ergebnis wird je Video zwischengespeichert, beim zweiten Mal geht es sofort. Mit Musik liegen die Schnitte auf dem Takt, und die Musik wird bei Sprache leiser. Leise und laute Clips werden aneinander angeglichen (abschaltbar), ohne zu übersteuern.

Die Modelle liegen im Ordner `modelle` neben der EXE: YuNet (MIT) und YAMNet (Apache 2.0), Lizenztexte daneben. Ausgeführt werden sie mit ONNX Runtime (MIT).
