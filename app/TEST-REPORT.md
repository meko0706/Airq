# AirQ Live – Testbericht

## UI-Lesbarkeit und Chatlayout – 28.10.2026

- App 1.3.2.0: ruhigere dunkle Blau-/Grauflächen, hellere Sekundärtexte und getrennte Farben für Akzenttext und primäre Knöpfe. Statischer Kontrast: Hauptknopf weiss auf Blau 5,24:1; Haupttext 13,87:1; Sekundärtext 8,42:1; Akzenttext 7,06:1. Dies ist eine Prüfung der genannten Farbpaare, keine pauschale Konformitätsbehauptung über alle Glaszustände.
- Glaseffekt über die vorhandenen Ressourcen beibehalten und zurückgenommen. Grössere Navigationsbeschriftungen und rechts verbleibende Fensterknöpfe mit sichtbaren Symbolen sowie 28×32 grossen Trefferflächen. Dashboard-Karten: Titel 14, Quelle/Status 12, Zahl bis 44 px; kompakte 164-px-Höhe, bestehende Messwertzuordnungen und Zustände erhalten. Hauptaktion „Auswertung öffnen“, präzisere Bezeichnung „Messverlauf“.
- Tagesauswertung trennt „Messwerte aktualisieren“ von der lokalen KI-Deutung. Messgrundlage vor dem Ergebnis, Status sichtbar, Modell/Erstellungszeit in Details. Tagesdeutung als schreibgeschütztes, vollständig markier- und kopierbares Textfeld mit expliziter OneWay-Bindung. Raum-KI zeigt Quelle und Fehler vollständig umgebrochen; Abbrechen nur während laufender Anfrage.
- Layoutprüfung entdeckte 95,2 px Überlappung zwischen Gespräch und Eingabebereich bei 684×470 mit langen Hinweisen. Reine Autoheight-Variante verworfen, weil sie bei langem Gespräch das innere Scrollen verlor und den Eingabebereich unter den Bildschirm schob. Kleine LayoutUpdated-Berechnung im bestehenden View-Code übernimmt die benötigten Zeilenhöhen, belässt dem Gespräch seine Mindesthöhe und hält den Eingabebereich bei normaler Bildschirmhöhe sichtbar.
- 91 Prüfungen gegen das tatsächlich gebaute BAML bestanden: normale/lange Texte, vier lange Antworten mit vier Fragen, wachsende und schrumpfende Quelle/Status, Busy/Abbrechen, mehrzeilige Frage, stabiler Layoutzustand nach weiteren Durchläufen, kleine und grosse Breite, Karten ohne Überlappung sowie vollständige selektierbare Tagesdeutung. 15 zusätzliche Ansichtsprüfungen und Fenstergeometrieprüfung bestanden. Bindungsaudit: 16 XAML-Dateien, 358 Attribute, 321 Zielmetadaten, 33 Ziele mit Schreibmodus/TwoWay-Standard; keine Fehler oder ungeklärten Bindungen. 311 Kernprüfungen bestanden; Release/Publish ohne Warnungen oder Fehler.
- Die PNGs unter work/ui-20261028-renders sind ausdrücklich mit „BEISPIEL / TESTDATEN“ gekennzeichnet und belegen keine Raumereignisse. Fehlernachweis ui-layout-proof-overlap-red.log; finaler Gegencheck ui-layout-proof-final.log. C#-Änderung auf den Assistant-Layout-Handler beschränkt; numerischer Core, ViewModels, Einstellungen und lokale Modellaufrufe unverändert.
- Installierte EXE entspricht Publish, SHA-256 6F3953DD4010BF44E778E5790C8447E832F07B238F2313BDAF42F63FC7CFBD11. Vorige 1.3.1-EXE und 115 Quelldateien unter work/before-ui-20261028 gesichert. Heutige Rohdatei bei Installation per SHA-256 unverändert. Fehlerprotokoll bei 6.950 Bytes unverändert. Aktivierung des nativen Fensters durch das Desktop-Werkzeug schlug fehl; die folgende Aufnahme zeigte den Desktop statt einer verwendbaren Appansicht. Deshalb keinen vollständigen nativen Bedienungs-/GPU-Glas-Test und keinen Hardwaretest behauptet. Die Oberfläche wurde mit realen WPF-Ansichten ausserhalb des produktiven Starts gerendert und visuell geprüft.


## Ponytail-Codeüberarbeitung – 28.10.2026

- Version 1.3.1.0: Messwertkarten verwenden die bereits vorhandene Metrikliste für Einheiten, Farben und Dezimalstellen. Haupt- und PM-Karten beziehen ihre Werte über die zugehörige Metrik; die doppelte, positionsabhängige Zuordnung entfällt. Statistiknamen, Kartenreihenfolge, Beschriftungen und die getrennte Verfallsbehandlung von SEN55 und SCD40 bleiben erhalten.
- Sechs identische Schweizer Zeitzonenauflösungen verwenden jetzt die vorhandene DailyChartHistory.SwissTimeZone. Die besondere Kennzeichnung doppelter Stunden bei der Zeitumstellung bleibt separat. Wiederholte Fensterwahl und Vergleichstexte in ResearchExplanation werden lokal gemeinsam berechnet. Fehlerbereinigung beim KI-Start zusammengeführt; redundantes ID-Set entfernt, exakte Anzahl und geordnete ID-Prüfung bleiben bestehen.
- Insgesamt 57 Produktionszeilen weniger in elf C#-Dateien; keine neuen Produktklassen, Abhängigkeiten oder Funktionen. Keine Änderung an numerischen ML-Entscheidungen, Kalibrierung, Prompts, Cache-Version, Exportformaten oder Rohdaten.
- Ausgangs- und Schlusslauf: jeweils 311 Kernprüfungen bestanden. Zusätzlich 63 Karten-/Metadaten-/Frischeprüfungen vor und nach der Änderung sowie 42 gezielte Core-Prüfungen bestanden. 24 vollständige Erklärungs-/Insight-/Ereignis-Snapshots sind bytegleich; SHA-256 5BBAB045DF8B117CB45106FCC4FDAF4CD92D1A865A803CEE04E72862698816F5. Ein erster manueller Harness-Aufruf ohne seinen erforderlichen Ausgabepfad schlug fehl; mit dem dokumentierten Argument bestanden alle Prüfungen. Kein Produktfehler daraus abgeleitet.
- Release und eigenständiger Windows-x64-Publish erfolgreich, Produkt-Build ohne Warnungen/Fehler. 15 echte Offscreen-Ansichtsprüfungen und Bindungsaudit bestanden: 16 XAML-Dateien, 359 Bindungsattribute, 322 Zielmetadaten, 32 Ziele mit Schreibmodus/TwoWay-Standard; keine Fehler oder ungeklärten Bindungen. Unabhängige Quellprüfung ohne offenen Blocker.
- Echte lokale Qwen3.5-4B-Laufzeit nach Überarbeitung gestartet: kurze Antwort „Bereit“ nach 29,6 Sekunden; eigener Modellprozess anschließend entladen. Dies ist ein Start-/Antworttest, kein neuer vollständiger Tagesinterpretations- oder Genauigkeitsnachweis.
- Graphify explain/query auf der getrennten historischen AirQ-Codekarte vom 21.10. verwendet: SensorCardViewModel mit 14 Verbindungen und MainViewModel als Aufrufer geprüft; Befund mit aktueller Quellcodesuche abgeglichen. Historischen Codegraphen nicht als neu berechnet ausgegeben. Dokumentgraph und Codegraph bleiben getrennt.
- Installierte EXE im bisherigen Desktop-Paket entspricht Publish, SHA-256 F3A2A7EC3A28B0313CA439A182C281CC00832BFDAA67828DE1A530954D1E1645. Vorzustand mit 115 Quelldateien und installierter 1.3.0-EXE unter work/before-ponytail-20261028 gesichert. Heutige CSV bei Installation per Prüfsumme unverändert (0662A9BEA521D9C0EE40D1B263E83C81935F8AE38AB3095DD7C1EBFEF4F5742C). Kein echter USB-/Sensortest und keine zusätzliche native Oberflächenbedienung durchgeführt; Kartenverhalten und Ansichten sind automatisiert geprüft.


## Qwen3.5-4B und native KI-Tagesdeutung – 27.10.2026

- App 1.3.0.0: gemeinsames lokales Modellprofil für Raum-KI und neue KI-Tagesdeutung direkt im Praxisprojekt. Qwen3.5-4B Q4_K_M, 2.740.937.888 Bytes, fixierter GGUF-Stand e87f176479d0855a907a41277aca2f8ee7a09523, SHA-256 00fe7986ff5f6b463e62455821146049db6f9313603938a70800d1fb69ef11a4 tatsächlich geprüft. Vorhandene llama.cpp b11371 unterstützt das Modell; keine zusätzliche Laufzeit nötig. CPU-Profil vier Generationsthreads, acht Batchthreads, Kontext 8192, nicht-denkender Antwortmodus. Lokaler Loopback mit privatem Schlüssel, Proxy deaktiviert, keine Weboberfläche.
- Die neue Karte startet Modellberechnung ausschliesslich auf Knopfdruck. Ergebnis mit Modell, Messgrundlage und tatsächlicher Erstellungszeit; Wiederverwendung passender lokaler Ergebnisse ohne Modellstart. Laufende Antworten verwenden einen festen Messstand und überstehen automatische Zahlenaktualisierungen. Datums-, Messreihen- und Ordnerwechsel sowie Abbruch/Dispose verwerfen verspätete Antworten. Neue Messdaten markieren einen vorhandenen Stand, ohne eine automatische Sprachmodellberechnung auszulösen.
- Der erste echte freie Modelltest nach 204,2 Sekunden ordnete den untimed Tageshöchstwert 1001 ppm fälschlich 04:16 Uhr zu. Diese Form wurde nicht als fertige Produktlösung übernommen. Daraufhin Tagesdeutung auf feste Messbelege und streng geprüfte JSON-Erklärungen umgestellt: Uhrzeiten und Zahlen kommen aus den Quellenzeilen; Qwen ergänzt nur Zahlen-/Uhrzeit-freie Hypothesen und Alternativen. Ungültige Struktur, fremde/fehlende/doppelte IDs und Zahlenbehauptungen werden vor Darstellung und Cache abgewiesen. Cache-Version qwen35-day-4 mit vollständigem Zeitraum als Hintergrund; keine rohe JSON-Zwischenausgabe. Ein echter V3-Lauf wurde wegen der zulässigen Formulierung „über Nacht“ zu streng abgewiesen; anhand der aufgezeichneten Modellantwort korrigiert und als Replay abgesichert. Breite Tageszeitbeschreibungen sind erlaubt, präzise Zahlen-/Uhrzeitbehauptungen bleiben gesperrt. Bei einem Formfehler genau ein lokaler Korrekturversuch; Laufzeitfehler oder Abbruch werden nicht wiederholt. Doppelte Möglich-/Alternative-Präfixe bereinigt.
- 311 Kernprüfungen und 34 isolierte ViewModel-/Auswahl-/Abbruchprüfungen bestanden. Die neuen Tagesdienst-Prüfungen umfassen Cache-Identität, beschädigte Dateien, atomare Speicherung, Abbruch, ungültige JSON-Antworten, fehlende/zusätzliche/doppelte IDs, erfundene Ziffern/Zahlwörter/Uhrzeiten und den tatsächlich beobachteten Zuordnungsfehler. Unabhängige Codeprüfung; dabei erkannte Starvation durch Fünf-Minuten-Refresh und sprachliche Filterlücken korrigiert.
- Release-Build und eigenständiger Windows-x64-Publish erfolgreich. Bindungsprüfung: 16 XAML-Dateien, 359 Attribute, 322 Zielmetadaten, 32 Ziele mit Schreibmodus/TwoWay-Standard, keine Fehler oder ungeklärten Bindungen. 15 echte Offscreen-Ansichtsprüfungen bestanden. Die installierte Übersicht 1.3 nativ angesehen; ein weiterer Seitenwechsel war wegen eines nicht mehr bedienbaren/minimierten Fensters nicht möglich und wurde nicht erzwungen. Keine native Sichtprüfung der Tageskarte behauptet.
- Vollständiger lokaler Produktionsablauf über echten ProjectViewModel, echten Tagesdienst und tatsächlich installiertes Modell erfolgreich: Zimmer Mersad, 27.10.2026, 470 geprüfte Minuten von 00:00 bis 07:49 Uhr. Finale Erstellung einschliesslich Laden der numerischen Tagesauswertung: 209.3 Sekunden. Passende gespeicherte Deutung in zweitem Lauf wieder geladen; Antworttext und Cache stimmen überein, kein Modellstart nötig. Antwort enthält die richtigen festen Messpaare statt des falsch zugeordneten Maximums. Qualitative Plausibilität bleibt eine Modellhypothese; keine bessere Trefferquote nachgewiesen.
- Installierte EXE stimmt mit Publish überein, SHA-256 F871ED8FA15CB014DAC01CBD357900686E8F849162054833414F66D1E732729A. Vorzustand 1.2.1 und Tagesdatei im Arbeitsordner erhalten. Tages-CSV nach allen Prüfungen per SHA-256 unverändert. Fehlerprotokoll seit dem vorherigen 1.2.1-Start bei 6.950 Bytes unverändert; kein USB-Gerät verfügbar, keine neue Live-Sensorprüfung behauptet. Numerische Regeln und lernende Anomalieerkennung unverändert; kein Sprachmodell-Finetuning.
- Einrichtungsskript, Bedienung, Methodenbeschreibung und Modelllizenz aktualisiert. Ergebnisse lokal im Datenordner Praxisprojekt/ki-auswertungen; Modell unter LocalAppData/AirQLive/KI. Kein zusätzlicher Scheduler oder Onlinedienst eingerichtet.


## Liquid Glass und Fensterknöpfe rechts – 27.10.2026

- Version 1.2.1.0: eigener Shader mit neun Unschärfe-Abtastungen, Rand-Lichtbrechung und Glanz; eigener unabhängiger Hintergrund statt Bildschirmaufnahme. Effekt nur auf einer Hintergrundfläche pro Karte, keine Verarbeitung von Text oder Diagrammen. Transparente Seitenhintergründe, Glas an Karten, Seitenleiste, Werkzeugleiste, Titelleiste und Kompaktansicht. Bei Tier 0 tatsächliche WPF-Unschärfe ohne Lichtbrechung. Pixelshader als 1.760-Byte-Ressource eingebunden; kein zusätzliches Runtime-Paket.
- Finaler normaler Release-Build und Windows-x64-Publish erfolgreich: 0 Warnungen, 0 Fehler. Anfangs wurden WPF-/WinForms-Namenskonflikte der neuen Klassen im App-Build erkannt und mit expliziten WPF-Aliasnamen korrigiert; der isolierte Shader-Harness verwendet jetzt dieselbe WinForms-Konfiguration.
- 286 Kernprüfungen bestanden. XAML-Audit: 16 Dateien, 349 Bindungsattribute, 312 Zielmetadaten, 31 Ziele mit Schreibmodus/TwoWay-Standard; keine Fehler oder ungeklärten Bindungen. 15 echte Offscreen-Ansichtsprüfungen bestanden; produktiver Startup im Harness nicht ausgeführt.
- 22 neue Materialprüfungen bestanden: unabhängige Quelle, Koordinaten, Resize, begrenzte Rundung/Intensität, Quellen-Fallback, Binding-Erhalt und Wiederherstellung nach Quellenänderung, Unload/Reload und Deaktivieren. Pixeltest belegt Unschärfe und Lichtbrechung: ausserhalb der reinen Unschärfebreite Grünwert 140 mit Brechung gegenüber 25 bei Stärke null.
- Fensterpositionsprüfung zuerst gegen den alten DLL-Stand mit Knöpfen links fehlgeschlagen, gegen 1.2.1 bestanden: Minimieren, Vergrössern, Schliessen bei 900×620, 1440×900 und kompakt 440×430 auf der rechten Seite; Titel zentriert. Maximiert/Kompakt/Maximiert und normale Grenzen erhalten; echte Einstellungen im Harness unverändert.
- Installierte Oberfläche nativ angesehen: Glanz und Farbtransmission sichtbar, Vergrössern über den rechten Knopf sowie Kompakt/Vollansicht mit allen acht Werten geprüft. Tagesdaten vorhanden, kein USB-Gerät beim Start verfügbar. Fehlerprotokoll bei 6.950 Bytes unverändert. Installierte EXE stimmt mit Publish überein: SHA-256 29F4AB9404276608636EAD312C42A72EA81D2024A47AE57B07C2058C5B352718. Vorheriger 1.2-Stand und Tagesdatei gesichert.

## macOS-Redesign – 27.10.2026

- Version 1.2 mit vier unveränderten MIT-Ressourcendateien aus MacWpfTheme (Commit c8472d5c083a8b472aab33a7a863a8f5a2b06c59). In AirQ werden Farbsystem, Card.Mac, Button.Primary und TextBox.Mac integriert; Lizenz und Quellenhinweis sind Publish-Inhalte. Alle acht Ansichten wurden überarbeitet, Geräte-/Analyse-ViewModels und ML unverändert.
- Release-Build und Windows-x64-Publish erfolgreich, 0 Warnungen und 0 Fehler. 286 Kernprüfungen bestanden. Bindungsprüfung: 16 XAML-Dateien, 349 Bindungsattribute, 312 Zielmetadaten, 31 Ziele mit TwoWay-Standard oder Schreibmodus; 0 Fehler, 0 ungeklärte Bindungen.
- 29 zusätzliche Tagesverlaufsprüfungen bestanden. Ein separater WPF-Smoke-Harness instanziiert alle acht echten Ansichten mit den importierten Ressourcen bei kleiner und normaler Breite; 15 Renderprüfungen bestanden, echte Einstellungen unverändert, kein Logger/USB im Harness gestartet. Der erste Harness pumpte versehentlich den produktiven App-Start; die Single-Instance-Prüfung beendete daraufhin den Testprozess und verursachte eine DeferredAppResourceReference-Ausnahme. Ursache im Harness behoben: kein Dispatcher-Start, zusätzliche Prüfung, dass der produktive Startup nicht betreten wird. Mit unveränderten Produktressourcen bestehen alle 15 Renderprüfungen. Die installierte Übersicht wurde separat nativ geprüft.
- Maximiert → Kompakt 440×430 → Maximiert als gezielter Regressionstest zuerst fehlgeschlagen; nach Zustandskorrektur bestanden. Die Fenstergeometrie und der vorherige maximierte Zustand werden erhalten.
- Installierte EXE Version 1.2.0.0 stimmt mit dem Publish überein: SHA-256 248016E0E3E99C4FE699B35D7B81D6B3ED6158C99EC05072D0E3A33612D4A891. Vorzustand und Tagesdatei vor dem Austausch gesichert; Rohdateien nicht umgeschrieben. Installierte Übersicht visuell geprüft, 2.813 gespeicherte heutige Punkte bis 07:49 Uhr angezeigt. Zum Prüfzeitpunkt kein USB-Gerät verfügbar; kein neuer Live-Sensortest behauptet.

## Ganzer heutiger Tag im Verlauf – 09.10.2026

- Neuer Zeitraum **Heute · ab 00:00** in Verläufe und Übersicht: Schweizer Kalendertag von Mitternacht bis jetzt, gespeicherte CSV-Rohmessungen plus neue Live-Messungen. Tageswechsel, mehrere Aufzeichnungssitzungen, Zurücksetzen des Sequenzzählers und Zeitumstellung berücksichtigt. Tagesdaten bleiben unabhängig von der begrenzten Live-Historie sichtbar.
- Release-Build und Windows-x64-Publish erfolgreich, jeweils 0 Warnungen und 0 Fehler. **286 Kernprüfungen bestanden**, darunter 26 neue Prüfungen für den Tageslader und die Datenzusammenführung. Aktive CSV-Schreiber, unvollständige Zeilen, Demo, fehlende Einzelwerte, Sommer-/Winterzeit und unveränderte Test-Rohdateien geprüft.
- Zusätzlicher unabhängiger WPF-Harness: **29 Prüfungen bestanden**. Echte Release-DLLs ohne USB-Verbindung, Einstellungen unverändert. Frühe CSV-Messungen plus 250 Live-Messungen bei nur 100 Live-History-Plätzen, laufendes Nachladen, Pause und Fortsetzen, Zeitraumwechsel, Ordnerwechsel, Mitternacht, Achsengrenzen und Hover bei Messlücken geprüft. Elf Kurven mit je 15.000 Punkten offscreen in rund 1.038 ms gerendert; Mehrkurven-Min/Max-Berechnung läuft einmal pro Serie und Frame.
- Bindungsprüfung: zwölf XAML-Dateien, 347 Binding-Attribute, 311 Zielmetadaten und 30 Ziele mit TwoWay-Standard/Schreibmodus; 0 Fehler und 0 ungeklärte Bindungen. Quellen der neuen MultiDataTrigger-Bedingungen ebenfalls geprüft.
- Installierte Tagesansicht mit echten COM7-Messungen visuell geprüft: über 3.900 heutige Messpunkte, X-Achse ab 00:00 Uhr, Einzelansicht und Mehrsensorvergleich. Messlücken werden offen dargestellt. Aufzeichnung vor dem Versionswechsel sauber angehalten und nach dem Neustart wieder aktiv; neue CSV-Zeilen bestätigt. Fehlerprotokoll unverändert. Installierte und veröffentlichte EXE haben identische SHA-256-Prüfsummen, Paket-Prüfsummen aktualisiert.

## Dark Mode und neues Seitenlayout – 09.10.2026

- Alle acht Ansichten vollständig auf dunkle Flächen mit hellen Beschriftungen und mintfarbener Bedienung umgestellt: Übersicht, Verläufe, Statistik, Praxisprojekt, Raum-KI, Diagnose, Einstellungen und Kompaktansicht. Auch Kalender, Auswahlmenüs, Checkboxen, aufklappbare Bereiche, Tabellen, Diagrammachsen und native Scrollleisten verwenden das dunkle Farbsystem.
- Seitenstruktur überarbeitet: kompakte Messwertkarten; Diagrammsteuerung in der Diagrammkarte; Statistik mit getrennten Gruppen für Jetzt, Sitzung und Rückblick; Tagesauswertung mit Zeitstrahl, Messkurven und Daten & Methode sowie nebeneinander angeordneten Ereignissen und Erklärungen. Minutenwertetabelle mit 32 Pixel hohen Zeilen.
- Raum-KI mit eigenem Gesprächsbereich und fester Eingabe bei normaler Fensterhöhe. Modellinformationen und Gesprächsaktionen öffnen begrenzte Popups. Bei kleiner Höhe lässt sich die gesamte Arbeitsfläche scrollen. Einstellungen behalten einen festen Speichern-Footer; Diagnose zeigt die Rohdaten weiter oben.
- Endgültiger Release-Build und Windows-x64-Publish erfolgreich, 0 Warnungen und 0 Fehler. Alle 260 bestehenden automatischen Kernprüfungen bestanden, 0 fehlgeschlagen.
- Bindungsprüfung: 321 Attribute in zwölf XAML-Dateien, 300 Zielmetadaten, 30 Ziele mit TwoWay-Standard oder explizitem Schreibmodus und zehn schreibgeschützte Tabellenspalten geprüft; 0 Fehler, 0 ungeklärte Bindungen. Der lokale Audit berücksichtigt jetzt auch Setter-Ziele und benannte WPF-Steuerelemente als Bindungsquelle.
- Installierte native Oberfläche mit echten COM7-Messungen und gespeicherten Tagesdaten visuell geprüft. Reiterwechsel, Kalender, Ereignisauswahl, Messkurven, Mehrsensorvergleich, Statistik, Einstellungen, Diagnose und KI-Popups geprüft. Bei 900 × 620 bleiben alle Navigationspunkte sichtbar, Speichern ist erreichbar und die KI-Eingabe lässt sich vollständig anzeigen. Die Kompaktansicht zeigt bei 440 × 430 alle acht Messwerte.
- Aufzeichnung für den Versionswechsel jeweils sauber angehalten; nach dem Neustart automatische USB-Verbindung und erneute CSV-Speicherung bestätigt. Keine neuen Einträge im App-Fehlerprotokoll. Installierte und veröffentlichte EXE haben dieselbe SHA-256-Prüfsumme; Paket-Prüfsummen aktualisiert.
- Mess- und Auswertungsverfahren bleiben erhalten. Änderungen an ViewModels und Diagrammcode betreffen ausschliesslich Darstellungsfarben. Die Rohdateien wurden nicht nachträglich bearbeitet.

## Vollständiges UI-Redesign – 09.10.2026

- Alle acht Ansichten neu gestaltet: Übersicht, Verläufe, Statistik, Praxisprojekt, Raum-KI, Diagnose, Einstellungen und Kompaktansicht. Gemeinsames helles Farbsystem mit dunkelblauer Navigation, angepasstem Kalender und nativen Diagrammen.
- Release-Build erfolgreich, 0 Warnungen und 0 Fehler. 260 automatische Kernprüfungen bestanden, 0 fehlgeschlagen.
- Bindungsprüfung: 301 Attribute in zwölf XAML-Dateien, 280 Zielmetadaten und zehn schreibgeschützte Tabellenspalten geprüft; 0 Fehler, 0 ungeklärte Zielbindungen. Der Audit läuft nun separat vom veralteten ViewModel-Harness und berücksichtigt die Raum-KI.
- Bestehende Aktionen, Eingabebindungen, Diagrammlücken, Ereignismarkierungen und Auswertungsverfahren erhalten. Änderungen in ViewModels und Diagrammcode beschränken sich auf Darstellungsfarben.
- Installierte Oberfläche mit echten COM7-Messungen geprüft. USB-Verbindung und aktive CSV-Aufzeichnung nach dem Versionswechsel bestätigt. Das zuvor offene KI-Gespräch wurde vor dem Neustart als lokale HTML-Datei gesichert.
- Breite und schmale Fenster sowie Kalender, Diagramme und Kompaktansicht visuell geprüft. Navigation für niedrige Fenster verdichtet; lange ComboBox-Auswahlen erhalten Platz vor dem Pfeil. Keine neuen Fehlerprotokolleinträge während der Prüfung.

## Tagesauswertung direkt in der App – 29.09.2026

- 214 automatische Kernprüfungen bestanden, 0 fehlgeschlagen. Neun neue Prüfungen betreffen Tagesstatistiken, alle chronologischen Episoden, reine Regelhinweise vor ML-Bereitschaft, zusätzliche Tagesbefunde, ungültige Werte und Schweizer Uhrzeiten.
- Nativer Tageschart: 18 Prüfungen bestanden, darunter Messlücken, ausgeschlossene Minuten, fehlende Einzelwerte, konstante Werte, Markierung, einzelne Punkte, Hoverwerte und Datumswechsel.
- Erweiterter Projekt-ViewModel-Harness bestanden: synthetische CSV-Dateien über den echten Auswertungspfad, sechs Kennzahlenreihen, vollständige Minutenansicht, Ereignisauswahl und Aufheben der Markierung, Auswahl nach Aktualisierung sowie Schutz vor alten Ergebnissen bei Datums-, Messreihen- und Datenordnerwechseln.
- XAML-Bindungsprüfung: 265 Bindungsattribute in elf Dateien, 247 Zielmetadaten sowie zehn explizit schreibgeschützte Tabellenspalten geprüft; 0 Fehler und 0 ungeklärte Zielbindungen.
- Release-Publish erfolgreich. Installierte native Tageskurven mit gespeicherten echten Messungen visuell geprüft; keine neuen Einträge im lokalen Fehlerprotokoll. Kein USB-Gerät angeschlossen, daher kein neuer Live-Gerätetest.
- Modelle und Detektorentscheidungen bleiben unverändert. App und HTML verwenden dieselben zusätzlichen Tagesbefunde; Rohdaten werden durch die neue Anzeige nicht verändert.

## Verständliche KI-Erklärungen – 29.09.2026

- 205 automatische Tests bestanden, 0 fehlgeschlagen; darunter 33 neue Prüfungen zu tatsächlichen Modellbeiträgen, gemeinsamen Sensormustern und Berichtsmigration.
- Projekt-ViewModel: 39 Prüfungen bestanden. XAML: 225 Bindungsattribute, keine fehlerhaften oder ungeklärten Zielbindungen.
- Raumvergleich erklärt die Beiträge derselben fünf Nachbarn, die das Modell bewertet. Unerwartet gleichbleibende Werte werden nicht als Anstieg um null dargestellt.
- Szenarien berücksichtigen mehrere Sensoren sowie anhaltende, kurze und gegenläufige Veränderungen. Tests sichern Datenlücken, ungültige Werte, keine zukünftigen Daten und den Bezug zum tatsächlich gelernten Signal ab.
- Replay echter gespeicherter Messungen vom 27.–29.09.: 3’241 frühere Minutenentscheidungen und Scores identisch. 23 Rohdaten-/Modelldateien nach der Prüfung bytegleich. Dies belegt Konsistenz, keine bessere Erkennungsquote.
- Eigene Berichtsversion `airq-report-6-explanations`; frühere Berichte werden vor der Aktualisierung archiviert. Beschädigte Berichtsmetadaten blockieren die Aktualisierung nicht. Eingefrorene Tagesmodelle bleiben erhalten.
- Release-Build und Single-file-Publish erfolgreich. Installierte und veröffentlichte EXE haben dieselbe SHA-256-Prüfsumme. App-Start und neue Praxisprojekt-Seite in der installierten Version geprüft; kein neuer Fehlerprotokolleintrag.
- Kein USB-Gerät beim Test erkannt; Funktionsprüfung mit gespeicherten echten Messungen und gezielt konstruierten Testfällen.

## Icons und Oberfläche – 29.09.2026

- Release-Publish für Windows x64: bestanden, keine Fehler oder Warnungen; installierte EXE und veröffentlichte EXE haben dieselbe SHA-256-Prüfsumme.
- Automatische Funktionsprüfung: 172 Tests bestanden, 0 fehlgeschlagen. Ergänzende ViewModel-Prüfung: 16 Prüfungen bestanden.
- XAML-Bindungsprüfung: 11 Dateien, 223 Bindungsattribute, 0 Fehler und 0 ungeklärte Zielbindungen. Schreibgeschützte Eigenschaften bleiben mit `OneWay` verbunden.
- App-Icon mit sieben Auflösungen, 31 Vektoricons, Fenster- und Tray-Icon erstellt; kleine Icons auf abgeschnittene Ränder geprüft und korrigiert.
- Laufende installierte App visuell geprüft: Übersicht, Praxisprojekt und Datumswahl. Breites Fenster sowie schmales Laptopfenster mit zwei Karten je Reihe geprüft.
- Dunkler Kalender: lesbare Tageszahlen und Monatsüberschrift, Auswahl, Monats-/Jahres-/Jahrzehntsansicht, Navigation, gesperrte Tage und Datumsgrenzen geprüft. Popup zusätzlich in der installierten App geöffnet.
- Start der endgültigen Version erfolgreich, kein neuer Eintrag im Fehlerprotokoll.
- Beim heutigen UI-Test wurde kein USB-Messgerät erkannt. Die neue Version wurde deshalb nicht mit neuen Live-Sensordaten geprüft. Bestehende Tagesdaten werden im Praxisprojekt angezeigt.

## Frühere Prüfung

Stand: 22.09.2026

## Build

- .NET 8 / WPF / Windows x64
- Release-Build: bestanden, 0 Fehler, 0 Warnungen
- Self-contained Single-file Publish: bestanden
- Finale Datei: `Release\AirQLive.exe`

## Gerät und Verbindung

- Gerät erkannt: M5Stack Air Quality Kit v1.1
- USB-Port: COM3
- Baudrate: 115200
- Automatische Verbindung: bestanden
- Manuelles Trennen und erneutes Verbinden: bestanden
- Start mit unterdrückter Geräteverbindung (`--no-connect`): bestanden; Oberfläche zeigt `GETRENNT`
- USB-Bootmeldungen nach dem Öffnen: werden ignoriert; Messungen werden danach übernommen

## Parser und Datenmodell

- reale SCD40-Zeile: bestanden
- reale SEN55-Zeile: bestanden
- `nan` als fehlender Wert: bestanden
- PM1.0, PM2.5, PM4.0 und PM10 eindeutig unterschieden: bestanden
- verschachteltes JSON: bestanden
- CSV-Kopf und CSV-Datenzeile: bestanden
- ungültige und unvollständige Zeilen: werden verworfen, kein Absturz
- nullable Felder: bestanden

## Speicherung und Statistik

- begrenzter Ringpuffer: bestanden
- Session-Minimum, -Mittelwert und -Maximum: bestanden
- rollender 30-Minuten-Mittelwert: bestanden
- tägliches CSV: bestanden
- vorhandene Tagesdatei wird ergänzt; Kopfzeile wird nicht dupliziert: bestanden
- echte COM3-Messung wurde nach `Dokumente\AirQ\Data\airq_2026-09-22.csv` geschrieben

## Oberfläche

- Dashboard mit echten Live-Werten: bestanden
- Diagramm und Verlauf: bestanden
- dunkle Dropdowns und Karten: visuell geprüft
- kompakter Modus: 440 × 430 px, bestanden
- Rückkehr zur Vollansicht: 1420 × 880 px, bestanden
- Tray-Minimierung: Fenster wird ausgeblendet, Erfassung bleibt aktiv
- 1920 × 1080 bei aktueller Windows-DPI-Einstellung: visuell geprüft
- Layout ist scrollbar und besitzt Mindestgrößen für kleinere Fenster und höhere DPI-Skalierung

## Stabilität

- Prozess blieb über mehrere echte 10-Sekunden-Messzyklen ansprechbar
- Arbeitsspeicher lag stabil bei ungefähr 174–175 MB während der erweiterten UI-Prüfung
- Verlauf und Raw-Serial sind fest begrenzt
- physisches USB-Abziehen wurde nicht automatisiert ausgeführt; Fehlerpfad, Port-Schließen und 5-Sekunden-Wiederverbindung sind implementiert
- echter Windows-Standby wurde nicht ausgelöst; `WM_POWERBROADCAST`-Resume löst bei aktivierter Wiederverbindung einen Neuaufbau aus

## Firmware 0.3.2-desktop-pm

Die installierte Firmware sendet im normalen Informationslevel CO₂, SCD40-Temperatur, Luftfeuchtigkeit, PM1.0, PM2.5, PM4.0, PM10, VOC und NOx. Drei aufeinanderfolgende serielle Messzyklen wurden geprüft. Anschließend zeigte AirQ Live alle vier PM-Werte als echte Live-Daten an.

## Praxisprojekt-Erweiterung vom 23.09.2026

- Lösung erfolgreich erstellt; 0 Warnungen, 0 Fehler beim Build.
- 35 automatische Prüfungen bestanden, 0 fehlgeschlagen (Parser, Logger, Datenqualität, ML-Train/Test-Trennung, Modellreproduzierbarkeit, Vergleichskennzahlen und Exporte).
- Release als eigenständige Windows-x64-App veröffentlicht und im App-Ordner eingesetzt.
- COM7 verbunden, LOGGING AKTIV in der Oberfläche geprüft; neue echte CSV-Zeilen nach der Veröffentlichung vorhanden.
- Praxisprojekt-Oberfläche visuell geprüft; manuelles AUSWERTEN aktualisiert Berichtsdateien und Status.
- Automatische Berichterstellung beim Start mit vorhandenem Datenbestand erfolgreich. Die tatsächliche Ausführung über einen Tageswechsel ist noch nicht beobachtet worden.
- Berichtsexporte HTML, CSV und JSON geprüft; alle sechs SVG-Diagramme als XML validiert, keine ungültigen Zahlen oder Skripte.
- Visuelle Browserprüfung des lokalen HTML-Berichts durch Browser-Sicherheitsrichtlinie blockiert; kein Umgehungsversuch.
- Reale ML-Vergleichsergebnisse stehen noch aus, da zum Testzeitpunkt erst 144 von 180 gültigen Minutenänderungen der anfänglichen Modellbasis vorlagen und keine Referenzbeobachtungen gespeichert waren.

LOKALE KI, 24.09.2026: 71 Tests bestanden. Geprüft wurden verständliche Erklärungen aus dem gespeicherten Isolation Forest, unveränderte Modellentscheidung, ungültige Sensordaten und die zusätzlichen Angaben im Tagesbericht. Die App wurde mit echten Zimmerdaten auf COM7 geprüft. Ohne Beobachtungsmarkierungen ist eine Aussage über die Erkennungsqualität noch nicht möglich.


## Allgemeine Stabilitätsverbesserung vom 24.09.2026

- Build ohne Warnungen oder Fehler; 82 automatische Prüfungen bestanden.
- Sensorstatus unterscheidet beide Quellen, Teildaten und vollständig fehlende Daten.
- Eine offene USB-Verbindung ohne auswertbare Messdaten wird nach 60 Sekunden bei aktivierter automatischer Wiederverbindung neu aufgebaut; erneute Versuche haben mindestens 30 Sekunden Abstand.
- Ein manueller Start bleibt sichtbar, auch wenn „minimiert starten“ für den Windows-Autostart eingestellt ist.
- COM-Port-Suche und serielle Trennung behandeln zusätzliche Treiber- und Zugriffsfehler; ungültige gespeicherte Einstellungen werden auf gültige Werte zurückgeführt.
- Beim Update bleiben bestehende Messdaten, Tagesmodelle und die Firmware unverändert.

## UI-Verbesserung vom 24.09.2026

- WPF-Build ohne Warnungen oder Fehler; 82 automatische Funktionsprüfungen bestanden.
- Dashboard, Praxisprojekt, Verläufe und Einstellungen bei breitem und 930 × 710 Pixel schmalem Fenster visuell geprüft.
- Karten verteilen sich auf die verfügbare Breite; Verlaufsdiagramm bleibt standardmäßig sichtbar. Aufgeklappte Messwerte ordnen sich schmal in zwei Spalten an.
- Aktive Navigation, Verbindung COM7 und aktives Logging in der installierten App geprüft.
- Messdaten, Tagesmodelle und Firmware nicht verändert.
# Lokales ML mit Raumgedächtnis – 25.09.2026

Stand der installierten Version: `airq-research-5-context`. Vollständiger Release-Build und selbstständige Windows-x64-Veröffentlichung ohne Warnungen oder Fehler. 172 automatische Prüfungen bestanden, keine fehlgeschlagen. Zusätzlich WPF-Modellprüfung mit temporären Daten: 39 Prüfungen, keine Fehler. Die Prüfung von 202 XAML-Bindungen ergab keine unzulässige Rückschreibbindung oder ungeklärte Bindung.

Geprüft: gelerntes robust skaliertes 5-Nachbarn-Modell, anhaltender synthetischer CO₂-Dauerzustand trotz ruhiger Änderungsregel, getrennte Trainings-/Kalibrierungs-/Testfenster mit 15-Minuten-Abständen, Ausschluss späterer Daten aus dem Lernen, reproduzierbare gemeinsame Modellwerte nach JSON-Neuladen, ältere Modellversionen, beschädigte Modelle, sichere Archivierung früherer Berichte und unveränderte Daten bei abgewiesener Modellüberschreibung.

Lokaler Probelauf mit der aktiven Zimmer-Messreihe am 25.09.2026: 1’248 Trainings- und 316 Kalibrierungsmuster, 512 gespeicherte Raumreferenzen, 990 gemeinsam bewertbare Minuten. Beide Verfahren meldeten in 4 Minuten, nur ML in 24, nur die Regel in 8; 954 Minuten blieben bei beiden unauffällig. Das ergibt vier ML-Zeiträume. Diese Zahlen sind Modellentscheidungen, keine gemessene Trefferquote und kein Nachweis einer richtigen Ereignisursache.

Die installierte App wurde um 22:59 Uhr gestartet. Gerätestatus verbunden auf COM7, System OK, echte Sensordaten sichtbar und neue CSV-Zeilen bestätigt. Praxisprojekt-Seite, Lernstand, aktuelle v5-Modellablage, Tagesbericht und archivierte Vorgängerdateien überprüft; mögliche Szenarien und historische Lernvergleiche in der sichtbaren App kontrolliert. Beim Teststart entstanden keine neuen Fehlerlog-Einträge. HTML-Inhalte und Archivverweise automatisch geprüft; die lokale HTML-Browseransicht konnte wegen der Browser-Dateiprotokoll-Sperre nicht zusätzlich visuell geprüft werden.

Installierte EXE SHA256: `61E7DCD102D4B0661652FC9C6A95B9B01D641FC99C4FF2B3E438F855F0FC7254`.

Die nachfolgenden Einträge dokumentieren frühere Entwicklungsstände.
