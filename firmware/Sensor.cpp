#include "Sensor.hpp"

#include "config.h"
#include <esp_adc_cal.h>
#include <time.h>

bool Sensor::getSCD40MeasurementResult() {
    scd40Fresh = false;
    // Read Measurement  SCD40
    // uint16_t co2 = 0;
    // float temperature = 0.0f;
    // float humidity = 0.0f;
    bool isDataReady = false;
    uint16_t error = _scd4x.getDataReadyFlag(isDataReady);
    if (error) {
        errorToString(error, _errorMessage, 256);
        log_w("Error trying to execute getDataReadyFlag(): %s", _errorMessage);
        return false;
    }
    if (!isDataReady) {
        return false;
    }

    auto next = scd40;
    error = _scd4x.readMeasurement(next.co2, next.temperature, next.humidity);
    if (error) {
        errorToString(error, _errorMessage, 256);
        log_w("Error trying to execute readMeasurement(): %s", _errorMessage);
        return false;
    } else if (next.co2 == 0 || !isfinite(next.temperature) ||
               !isfinite(next.humidity) || next.humidity < 0 || next.humidity > 100) {
        log_w("Invalid sample detected, skipping.");
        return false;
    } else {
        scd40 = next;
        scd40Fresh = true;
        log_d("SCD40 Measurement Result:");
        log_d("  Co2: %d ppm", scd40.co2);
        log_d("  Temperature: %f °C", scd40.temperature);
        log_d("  Humidity: %f %RH", scd40.humidity);
        return true;
    }
    return false;
}


bool Sensor::getSEN55MeasurementResult() {
    sen55Fresh = false;
    bool ready = false;
    uint16_t readyError = _sen5x.readDataReady(ready);
    if (readyError) {
        errorToString(readyError, _errorMessage, sizeof(_errorMessage));
        log_w("SEN55 readDataReady failed: %s", _errorMessage);
        return false;
    }
    if (!ready) return false;
    auto next = sen55;
    // Read Measurement SEN55
    uint16_t error = _sen5x.readMeasuredValues(
        next.massConcentrationPm1p0,
        next.massConcentrationPm2p5,
        next.massConcentrationPm4p0,
        next.massConcentrationPm10p0,
        next.ambientHumidity,
        next.ambientTemperature,
        next.vocIndex,
        next.noxIndex
    );

    if (error) {
        errorToString(error, _errorMessage, 256);
        log_w("Error trying to execute readMeasuredValues(): %s", _errorMessage);
        return false;
    } else {
        // Gas indices may be NaN during warmup; missing PM data means that
        // this measurement is not yet usable for the main sensor display.
        if (!isfinite(next.massConcentrationPm1p0) || next.massConcentrationPm1p0 < 0 ||
            !isfinite(next.massConcentrationPm2p5) || next.massConcentrationPm2p5 < 0 ||
            !isfinite(next.massConcentrationPm4p0) || next.massConcentrationPm4p0 < 0 ||
            !isfinite(next.massConcentrationPm10p0) || next.massConcentrationPm10p0 < 0) {
            log_w("SEN55 PM values unavailable; waiting for usable measurement");
            return false;
        }
        sen55 = next;
        sen55Fresh = true;
        log_d("SEN55 Measurement Result:");
        log_d("  PM1.0: %f µg/m³", sen55.massConcentrationPm1p0);
        log_d("  PM2.5: %f µg/m³", sen55.massConcentrationPm2p5);
        log_d("  PM4.0: %f µg/m³", sen55.massConcentrationPm4p0);
        log_d("  PM10.0: %f µg/m³", sen55.massConcentrationPm10p0);
        if (isnan(sen55.ambientHumidity)) {
            log_d("  AmbientHumidity: n/a");
        } else {
            log_d("  AmbientHumidity: %f %RH",sen55.ambientHumidity);
        }
        if (isnan(sen55.ambientTemperature)) {
            log_d("  AmbientTemperature: n/a");
        } else {
            log_d("  AmbientTemperature: %f °C", sen55.ambientTemperature);
        }

        if (isnan(sen55.vocIndex)) {
            log_d("  VOC Index: n/a");
        } else {
            log_d("  VOC Index: %f", sen55.vocIndex);
        }

        if (isnan(sen55.noxIndex)) {
            log_d("  NOx Index: n/a");
        } else {
            log_d("  NOx Index: %f", sen55.noxIndex);
        }
        return true;
    }
    return false;
}


void Sensor::logSEN55Diagnostics() {
    uint32_t deviceStatus = 0;
    // Read only: do not clear sticky error bits or reset the sensor.
    const uint16_t statusError = _sen5x.readDeviceStatus(deviceStatus);
    int16_t rawHumidity = 0, rawTemperature = 0;
    uint16_t rawVoc = 0xffff, rawNox = 0xffff;
    const uint16_t rawError = _sen5x.readMeasuredRawValues(rawHumidity, rawTemperature, rawVoc, rawNox);
    if (_senProductName[0] == 0) {
        if (_sen5x.getProductName(_senProductName, sizeof(_senProductName))) _senProductName[0] = 0;
        _senProductName[sizeof(_senProductName) - 1] = 0;
    }
    log_i("SEN55_DIAG: status=0x%08lX status_error=%u raw_error=%u raw_nox=%u raw_voc=%u uptime_s=%lu model=%s firmware=%s",
          (unsigned long)deviceStatus, statusError, rawError, rawNox, rawVoc,
          (unsigned long)(millis() / 1000UL), _senProductName[0] ? (const char*)_senProductName : "unknown", APP_VERSION);
}

void Sensor::getBatteryVoltageRaw() {
    esp_adc_cal_characteristics_t adc_chars;
    esp_adc_cal_characterize(
        ADC_UNIT_1,
        ADC_ATTEN_DB_11,
        ADC_WIDTH_BIT_12,
        1100,
        &adc_chars
    );
    battery.raw = esp_adc_cal_raw_to_voltage(analogRead(BAT_ADC_PIN), &adc_chars);
}


void Sensor::getTimeString() {
    time_t now = ::time(nullptr);
    struct tm local = {};
    localtime_r(&now, &local);
    strftime(this->time.time, sizeof(this->time.time), "%H:%M", &local);
}


void Sensor::getDateString() {
    time_t now = ::time(nullptr);
    struct tm local = {};
    localtime_r(&now, &local);
    strftime(this->time.date, sizeof(this->time.date), "%d.%m.%Y", &local);
}
