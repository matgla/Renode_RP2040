import { act, fireEvent, render, screen } from '@testing-library/react';
import App from './App';
import { saveLayoutFile } from './saveLayoutFile';

jest.mock('./saveLayoutFile', () => ({ saveLayoutFile: jest.fn() }));

let socket;

beforeEach(() => {
  jest.useFakeTimers();
  saveLayoutFile.mockReset();
  saveLayoutFile.mockResolvedValue();
  global.WebSocket = function () {
    socket = this;
    this.close = () => { };
  };
  global.ResizeObserver = class {
    observe() { }
    disconnect() { }
  };
  // Missing in jsdom
  Element.prototype.setPointerCapture = () => { };
});

afterEach(() => {
  jest.useRealTimers();
});

const receive = (msg) => act(() => socket.onmessage({ data: JSON.stringify(msg) }));

const savedBoard = () => {
  fireEvent.click(screen.getByText('Save'));
  return saveLayoutFile.mock.calls.at(-1)[0].boards[0];
}

const pickColor = (item, color) => {
  fireEvent.pointerDown(item.querySelector('svg'));
  fireEvent.click(document.querySelector(`.colorPicker [title="${color}"]`));
  // The color picker reports a change with a delay
  act(() => jest.advanceTimersByTime(500));
}

const lastItem = () => [...document.querySelectorAll('.grid-item')].at(-1);

test('saves the edited color of a LED', () => {
  render(<App />);
  receive({ msg: 'register', peripheral_type: 'led', name: 'led1', state: false });

  // The second change is made after a render caused by the first one
  pickColor(lastItem(), '#673ab7');
  pickColor(lastItem(), '#4caf50');

  expect(savedBoard().leds.led1.color).toBe('#4caf50');
});

test('saves the color of a LED from a loaded layout', () => {
  render(<App />);
  receive({ msg: 'register', peripheral_type: 'led', name: 'led1', state: false });
  receive({
    msg: 'load_layout',
    file: { boards: [{ leds: { led1: { position: { row: 2, column: 3 }, color: '#4caf50' } } }] },
  });

  expect(savedBoard().leds.led1).toEqual({ position: { row: 2, column: 3 }, color: '#4caf50' });
});

test('saves the edited color of a segment display', () => {
  render(<App />);
  receive({ msg: 'register', peripheral_type: 'segment_display', name: 'display', segments: [], cells: [], colon: 0 });

  pickColor(lastItem(), '#673ab7');
  pickColor(lastItem(), '#4caf50');

  expect(savedBoard().segmentDisplays.display.color).toBe('#4caf50');
});
