#include "battery_monitor.h"

#include <Arduino.h>

BatteryMonitor battery;

namespace {

// 单节锂电静置电压 -> 剩余电量，分段线性近似（放电曲线非线性）。
// 只用于给档位参考；充电中或读数无效时不调用。
struct Point { uint32_t mv; uint8_t pct; };
constexpr Point kCurve[] = {
    {3400,   0}, {3650,  10}, {3750,  25}, {3850,  50},
    {3950,  75}, {4050,  90}, {4200, 100},
};
constexpr size_t kCurveLen = sizeof(kCurve) / sizeof(kCurve[0]);

}  // namespace

void BatteryMonitor::begin() {
    analogReadResolution(12);
    // GPIO3 满量程约 2.5V（插 USB），11dB 衰减覆盖到 3.3V。
    analogSetAttenuation(ADC_11db);
    _lastPollMs = millis() - BATTERY_POLL_MS;  // 启动后马上采一次
}

uint32_t BatteryMonitor::readSenseMv() {
    // 100k/100k 分压输出阻抗约 50kΩ，ADC 采样电容充电慢：
    // 丢掉前 2 次，再多次平均，抑制 Wi-Fi 与 USB 带来的抖动。
    uint32_t sum = 0;
    for (size_t i = 0; i < BATTERY_SAMPLES + 2; ++i) {
        const uint32_t mv = analogReadMilliVolts(PIN_BATTERY_SENSE);
        if (i >= 2) {
            sum += mv;
        }
        delayMicroseconds(300);
    }
    return sum / BATTERY_SAMPLES;
}

uint8_t BatteryMonitor::voltageToPercent(uint32_t mv) {
    if (mv <= kCurve[0].mv) {
        return 0;
    }
    for (size_t i = 1; i < kCurveLen; ++i) {
        if (mv <= kCurve[i].mv) {
            const uint32_t span  = kCurve[i].mv - kCurve[i - 1].mv;
            const uint32_t off   = mv - kCurve[i - 1].mv;
            const uint32_t pspan = kCurve[i].pct - kCurve[i - 1].pct;
            return static_cast<uint8_t>(kCurve[i - 1].pct + off * pspan / span);
        }
    }
    return 100;
}

void BatteryMonitor::update(uint32_t now, bool idle) {
    if (!idle || (now - _lastPollMs) < BATTERY_POLL_MS) {
        return;
    }
    _lastPollMs = now;

    _senseMv = readSenseMv();
    _valid   = _senseMv >= BATTERY_SENSE_MIN_MV &&
               _senseMv <= BATTERY_SENSE_MAX_MV;
    _usb     = _valid &&
               static_cast<uint32_t>(_senseMv * BATTERY_DIVIDER * BATTERY_CALIBRATION)
                   >= BATTERY_USB_MIN_MV;

    _vbatMv  = 0;
    _percent = 0;
    if (!_valid || _usb) {
        return;  // 未接电池 / 浮空，或正在充电（VBUS 恒 5V，测不到电池）
    }

    // VBUS = 电池电压 - BAT60B 压降；分压后 GPIO3 = VBUS / 2。
    uint32_t mv = static_cast<uint32_t>(
        _senseMv * BATTERY_DIVIDER * BATTERY_CALIBRATION) + BATTERY_DIODE_DROP_MV;
    if (mv > 4200) {
        mv = 4200;
    }
    _vbatMv  = mv;
    _percent = voltageToPercent(mv);
}

const char* BatteryMonitor::levelName() const {
    if (!_valid)  return "未知";
    if (_usb)     return "充电中";
    if (_percent >= 75) return "高";
    if (_percent >= 40) return "中";
    if (_percent >= 10) return "低";
    return "极低";
}
