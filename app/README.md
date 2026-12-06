# AirQ Live

Version 1.3.2 (28.10.2026): lesbarere dunkle Oberfläche, ruhigere Glasflächen, grössere Kartenbeschriftungen und auswählbarer Text in der KI-Tagesdeutung. Quelle/Status bleiben sichtbar; langes Chatlayout ist gegen Überlappung abgesichert.

Seit 28.10.2026, Version 1.3.1: gemeinsame Messwertzuordnung, wiederverwendete Schweizer Zeitzone und vereinfachte KI-Hilfslogik. Bedienung und Auswertungsverfahren bleiben erhalten. Prüfdetails stehen im TEST-REPORT.md.

AirQ Live ist eine native Windows-Desktop-App für das **M5Stack Air Quality Kit v1.1**. Sie liest die USB-/Serial-Ausgabe, zeigt Live-Messwerte und Verläufe an und kann die Daten als CSV protokollieren. Die zugehörige Firmware `0.3.2-desktop-pm` erweitert die serielle SEN55-Zeile um alle vier Partikelgrößen.

## Aktuell: Version 1.3.0 vom 27.10.2026

**Raum-KI und KI-Tagesdeutung verwenden Qwen3.5-4B lokal auf dem Laptop.** Unter **Praxisprojekt** stehen zur gewählten Messreihe und zum gewählten Tag sowohl die zahlenbasierte Auswertung als auch die Karte **KI-Tagesdeutung**. **Lokal auswerten** startet eine Erklärung des gemessenen Verlaufs mit tatsächlichen Schweizer Uhrzeiten, Messhinweisen, möglichen Alltagsszenarien und Alternativen. Modell, Messgrundlage und Erstellungszeitpunkt stehen am Ergebnis. Die Raum-KI bleibt für Fragen und Rückfragen verfügbar.

Eine neue Sprachmodell-Deutung entsteht nur auf Wunsch. Beim Laden eines Tages prüft die App, ob eine gespeicherte Deutung genau zur aktuellen Messgrundlage passt. Neue Messungen ändern den angegebenen Stand eines sichtbaren Textes nicht; **Aktualisieren** erstellt bei geänderter Grundlage eine neue Deutung. Automatische Tagesberichte und Messungen starten keine Sprachmodell-Berechnung. Der lokale Cache unter `<Datenordner>\Praxisprojekt\ki-auswertungen` trennt Datenordner, Messreihe, Tag, Messgrundlage, Modell und Hinweisversion. Pro Tageszuordnung wird ein fertiger Text ersetzt; abgebrochene oder unvollständige Antworten werden nicht als fertiges Ergebnis gespeichert.

Die zwei lernenden Verfahren zur Auffälligkeitserkennung, ihre Tagesmodelle und die feste Vergleichsregel bleiben unverändert. Für die Tagesdeutung wählt die App bis zu drei feste Zeitabschnitte aus gültigen, abgeschlossenen Messminuten; das vortrainierte Sprachmodell formuliert dazu nur mögliche Erklärungen und Alternativen. Uhrzeiten und Messwerte setzt die App aus diesen Belegen ein. Antworten mit neuen Zahlen oder nicht zuordenbaren Abschnitten werden verworfen. Das Sprachmodell wird mit den Messdaten nicht nachtrainiert. Messrichtung, Lücken und Sensorgrenzen werden im Kontext ausdrücklich benannt. Mögliche Ursachen sind keine bestätigten Ereignisse. Wichtige Aussagen lassen sich an den Messkurven prüfen.

Die Berechnung verwendet ausschliesslich die eigene lokale Laufzeit auf `127.0.0.1`. Fragen und Messwerte werden nicht an einen Online-KI-Dienst übertragen. Beim ersten Auftrag wird das Modell geladen; nach fünf Minuten ohne Anfrage wird es entladen. **Modell entladen** ist in der Raum-KI auch manuell verfügbar. Die Modellberechnung nutzt denselben Dienst für Chat und Tagesdeutung.

Modell und Laufzeit liegen unter `%LOCALAPPDATA%\AirQLive\KI`. Die Einrichtung erfolgt mit `KI-EINRICHTEN.cmd` aus dem Laptop-Paket; dafür wird einmalig Internet benötigt. Auf dem eingerichteten Laptop läuft die Auswertung offline.

| Komponente | Festgelegter Stand |
| --- | --- |
| Modell | [Qwen/Qwen3.5-4B](https://huggingface.co/Qwen/Qwen3.5-4B), Apache License 2.0 |
| GGUF | [Unsloth Qwen3.5-4B-GGUF](https://huggingface.co/unsloth/Qwen3.5-4B-GGUF/tree/e87f176479d0855a907a41277aca2f8ee7a09523), `Qwen3.5-4B-Q4_K_M.gguf` |
| Fixierte GGUF-Revision | `e87f176479d0855a907a41277aca2f8ee7a09523` |
| Modelldatei | 2.740.937.888 Bytes, etwa 2,74 GB Download |
| Modell-SHA-256 | `00fe7986ff5f6b463e62455821146049db6f9313603938a70800d1fb69ef11a4` |
| Laufzeit | [llama.cpp b11371](https://github.com/ggml-org/llama.cpp/releases/tag/b11371), Windows x64 CPU, MIT-Lizenz |

Das Einrichtungsskript prüft die SHA-256-Prüfsummen der Downloads. Die folgenden datierten Abschnitte beschreiben auch frühere Versionen.

## Unterstützte Live-Daten der aktuell installierten Firmware

Die Ausgabe auf **COM3 mit 115200 Baud** wurde am 22.09.2026 direkt geprüft. Folgende Werte werden erkannt:

- SCD40: CO₂, Temperatur, Luftfeuchtigkeit
- SEN55: PM1.0, PM2.5, PM4.0, PM10, VOC-Index und NOx-Index
- Alle vier Partikelwerte wurden nach dem Flashen direkt auf COM3 und anschließend in der Desktop-App geprüft.

Erkannte Formate:

- ESP32-Logzeilen mit `Key=Value`
- allgemeine strukturierte Textzeilen
- JSON, auch mit verschachtelten `scd40`- und `sen55`-Objekten
- CSV mit Kopfzeile

`nan`, `null`, ungültige und fehlende Werte werden als nicht vorhanden behandelt und nie als `0` ersetzt.

## Funktionen

- **Liquid Glass seit Version 1.2.1:** eigene Glasflächen mit Hintergrundunschärfe, Randlicht und Lichtbrechung über einem blau-violetten App-Hintergrund. Nur die Flächen werden verarbeitet; Text, Bedienelemente und Diagramme bleiben ausserhalb des Shaders. WPF PS 2.0 auf grafikbeschleunigten Systemen, einfachere Unschärfe bei Tier 0. Die Fensterknöpfe stehen rechts in der Reihenfolge Minimieren, Vergrössern/Wiederherstellen, Schliessen – auch in der Kompaktansicht. Es werden keine Desktop-Pixel aufgenommen und keine zusätzlichen Laufzeitpakete benötigt.

- **macOS-Redesign seit 27.10.2026 (Version 1.2):** dunkle neutrale Flächen, blaue Hauptaktionen, gruppierte Navigation mit farbigen Symbolen und Fensterampeln. Grössere Messkarten, segmentierte Zeitraumwahl, ruhigere Tagesauswertung, native Chatoberfläche und gruppierte Einstellungen. Ausgewählte WPF-Ressourcen stammen aus [MacWpfTheme](https://github.com/xiaofeiyuciwei/MacWpfTheme), Commit `c8472d5c083a8b472aab33a7a863a8f5a2b06c59`; MIT-Lizenz und Herkunftshinweis werden unter `App/ThirdParty` mitgeliefert. Die App bleibt bei .NET 8 und benötigt kein zusätzliches Grafikpaket. Die Kompaktansicht funktioniert nun auch aus einem maximierten Fenster und stellt dessen Zustand beim Zurückwechseln wieder her.

- **Neue Oberfläche seit 09.10.2026:** dunkle Flächen, klare Kontraste, mintfarbene Bedienelemente und kompakte Messkarten. Die Tagesauswertung ist in **Zeitstrahl**, **Messkurven** und **Daten & Methode** gegliedert. In der Raum-KI scrollt der Chatverlauf in einem festen Bereich; das Eingabefeld bleibt sichtbar. Die Einstellungen haben eine kompakte, feste Fussleiste zum Speichern. Auch Diagramme, Tabellen, Kalender und Kompaktansicht passen zum dunklen Design.

- Getrennte Klimaangaben: **SEN55-Klima** und **SCD40-intern**, jeweils als eigene Karten, Statistiken, CSV-Spalten und Diagrammkurven. Beide Sensoren sitzen im Gerät; die Temperaturen sind noch nicht gegen eine Referenz abgeglichen.
- **Verläufe:** aufklappbare Live-Wertetabelle mit allen elf Messwerten
- **Heute · ab 00:00:** zeigt den aktuellen Schweizer Kalendertag seit Mitternacht bis jetzt. Gespeicherte Rohmessungen aus Tages- und Session-Dateien werden auch nach einem App-Neustart geladen und mit neuen Live-Messungen zusammengeführt. Die Tagesauswahl bleibt gespeichert, wechselt um Mitternacht automatisch zum neuen Tag und zeigt Messlücken offen. Dieselbe Auswahl gibt es auf der Übersicht. Die bisherigen Minutenansichten zeigen weiter die aktuelle App-Sitzung; ein Wechsel des Zeitraums setzt eine pausierte Anzeige fort.
- **Gemeinsames Live-Diagramm:** wahlweise eine Messreihe oder alle Kurven gleichzeitig; in der Gesamtansicht wird jede Reihe relativ skaliert, damit auch kleine Werte neben CO₂ sichtbar bleiben
- Farbige Legende und Maus-Hinweis mit Uhrzeit und echten Werten aller Kurven
- Einzelne Kurven können über die Legende oder die Wertetabelle ein- und ausgeblendet werden; ein großzügiger Trefferbereich folgt auch zwischen den 10-Sekunden-Messpunkten dem gezeichneten Liniensegment. Die erkannte Kurve erhält eine farbige Leuchtkontur und bleibt an Kreuzungen stabil ausgewählt.

- Dashboard mit CO₂, PM2.5, VOC, NOx, Temperatur und Luftfeuchtigkeit
- Partikeldetail für PM1.0, PM2.5, PM4.0 und PM10
- native Live-Diagramme mit 1, 5, 15, 30 und 60 Minuten, Pause, Reset und Hoverwerten
- Session-Statistik mit aktuell, Minimum, Durchschnitt und Maximum
- rollender 30-Minuten-Mittelwert aus den Rohmessungen
- COM-Port-Suche, konfigurierbare Baudrate und automatische Wiederverbindung
- Sensorstatus, Stale-Data-Erkennung und Warming-up-Zustand
- Getrennter Datenstatus für SCD40 und SEN55; bei Ausfall nur eines Sensors zeigt die Kopfzeile `TEILDATEN` statt `OK`
- Der Kopfbereich erklärt in einem Satz, ob beide Sensoren aktuelle Werte liefern, ob gespeichert wird und ob noch eine Aufwärmphase läuft.
- Automatischer Neuaufbau einer offenen, aber seit 60 Sekunden stummen USB-Verbindung bei aktivierter Wiederverbindung
- Ein zeitweise fehlender COM-Port bleibt als Auswahl gespeichert, damit die automatische Verbindung ihn nach dem Wiedererscheinen erneut findet.
- Beim Trennen oder Neuverbinden verschwinden alte Live-Werte aus den Messkarten; die gespeicherte Historie bleibt erhalten.
- CSV-Logging täglich oder pro Session
- Live-Diagramme zeigen längere Messlücken offen und berechnen dort keine Hoverwerte.
- Die Praxisprojekt-Seite zeigt auswertbare Minuten, Messlücken, Aufwärmphase und den letzten gültigen Messpunkt des gewählten Tages.
- **Tagesauswertung direkt im Programm:** Unter Praxisprojekt stehen Tagesüberblick, alle erkannten Zeiträume mit möglichen Erklärungen, zusätzliche langsame Entwicklungen und sechs getrennte Tageskurven. Die Auswahl eines Zeitraums markiert ihn in den Kurven. Kennzahlen und eine aufklappbare Minutenwertetabelle ergänzen die Ansicht; HTML bleibt eine optionale Kopie zum Weitergeben.
- Diagnoseansicht mit den letzten 200 Serial-Zeilen
- System-Tray, Windows-Autostart, Always-on-top und kompakter Desktop-Modus
- Ein manueller Start öffnet das Fenster sichtbar. Nur der Windows-Autostart kann es auf Wunsch im Tray starten.
- klar gekennzeichneter, optionaler Demo-Modus
- begrenzter Verlaufsspeicher für stabilen Langzeitbetrieb
- Zweiter App-Start zeigt das bestehende Fenster; ein zweiter Prozess öffnet weder COM-Port noch Messdatei.
- Bestätigte Speicherung: Zeitpunkt, Anzahl geschriebener Messpunkte und tatsächlicher Dateipfad sind sichtbar.
- Sichere CSV-Fortsetzung: unpassende Kopfzeilen oder unvollständige letzte Zeilen werden nicht überschrieben; die Aufzeichnung setzt in einer passenden zusätzlichen Tagesdatei fort.
- Jede Session erhält eine eigene Datei, auch bei mehreren Starts innerhalb derselben Sekunde.
- Tagesnavigation mit automatischem Laden, Fortschrittsanzeige und Schutz gegen verspätete Ergebnisse eines vorherigen Datums oder Datenordners.
- Ordnerauswahl, Speicherbestätigung für Einstellungen, kopierbare Diagnose und dauerhaftes lokales Fehlerprotokoll.
- Kontinuierlich eintreffende Sensorzeilen werden im gewählten Intervall zusammengefasst; sie können die nächste Aktualisierung nicht unbegrenzt aufschieben.

## Datenspeicherung

Standardordner:

`Dokumente\AirQ\Data\`

Tägliche Datei:

`airq_YYYY-MM-DD.csv`

Falls eine vorhandene Tagesdatei ein anderes Format hat oder mit einer abgebrochenen Zeile endet, bleibt sie erhalten. Die Aufzeichnung verwendet dann `airq_YYYY-MM-DD_dual-temperature.csv` beziehungsweise eine nummerierte Fortsetzung. Die Auswertung liest auch diese Tagesdateien ein. Unter **Diagnose → Speicherkontrolle** steht der tatsächlich verwendete Pfad.

Spalten:

`received_timestamp, device_timestamp, sequence, co2, pm1, pm2_5, pm4, pm10, voc, nox, temperature_internal, humidity_internal, temperature_outside, humidity_outside, sensor_status, connection_status`

Einstellungen liegen unter:

`%LOCALAPPDATA%\AirQLive\settings.json`

Fehlerprotokoll: `%LOCALAPPDATA%\AirQLive\Logs\errors.log`, mit drei begrenzten Archivdateien. Unter **Diagnose** lässt sich das Protokoll öffnen oder eine Zusammenfassung in die Zwischenablage kopieren. Während der Aufzeichnung bleiben Ordner und Dateimodus gesperrt; dafür kurz **Speichern: AKTIV** anhalten. Anschluss und Baudrate lassen sich bei getrennter Verbindung ändern.

## Projektaufbau

- `AirQLive.Core`: Datenmodell, Parser, Ringpuffer, Statistik und CSV-Logger
- `AirQLive`: WPF-Oberfläche, Serial-Service, Wiederverbindung, Tray und Einstellungen
- `AirQLive.SelfTest`: ausführbare Funktionsprüfungen ohne Test-Framework-Abhängigkeit

## Entwickeln und prüfen

Benötigt wird .NET 8 SDK. In PowerShell:

```powershell
.\build-release.ps1
```

Der Skriptlauf baut die Lösung, führt die automatischen Tests aus und veröffentlicht eine selbstständig lauffähige Windows-x64-App.

## Hinweise

Die Seite **Praxisprojekt** verwendet seit dem 25.09.2026 zwei lokale Lernverfahren: einen Isolation Forest für kurze und langsame Veränderungen und ein gelerntes Nachbarschaftsmodell für typische Raumzustände. Zu einem Hinweis stehen mögliche Szenarien, der konkrete Messbefund und ein Vergleich mit früheren Lernmustern. Auch länger anhaltende ungewöhnliche Werte können dadurch auffallen. Die Modelle lernen täglich aus früheren Tagen derselben Messreihe weiter. Die feste Änderungsregel bleibt ein unabhängiger Vergleich. Details zum Projekt und zur Trennung von Lernen und Bewertung stehen in [PRAXISPROJEKT.md](PRAXISPROJEKT.md).

Die neue Modellversion wird sofort für die aktuelle Auswertung verwendet. Bisherige Tagesmodelle bleiben erhalten; frühere HTML-, CSV- und JSON-Berichte werden vor der Neuauswertung archiviert und im neuen Bericht verlinkt. Messdaten bleiben lokal und werden durch die Analyse nicht verändert.

Beim Öffnen der USB-Serial-Verbindung kann der ESP32-S3 einmal neu starten. AirQ Live bleibt verbunden, ignoriert die Bootmeldungen und wartet auf die ersten Sensordaten. Das ist in der Oberfläche als `WARMING UP` sichtbar.

Die Statuschips an den Messkarten bleiben bewusst neutral (`Live` oder `Kein Messwert`). Es werden keine nicht belegten Gesundheitsgrenzwerte erfunden.

Für einen kontrollierten Start ohne automatische Geräteverbindung kann die App mit `AirQLive.exe --no-connect` aufgerufen werden. Die Schaltfläche **VERBINDEN** bleibt dabei verfügbar.

## Oberfläche

### Icons und einfachere Oberfläche vom 29.09.2026

- Eigenes AirQ-Symbol für Programmdatei, Fenster und Windows-Infobereich; skalierbare Vektoricons für Navigation, Sensoren und Aktionen.
- Die Übersicht trennt Luftqualität und Klima. Kurze Kartentitel zeigen die Sensorquelle separat; auf schmalen Fenstern stehen die Werte in zwei Spalten.
- Klarere Statusleiste und beschriftete Schaltflächen, besser lesbare Scrollleisten und Datumswahl.
- Lange Erklärungen im Praxisprojekt sind aufklappbar; Ergebnisse und mögliche Szenarien bleiben direkt sichtbar.
- Messdatenerfassung, gespeicherte Messreihen und Lernverfahren bleiben unverändert.

### Verbesserungen vom 24.09.2026

- Messkarten füllen die verfügbare Breite und wechseln auf schmalen Fenstern zu zwei Spalten.
- Höherer Kontrast und etwas größere Standardtexte verbessern die Lesbarkeit.
- Der aktuelle Navigationspunkt bleibt sichtbar markiert; Schaltflächen zeigen Tastaturfokus.
- Im Praxisprojekt stehen Tagesergebnis und aktuelle KI-Hinweise vor den selten benötigten Standortdetails.
- Das Verlaufsdiagramm ist auch bei 930 × 710 Pixeln direkt sichtbar; die Messwertliste kann aufgeklappt werden.
- Einstellungen und Verlaufssteuerung ordnen sich auf schmalen Fenstern ohne überlappende Bedienelemente an.
