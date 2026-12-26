#pragma once
// 电池电量检测：复用板载 USB_IN 分压，不需要额外焊电阻。
//
// 官方原理图里 PR1/PR2 是 100kΩ/100kΩ，从 VBUS 分压到 GND，中点网络 USB_IN
// 接 GPIO3（ADC1_CH2）。所以：
//   插 USB 时  VBUS = 5V            -> GPIO3 ≈ 2.5V，只能判「充电中」，测不到电池
//   电池供电   VBUS = Vbat - Vf     -> GPIO3 = (Vbat - Vf) / 2，Vf 是 BAT60B 压降
// 反推：Vbat = GPIO3 * 2 + Vf（Vf 用 BATTERY_DIODE_DROP_MV 近似补偿）。
//
// 精度说明：BAT60B 的压降随负载电流变化（Wi-Fi 发射时明显变大），因此只在
// 空闲时采样，且结果只作档位参考，不能当精确的电量计。需要精确测量时，
// 另用 B+ -> 100k -> GPIO1 -> 100k -> GND 外接分压，见 docs/WIRING.md。

#include <Arduino.h>

#include <stdint.h>

#include "airmic_config.h"

class BatteryMonitor {
public:
    void begin();

    /// 只在空闲时采样（录音 / 网页上传 / 按键期间负载会改变二极管压降）。
    /// 每 BATTERY_POLL_MS 更新一次，忙时直接跳过，不阻塞主循环。
    void update(uint32_t now, bool idle);

    bool     valid()      const { return _valid; }       // 读数在合理范围内
    bool     usbPlugged() const { return _usb; }         // 插着 USB（充电中）
    uint32_t senseMv()    const { return _senseMv; }    // GPIO3 上的分压电压
    uint32_t voltageMv()  const { return _vbatMv; }     // 反推的电池电压（充电中为 0）
    uint8_t  percent()    const { return _percent; }    // 0..100（充电中 / 无效为 0）
    const char* levelName() const;

private:
    uint32_t readSenseMv();
    static uint8_t voltageToPercent(uint32_t mv);

    uint32_t _lastPollMs = 0;
    uint32_t _senseMv    = 0;
    uint32_t _vbatMv     = 0;
    uint8_t  _percent    = 0;
    bool     _valid      = false;
    bool     _usb        = false;
};

extern BatteryMonitor battery;
