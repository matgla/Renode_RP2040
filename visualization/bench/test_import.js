/*
 * test_import.js
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// node --test visualization/bench/test_import.js

const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const repo = path.resolve(__dirname, '../..'), cases = repo + '/tests/testcases/';
const page = vm.createContext({});
for (const f of ['models.js', 'import.js', 'examples.js']) vm.runInContext(fs.readFileSync(path.join(__dirname, f), 'utf8'), page);
const [importPlatform, MODELS, EXAMPLES] = vm.runInContext('[importPlatform, MODELS, EXAMPLES]', page);
const header = [...Array(23).keys(), 26, 27, 28];

async function load(file, text, near = {}) {
  const read = async p => near[p.split('/').pop()] ?? fs.readFileSync(p, 'utf8');
  // through JSON, objects of another vm context are never deepStrictEqual
  return JSON.parse(JSON.stringify(await importPlatform({ path: file, text: text ?? fs.readFileSync(file, 'utf8') }, read, header)));
}

test('a script gives the device, its settings and the firmware', async () => {
  const r = await load(cases + 'i2c/bmp280_i2c/bmp280_i2c.resc');
  assert.equal(r.chip, 'rp2040');
  assert.deepEqual(r.parts, [{ kind: 'bmp280', name: 'bmp280', pins: { SDA: 4, SCL: 5 }, bus: 0, addr: 0x76, set: { t: 25, p: 1013.25 } }]);
  assert.match(r.firmware, /tests\/pico-examples\/build\/i2c\/bmp280_i2c\/bmp280_i2c\.elf$/);
  assert.deepEqual(r.uarts, ['uart0']);
});

test('ranges of pins, wires between pins and unknown peripherals', async () => {
  const digit = (await load(cases + 'gpio/hello_7segment/raspberry_7segment.repl')).parts;
  assert.deepEqual(digit[0].pins, { A: 2, B: 3, C: 4, D: 5, E: 6, F: 7, G: 8 });
  assert.equal(digit[0].low, true);
  assert.deepEqual(digit[1].pins, { S: 9 });
  assert.deepEqual((await load(cases + 'pio/clocked_input/clocked_input.resc')).links, [[2, 5], [3, 4]]);
  const dac = await load(cases + 'adc/dma_capture/raspberry_pico_with_resistor_dac.repl');
  assert.match(dac.extra.text, /resistor_dac: Miscellaneous\.ResistorDAC @ sysbus/);
  assert.equal(dac.extra.wires.length, 6);
});

test('an exported script opens outside of the repository', async () => {
  const script = '$platform_file=$ORIGIN/my.repl\ninclude $ORIGIN/initialize_custom_board.resc\nsysbus.i2c0.t SetAmbientTemperature 30\n';
  const near = { 'my.repl': 'using "cores/rp2040.repl"\n\nt: I2C.MCP9808 @ i2c0 0x18\n' };
  const read = async p => { const f = near[p.split('/').pop()]; if (!f) throw Error('missing ' + p); return f; };
  const r = await importPlatform({ path: 'my.resc', text: script }, read, header);
  assert.equal(r.parts[0].set.t, 30);
  await assert.rejects(importPlatform({ path: 'my.resc', text: script.split('\n')[1] }, read, header), /missing/);
});

test('a script outside of the repository can use the script of the Pico', async () => {
  const read = async p => { throw Error('missing ' + p); };
  const r = await importPlatform({ path: 'my.resc', text: 'include @boards/initialize_raspberry_pico.resc\nshowAnalyzer sysbus.uart1\n' }, read, header);
  assert.equal(r.chip, 'rp2040');
  assert.equal(r.uarts.join(), 'uart1');
  await assert.rejects(importPlatform({ path: 'my.resc', text: 'include @other.resc\n' }, read, header), /missing/);
});

test('files that are not boards are refused', async () => {
  await assert.rejects(load('a.resc', 'start\n'), /loads no platform/);
  await assert.rejects(load('a.repl', 'led: Miscellaneous.LED @ sysbus\n'), /not based on/);
});

test('examples use known parts and each pin once', () => {
  const kinds = new Set(['led', 'button', 'seg1', 'seg4', ...MODELS.map(m => m.kind)]);
  assert.equal(new Set(EXAMPLES.map(e => e.elf)).size, EXAMPLES.length);
  for (const e of EXAMPLES) {
    const used = e.serial === false ? [] : [0, 1], i2c = new Set();
    for (const p of e.parts) {
      assert.ok(kinds.has(p.kind), `${e.elf}: ${p.kind}`);
      for (const [terminal, pin] of Object.entries(p.pins)) {
        assert.ok(header.includes(pin), `${e.elf}: GP${pin}`);
        if (/^S(DA|CL)$/.test(terminal)) i2c.add(pin); else used.push(pin);
      }
    }
    const all = [...used, ...i2c, ...(e.links || []).flat()];
    assert.equal(new Set(all).size, all.length, `${e.elf}: a pin is used twice`);
  }
});
