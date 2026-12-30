# Missing features and tests

What is implemented is in [peripherals](peripherals/README.md), what is tested in [tests.md](tests.md).

## Peripherals

| Missing on | Peripherals |
| :--- | :--- |
| Both chips | USB, PWM, SysInfo, SysConfig, interpolators of the SIO |
| RP2040 | RTC, reset of cores by the PSM, DMA and slave mode of [I2C](peripherals/i2c.md) |
| RP2350 | DMA, PIO, SPI, I2C, ADC, PSM, QMI, OTP, POWMAN, HSTX, TRNG, SHA-256, double coprocessor arithmetic, start of the firmware by the bootrom, RISC-V cores, GPIO30-47 |

## pico-examples without a test

### They need something that is not simulated

| Missing | Examples |
| :--- | :--- |
| USB | [hello_world/usb](https://github.com/raspberrypi/pico-examples/tree/master/hello_world/usb), [usb/device](https://github.com/raspberrypi/pico-examples/tree/master/usb/device), [usb/dual](https://github.com/raspberrypi/pico-examples/tree/master/usb/dual), [usb/host](https://github.com/raspberrypi/pico-examples/tree/master/usb/host) |
| PWM | [pwm/hello_pwm](https://github.com/raspberrypi/pico-examples/tree/master/pwm/hello_pwm), [pwm/led_fade](https://github.com/raspberrypi/pico-examples/tree/master/pwm/led_fade), [pwm/measure_duty_cycle](https://github.com/raspberrypi/pico-examples/tree/master/pwm/measure_duty_cycle) |
| RTC | [rtc/hello_rtc](https://github.com/raspberrypi/pico-examples/tree/master/rtc/hello_rtc), [rtc/rtc_alarm](https://github.com/raspberrypi/pico-examples/tree/master/rtc/rtc_alarm), [rtc/rtc_alarm_repeat](https://github.com/raspberrypi/pico-examples/tree/master/rtc/rtc_alarm_repeat) |
| Interpolators | [interp/hello_interp](https://github.com/raspberrypi/pico-examples/tree/master/interp/hello_interp) |
| XIP cache and streaming | [flash/cache_perfctr](https://github.com/raspberrypi/pico-examples/tree/master/flash/cache_perfctr), [flash/xip_stream](https://github.com/raspberrypi/pico-examples/tree/master/flash/xip_stream) |
| HSTX | [hstx/dvi_out_hstx_encoder](https://github.com/raspberrypi/pico-examples/tree/master/hstx/dvi_out_hstx_encoder), [hstx/spi_lcd](https://github.com/raspberrypi/pico-examples/tree/master/hstx/spi_lcd) |
| OTP | [otp/hello_otp](https://github.com/raspberrypi/pico-examples/tree/master/otp/hello_otp) |
| SHA-256 | [sha/sha256](https://github.com/raspberrypi/pico-examples/tree/master/sha/sha256), [sha/mbedtls_sha256](https://github.com/raspberrypi/pico-examples/tree/master/sha/mbedtls_sha256) |
| Double coprocessor | [dcp/hello_dcp](https://github.com/raspberrypi/pico-examples/tree/master/dcp/hello_dcp) |
| Bootrom of RP2350 | [bootloaders/encrypted](https://github.com/raspberrypi/pico-examples/tree/master/bootloaders/encrypted), [system/boot_info](https://github.com/raspberrypi/pico-examples/tree/master/system/boot_info) |
| Wireless chip of Pico W | [pico_w/bt](https://github.com/raspberrypi/pico-examples/tree/master/pico_w/bt), [pico_w/wifi](https://github.com/raspberrypi/pico-examples/tree/master/pico_w/wifi) |

### Not checked yet

Nobody has checked if they work. Some of them need a model of an external device.

| Category | Examples |
| :--- | :--- |
| dma | [dma/channel_irq](https://github.com/raspberrypi/pico-examples/tree/master/dma/channel_irq) |
| flash | [flash/runtime_flash_permissions](https://github.com/raspberrypi/pico-examples/tree/master/flash/runtime_flash_permissions) |
| freertos | [freertos/hello_freertos](https://github.com/raspberrypi/pico-examples/tree/master/freertos/hello_freertos) |
| gpio | [gpio/dht_sensor](https://github.com/raspberrypi/pico-examples/tree/master/gpio/dht_sensor) |
| pio | [pio/apa102](https://github.com/raspberrypi/pico-examples/tree/master/pio/apa102), [pio/hub75](https://github.com/raspberrypi/pico-examples/tree/master/pio/hub75), [pio/ir_nec](https://github.com/raspberrypi/pico-examples/tree/master/pio/ir_nec), [pio/logic_analyser](https://github.com/raspberrypi/pico-examples/tree/master/pio/logic_analyser), [pio/onewire](https://github.com/raspberrypi/pico-examples/tree/master/pio/onewire), [pio/pwm](https://github.com/raspberrypi/pico-examples/tree/master/pio/pwm), [pio/quadrature_encoder](https://github.com/raspberrypi/pico-examples/tree/master/pio/quadrature_encoder), [pio/quadrature_encoder_substep](https://github.com/raspberrypi/pico-examples/tree/master/pio/quadrature_encoder_substep), [pio/squarewave](https://github.com/raspberrypi/pico-examples/tree/master/pio/squarewave), [pio/st7789_lcd](https://github.com/raspberrypi/pico-examples/tree/master/pio/st7789_lcd), [pio/uart_rx](https://github.com/raspberrypi/pico-examples/tree/master/pio/uart_rx), [pio/uart_tx](https://github.com/raspberrypi/pico-examples/tree/master/pio/uart_tx), [pio/ws2812](https://github.com/raspberrypi/pico-examples/tree/master/pio/ws2812) |
| reset | [reset/hello_reset](https://github.com/raspberrypi/pico-examples/tree/master/reset/hello_reset) |
| spi | [spi/bme280_spi](https://github.com/raspberrypi/pico-examples/tree/master/spi/bme280_spi), [spi/max7219_32x8_spi](https://github.com/raspberrypi/pico-examples/tree/master/spi/max7219_32x8_spi), [spi/max7219_8x7seg_spi](https://github.com/raspberrypi/pico-examples/tree/master/spi/max7219_8x7seg_spi), [spi/mpu9250_spi](https://github.com/raspberrypi/pico-examples/tree/master/spi/mpu9250_spi), [spi/spi_dma](https://github.com/raspberrypi/pico-examples/tree/master/spi/spi_dma), [spi/spi_flash](https://github.com/raspberrypi/pico-examples/tree/master/spi/spi_flash), [spi/spi_master_slave](https://github.com/raspberrypi/pico-examples/tree/master/spi/spi_master_slave) |
| system | [system/hello_double_tap](https://github.com/raspberrypi/pico-examples/tree/master/system/hello_double_tap), [system/narrow_io_write](https://github.com/raspberrypi/pico-examples/tree/master/system/narrow_io_write), [system/rand](https://github.com/raspberrypi/pico-examples/tree/master/system/rand), [system/unique_board_id](https://github.com/raspberrypi/pico-examples/tree/master/system/unique_board_id) |
| timer | [timer/periodic_sampler](https://github.com/raspberrypi/pico-examples/tree/master/timer/periodic_sampler) |
| uart | [uart/hello_uart](https://github.com/raspberrypi/pico-examples/tree/master/uart/hello_uart), [uart/lcd_uart](https://github.com/raspberrypi/pico-examples/tree/master/uart/lcd_uart), [uart/uart_advanced](https://github.com/raspberrypi/pico-examples/tree/master/uart/uart_advanced) |
| other | [binary_info/blink_any](https://github.com/raspberrypi/pico-examples/tree/master/binary_info/blink_any), [binary_info/hello_anything](https://github.com/raspberrypi/pico-examples/tree/master/binary_info/hello_anything), [picoboard/blinky](https://github.com/raspberrypi/pico-examples/tree/master/picoboard/blinky), [picoboard/button](https://github.com/raspberrypi/pico-examples/tree/master/picoboard/button), [universal/hello_universal](https://github.com/raspberrypi/pico-examples/tree/master/universal/hello_universal), [universal/wrapper](https://github.com/raspberrypi/pico-examples/tree/master/universal/wrapper) |

## Tests that are not enabled

These directories are not in `tests/tests.yaml` because the tests do not work:

- `tests/testcases/pio/pwm` and `tests/testcases/pio/quadrature_encoder` are copies of `hello_pio` and include a script that does not exist
- `tests/testcases/adc/adc_capture` loads an example that pico-examples does not have

## Adding a peripheral

1. Write the model in `emulation/peripherals/<name>/`.
2. Add the file to `emulation/Peripherals.csproj` and `cores/initialize_peripherals_source.resc`.
3. Register it in `cores/rp2040.repl` or `cores/rp2350a.repl` with its address, interrupts and DMA requests.
4. Add unit tests in `tests/unit/<name>/` and update [peripherals](peripherals/README.md).

## Adding a test

1. Create `tests/testcases/<category>/<name>/` with a `.resc` and a `.robot` file. Tests of RP2350 are in `tests/testcases/rp2350`.
2. Add the `.robot` file to `tests/tests.yaml` (RP2040) or `tests/tests_rp2350.yaml` (RP2350).
3. Update [tests.md](tests.md).
