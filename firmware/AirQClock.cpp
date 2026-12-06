#include "AirQClock.hpp"
#include "config.h"
#include <Wire.h>
#include <sys/time.h>
#include <esp_sntp.h>

AirQClock airqClock;
static volatile bool ntpPending = false;
static void ntpReceived(struct timeval*) { ntpPending = true; }

static bool validFields(int y, int m, int d, int h, int min, int sec) {
    if (y < 2020 || y > 2037 || m < 1 || m > 12 || h < 0 || h > 23 ||
        min < 0 || min > 59 || sec < 0 || sec > 59) return false;
    const int days[] = {31,28,31,30,31,30,31,31,30,31,30,31};
    int limit = days[m-1] + (m == 2 && y % 4 == 0 && (y % 100 != 0 || y % 400 == 0));
    return d >= 1 && d <= limit;
}

void AirQClock::begin(I2C_BM8563& device, Preferences& prefs) {
    rtc = &device;
    storage = &prefs;
    Wire.beginTransmission(I2C_BM8563_DEFAULT_ADDRESS);
    rtcPresent = Wire.endTransmission() == 0;
    time_t seed = AIRQ_BUILD_EPOCH;
    // Startup runs before WiFi/SNTP: interpret the migrated RTC as UTC without
    // changing timezone concurrently with network callbacks.
    setenv("TZ", "UTC0", 1);
    tzset();
    if (rtcPresent && prefs.getBool("clock_utc", false) && !rtc->getVoltLow()) {
        I2C_BM8563_DateTypeDef date = {};
        I2C_BM8563_TimeTypeDef clock = {};
        rtc->getDate(&date);
        rtc->getTime(&clock);
        if (validFields(date.year, date.month, date.date, clock.hours, clock.minutes, clock.seconds)) {
            struct tm value = {};
            value.tm_year = date.year - 1900;
            value.tm_mon = date.month - 1;
            value.tm_mday = date.date;
            value.tm_hour = clock.hours;
            value.tm_min = clock.minutes;
            value.tm_sec = clock.seconds;
            seed = mktime(&value);
            accurate = true;
            origin = "RTC";
        }
    }
    struct timeval initial = {seed, 0};
    settimeofday(&initial, nullptr);
    setenv("TZ", AIRQ_TIMEZONE, 1);
    tzset();
    sntp_set_time_sync_notification_cb(ntpReceived);
    log_i("Clock source=%s; timezone=Europe/Zurich", origin);
}

void AirQClock::sync() {
    configTzTime(AIRQ_TIMEZONE, "ch.pool.ntp.org", "pool.ntp.org", "time.cloudflare.com");
}

void AirQClock::saveRTC() {
    if (!rtcPresent) return;
    time_t now = time(nullptr);
    struct tm utc = {};
    gmtime_r(&now, &utc);
    I2C_BM8563_TimeTypeDef clock = {(int8_t)utc.tm_hour, (int8_t)utc.tm_min, (int8_t)utc.tm_sec};
    I2C_BM8563_DateTypeDef date = {(int8_t)utc.tm_wday, (int8_t)(utc.tm_mon+1),
                                (int8_t)utc.tm_mday, (int16_t)(utc.tm_year+1900)};
    rtc->setTime(&clock);
    rtc->setDate(&date);
    // Check the written date before marking the RTC as migrated/trusted.
    I2C_BM8563_DateTypeDef readback = {};
    I2C_BM8563_TimeTypeDef clockReadback = {};
    rtc->getDate(&readback);
    rtc->getTime(&clockReadback);
    int secondsWritten = clock.hours*3600 + clock.minutes*60 + clock.seconds;
    int secondsRead = clockReadback.hours*3600 + clockReadback.minutes*60 + clockReadback.seconds;
    if (readback.year == date.year && readback.month == date.month && readback.date == date.date &&
        abs(secondsRead-secondsWritten) <= 2) {
        storage->putBool("clock_utc", true);
    } else {
        storage->putBool("clock_utc", false);
        log_w("RTC save verification failed");
    }
}

bool AirQClock::setLocalDate(const char* text) {
    int y, m, d, h, min, sec;
    char extra;
    if (sscanf(text, "%d-%d-%d %d:%d:%d %c", &y, &m, &d, &h, &min, &sec, &extra) != 6 ||
        !validFields(y, m, d, h, min, sec)) return false;
    struct tm value = {};
    value.tm_year = y-1900; value.tm_mon = m-1; value.tm_mday = d;
    value.tm_hour = h; value.tm_min = min; value.tm_sec = sec; value.tm_isdst = -1;
    time_t epoch = mktime(&value);
    if (epoch < 0 || value.tm_hour != h || value.tm_mday != d || value.tm_mon != m-1) return false;
    struct timeval manual = {epoch, 0};
    settimeofday(&manual, nullptr);
    accurate = true;
    origin = "Manuell";
    saveRTC();
    return true;
}

void AirQClock::service() {
    if (ntpPending) {
        ntpPending = false;
        accurate = true;
        origin = "Internet";
        saveRTC(); // I2C only from the main loop, never the SNTP callback.
        log_i("Clock synchronized and RTC updated (UTC)");
    }
    static char line[64];
    static size_t used = 0;
    while (Serial.available()) {
        char c = Serial.read();
        if (c == '\n' || c == '\r') {
            if (used) {
                line[used] = 0;
                if (!strncmp(line, "date ", 5)) {
                    Serial.println(setLocalDate(line+5) ? "Datum gesetzt (Europe/Zurich)" : "Ungueltig: date YYYY-MM-DD HH:MM:SS");
                } else if (!strcmp(line, "sync")) sync();
                else Serial.println("Befehle: date YYYY-MM-DD HH:MM:SS | sync");
                used = 0;
            }
        } else if (used < sizeof(line)-1) line[used++] = c;
    }
}
