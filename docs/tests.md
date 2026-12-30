# Integration tests

The simulator is tested with the official [pico-examples](https://github.com/raspberrypi/pico-examples) and with a few examples added in `tests/pico_examples_patches`.
The lists used by the test runner are `tests/tests.yaml` (RP2040) and `tests/tests_rp2350.yaml` (RP2350), update this page together with them.

✅ tested, — no test on this chip

## pico-examples

| Example | RP2040 | RP2350 | Notes |
| :--- | :---: | :---: | :--- |
| [adc/adc_console](https://github.com/raspberrypi/pico-examples/tree/master/adc/adc_console) | ✅ | — |  |
| [adc/dma_capture](https://github.com/raspberrypi/pico-examples/tree/master/adc/dma_capture) | ✅ | — |  |
| [adc/hello_adc](https://github.com/raspberrypi/pico-examples/tree/master/adc/hello_adc) | ✅ | — |  |
| [adc/joystick_display](https://github.com/raspberrypi/pico-examples/tree/master/adc/joystick_display) | ✅ | — |  |
| [adc/microphone_adc](https://github.com/raspberrypi/pico-examples/tree/master/adc/microphone_adc) | ✅ | — |  |
| [adc/onboard_temperature](https://github.com/raspberrypi/pico-examples/tree/master/adc/onboard_temperature) | ✅ | — |  |
| [adc/read_vsys](https://github.com/raspberrypi/pico-examples/tree/master/adc/read_vsys) | ✅ | — |  |
| [blink](https://github.com/raspberrypi/pico-examples/tree/master/blink) | ✅ | ✅ |  |
| [clocks/detached_clk_peri](https://github.com/raspberrypi/pico-examples/tree/master/clocks/detached_clk_peri) | ✅ | — |  |
| [clocks/hello_48MHz](https://github.com/raspberrypi/pico-examples/tree/master/clocks/hello_48MHz) | ✅ | ✅ |  |
| [clocks/hello_gpout](https://github.com/raspberrypi/pico-examples/tree/master/clocks/hello_gpout) | ✅ | — |  |
| [clocks/hello_resus](https://github.com/raspberrypi/pico-examples/tree/master/clocks/hello_resus) | ✅ | — |  |
| [divider/hello_divider](https://github.com/raspberrypi/pico-examples/tree/master/divider) | ✅ | ✅ |  |
| [dma/control_blocks](https://github.com/raspberrypi/pico-examples/tree/master/dma/control_blocks) | ✅ | — |  |
| [dma/hello_dma](https://github.com/raspberrypi/pico-examples/tree/master/dma/hello_dma) | ✅ | — |  |
| [dma/sniff_crc](https://github.com/raspberrypi/pico-examples/tree/master/dma/sniff_crc) | ✅ | — |  |
| [flash/nuke](https://github.com/raspberrypi/pico-examples/tree/master/flash/nuke) | ✅ | — |  |
| [flash/program](https://github.com/raspberrypi/pico-examples/tree/master/flash/program) | ✅ | — |  |
| [flash/ssi_dma](https://github.com/raspberrypi/pico-examples/tree/master/flash/ssi_dma) | ✅ | — |  |
| [gpio/hello_7segment](https://github.com/raspberrypi/pico-examples/tree/master/gpio/hello_7segment) | ✅ | — |  |
| [gpio/hello_gpio_irq](https://github.com/raspberrypi/pico-examples/tree/master/gpio/hello_gpio_irq) | ✅ | ✅ |  |
| [hello_world/serial](https://github.com/raspberrypi/pico-examples/tree/master/hello_world/serial) | ✅ | ✅ |  |
| [i2c/bmp280_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/bmp280_i2c) | ✅ | — |  |
| [i2c/bus_scan](https://github.com/raspberrypi/pico-examples/tree/master/i2c/bus_scan) | ✅ | — |  |
| [i2c/ht16k33_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/ht16k33_i2c) | ✅ | — |  |
| [i2c/lcd_1602_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/lcd_1602_i2c) | ✅ | — |  |
| [i2c/lis3dh_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/lis3dh_i2c) | ✅ | — |  |
| [i2c/mcp9808_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/mcp9808_i2c) | ✅ | — |  |
| [i2c/mma8451_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/mma8451_i2c) | ✅ | — |  |
| [i2c/mpl3115a2_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/mpl3115a2_i2c) | ✅ | — |  |
| [i2c/mpu6050_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/mpu6050_i2c) | ✅ | — |  |
| [i2c/pa1010d_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/pa1010d_i2c) | ✅ | — |  |
| [i2c/pcf8523_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/pcf8523_i2c) | ✅ | — |  |
| [i2c/slave_mem_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/slave_mem_i2c) | ✅ | — |  |
| [i2c/ssd1306_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/ssd1306_i2c) | ✅ | — |  |
| [multicore/hello_multicore](https://github.com/raspberrypi/pico-examples/tree/master/multicore/hello_multicore) | ✅ | ✅ |  |
| [multicore/multicore_doorbell](https://github.com/raspberrypi/pico-examples/tree/master/multicore/multicore_doorbell) | — | ✅ |  |
| [multicore/multicore_fifo_irqs](https://github.com/raspberrypi/pico-examples/tree/master/multicore/multicore_fifo_irqs) | ✅ | — |  |
| [multicore/multicore_runner](https://github.com/raspberrypi/pico-examples/tree/master/multicore/multicore_runner) | ✅ | ✅ |  |
| [multicore/multicore_runner_queue](https://github.com/raspberrypi/pico-examples/tree/master/multicore/multicore_runner_queue) | ✅ | ✅ |  |
| [pio/addition](https://github.com/raspberrypi/pico-examples/tree/master/pio/addition) | ✅ | — |  |
| [pio/clocked_input](https://github.com/raspberrypi/pico-examples/tree/master/pio/clocked_input) | ✅ | — |  |
| [pio/differential_manchester](https://github.com/raspberrypi/pico-examples/tree/master/pio/differential_manchester) | ✅ | — |  |
| [pio/hello_pio](https://github.com/raspberrypi/pico-examples/tree/master/pio/hello_pio) | ✅ | — |  |
| [pio/i2c](https://github.com/raspberrypi/pico-examples/tree/master/pio/i2c) | ✅ | — | bus scan only |
| [pio/manchester_encoding](https://github.com/raspberrypi/pico-examples/tree/master/pio/manchester_encoding) | ✅ | — |  |
| [pio/pio_blink](https://github.com/raspberrypi/pico-examples/tree/master/pio/pio_blink) | ✅ | — |  |
| [pio/spi](https://github.com/raspberrypi/pico-examples/tree/master/pio/spi) | ✅ | — | loopback only |
| [timer/hello_timer](https://github.com/raspberrypi/pico-examples/tree/master/timer/hello_timer) | ✅ | ✅ |  |
| [timer/timer_lowlevel](https://github.com/raspberrypi/pico-examples/tree/master/timer/timer_lowlevel) | ✅ | ✅ |  |
| [watchdog/hello_watchdog](https://github.com/raspberrypi/pico-examples/tree/master/watchdog/hello_watchdog) | ✅ | ✅ |  |

`pio/manchester_encoding`, `pio/spi` and `pio/i2c` are tested together in `tests/testcases/pio/examples`.

## Tests added in this repository

| Test | RP2040 | RP2350 |
| :--- | :---: | :---: |
| [blink_simple](../tests/testcases/blink_simple) | ✅ | — |
| [button](../tests/testcases/button) | ✅ | — |
| [dma/dreq_with_ring](../tests/testcases/dma/dreq_with_ring) | ✅ | — |
| [dma/ring_tests](../tests/testcases/dma/ring_tests) | ✅ | — |
| [dma/sniff_crc16](../tests/testcases/dma/sniff_crc16) | ✅ | — |
| [dma/sniff_crc16r](../tests/testcases/dma/sniff_crc16r) | ✅ | — |
| [dma/sniff_crc32](../tests/testcases/dma/sniff_crc32) | ✅ | — |
| [dma/sniff_even](../tests/testcases/dma/sniff_even) | ✅ | — |
| [dma/sniff_sum](../tests/testcases/dma/sniff_sum) | ✅ | — |
| [gpio/gpio_level_first](../tests/testcases/gpio/gpio_level_first) | ✅ | ✅ |
| [multicore/sio_regression](../tests/testcases/multicore/sio_regression) | ✅ | — |

## Not tested

These examples have no enabled test. Many of them need a peripheral that is not simulated yet.

| Category | Examples |
| :--- | :--- |
| dma | [channel_irq](https://github.com/raspberrypi/pico-examples/tree/master/dma/channel_irq) |
| flash | [cache_perfctr](https://github.com/raspberrypi/pico-examples/tree/master/flash/cache_perfctr), [xip_stream](https://github.com/raspberrypi/pico-examples/tree/master/flash/xip_stream) |
| gpio | [dht_sensor](https://github.com/raspberrypi/pico-examples/tree/master/gpio/dht_sensor) |
| hello_world | [usb](https://github.com/raspberrypi/pico-examples/tree/master/hello_world/usb) |
| interp | [hello_interp](https://github.com/raspberrypi/pico-examples/tree/master/interp/hello_interp) |
| pio | [apa102](https://github.com/raspberrypi/pico-examples/tree/master/pio/apa102), [hub75](https://github.com/raspberrypi/pico-examples/tree/master/pio/hub75), [ir_nec](https://github.com/raspberrypi/pico-examples/tree/master/pio/ir_nec), [logic_analyser](https://github.com/raspberrypi/pico-examples/tree/master/pio/logic_analyser), [onewire](https://github.com/raspberrypi/pico-examples/tree/master/pio/onewire), [pwm](https://github.com/raspberrypi/pico-examples/tree/master/pio/pwm), [quadrature_encoder](https://github.com/raspberrypi/pico-examples/tree/master/pio/quadrature_encoder), [squarewave](https://github.com/raspberrypi/pico-examples/tree/master/pio/squarewave), [st7789_lcd](https://github.com/raspberrypi/pico-examples/tree/master/pio/st7789_lcd), [uart_rx](https://github.com/raspberrypi/pico-examples/tree/master/pio/uart_rx), [uart_tx](https://github.com/raspberrypi/pico-examples/tree/master/pio/uart_tx), [ws2812](https://github.com/raspberrypi/pico-examples/tree/master/pio/ws2812) |
| pwm | [hello_pwm](https://github.com/raspberrypi/pico-examples/tree/master/pwm/hello_pwm), [led_fade](https://github.com/raspberrypi/pico-examples/tree/master/pwm/led_fade), [measure_duty_cycle](https://github.com/raspberrypi/pico-examples/tree/master/pwm/measure_duty_cycle) |
| reset | [hello_reset](https://github.com/raspberrypi/pico-examples/tree/master/reset/hello_reset) |
| rtc | [hello_rtc](https://github.com/raspberrypi/pico-examples/tree/master/rtc/hello_rtc), [rtc_alarm](https://github.com/raspberrypi/pico-examples/tree/master/rtc/rtc_alarm), [rtc_alarm_repeat](https://github.com/raspberrypi/pico-examples/tree/master/rtc/rtc_alarm_repeat) |
| spi | [bme280_spi](https://github.com/raspberrypi/pico-examples/tree/master/spi/bme280_spi), [max7219_32x8_spi](https://github.com/raspberrypi/pico-examples/tree/master/spi/max7219_32x8_spi), [max7219_8x7seg_spi](https://github.com/raspberrypi/pico-examples/tree/master/spi/max7219_8x7seg_spi), [mpu9250_spi](https://github.com/raspberrypi/pico-examples/tree/master/spi/mpu9250_spi), [spi_dma](https://github.com/raspberrypi/pico-examples/tree/master/spi/spi_dma), [spi_flash](https://github.com/raspberrypi/pico-examples/tree/master/spi/spi_flash), [spi_master_slave](https://github.com/raspberrypi/pico-examples/tree/master/spi/spi_master_slave) |
| system | [hello_double_tap](https://github.com/raspberrypi/pico-examples/tree/master/system/hello_double_tap), [narrow_io_write](https://github.com/raspberrypi/pico-examples/tree/master/system/narrow_io_write), [unique_board_id](https://github.com/raspberrypi/pico-examples/tree/master/system/unique_board_id) |
| timer | [periodic_sampler](https://github.com/raspberrypi/pico-examples/tree/master/timer/periodic_sampler) |
| usb | [device](https://github.com/raspberrypi/pico-examples/tree/master/usb/device), [dual](https://github.com/raspberrypi/pico-examples/tree/master/usb/dual), [host](https://github.com/raspberrypi/pico-examples/tree/master/usb/host) |
