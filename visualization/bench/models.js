/*
 * models.js
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Device models of the parts library. One entry adds a device to the page: to the tree,
// to the search, to the generated .repl and to the settings shown beside the part.
//
//   kind   unique id, stored in layouts, so never rename it
//   cat    place in the tree, levels are separated by /
//   tags   more words for the search
//   i2c    type: class in Renode, addrs: possible addresses, the first one is the default
//   irq    interrupt outputs of the model, with the Pico pin to try first
//   face   how the part is drawn: sensor, oled, lcd, alnum or knob
//   w, h   size in grid steps of 2.54 mm
//   set    settings the user can change while firmware runs. row: also written on the part.
//          calls(value, part) lists the calls [method, ...arguments] made on the model.
//          Only methods named Set... are allowed
//   vector setters of several settings at once, for scripts: { SetData: ['a', 't'] }
//   read   (method, arguments, set) => true, for setters that are not numbers with a scale
const MODELS = (() => {
  const temperature = (method, min = -40, max = 85) =>
    ({ k: 't', label: 'Temperature', row: 'T', unit: '°C', min, max, step: 0.5, val: 25, calls: v => [[method, v]] });
  const axes = (id, name, method, range, step, unit, z, row = false, scale = v => v) =>
    ['X', 'Y', 'Z'].map(a => ({
      k: id + a.toLowerCase(), label: `${name} ${a}`, row: row && a, unit, min: -range, max: range, step,
      val: a === 'Z' ? z : 0, calls: v => [[method + a, scale(v)]],
    }));
  const range = (from, count) => Array.from({ length: count }, (_, i) => from + i);
  // degrees to ddmm.mmm of NMEA
  const nmea = (v, digits) => {
    const minutes = Math.round(Math.abs(v) * 60000);
    return String(Math.floor(minutes / 60000)).padStart(digits, '0') + (minutes % 60000 / 1000).toFixed(3).padStart(6, '0');
  };
  const climate = 'Sensors/Temperature and pressure', motion = 'Sensors/Motion';

  return [
    {
      kind: 'ssd1306', label: 'OLED 128×64', cat: 'Displays', about: 'SSD1306, one colour', tags: 'screen graphic lcd i2c',
      i2c: { type: 'I2C.SSD1306', addrs: [0x3C, 0x3D] }, face: 'oled', rows: 64, w: 15, h: 11, set: [],
    },
    {
      kind: 'ssd1306_32', label: 'OLED 128×32', cat: 'Displays', about: 'SSD1306, half height', tags: 'screen graphic lcd i2c',
      i2c: { type: 'I2C.SSD1306', addrs: [0x3C, 0x3D] }, face: 'oled', rows: 32, w: 15, h: 7, set: [],
    },
    {
      kind: 'lcd1602', label: 'LCD 16×2', cat: 'Displays', about: 'Two lines of text, PCF8574 adapter', tags: 'hd44780 character screen i2c 1602',
      i2c: { type: 'I2C.LCD1602_I2C', addrs: [0x27, 0x3F] }, face: 'lcd', w: 24, h: 10, set: [],
    },
    {
      kind: 'ht16k33', label: 'Alphanumeric', cat: 'Displays', about: 'HT16K33, 4 characters', tags: '14 segment letters led backpack i2c',
      i2c: { type: 'I2C.HT16K33', addrs: range(0x70, 8) }, face: 'alnum', w: 20, h: 10, set: [],
    },
    {
      kind: 'pot', label: 'Potentiometer', cat: 'Input', about: '0 to 3.3 V for the ADC', tags: 'knob analog voltage adc trimmer',
      analog: true, face: 'knob', w: 4, h: 4,
      set: [{ k: 'v', label: 'Voltage', row: ' ', unit: 'V', min: 0, max: 3.3, step: 0.01, val: 1.65, calls: (v, p) => [['SetDefaultVoltageOnChannel', p.pins.OUT - 26, v]] }],
    },
    {
      kind: 'bmp280', label: 'BMP280', cat: climate, about: 'Temperature and air pressure', tags: 'bosch barometer thermometer weather i2c',
      i2c: { type: 'I2C.BMP280', addrs: [0x76, 0x77] }, face: 'sensor', pcb: '#3c3670', w: 7, h: 7,
      set: [temperature('SetTemperatureCelsius'),
        { k: 'p', label: 'Pressure', row: 'P', unit: 'hPa', min: 300, max: 1100, step: 1, val: 1013, calls: v => [['SetPressureHpa', v]] }],
    },
    {
      kind: 'mcp9808', label: 'MCP9808', cat: climate, about: 'Precise temperature', tags: 'thermometer microchip i2c',
      i2c: { type: 'I2C.MCP9808', addrs: range(0x18, 8) }, face: 'sensor', pcb: '#23405f', w: 7, h: 7,
      set: [temperature('SetAmbientTemperature', -40, 125)],
    },
    {
      kind: 'mpl3115a2', label: 'MPL3115A2', cat: climate, about: 'Altitude and temperature', tags: 'barometer altimeter pressure nxp i2c',
      i2c: { type: 'I2C.MPL3115A2', addrs: [0x60] }, irq: { INT1: 16 }, face: 'sensor', pcb: '#23405f', w: 7, h: 7,
      set: [{ k: 'a', label: 'Altitude', row: 'A', unit: 'm', min: -500, max: 9000, step: 10, val: 100, calls: v => [['SetAltitude', v]] },
        temperature('SetTemperature')],
      vector: { SetData: ['a', 't'] },
    },
    {
      kind: 'lis3dh', label: 'LIS3DH', cat: motion, about: '3-axis accelerometer', tags: 'acceleration tilt st gravity i2c',
      i2c: { type: 'I2C.LIS3DH', addrs: [0x18, 0x19] }, face: 'sensor', pcb: '#23405f', w: 7, h: 7,
      set: [...axes('a', 'Acceleration', 'SetAccel', 2, 0.05, 'g', 1, true), { ...temperature('SetTemperatureCelsius'), row: false }],
      vector: { SetAcceleration: ['ax', 'ay', 'az'] },
    },
    {
      kind: 'mma8451', label: 'MMA8451', cat: motion, about: '3-axis accelerometer', tags: 'acceleration tilt nxp gravity i2c',
      i2c: { type: 'I2C.MMA8451', addrs: [0x1D, 0x1C] }, face: 'sensor', pcb: '#23405f', w: 7, h: 7,
      set: axes('a', 'Acceleration', 'SetAccel', 2, 0.05, 'g', 1, true),
      vector: { SetAcceleration: ['ax', 'ay', 'az'] },
    },
    {
      kind: 'mpu6050', label: 'MPU6050', cat: motion, about: 'Accelerometer and gyroscope', tags: 'imu rotation gyro invensense gy-521 i2c',
      i2c: { type: 'I2C.MPU6050', addrs: [0x68, 0x69] }, face: 'sensor', pcb: '#1d4e89', w: 7, h: 7,
      // the model takes raw registers, these are the scales after reset (2 g, 250 °/s)
      set: [...axes('a', 'Acceleration', 'SetAccel', 1.95, 0.05, 'g', 1, true, v => Math.round(v * 16384)),
        ...axes('g', 'Rotation', 'SetGyro', 250, 1, '°/s', 0, false, v => Math.round(v * 131)),
        { ...temperature('SetTemperature'), row: false }],
      vector: { SetAcceleration: ['ax', 'ay', 'az'], SetGyro: ['gx', 'gy', 'gz'] },
    },
    {
      kind: 'pa1010d', label: 'PA1010D', cat: 'Sensors/Position', about: 'GPS receiver', tags: 'gnss location nmea satellite i2c',
      i2c: { type: 'I2C.PA1010D', addrs: [0x10] }, face: 'sensor', pcb: '#23405f', w: 7, h: 7,
      set: [{ k: 'lat', label: 'Latitude', row: 'N', unit: '°', min: -90, max: 90, step: 0.001, val: 50.062, calls: v => [['SetLatitude', nmea(v, 2)], ['SetNsIndicator', v < 0 ? 'S' : 'N']] },
        { k: 'lon', label: 'Longitude', row: 'E', unit: '°', min: -180, max: 180, step: 0.001, val: 19.937, calls: v => [['SetLongitude', nmea(v, 3)], ['SetEwIndicator', v < 0 ? 'W' : 'E']] },
        { k: 'fix', label: 'Has a position fix', check: true, val: 1, calls: v => [[v ? 'SetDataValid' : 'SetDataInvalid']] }],
      read(method, [text], set) {
        const angle = k => { const v = parseFloat(text), d = Math.floor(v / 100); set[k] = Math.sign(set[k] ?? 1) * (d + (v - d * 100) / 60); };
        const side = (k, minus) => { set[k] = Math.abs(set[k] ?? 0) * (text === minus ? -1 : 1); };
        if (method === 'SetLatitude') angle('lat');
        else if (method === 'SetLongitude') angle('lon');
        else if (method === 'SetNsIndicator') side('lat', 'S');
        else if (method === 'SetEwIndicator') side('lon', 'W');
        else if (method === 'SetDataValid') set.fix = 1;
        else if (method === 'SetDataInvalid') set.fix = 0;
        else return false;
        return true;
      },
    },
    {
      kind: 'pcf8523', label: 'PCF8523', cat: 'Time and memory', about: 'Real-time clock. Does not tick yet', tags: 'rtc calendar date i2c',
      i2c: { type: 'I2C.PCF8523', addrs: [0x68] }, face: 'sensor', pcb: '#23405f', w: 7, h: 5, set: [],
    },
    {
      kind: 'eeprom', label: 'EEPROM', cat: 'Time and memory', about: '24C02, 256 bytes', tags: 'at24c memory storage i2c',
      i2c: { type: 'I2C.I2CEEPROM', addrs: range(0x50, 8) }, face: 'sensor', pcb: '#23405f', w: 7, h: 5, set: [],
    },
  ];
})();
