/*
 * examples.js
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Boards for pico-examples, shown in the projects panel. The page places the parts itself.
//
//   elf    firmware in the build folder of pico-examples, without .elf. Also the id, never rename it
//   cat    place in the tree
//   chips  chips on which the simulation runs it
//   parts  what is wired to the Pico: kind (see models.js and KIND in index.html), name, pins, settings
//   links  wires between pins of the Pico: [output, input]
//   term   width of the terminal in grid steps, for long lines
//   try    what to do or to look at, shown when it opens
//
// A Serial part on GP0 and GP1 is added to each one, unless it has serial: false.
const EXAMPLES = (() => {
  const both = ['rp2040', 'rp2350'], pico = ['rp2040'], pico2 = ['rp2350'];
  const i2c = (kind, more = {}) => ({ kind, name: kind + '_1', pins: { SDA: 4, SCL: 5 }, ...more });
  const led = (name, pin, color) => ({ kind: 'led', name, color, pins: { A: pin } });
  const button = (name, pin, low, key = '1') => ({ kind: 'button', name, pins: { S: pin }, low, key });
  const pot = (name, pin) => ({ kind: 'pot', name, pins: { OUT: pin } });
  const list = [];
  const add = (cat, chips, elf, title, about, parts = [], more = {}) => list.push({ cat, chips, elf, title, about, parts, ...more });

  add('First steps', both, 'blink/blink', 'Blink', 'The LED of the Pico', [], { serial: false });
  add('First steps', both, 'hello_world/serial/hello_serial', 'Hello serial', 'Text on the default UART');
  add('First steps', both, 'button/button', 'Button', 'A button turns the LED on', [button('button', 4, false)],
    { serial: false, try: 'Press the button or key 1: the LED of the Pico lights.' });

  add('GPIO', both, 'gpio/hello_7segment/hello_7segment', '7-segment counter', 'Counts down, or up while the button is held',
    [{ kind: 'seg1', name: 'digit', pins: { A: 2, B: 3, C: 4, D: 5, E: 6, F: 7, G: 8 }, low: true }, button('down', 9, true)],
    { try: 'Hold the button or key 1 to count up. The program prints that it counts down, but its code does the opposite.' });
  add('GPIO', both, 'gpio/hello_gpio_irq/hello_gpio_irq', 'GPIO interrupt', 'Prints each edge on GP2', [button('button', 2, true)],
    { try: 'Press the button or key 1: the terminal shows the edges.' });

  add('UART', both, 'uart/hello_uart/hello_uart', 'Hello UART', 'The smallest use of a UART');
  add('UART', both, 'uart/uart_advanced/uart_advanced', 'UART interrupts', 'Sends back each character plus one', [],
    { try: 'Type in the terminal: a comes back as b.' });

  add('ADC', both, 'adc/hello_adc/hello_adc', 'Hello ADC', 'Voltage on GP26', [pot('voltage', 26)],
    { try: 'Turn the mouse wheel over the potentiometer to change its voltage.' });
  add('ADC', both, 'adc/joystick_display/joystick_display', 'Joystick', 'Two axes drawn as bars in the terminal', [pot('x', 26), pot('y', 27)],
    { term: 44, try: 'Turn the mouse wheel over a potentiometer to change its voltage.' });
  add('ADC', both, 'adc/microphone_adc/microphone_adc', 'Microphone', 'Samples of GP26', [pot('sound', 26)]);
  add('ADC', both, 'adc/adc_console/adc_console', 'ADC console', 'Commands to select and read a channel', [pot('voltage', 26)],
    { try: 'Type c0 to select channel 0 and s to read it.' });
  add('ADC', both, 'adc/onboard_temperature/onboard_temperature', 'Chip temperature', 'The sensor inside the chip');

  add('I2C/Displays', pico, 'i2c/ssd1306_i2c/ssd1306_i2c', 'OLED display', 'Pictures and text on SSD1306', [i2c('ssd1306_32')]);
  add('I2C/Displays', pico, 'i2c/lcd_1602_i2c/lcd_1602_i2c', 'LCD 16×2', 'Text on a character display', [i2c('lcd1602')], { serial: false });
  add('I2C/Displays', pico, 'i2c/ht16k33_i2c/ht16k33_i2c', 'Alphanumeric display', 'Text on 14-segment digits', [i2c('ht16k33')]);
  const change = { try: 'Select the sensor and change what it measures.' };
  add('I2C/Sensors', pico, 'i2c/bmp280_i2c/bmp280_i2c', 'BMP280', 'Temperature and pressure', [i2c('bmp280')], change);
  add('I2C/Sensors', pico, 'i2c/mcp9808_i2c/mcp9808_i2c', 'MCP9808', 'Temperature with alarm limits', [i2c('mcp9808')], change);
  add('I2C/Sensors', pico, 'i2c/mpl3115a2_i2c/mpl3115a2_i2c', 'MPL3115A2', 'Altitude and temperature', [i2c('mpl3115a2', { pins: { SDA: 4, SCL: 5, INT1: 16 } })], change);
  add('I2C/Sensors', pico, 'i2c/lis3dh_i2c/lis3dh_i2c', 'LIS3DH', 'Acceleration', [i2c('lis3dh')], change);
  add('I2C/Sensors', pico, 'i2c/mma8451_i2c/mma8451_i2c', 'MMA8451', 'Acceleration', [i2c('mma8451')], change);
  add('I2C/Sensors', pico, 'i2c/mpu6050_i2c/mpu6050_i2c', 'MPU6050', 'Acceleration and rotation', [i2c('mpu6050')], change);
  add('I2C/Sensors', pico, 'i2c/pa1010d_i2c/pa1010d_i2c', 'PA1010D', 'Position from a GPS receiver', [i2c('pa1010d')], change);
  add('I2C/Other', pico, 'i2c/pcf8523_i2c/pcf8523_i2c', 'PCF8523 clock', 'Real time clock with an alarm', [i2c('pcf8523')]);
  add('I2C/Other', pico, 'i2c/bus_scan/i2c_bus_scan', 'Bus scan', 'Finds the devices on the bus', [i2c('bmp280'), i2c('pcf8523'), i2c('mcp9808')]);

  add('PIO', pico, 'pio/hello_pio/hello_pio', 'Hello PIO', 'PIO blinks the LED of the Pico');
  add('PIO', pico, 'pio/pio_blink/pio_blink', 'PIO blink', 'Four LEDs, each at its own rate',
    [led('led1', 3, 'red'), led('led2', 4, 'amber'), led('led3', 5, 'green'), led('led4', 6, 'blue')]);
  add('PIO', pico, 'pio/addition/pio_addition', 'PIO addition', 'PIO adds two numbers');
  add('PIO', pico, 'pio/clocked_input/pio_clocked_input', 'Clocked input', 'PIO receives what SPI sends', [], { links: [[2, 5], [3, 4]] });
  add('PIO', pico, 'pio/differential_manchester/pio_differential_manchester', 'Differential Manchester', 'Sends and receives over one wire', [], { links: [[2, 3]] });
  add('PIO', pico, 'pio/quadrature_encoder/pio_quadrature_encoder', 'Rotary encoder', 'Counts steps of an encoder',
    [button('phase_a', 10, true, '1'), button('phase_b', 11, true, '2')],
    { try: 'Hold key 1, press 2, release 1, release 2: the position changes by 4.' });

  add('Timers', both, 'timer/hello_timer/hello_timer', 'Hello timer', 'Alarms and repeating timers');
  add('Timers', both, 'timer/timer_lowlevel/timer_lowlevel', 'Low level timer', 'An alarm through the registers');
  add('Timers', both, 'watchdog/hello_watchdog/hello_watchdog', 'Watchdog', 'Reboots when the program hangs');

  add('Multicore', both, 'multicore/hello_multicore/hello_multicore', 'Hello multicore', 'Two cores talk over the FIFO');
  add('Multicore', both, 'multicore/multicore_runner/multicore_runner', 'Runner', 'Functions sent to core 1');
  add('Multicore', both, 'multicore/multicore_runner_queue/multicore_runner_queue', 'Runner with a queue', 'Functions sent through queues');
  add('Multicore', pico, 'multicore/multicore_fifo_irqs/multicore_fifo_irqs', 'FIFO interrupts', 'Interrupts on both cores');
  add('Multicore', pico2, 'multicore/multicore_doorbell/multicore_doorbell', 'Doorbells', 'Interrupts between the cores');

  add('DMA', pico, 'dma/hello_dma/hello_dma', 'Hello DMA', 'Copies a text');
  add('DMA', pico, 'dma/control_blocks/dma_control_blocks', 'Control blocks', 'Sends scattered texts to the UART');
  add('DMA', pico, 'dma/sniff_crc/sniff_crc', 'CRC', 'Checksum counted during a copy');

  add('Clocks and system', both, 'clocks/hello_48MHz/hello_48MHz', '48 MHz', 'Changes the system clock');
  add('Clocks and system', both, 'clocks/hello_resus/hello_resus', 'Clock resus', 'Recovers from a stopped clock');
  add('Clocks and system', both, 'divider/hello_divider', 'Divider', 'Division in hardware');
  add('Clocks and system', pico, 'flash/program/flash_program', 'Flash', 'Erases and writes flash');
  add('Clocks and system', both, 'system/unique_board_id/unique_board_id', 'Board id', 'The unique number of the flash chip');
  return list;
})();
