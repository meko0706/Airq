#pragma once
#include <M5Unified.h>

enum class DashboardAction { None, WifiSetup, ToggleTone, SyncTime };
class DashboardView {
public:
    explicit DashboardView(LGFX_Device* lcd) : screen(lcd), canvas(lcd) {}
    bool begin();
    DashboardAction handle(bool a, bool b, bool longA, bool longB);
    void draw();
    void setupScreen(const String& title, const String& qr, const String& note);
    void invalidate() { dirty = true; }
    bool needsDraw() const { return dirty; }
private:
    LGFX_Device* screen;
    M5Canvas canvas;
    int page = 0;
    int menuCursor = 0;
    int settingCursor = 0;
    bool menu = false;
    bool dirty = true;
    bool allocated = false;
    void label(const String& text, int x, int y, bool right = false);
    void row(int y, const String& name, const String& value);
    String value(float number, const char* unit = "", int decimals = 1);
};
