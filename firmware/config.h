#pragma once

#define USER_BTN_A 0
#define USER_BTN_B 8

#define POWER_HOLD 46
#define BUZZER_PIN 9

#define GROVE_SDA 13
#define GROVE_SCL 15

#define I2C1_SDA_PIN 11
#define I2C1_SCL_PIN 12

#define BAT_ADC_PIN 14

#define SEN55_POWER_EN 10

#define USER_BUTTON_POWER 42

#define EPD_MOSI 6
#define EPD_MISO -1
#define EPD_SCLK 5
#define EPD_DC   3
#define EPD_FREQ 40000000

#define EPD_CS   4
#define EPD_RST  2
#define EPD_BUSY 1

#define APP_VERSION "0.3.4-sen55-diag"
#define AIRQ_WIFI_SETUP_TIMEOUT_SECONDS 20
#define AIRQ_TIMEZONE "CET-1CEST,M3.5.0/2,M10.5.0/3"
// Read both sensors and refresh the main view every 10 seconds.
#define AIRQ_SENSOR_REFRESH_SECONDS 10
#define AIRQ_SENSOR_START_TIMEOUT_MS 8000UL
#define AIRQ_UPLOAD_RETRY_DELAY_MS 3000UL
#define AIRQ_HTTP_TIMEOUT_MS 2000

#define FORMAT_FILESYSTEM false
#define FILESYSTEM LittleFS

/* Number of retries for ezdata failed data upload
 *
 * ezdata上传数据失败的重试次数
 */
#define EZDATA_UPLOAD_RETRY_COUNT 3

/* EzData HTTP request/response trace logging (0=off, 1=on)
 *
 * EzData HTTP 完整报文调试日志开关
 */
#ifndef EZDATA_HTTP_DEBUG
#define EZDATA_HTTP_DEBUG 0
#endif

/* AirQ shutdown timeout in wake state, unit is seconds
 *
 * AirQ在唤醒状态下的关机超时时间，单位是秒
 */
// Continuous-operation comparison: do not cycle HOLD, program RTC wakeup,
// or enter deep sleep. Set to 1 to restore the original shutdown behavior.
#define AIRQ_AUTO_SHUTDOWN 0
#define AIRQ_SHUTDOWN_TIMEOUT 10

/* WiFi connection timeout, unit is seconds
 *
 * WiFi连接超时时间，单位是秒
 */
#define WIFI_CONNECT_TIMEOUT 10
