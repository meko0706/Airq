# Praxisprojekt: Luftqualität im Zimmer

AirQ Live erfasst CO₂, Feinstaub, VOC-Index, Temperatur und Luftfeuchte, speichert die echten Messungen und erstellt automatisch Tagesberichte. Zwei lokale Machine-Learning-Verfahren lernen typische Messmuster dieses Standorts und erkennen Abweichungen. Eine feste Änderungsregel dient als einfacher Vergleich. Das entspricht dem Projektziel: Datenerfassung, Verarbeitung und der nachvollziehbare Vergleich von regelbasierter und lernender Zustandsüberwachung.

Die KI zeigt zu auffälligen Zeiträumen, was anders ist als in ihrer Lernbasis, und schlägt mögliche Alltagsszenarien vor. Fensteröffnung, Person oder Tätigkeit bleiben Vermutungen. Ohne unabhängig bekannte Ereignisse lässt sich weder eine Trefferquote noch ein Vorteil gegenüber der Regel nachweisen. Das Projekt veranschaulicht Zustandsüberwachung; eine Vorhersage von Geräteausfällen ist damit nicht nachgewiesen.

## Neu in Version 1.3.0: lokale KI-Tagesdeutung

Die Karte **KI-Tagesdeutung** ergänzt die Auswertung direkt im Praxisprojekt. Nach Auswahl von Messreihe und Tag startet **Lokal auswerten** das vortrainierte Sprachmodell **Qwen3.5-4B** auf dem Laptop. Es erklärt den aufgezeichneten Zeitraum in bis zu drei zeitlich geordneten Phasen. Zu tatsächlichen Uhrzeiten und Messhinweisen nennt es mögliche Alltagsabläufe und jeweils eine Alternative. Reichen die Messdaten dafür nicht aus, soll es die begrenzte Grundlage beschreiben. Unter dem Text stehen Modell, Messgrundlage und Erstellungszeitpunkt.

Die Berechnung startet nur auf Knopfdruck. Beim Öffnen eines Tages wird eine genau passende bereits gespeicherte Deutung geladen, sofern sie vorhanden ist. Treffen neue Messwerte ein, bleibt der angegebene Stand eines bereits sichtbaren Textes erkennbar. **Aktualisieren** deutet die geänderte Messgrundlage auf Wunsch. Automatische Messung, Tagesnavigation und die regelmässige zahlenbasierte Berichtserstellung starten keine neue Sprachmodell-Berechnung. **Abbrechen** beendet einen laufenden Auftrag; eine Teilantwort gilt nicht als fertiges Ergebnis.

Für die Tagesdeutung wählt die App bis zu drei zeitlich geordnete Messabschnitte aus gültigen, abgeschlossenen Messminuten aus. Zeiträume und Messhinweise stehen dabei fest. Das Sprachmodell ergänzt nur mögliche Erklärungen und Alternativen; die App setzt die geprüften Uhrzeiten und Werte in den fertigen Text ein. Antworten mit neuen Zahlen, Uhrzeiten oder nicht zuordenbaren Abschnitten werden verworfen. Fehlt ein belegtes Änderungsfenster, steht ein gekennzeichneter Messpunkt mit Hinweis auf die begrenzte Grundlage bereit. Anstieg, Rückgang und praktisch stabile Werte bleiben unterschieden; aus ähnlichen Endwerten folgt kein durchgehend ruhiger Verlauf. Aufwärmphase, Demo, ungültige Daten und Lücken ergeben keine erfundenen Ereignisse. VOC bleibt ein relativer Index ohne sichere Stoffidentifikation. Bestimmte Personen, Tätigkeiten, Fensteröffnungen oder Hardwaredefekte sind ohne passende Belege keine gesicherten Erklärungen.

Die tägliche Auffälligkeitserkennung bleibt bei den zwei bestehenden Lernverfahren und der festen Vergleichsregel. Ihre Entscheidungen und gespeicherten Tagesmodelle werden durch die Sprachmodell-Erklärung nicht ersetzt. Qwen3.5-4B wird mit den Messdaten nicht nachtrainiert. Ein flüssig formulierter Text belegt weder eine Ursache noch eine bessere Trefferquote; wichtige Aussagen sind mit den Kurven und Messwerten abzugleichen. Die **Raum-KI** verwendet dasselbe Modell für freie Fragen und Rückfragen zur Auswahl.

Alles wird über die lokale Laufzeit auf `127.0.0.1` berechnet. Die fertigen Deutungen liegen im gewählten Datenordner unter `Praxisprojekt\ki-auswertungen`. Der Cache prüft Datenordner, Messreihe, Tag, Messgrundlage, Modell und Hinweisversion; er speichert fertigen Text und Zuordnung, keinen vollständigen Messdatenblock. Pro Tageszuordnung gibt es einen ersetzbaren gespeicherten Stand. Rohdateien werden nicht verändert. Für die Modelleinrichtung wird einmalig Internet benötigt; Fragen und Messdaten werden an keinen Online-KI-Dienst übertragen.

Verwendet wird die [Q4_K_M-GGUF-Datei von Unsloth](https://huggingface.co/unsloth/Qwen3.5-4B-GGUF/tree/e87f176479d0855a907a41277aca2f8ee7a09523) auf Basis von [Qwen/Qwen3.5-4B](https://huggingface.co/Qwen/Qwen3.5-4B), beide unter Apache License 2.0. Die Datei umfasst 2.740.937.888 Bytes, der fixierte Stand lautet `e87f176479d0855a907a41277aca2f8ee7a09523`, die SHA-256-Prüfsumme `00fe7986ff5f6b463e62455821146049db6f9313603938a70800d1fb69ef11a4`. Die lokale Windows-CPU-Laufzeit bleibt [llama.cpp b11371](https://github.com/ggml-org/llama.cpp/releases/tag/b11371), MIT-Lizenz. Die folgenden Abschnitte erläutern weiterhin die unveränderte numerische Lern- und Vergleichsmethode.

## Die KI einfach erklärt

Stell dir die KI wie jemanden vor, der die Luftwerte deines Zimmers kennenlernt. Sie hat keine Kamera und hört nichts mit. Sie kennt ausschliesslich die gespeicherten Messdaten.

1. **Kennenlernen:** Aus früheren Messungen lernt sie, welche Kombinationen aus CO₂, Feinstaub, VOC, Temperatur und Feuchte an diesem Messplatz üblich sind.
2. **Vergleichen:** Sie prüft neue Werte und die Veränderungen über eine, fünf und 15 Minuten. So können sowohl ein kurzer Ausschlag als auch ein langsamerer Anstieg auffallen.
3. **Erklären:** Die App betrachtet mehrere Sensoren und einen zusammenhängenden Zeitraum. Sie nennt, was passiert sein könnte, welche Messwerte dazu passen und welche andere Erklärung ebenfalls möglich ist.

**Beispiel:** CO₂ fällt und gleichzeitig ändert sich die Temperatur. Das passt möglicherweise zu einem geöffneten Fenster. Eine offene Tür oder eine Lüftungsanlage kann aber ähnlich aussehen. Steigt CO₂ längere Zeit an, könnte jemand im Raum sein – oder es wird weniger gelüftet. Die App behauptet daher keine sichere Personenerkennung.

In App und HTML-Bericht stehen zu einer auffälligen Phase vier gut lesbare Angaben: **Was könnte passiert sein?**, **Daran erkennt man das**, **Andere Möglichkeit** und **Wie deutlich ist das Muster?** Die letzte Angabe beschreibt, wie gut die Messhinweise zusammenpassen. Sie ist keine ausgerechnete Wahrscheinlichkeit für eine Tätigkeit. Der technische Vergleich mit früheren Messungen ist aufklappbar.

**Lernt sie weiter?** Ja. Jeder neue Tag erhält ein Modell aus bis zu sieben vergangenen Tagen derselben Messreihe. Das heutige Modell bleibt heute fest. Neue Messungen können erst an einem Folgetag zum Lernen beitragen. Mehr Daten helfen beim Kennenlernen, garantieren aber keine besseren Ergebnisse: Was oft vorkommt, kann die KI irgendwann als Alltag ansehen.

**Ist das echte KI?** Ja. Zwei lokale Lernverfahren lernen aus den Messdaten, welche Muster gewohnt sind. Mögliche Ursachen werden anschliessend aus den gemeinsamen Sensorverläufen abgeleitet. Es wurden keine bestätigten Tätigkeiten trainiert. Zusätzlich formuliert das vortrainierte lokale Sprachmodell die KI-Tagesdeutung und Antworten in der Raum-KI. Das gesamte Verfahren läuft auf dem Laptop und verwendet kein Online-Sprachmodell wie ChatGPT.

## Bedienung

1. Messgerät per USB verbinden und AirQ Live starten. Oben müssen **Verbunden** und **Aufzeichnung: AKTIV** stehen.
2. Unter **Praxisprojekt** Messreihe und Tag auswählen. Die Auswertung lädt automatisch; **Aktualisieren** liest sofort neu ein.
3. Die vollständige **Tagesauswertung** steht direkt im Programm: Tagesüberblick, alle erkannten Zeiträume, verständliche Erklärungen und sechs getrennte Kurven. Einen Zeitraum anklicken, um seine Messhinweise und Alternativen zu lesen und ihn in den Kurven zu markieren. **Markierung aufheben** zeigt die Kurven ohne Hervorhebung.
4. Für die zusätzliche **KI-Tagesdeutung** auf **Lokal auswerten** klicken. Einen neuen Messstand bei Bedarf über **Aktualisieren** deuten lassen; die darunter angegebene Messgrundlage beachten. **Die Raum-KI fragen** öffnet das Gespräch zur gewählten Auswahl.
5. Bei einem dauerhaften Standortwechsel eine neue Messreihe starten. Dadurch lernt die KI den neuen Standort getrennt kennen.

Unter jeder Kurve stehen tiefster Wert, Durchschnitt und höchster Wert der gültigen Minutenmittel. Die Uhrzeiten sind Schweizer Ortszeit ohne Zeitzonenanhang. Messlücken und ausgeschlossene Minuten bleiben in den Kurven offen. Unter **Datenqualität → Minutenwerte als Tabelle** lassen sich die einzelnen Minuten samt Datenqualität sowie KI- und Regelhinweis nachsehen. Die Tabelle enthält auch gekennzeichnete ausgeschlossene Minuten.

Längere erhöhte Werte und langsame Entwicklungen stehen unter **Weitere Entwicklungen im Tagesverlauf**, auch wenn KI und Änderungsregel sie nicht melden. Methodendetails und die einfache KI-Erklärung bleiben aufklappbar. Unter **Bericht zum Weitergeben und Dateien → HTML-Kopie öffnen** gibt es weiterhin die zusätzliche HTML-Datei; zum Lesen der Auswertung wird sie nicht benötigt.

Die zahlenbasierten Berichte werden etwa alle fünf Minuten aktualisiert; die Sprachmodell-Deutung wird dabei nicht automatisch neu berechnet. Neue Messungen entstehen nur, während Laptop, App und Gerät laufen. Fehlende Zeit wird nicht aufgefüllt. Eine manuelle Markierung ist nicht nötig; frühere Beobachtungsdateien bleiben erhalten, werden aber nicht für neue App-Auswertungen verwendet.

## Was die KI tatsächlich lernt

**Verläufe:** Ein Isolation Forest lernt Kombinationen der Änderungen von sechs Messgrössen über eine, fünf und 15 Minuten. Er verwendet 100 Bäume, höchstens 128 Trainingsbeispiele pro Baum und den festen Zufalls-Seed 42. Es gibt 18 Änderungsmerkmale. Für einen vollständigen Verlauf sind 16 direkt aufeinanderfolgende gültige Minuten nötig; über Lücken hinweg wird nichts berechnet.

**Raumzustände:** Ein zweites Modell lernt Kombinationen der sechs absoluten Messwerte. Es skaliert die Grössen anhand der Trainingsdaten robust und vergleicht neue Zustände mit den fünf nächsten Nachbarn unter höchstens 512 gespeicherten Trainingsreferenzen. Damit kann ein ungewöhnlicher länger anhaltender Zustand auffallen, obwohl sich von Minute zu Minute kaum etwas ändert. Der Bericht nennt die Abweichung von ähnlichen früheren Messungen.

Die Erklärung dieses Raumvergleichs verwendet dieselben fünf Nachbarn wie die Modellbewertung. Sie hebt die Messgrössen hervor, die zum Abstand beitragen, und kann die Spannweite der ähnlichen früheren Werte nennen. Ein unerwartet flacher Verlauf wird als solcher beschrieben; eine Änderung von null wird nicht als Anstieg ausgegeben. Diese Verbesserungen machen den Modellhinweis nachvollziehbarer. Sie verändern weder die gespeicherten Entscheidungen noch belegen sie eine bessere Trefferquote.

Beide Verfahren laufen vollständig lokal. Sie lernen aus Daten und verwenden keine vorgegebenen Tätigkeitsklassen. Die **Auffälligkeit** ist gelernt; die **Szenariobezeichnungen** sind dazu passende fachliche Hypothesen. Zum Beispiel kann ungewohnt erhöhtes CO₂ zu längerem Aufenthalt oder weniger Luftaustausch passen. Die App erfindet keine bestätigte Tätigkeit und behauptet keine genaue Personenerkennung.

## Tägliches Lernen und getrennte Bewertung

Für jeden Tag entsteht ein eigenes Modell aus höchstens sieben vorherigen Kalendertagen derselben Messreihe. Die chronologisch letzten 20 Prozent der verfügbaren Muster, mindestens 60 und höchstens 720, dienen der Kalibrierung. Davor liegt ein Abstand von 15 Minuten. Die verbleibenden früheren Muster trainieren das Modell. Skalierung und Raumreferenzen stammen ausschliesslich aus diesem Training.

Reicht die Vorgeschichte noch nicht, beginnt das Startmodell mit mindestens 120 Trainingsmustern und 60 späteren Kalibrierungsmustern. Dazwischen bleiben 15 Minuten frei. Nach Ende der Kalibrierung werden nochmals 15 Minuten Abstand eingehalten, bevor neue Minuten bewertet werden. So greifen die 15-Minuten-Verläufe der Lern-, Kalibrierungs- und Bewertungsphasen nicht auf gemeinsame Rohwerte zurück. Die App zeigt den tatsächlich erreichten Lernstand.

Die Rohwerte beider Modelle werden getrennt mit den zurückgehaltenen Kalibrierungswerten verglichen. Gleiche Werte erhalten den mittleren Rang; kleine Rundungsunterschiede werden toleriert. Der höhere der beiden empirischen Ränge entscheidet. Als Meldeschwelle gilt das 95. Perzentil der kombinierten Kalibrierungsränge; der neue Wert muss strikt höher liegen. Diese Ränge sind **keine Wahrscheinlichkeit für ein Ereignis** und garantieren keine Fehlalarmquote.

Ein gespeichertes Tagesmodell bleibt innerhalb seiner Version fest. Heutige Messungen verändern seine heutige Entscheidung nicht. Sie dürfen erst an Folgetagen zum Lernen beitragen. Die Lernphase ist unüberwacht und kann selbst ungewöhnliche Ereignisse enthalten. Wiederkehrende Auffälligkeiten können dadurch als Alltag gelten; mehr Daten garantieren keine bessere Erkennung. Auch ein vertrauter hoher Wert kann unauffällig bleiben.

## Auswertung und feste Vergleichsregel

Benachbarte Meldungen werden zu Zeiträumen zusammengefasst. Die KI-Erklärung nennt einflussreiche Messwerte und den Vergleich zur gelernten Basis. Dazu stehen passende mögliche Szenarien. Die Erklärung beschreibt den Modellhinweis und beweist keine Ursache. Auch reine Regelhinweise erhalten eine mögliche Deutung.

App und HTML-Bericht enthalten zusätzlich einfache Messbefunde, etwa eine CO₂-Phase von mindestens 30 gültigen Minuten bei mindestens 1000 ppm. Diese Orientierung ist getrennt von den KI-Hinweisen und keine Gesundheitswarnung. VOC und NOx identifizieren keine bestimmte Substanz.

Die feste Regel meldet, sobald die absolute Änderung zur direkt vorherigen gültigen Minute einen dieser Werte überschreitet: CO₂ 200 ppm, PM2.5 10 µg/m³, PM10 15 µg/m³, VOC-Index 30 Punkte, SEN55-Temperatur 1 °C oder SEN55-Feuchte 5 Prozentpunkte. Das sind vorab festgelegte Projektparameter, keine gesetzlichen oder medizinischen Grenzwerte.

Der Vergleich verwendet ausschliesslich Minuten, die beide Verfahren beurteilt haben. Er zeigt vier Fälle: **beide melden**, **nur KI**, **nur Regel**, **beide unauffällig**. Mehr Meldungen bedeuten nicht automatisch eine bessere Erkennung. Für Treffer, Fehlalarme, Precision oder Recall wären unabhängig bestätigte Ereignisse erforderlich; solche Kennzahlen werden ohne diese Grundlage nicht ausgegeben.

## Datenqualität und Dateien

Eine Minute benötigt mindestens drei vollständige echte Messungen. Demozeilen, fehlende Sensorwerte und die ersten 15 Minuten nach Beginn der Aufzeichnung oder einer Lücke über 90 Sekunden sind ausgeschlossen. Werte werden weder durch null ersetzt noch interpoliert. Die Karte **Datenqualität des Tages** zeigt Lücken, Aufwärmzeit, unvollständige Minuten und die letzte auswertbare Minute.

Die sechs Modellgrössen sind CO₂, PM2.5, PM10, VOC-Index sowie SEN55-Temperatur und -Feuchte. SCD40-Klimawerte und NOx bleiben in den Rohdaten, werden aber nicht in diesem Vergleich verwendet. VOC und NOx sind relative Indizes; SEN55-Temperatur und -Feuchte sind noch nicht mit einer Referenz abgeglichen.

Die Rohdateien liegen unter `Dokumente\AirQ\Data` als `airq_YYYY-MM-DD.csv`. Berichte liegen unter `Praxisprojekt\messreihen\<Messreihen-ID>`; **BERICHTSORDNER** öffnet diesen Ort. Die Minuten-CSV enthält auch Modellhinweis, Vergleich zur Lernbasis, Zeitpunkt der ähnlichen Trainingsreferenz und die getrennten Vergleichswerte beider Lernverfahren. Das Methoden-JSON dokumentiert Lern- und Kalibrierungszeitraum, Modellversion und Vergleichszahlen.

Das neue Modell wird unter `modelle\airq-research-5-context` gespeichert. Ältere Modelle bleiben unverändert in ihrem bisherigen Ordner. Beim ersten Ersetzen eines älteren Tagesberichts werden dessen HTML-, CSV- und JSON-Datei ohne Überschreiben nach `archiv-vor-airq-research-5-context` kopiert. Der neue HTML-Bericht verlinkt diese frühere Auswertung. Ergebnisse unterschiedlicher Versionen können abweichen; eine Neuauswertung ist kein damals bereits erfolgter Alarm.

Die verständlichere Erklärung hat eine eigene Berichtsversion: `airq-report-6-explanations`. Beim ersten Aktualisieren wird die bisherige Berichtsfassung unter `archiv-vor-airq-report-6-explanations` aufbewahrt und im neuen HTML verlinkt. Das Methoden-JSON hält Modellversion und Berichtsversion getrennt fest. Auch ältere Tagesberichte werden bei der nächsten Aktualisierung auf die neue Erklärung umgestellt. Die gespeicherten Tagesmodelle bleiben dabei erhalten.

Rohdaten werden durch die Auswertung nicht verändert. Kein Messwert wird an einen Online-KI-Dienst übertragen.

Methodischer Hintergrund: [Isolation-Based Anomaly Detection, Liu, Ting und Zhou](https://www.lamda.nju.edu.cn/publication/tkdd11.pdf), [scikit-learn: Neuheits- und Ausreissererkennung](https://scikit-learn.org/stable/modules/outlier_detection.html) sowie [zeitlich getrennte Prüfung mit Abstand](https://scikit-learn.org/stable/modules/generated/sklearn.model_selection.TimeSeriesSplit.html). AirQ verwendet eigene lokale C#-Implementierungen; das Nachbarschaftsmodell ist ein Distanzvergleich und kein Local Outlier Factor.
