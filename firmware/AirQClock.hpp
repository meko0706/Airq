#pragma once
#include <Arduino.h>
#include <Preferences.h>
#include <I2C_BM8563.h>
#include <time.h>

class AirQClock {
public:
    void begin(I2C_BM8563& rtc, Preferences& storage);
    void sync();
    void service();
    bool setLocalDate(const char* text);
    const char* source() const { return origin; }
    bool trusted() const { return accurate; }
    bool rtcAvailable() const { return rtcPresent; }
private:
    I2C_BM8563* rtc = nullptr;
    Preferences* storage = nullptr;
    const char* origin = "Build / pruefen";
    bool accurate = false;
    bool rtcPresent = false;
    void saveRTC();
};
extern AirQClock airqClock;
