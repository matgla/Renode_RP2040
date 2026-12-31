/*
 * import.js
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Reads Renode platforms (.repl) and scripts (.resc) and finds the parts of the bench in them.
//
//   importPlatform({ path, text }, read) -> { chip, parts, links, extra, layout, firmware, uarts, notes }
//
// read(path) returns the text of another file or throws. Parts have no positions.
// What has no part goes to `extra` and is written back to the exported .repl.
const importPlatform = (() => {
  const SEGMENTS = ['A', 'B', 'C', 'D', 'E', 'F', 'G', 'DP'];
  const LAYOUT = '// bench-layout: ';
  const base = path => path.split('/').pop();
  const folder = path => path.includes('/') ? path.slice(0, path.lastIndexOf('/')) : '.';

  function join(dir, path) {
    if (/^([a-z]:)?\//i.test(path)) dir = '';
    const out = [];
    for (const step of (dir ? dir + '/' + path : path).split('/')) {
      if (step === '..' && out.length && !['..', ''].includes(out.at(-1))) out.pop();
      else if (step !== '.' && (step || !out.length)) out.push(step);
    }
    return out.join('/');
  }

  // ---- .repl
  // Statements end with a new line, a semicolon or a brace. Only those that start in the
  // first column outside of braces open an entry
  function statements(text) {
    const out = [];
    let depth = 0, inner = 0, now = '', first = true, column = 0;
    const end = () => {
      if (now.trim()) out.push({ text: now.trim(), top: depth === 0 && column === 0 });
      now = '';
    };
    for (let i = 0; i < text.length; i++) {
      const c = text[i];
      if (text.startsWith("'''", i) || text.startsWith('"""', i)) {
        const close = text.indexOf(text.substr(i, 3), i + 3), stop = close < 0 ? text.length : close + 3;
        now += text.slice(i, stop); i = stop - 1;
      } else if (c === '"') {
        let j = i + 1;
        while (j < text.length && text[j] !== '"') j += text[j] === '\\' ? 2 : 1;
        now += text.slice(i, j + 1); i = j;
      } else if (text.startsWith('//', i)) {
        i = (text.indexOf('\n', i) + 1 || text.length + 1) - 2;
      } else if (text.startsWith('/*', i)) {
        i = (text.indexOf('*/', i) + 2 || text.length + 2) - 1;
        if (i < 1) i = text.length;
      } else if (c === '\n') {
        if (!inner) end(); else now += ' ';
        first = true;
      } else if (c === ';' && !inner) end();
      else if (c === '{' && !inner) { end(); depth++; }
      else if (c === '}' && !inner) { end(); depth = Math.max(0, depth - 1); }
      else {
        if (c === '[' || c === '(') inner++;
        if (c === ']' || c === ')') inner = Math.max(0, inner - 1);
        if (first && !/\s/.test(c)) first = false;
        if (!now.trim() && !/\s/.test(c)) column = i - (text.lastIndexOf('\n', i - 1) + 1);
        now += c;
      }
    }
    end();
    return out;
  }

  // "[6-10, 12]" -> 6, 7, 8, 9, 10, 12
  function numbers(text) {
    if (!text.startsWith('[')) return [/^\d+$/.test(text) ? +text : text];
    return text.slice(1, -1).split(',').flatMap(p => {
      const [a, b = a] = p.trim().split('-').map(Number), step = a <= b ? 1 : -1;
      return Array.from({ length: Math.min(Math.abs(b - a) + 1, 1024) }, (_, i) => a + i * step);
    });
  }

  function readEntries(text, entries, notes) {
    let entry = null;
    for (const s of statements(text)) {
      const head = s.top && s.text.match(/^(\w+)\s*:\s*(?:([\w.]+)\s*)?(?:@\s*(.*))?$/s);
      if (/^using\b/.test(s.text)) continue;
      if (head) {
        entry = entries.get(head[1]) || { name: head[1], attributes: {}, wires: [], raw: [] };
        if (head[2]) entry.type = head[2].replace(/^Antmicro\.Renode\.Peripherals\./, '');
        if (head[3] !== undefined) entry.at = head[3].trim();
        entries.set(head[1], entry);
        continue;
      }
      if (!entry) continue;
      const wire = s.text.match(/^(\[[^\]]*\]|\w+)?\s*->\s*(.+)$/s);
      if (wire) {
        for (const target of wire[2].split('|')) {
          const t = target.trim().match(/^(\w+(?:#\d+)?)(?:@(\[[^\]]*\]|\d+))?$/);
          if (!t) { entry.raw.push(`${wire[1] || ''} -> ${target.trim()}`); continue; }
          const from = numbers(wire[1] || ''), to = numbers(t[2] || '0');
          from.forEach((f, i) => entry.wires.push({ from: f, to: t[1], line: to[from.length === to.length ? i : 0] }));
        }
        continue;
      }
      const attribute = s.text.match(/^(\w+)\s*:\s*(.+)$/s);
      if (attribute) entry.attributes[attribute[1]] = attribute[2].trim();
      else if (/^init\b/.test(s.text) || entry.init) entry.init = true;
    }
    for (const e of entries.values()) if (e.init) { notes.push(`Commands in "init" of ${e.name} are not used.`); delete e.init; }
  }

  async function readPlatform(path, text, state, read, seen = new Set()) {
    if (seen.has(path)) return;
    seen.add(path);
    for (const [, used] of text.matchAll(/^using\s+"([^"]+)"/gm)) {
      const name = base(used);
      if (name === 'rp2040.repl' || name === 'raspberry_pico.repl') state.chip = 'rp2040';
      else if (name === 'rp2350a.repl' || name === 'raspberry_pico2.repl') state.chip = 'rp2350';
      else {
        const next = join(folder(path), used);
        await readPlatform(next, await read(next), state, read, seen);
      }
    }
    if (/^raspberry_pico2?\.repl$/.test(base(path))) state.chip ??= path.includes('pico2') ? 'rp2350' : 'rp2040';
    const mark = text.lastIndexOf('\n' + LAYOUT);
    if (mark >= 0) {
      try { state.layout = JSON.parse(text.slice(mark + 1 + LAYOUT.length).split('\n')[0]); } catch { state.notes.push('The layout stored in the file is damaged, parts were placed again.'); }
    }
    readEntries(text, state.entries, state.notes);
    state.platforms++;
  }

  // ---- .resc
  function words(line) {
    return [...line.matchAll(/"((?:[^"\\]|\\.)*)"|(\S+)/g)].map(m => m[1] !== undefined ? { text: m[1], quoted: true } : { text: m[2] });
  }

  async function runScript(path, text, state, read, depth = 0) {
    if (depth > 12) throw Error('The scripts include each other.');
    const vars = state.vars, origin = folder(path);
    const fill = t => t.replace(/\$([\w.]+)/g, (all, n) => n === 'ORIGIN' ? origin : vars.get(n.replace(/^global\./, '')) ?? all);
    const file = w => join(/^\$ORIGIN/.test(w) ? '' : origin, fill(w).replace(/^@/, '').replace(/\\ /g, ' '));
    // macros are not run
    text = text.replace(/^\s*macro\s+\w+\s*("""[\s\S]*?"""|'''[\s\S]*?''')/gm, '').replace(/^\s*python\s*("""[\s\S]*?""")/gm, '');
    for (const raw of text.split('\n')) {
      const line = raw.trim();
      if (!line || line.startsWith('#') || line.startsWith(':')) continue;
      const set = line.match(/^\$([\w.]+)\s*(\?)?=\s*(.*)$/);
      if (set) {
        const name = set[1].replace(/^global\./, '');
        if (!set[2] || !vars.has(name)) vars.set(name, fill(set[3].trim().replace(/^"(.*)"$/, '$1').replace(/^@/, '')));
        continue;
      }
      const w = words(line), command = w[0].text, last = w.at(-1).text;
      if ((command === 'include' || command === 'i') && w[1]) {
        const next = file(w[1].text), name = base(next);
        if (!name.endsWith('.resc') || name.startsWith('initialize_peripherals') || name === 'load_testers.resc') continue;
        let script;
        try { script = await read(next); } catch (e) {
          // a script of boards/, but this file was opened from another folder. All it does here is to load $platform_file
          const pico = name.match(/^initialize_raspberry_pico(2?)\.resc$/);
          if (pico && !vars.has('platform_file')) {
            state.chip = pico[1] ? 'rp2350' : 'rp2040';
            state.platforms++;
            continue;
          }
          if (!pico && !/^initialize_\w*board\.resc$/.test(name) || !vars.has('platform_file')) throw e;
          const platform = file('$platform_file');
          await readPlatform(platform, await read(platform), state, read);
          continue;
        }
        await runScript(next, script, state, read, depth + 1);
      } else if (command === 'machine' && w[1]?.text === 'LoadPlatformDescription') {
        const next = file(last);
        await readPlatform(next, await read(next), state, read);
      } else if (command === 'machine' && w[1]?.text === 'LoadPlatformDescriptionFromString') {
        await readPlatform(path + '#', last, state, read);
      } else if (command === 'loadFirmware' || /^(sysbus|machine)$/.test(command) && /^Load(ELF|Binary|UF2)$/.test(w[1]?.text)) {
        const image = file(w[command === 'loadFirmware' ? 1 : 2]?.text || '');
        if (/\.(elf|uf2|bin)$/i.test(image) && !/\/bootroms\//.test(image)) state.firmware = image;
      } else if (command === 'showAnalyzer') {
        const uart = line.match(/\buart[01]\b/);
        if (uart && !state.uarts.includes(uart[0])) state.uarts.push(uart[0]);
      } else if (/^sysbus\./.test(command) && /^Set[A-Z]\w*$/.test(w[1]?.text)) {
        const values = w.slice(2).map(a => {
          const t = fill(a.text);
          return a.quoted ? t : /^(true|false)$/i.test(t) ? /^t/i.test(t) : Number.isFinite(+t) ? +t : t;
        });
        state.calls.push([base(command.replaceAll('.', '/')), w[1].text, values]);
      }
    }
  }

  // ---- parts
  // Turns calls of setters into settings of the part. Returns the calls that are not settings
  function readSettings(model, part, calls) {
    const set = {}, rest = [];
    for (const [method, values] of calls) {
      const scale = c => c.calls(1, { pins: { OUT: 26 } })[0].at(-1);
      const plain = c => !c.check && c.calls(1, { pins: { OUT: 26 } })[0][0] === method && typeof scale(c) === 'number';
      const vector = model.vector?.[method], one = model.set.find(plain);
      if (model.read?.(method, values, set)) continue;
      if (vector && values.length === vector.length) vector.forEach((k, i) => { set[k] = values[i] / scale(model.set.find(c => c.k === k)); });
      else if (one && values.every(v => typeof v === 'number')) set[one.k] = values.at(-1) / scale(one);
      else rest.push([method, ...values]);
    }
    for (const k in set) set[k] = +set[k].toFixed(6);
    if (Object.keys(set).length) part.set = set;
    if (rest.length) part.calls = rest;
  }

  function findParts(state, header) {
    const { entries, notes } = state, parts = [], links = [], extra = { text: '', wires: [] };
    const gpio = entries.get('gpio')?.wires || [], drawn = new Set(['gpio']), onboard = new Set();
    const lines = name => gpio.filter(g => g.to === name);
    const wire = (part, terminal, pin) => {
      if (header.includes(pin)) part.pins[terminal] = pin;
      else notes.push(`${part.name}: GP${pin} is not on the header of the Pico, ${terminal} is not connected.`);
    };
    const add = (part, entry) => { parts.push(part); drawn.add(entry.name); return part; };

    for (const e of entries.values()) {
      const low = /^true$/i.test(e.attributes.invert || '');
      const at = Number(e.at?.match(/^gpio\s+(\d+)/)?.[1] ?? NaN);
      if (e.type === 'Miscellaneous.LED') {
        const pin = lines(e.name)[0]?.from ?? at;
        if (pin === 25) { drawn.add(e.name); onboard.add(e.name); continue; }
        const part = add({ kind: 'led', name: e.name, pins: {}, low }, e);
        if (typeof pin === 'number' && !Number.isNaN(pin)) wire(part, 'A', pin);
      } else if (e.type === 'Miscellaneous.Button') {
        const pin = e.wires.find(w => w.to === 'gpio')?.line;
        const part = add({ kind: 'button', name: e.name, pins: {}, low }, e);
        if (pin !== undefined) wire(part, 'S', pin);
      } else if (e.type === 'Miscellaneous.SegmentDisplay') {
        const cells = parseInt(e.attributes.cells ?? 0, 10) || 0;
        if (cells > 4) continue;
        const part = add({ kind: cells > 1 ? 'seg4' : 'seg1', name: e.name, pins: {}, low: e.attributes.commonAnode === 'true' }, e);
        if (cells === 2 || cells === 3) notes.push(`${e.name} has ${cells} digits, it became a display with 4.`);
        for (const { from, line } of lines(e.name)) {
          const terminal = line < cells ? cells > 1 && 'D' + (line + 1) : SEGMENTS[line - cells];
          if (terminal) wire(part, terminal, from);
        }
      } else {
        const model = MODELS.find(m => m.i2c?.type === e.type), bus = e.at?.match(/^i2c([01])\s+(0x[0-9a-f]+|\d+)$/i);
        if (!model || !bus) continue;
        const part = add({ kind: model.kind, name: e.name, pins: {}, bus: +bus[1], addr: Number(bus[2]) }, e);
        for (const w of e.wires) if (w.to === 'gpio' && model.irq?.[w.from]) wire(part, w.from, w.line);
      }
    }

    // I2C devices are on a bus in .repl, pins are chosen here: first those of the Pico SDK
    const taken = new Set(parts.flatMap(p => Object.values(p.pins)).concat(gpio.map(g => g.from)));
    for (const bus of [0, 1]) {
      const pairs = [4 + 2 * bus, ...header].filter(g => g % 2 === 0 && (g >> 1 & 1) === bus && header.includes(g + 1)).map(g => [g, g + 1]);
      const pair = pairs.find(p => !p.some(g => taken.has(g)));
      for (const p of parts) if (p.bus === bus && pair) { p.pins.SDA = pair[0]; p.pins.SCL = pair[1]; }
    }

    const analog = {};
    for (const [name, method, values] of state.calls) {
      if (name === 'adc' && method === 'SetDefaultVoltageOnChannel' && values[0] <= 2) analog[values[0]] = values[1];
    }
    for (const c in analog) parts.push({ kind: 'pot', name: 'pot_' + (+c + 1), pins: { OUT: 26 + +c }, set: { v: +analog[c] || 0 } });
    for (const p of parts) {
      const model = MODELS.find(m => m.kind === p.kind);
      if (model?.i2c) readSettings(model, p, state.calls.filter(c => c[0] === p.name).map(c => c.slice(1)));
    }

    const lost = [];
    for (const e of entries.values()) {
      if (drawn.has(e.name) || !e.type) continue;
      lost.push(`${e.name} (${e.type})`);
      extra.text += `${e.name}: ${e.type}${e.at ? ' @ ' + e.at.replace(/\s+/g, ' ') : ''}\n`
        + Object.entries(e.attributes).map(([k, v]) => `    ${k}: ${v}\n`).join('')
        + e.wires.map(w => `    ${w.from} -> ${w.to}@${w.line}\n`).join('') + '\n';
    }
    for (const g of gpio) {
      if (g.to === 'gpio' && typeof g.from === 'number') {
        if (header.includes(g.from) && header.includes(g.line)) links.push([g.from, g.line]);
        else notes.push(`The wire from GP${g.from} to GP${g.line} is not on the header of the Pico.`);
      } else if (!drawn.has(g.to)) extra.wires.push([String(g.from), `${g.to}@${g.line}`]);
    }
    if (lost.length) notes.push(`Not drawn, but still simulated: ${lost.join(', ')}.`);
    return { parts, links, extra: extra.text || extra.wires.length ? extra : null };
  }

  return async (file, read, header) => {
    const state = { chip: null, entries: new Map(), layout: null, notes: [], vars: new Map(), firmware: null, uarts: [], calls: [], platforms: 0 };
    if (/\.resc$/i.test(file.path)) await runScript(file.path, file.text, state, read);
    else await readPlatform(file.path, file.text, state, read);
    if (!state.platforms) throw Error('This script loads no platform (.repl).');
    if (!state.chip) throw Error('This platform is not based on rp2040.repl or rp2350a.repl.');
    return { ...findParts(state, header), chip: state.chip, layout: state.layout, firmware: state.firmware, uarts: state.uarts, notes: state.notes };
  };
})();
