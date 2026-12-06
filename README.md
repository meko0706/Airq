# AirQ Live – Raumluft messen und mit KI auswerten

AirQ ist das Praxisprojekt meiner Vertiefungsarbeit 2026/27 (Thema «KI in der Arbeitswelt und Industrie – Unterstützung oder Ersatz für Fachkräfte?», Podcastserie «Mensch + Maschine: Wer arbeitet morgen?»).

Ein M5Stack Air Quality Kit misst in meinem Zimmer CO₂, Feinstaub, VOC, NOx, Temperatur und Luftfeuchte. Eine eigene Windows-App zeigt die Werte live an, speichert sie als CSV und wertet die Tage aus: mit einer festen Regel, mit zwei lernenden Verfahren und optional mit einem lokalen Sprachmodell. So lässt sich im Kleinen zeigen, was Zustandsüberwachung mit KI kann und wo man die Ergebnisse selbst prüfen muss.

## Inhalt des Repositorys

| Ordner | Inhalt |
| --- | --- |
| [`app/`](app/) | Windows-App **AirQ Live** (C#, WPF, .NET 8), Version 1.3.2 vom 28.10.2026, mit automatischen Selbsttests |
| [`firmware/`](firmware/) | Angepasste Gerätefirmware 0.3.4-sen55-diag für das M5Stack Air Quality Kit (ESP32-S3, PlatformIO) |

Messdaten aus meinem Zimmer sind bewusst **nicht** enthalten. Ein Beispiel der seriellen Ausgabe liegt in [`app/docs/captured-serial-sample.txt`](app/docs/captured-serial-sample.txt).

## Bilder

| Windows-App: Übersicht (Entwicklungsstand 22.09.2026) | Raum-KI mit lokalem Sprachmodell (Version 1.1, 03.10.2026) |
| --- | --- |
| ![AirQ Live: Live-Werte, Verlauf und alle vier Partikelgrössen](docs/bilder/app-dashboard-2026-09-22.png) | ![AirQ Live: Raum-KI-Seite mit Beispielfragen](docs/bilder/app-raum-ki-2026-10-03.png) |

![Entwurf der Gerätemenüs für das E-Ink-Display](docs/bilder/firmware-menues-entwurf.png)

*Entwurf der Gerätemenüs für das E-Ink-Display (16.09.2026, Beispielwerte).* Die Bilder zeigen frühere Stände; die aktuelle Version 1.3.2 hat eine überarbeitete Oberfläche. Im Raum-KI-Bild habe ich Raumangabe und Messumfang unkenntlich gemacht.

## So arbeiten die Teile zusammen

```
SCD40 + SEN55 ──► Firmware (alle 10 s) ──USB-Serial 115200──► AirQ Live ──► CSV pro Tag
                                                                   │
                       ┌───────────────────────────────────────────┤
                       ▼                    ▼                      ▼
                 feste Regel     Isolation Forest +        Qwen3.5-4B lokal
              (Vergleichswert)   Nachbarschaftsmodell      (nur Formulierung,
                                 (lernen aus Vortagen)      optional)
```

Ich unterscheide dabei vier Dinge, die oft alle «KI» genannt werden:

1. **Datensammlung:** Sensoren und Software messen und speichern. Das allein ist noch keine KI.
2. **Feste Regel:** eine einfache, nachvollziehbare Änderungsregel als Vergleich.
3. **Numerische KI:** ein Isolation Forest und ein gelerntes Nachbarschaftsmodell erkennen ungewöhnliche Messmuster. Sie lernen täglich aus früheren Tagen derselben Messreihe.
4. **Sprachmodell:** Qwen3.5-4B formuliert auf Wunsch eine Tagesdeutung mit möglichen Erklärungen. Uhrzeiten und Messwerte setzt die App aus festen Belegen ein; Antworten mit erfundenen Zahlen werden verworfen. Das Modell wird nicht mit meinen Daten nachtrainiert und läuft komplett offline auf `127.0.0.1`.

Details: [`app/PRAXISPROJEKT.md`](app/PRAXISPROJEKT.md) und [`app/README.md`](app/README.md).

## Fertige Dateien zum Ausprobieren

Unter [Releases](https://github.com/meko0706/Airq/releases) liegen fertige Dateien, damit man nichts selbst bauen muss:

- **`AirQ-Live-1.3.2-Windows-x64.zip`**: eigenständige Windows-App, .NET muss nicht installiert sein. Entpacken und `START-AIRQ-LIVE.cmd` starten; ohne Gerät `App\AirQLive.exe --no-connect`. Die exe ist nicht signiert, Windows SmartScreen kann deshalb warnen.
- **`AirQ-Firmware-0.3.4-sen55-diag.zip`**: fertig gebaute Firmware mit Flash-Adressen, falls das Gerät noch die Originalfirmware hat.

Beide Pakete enthalten eine `SHA256.txt` mit Prüfsummen und die Lizenzhinweise.

## Nachbauen

**Hardware:** M5Stack Air Quality Kit v1.1 (ESP32-S3, Sensirion SCD40 und SEN55), USB-Datenkabel, Windows-PC (x64, für das Sprachmodell 16 GB RAM empfohlen).

**Firmware** (nur nötig, wenn das Gerät noch die Originalfirmware hat): Visual Studio Code mit PlatformIO installieren, dann im Ordner `firmware`:

```powershell
pio run -e airq
pio run -e airq -t upload --upload-port COM3   # Anschluss anpassen
```

Vorher AirQ Live und jeden seriellen Monitor schliessen. Weitere Hinweise: [`firmware/FIRMWARE-NOTES.md`](firmware/FIRMWARE-NOTES.md).

**App:** .NET 8 SDK installieren, dann im Ordner `app`:

```powershell
.\build-release.ps1
```

Das Skript baut die Lösung, führt die Selbsttests aus und erstellt eine eigenständige `AirQLive.exe` im Ordner `app\Release`. Ohne Gerät lässt sich die App mit `AirQLive.exe --no-connect` oder im Demo-Modus öffnen.

**Lokales Sprachmodell (optional):** `app\KI-EINRICHTEN.cmd` lädt einmalig Qwen3.5-4B (etwa 2,74 GB) und llama.cpp herunter und prüft beide Dateien per SHA-256. Messung und Auswertung funktionieren auch ohne.

## Was das Projekt zeigt – und was nicht

- Es zeigt Sensorik, Datenerfassung und den Vergleich von Regel und lernenden Verfahren im kleinen Massstab.
- Für die Vertiefungsarbeit habe ich drei Messfenster vom 10.10.2026 (75 gepaarte Minuten) rückblickend verglichen. Die tatsächlichen Ursachen der Ausschläge sind unbekannt. Daraus folgt **keine** Trefferquote.
- Eine Tagesdeutung des Sprachmodells ist eine Vermutung, kein Beweis. Wichtige Aussagen müssen an den Messkurven geprüft werden.
- Die Temperaturen sind nicht gegen eine Referenz kalibriert. Die App bewertet keine Gesundheitsgrenzwerte.

## Entstehung und KI-Unterstützung

Ich habe AirQ Live von September bis Oktober 2026 entwickelt, ohne vorherige Programmiererfahrung in C#. Der Code entstand mit Unterstützung von KI-Codierassistenten. Ziele, Anforderungen, die Tests mit dem echten Gerät und die Entscheidungen, was übernommen wird, lagen bei mir. Die automatischen Prüfungen und ihre Ergebnisse stehen in [`app/TEST-REPORT.md`](app/TEST-REPORT.md).

## Fremdbestandteile und Lizenzen

| Bestandteil | Herkunft | Lizenz |
| --- | --- | --- |
| Firmware | Angepasst aus [M5Stack AirQUserDemo](https://github.com/m5stack/AirQUserDemo), Commit `a2abd67` | MIT, siehe [`firmware/LICENSE`](firmware/LICENSE) |
| Oberflächenressourcen | [MacWpfTheme](https://github.com/xiaofeiyuciwei/MacWpfTheme), Commit `c8472d5` | MIT, siehe `app/AirQLive/ThirdParty` |
| Sprachmodell (nicht enthalten, wird heruntergeladen) | [Qwen/Qwen3.5-4B](https://huggingface.co/Qwen/Qwen3.5-4B), GGUF von Unsloth | Apache 2.0 |
| Laufzeit (nicht enthalten, wird heruntergeladen) | [llama.cpp b11371](https://github.com/ggml-org/llama.cpp/releases/tag/b11371) | MIT |

Mein eigener Code steht unter der MIT-Lizenz, siehe [`LICENSE`](LICENSE). Für die Firmware gilt zusätzlich die MIT-Lizenz von M5Stack.
