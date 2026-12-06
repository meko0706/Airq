# AirQ 0.3.0-menus-10s

## Menus and date update

Ten pages: overview, CO2, particles, climate, VOC/NOx, device status, WiFi,
cloud QR, date/time, settings. A goes to the next page. B opens the menu,
except WiFi (setup), clock (sync) and settings (execute selected action).
In the menu A changes selection and B opens it. In settings A changes
selection and B executes. Hold A for 800 ms to return home; hold B to toggle
the menu. On the WiFi setup screen A returns home.

The new dashboard uses one 1-bit 200x200 framebuffer, clear units, larger
CO2/time text and a visible footer. It performs one screen push per update
instead of the previous repeated black/white clears and per-second countdown
refresh. Firmware screen strings are ASCII to match the bundled font glyphs.
Actual sensor reads still occur every 10 seconds while on dashboard pages.

Timezone is Europe/Zurich, with automatic CET/CEST transitions using
CET-1CEST,M3.5.0/2,M10.5.0/3. Format: DD.MM.YYYY and HH:MM.
On first installation, the old RTC date is intentionally not trusted because
the original demo stored an uncertain local date. The build timestamp provides
a provisional running clock, marked with * and source Build / pruefen.
Internet sync or manual date input establishes a trusted clock. The RTC then
stores UTC, independent of summer/winter time; on later boots this migrated
RTC is read if present and its voltage-low flag is clear. RTC writes occur
from the main loop, not the NTP callback, and are checked by reading back.

To set actual PC time after uploading, close all serial monitors and run:

```powershell
& .\set-date-com3.ps1
```

This script waits for the firmware command handler, then transfers the current
PC time converted to Zurich time. It requires an accurate PC clock.
Alternatively, in the monitor enter date YYYY-MM-DD HH:MM:SS followed by Enter,
or sync for Internet synchronization. Invalid calendar dates are rejected.

Previous stable version backup:
%USERPROFILE%\Downloads\AirQ-firmware-backup-before-menus

Display font-width checks passed and an illustrative preview using the real
firmware glyph bitmaps is in artifacts/menu-preview.png. This is a layout
preview with sample readings, not a screenshot of the connected device.
Hardware navigation, NTP, manual time transfer and RTC retention still need
verification after flashing.

Based on official M5Stack AirQUserDemo commit a2abd67, with the continuous
operation change that resolved the reported shutdown-associated buzzing.

## Changes

- No automatic shutdown, RTC wake alarm, HOLD power cycling or deep sleep.
- Main-view sensor reads and updates scheduled every 10 seconds, independently
  of the persisted RTC sleep interval. Sensors continue measuring internally.
- Startup CO2-ready wait limited to 8 seconds; a sensor error no longer returns
  early before the button queue/task is initialized. This limit applies to the
  ready wait, not the total boot time.
- I2C at 100 kHz with a 100 ms transaction timeout.
- Both sensors are checked for ready data before reading. Read into temporary
  samples and only commit after communication and basic validity checks succeed.
- Missing current readings display --. Previously cached readings are retained
  internally but are not presented as current readings in the main view.
- Unavailable VOC/NOx values, including warmup NaN, also display --.
- Sensor display formatting uses bounded buffers.
- Cloud uploads scheduled only when both sensors provided usable current data.
  A new refresh cancels retries for the previous reading. At most 3 attempts per
  scheduled sample, separated by at least 3 seconds after the previous attempt.
- Upload HTTP connect and read timeout set to 2 seconds each. HTTP and E-Ink
  remain synchronous, so long operations can still delay the 10-second schedule.
- USB serial output includes readiness and the current measurements.

## Build and flash

```powershell
Set-Location '%USERPROFILE%\Downloads\AirQUserDemo-official-20260916'
$pio = '%USERPROFILE%\AppData\Local\Programs\Python\Python312\Scripts\platformio.exe'
& $pio run -e airq
# Close existing serial monitors first:
& $pio run -e airq -t upload --upload-port COM3
& $pio device monitor --port COM3 --baud 115200
```

Build output: .pio/build-menus/airq/firmware.bin

## Validation

PlatformIO airq build and diff whitespace check passed. Hardware execution,
sensor-failure behavior, cloud timeout behavior and the changed display rendering
have not yet been tested on the connected device. No hardware changes are needed.

After flashing, check the version string, readings and the 10-second updates for
several minutes. No shutdown log or repeated USB disconnect should occur. During
warmup, -- is expected where a value is not available; populated values should
appear as readings become ready. Sensor failure testing should use software fault
injection rather than unplugging or dismantling the device.

Previous 10-second continuous version source and firmware backup:
%USERPROFILE%\Downloads\AirQ-firmware-backup-before-stable

Continuous mode also applies on battery and consumes more power than sleep mode.
The exact acoustic source of the original buzzing remains unidentified.
# 0.3.2 – Desktop-PM-Ausgabe

- Die regelmäßige SEN55-Statuszeile enthält jetzt PM1.0, PM2.5, PM4.0, PM10, VOC und NOx.
- Das 10-Sekunden-Messintervall und alle bisherigen Dauerbetrieb-, Datums-, Menü- und WLAN-Korrekturen bleiben erhalten.
- AirQ Live kann dadurch alle vier Partikelwerte ohne erfundene oder abgeleitete Daten anzeigen und protokollieren.

# 0.3.3 – Getrennte Innen-/Außenwerte

- SEN55 gibt zusätzlich `temperature_outside` und `humidity_outside` aus.
- SCD40 kennzeichnet seine Werte eindeutig als `temperature_internal` und `humidity_internal`.
- Das 10-Sekunden-Messintervall und der stabile Dauerbetrieb bleiben unverändert.
