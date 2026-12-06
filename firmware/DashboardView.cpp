#include "DashboardView.hpp"
#include "Sensor.hpp"
#include "DataBase.hpp"
#include "AirQClock.hpp"
#include "config.h"
#include <WiFi.h>
extern String mac;

static const char* titles[] = {"Uebersicht", "CO2", "Feinstaub", "Klima", "VOC / NOx",
                              "Geraet", "WLAN", "Cloud", "Datum & Zeit", "Einstellungen"};
bool DashboardView::begin() {
    canvas.setColorDepth(1);
    allocated = canvas.createSprite(200, 200) != nullptr;
    canvas.setTextColor(TFT_BLACK, TFT_WHITE);
    return allocated;
}

DashboardAction DashboardView::handle(bool a, bool b, bool longA, bool longB) {
    if (longA) { page = 0; menu = false; dirty = true; return DashboardAction::None; }
    if (longB) { menu = !menu; menuCursor = page; dirty = true; return DashboardAction::None; }
    if (menu) {
        if (a) { menuCursor = (menuCursor+1)%10; dirty = true; }
        if (b) { page = menuCursor; menu = false; dirty = true; }
    } else if (page == 9) {
        if (a) { settingCursor = (settingCursor+1)%3; dirty = true; }
        if (b) {
            dirty = true;
            if (settingCursor == 0) return DashboardAction::ToggleTone;
            if (settingCursor == 1) return DashboardAction::SyncTime;
            return DashboardAction::WifiSetup;
        }
    } else {
        if (a) { page = (page+1)%10; dirty = true; }
        if (b) {
            dirty = true;
            if (page == 6) return DashboardAction::WifiSetup;
            if (page == 8) return DashboardAction::SyncTime;
            menu = true; menuCursor = page;
        }
    }
    return DashboardAction::None;
}

void DashboardView::label(const String& text, int x, int y, bool right) {
    String fitted = text;
    int width = right ? x-6 : 194-x;
    while (fitted.length() && canvas.textWidth(fitted, &fonts::DejaVu12) > width) fitted.remove(fitted.length()-1);
    if (right) canvas.drawRightString(fitted, x, y, &fonts::DejaVu12);
    else canvas.drawString(fitted, x, y, &fonts::DejaVu12);
}
void DashboardView::row(int y, const String& name, const String& val) {
    label(name, 6, y);
    label(val, 194, y, true);
}
String DashboardView::value(float number, const char* unit, int decimals) {
    return isfinite(number) ? String(number, decimals) + unit : "--";
}

void DashboardView::draw() {
    if (!allocated) return;
    canvas.fillSprite(TFT_WHITE);
    canvas.drawString(menu ? "Menue" : titles[page], 6, 4, &fonts::DejaVu18);
    sensor.getTimeString();
    sensor.getDateString();
    label(String(sensor.time.date) + (airqClock.trusted() ? "  " : "* ") + sensor.time.time, 6, 28);
    canvas.drawFastHLine(6, 46, 188, TFT_BLACK);
    const auto& scd = sensor.scd40;
    const auto& sen = sensor.sen55;
    bool s = sensor.scd40Fresh, p = sensor.sen55Fresh;
    String footer = "A:Weiter  B:Menue";
    if (menu) {
        int first = menuCursor/6*6;
        for (int i = first; i < 10 && i < first+6; ++i) {
            int y = 55 + (i-first)*20;
            if (i == menuCursor) canvas.drawRect(3, y-2, 194, 19, TFT_BLACK);
            label(String(i == menuCursor ? "> " : "  ")+titles[i], 8, y);
        }
        footer = "A:Auswahl  B:Oeffnen";
    } else switch (page) {
        case 0:
            label("CO2 / ppm", 6, 54);
            canvas.drawString(s ? String(scd.co2) : "--", 6, 72, &fonts::FreeSansBold24pt7b);
            row(126, "PM2.5", value(p ? sen.massConcentrationPm2p5 : NAN, " ug/m3"));
            row(146, "Temperatur", value(s ? scd.temperature : NAN, " C"));
            row(166, "Feuchte", value(s ? scd.humidity : NAN, " %"));
            break;
        case 1:
            label("Kohlendioxid / ppm", 6, 54);
            canvas.drawString(s ? String(scd.co2) : "--", 6, 75, &fonts::FreeSansBold24pt7b);
            row(134, "Sensor", s ? "SCD40 bereit" : "Kein Messwert");
            label("Neue Werte alle 10 s", 6, 160);
            break;
        case 2:
            row(57, "PM1.0", value(p ? sen.massConcentrationPm1p0 : NAN));
            row(80, "PM2.5", value(p ? sen.massConcentrationPm2p5 : NAN));
            row(103, "PM4.0", value(p ? sen.massConcentrationPm4p0 : NAN));
            row(126, "PM10", value(p ? sen.massConcentrationPm10p0 : NAN));
            label("Einheit: ug/m3 | SEN55", 6, 158);
            break;
        case 3:
            row(56, "SCD40 Temp.", value(s ? scd.temperature : NAN, " C"));
            row(80, "SCD40 Feuchte", value(s ? scd.humidity : NAN, " %"));
            row(111, "SEN55 Temp.", value(p ? sen.ambientTemperature : NAN, " C"));
            row(135, "SEN55 Feuchte", value(p ? sen.ambientHumidity : NAN, " %"));
            label("Beide Sensoren im Vergleich", 6, 162);
            break;
        case 4:
            row(61, "VOC-Index", value(p ? sen.vocIndex : NAN, "", 0));
            row(92, "NOx-Index", value(p ? sen.noxIndex : NAN, "", 0));
            label("Relative Indizes, keine ppm", 6, 133);
            label("-- = Aufwaermen / fehlt", 6, 159);
            break;
        case 5:
            row(55, "Batterie", value(sensor.battery.raw/500.0f, " V", 2));
            row(77, "Laufzeit", String(millis()/60000)+" min");
            row(99, "SCD40", s ? "Bereit" : "Kein Messwert");
            row(121, "SEN55", p ? "Bereit" : "Kein Messwert");
            row(143, "RTC", airqClock.rtcAvailable() ? "Erkannt" : "Fehlt");
            label("Dauerbetrieb | Refresh 10 s", 6, 165);
            break;
        case 6:
            label(WiFi.isConnected() ? "Verbunden" : "Nicht verbunden", 6, 56);
            label("SSID: "+(WiFi.isConnected() ? WiFi.SSID() : db.wifi.ssid), 6, 81);
            row(106, "IP", WiFi.isConnected() ? WiFi.localIP().toString() : "--");
            row(130, "Signal", WiFi.isConnected() ? String(WiFi.RSSI())+" dBm" : "--");
            label("Einrichten ueber WLAN-AP", 6, 159);
            footer = "A:Weiter B:Einrichten";
            break;
        case 7:
            canvas.qrcode(String("https://airq.m5stack.com/")+mac, 45, 52, 110);
            label(db.ezdata2.devToken.length() ? "Cloud konfiguriert" : "Cloud nicht eingerichtet", 6, 166);
            break;
        case 8:
            canvas.drawString(sensor.time.time, 6, 55, &fonts::FreeSansBold24pt7b);
            label(sensor.time.date, 6, 108);
            row(131, "Quelle", airqClock.source());
            label("Zuerich | Sommerzeit auto", 6, 153);
            footer = "A:Weiter B:Zeit sync";
            break;
        case 9: {
            String options[] = {String("Toene: ")+(db.buzzer.onoff ? "Ein" : "Aus"),
                                "Zeit synchronisieren", "WLAN einrichten"};
            for (int i = 0; i < 3; ++i) {
                int y = 57+i*28;
                if (i == settingCursor) canvas.drawRect(3, y-3, 194, 23, TFT_BLACK);
                label(String(i == settingCursor ? "> " : "  ")+options[i], 8, y);
            }
            label("A lang: zur Uebersicht", 6, 156);
            footer = "A:Auswahl B:Aendern";
            break;
        }
    }
    canvas.drawFastHLine(6, 182, 188, TFT_BLACK);
    label(footer, 6, 186);
    canvas.pushSprite(0, 0);
    screen->waitDisplay();
    dirty = false;
}

void DashboardView::setupScreen(const String& title, const String& qr, const String& note) {
    if (!allocated) return;
    canvas.fillSprite(TFT_WHITE);
    canvas.drawString(title, 6, 4, &fonts::DejaVu18);
    label(note, 6, 30);
    canvas.drawFastHLine(6, 46, 188, TFT_BLACK);
    if (qr.length()) canvas.qrcode(qr, 44, 51, 112);
    else label("Verbindung wird geprueft", 6, 90);
    label(qr.length() ? "Mit dem Handy scannen" : "Bitte kurz warten", 6, 167);
    canvas.drawFastHLine(6, 182, 188, TFT_BLACK);
    label("A:Zurueck", 6, 186);
    canvas.pushSprite(0, 0);
    screen->waitDisplay();
    dirty = true;
}
