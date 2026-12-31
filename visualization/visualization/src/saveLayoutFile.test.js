import { saveLayoutFile } from './saveLayoutFile';

const layout = { boards: [] };
let names;

beforeEach(() => {
  names = [];
  URL.createObjectURL = () => 'blob:layout';
  URL.revokeObjectURL = () => { };
  jest.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function () { names.push(this.download); });
  jest.spyOn(console, 'log').mockImplementation(() => { });
  window.prompt = jest.fn();
});

afterEach(() => {
  delete window.showSaveFilePicker;
  jest.restoreAllMocks();
});

test('writes to the file chosen in the save dialog', async () => {
  const stream = { write: jest.fn(), close: jest.fn() };
  window.showSaveFilePicker = jest.fn(async () => ({ createWritable: async () => stream }));
  await saveLayoutFile(layout);
  expect(JSON.parse(stream.write.mock.calls[0][0])).toEqual(layout);
  expect(stream.close).toHaveBeenCalled();
  expect(window.prompt).not.toHaveBeenCalled();
});

test('saves nothing if the save dialog is cancelled', async () => {
  window.showSaveFilePicker = async () => { throw Object.assign(new Error(), { name: 'AbortError' }); };
  await saveLayoutFile(layout);
  expect(window.prompt).not.toHaveBeenCalled();
  expect(names).toEqual([]);
});

test('asks for the name if the save dialog is blocked', async () => {
  window.showSaveFilePicker = async () => { throw Object.assign(new Error(), { name: 'SecurityError' }); };
  window.prompt.mockReturnValue('clock.json');
  await saveLayoutFile(layout);
  expect(names).toEqual(['clock.json']);
});

test.each([['clock', ['clock.json']], ['a.JSON', ['a.JSON']], [' ', ['layout.json']], [null, []]])(
  'without the save dialog the name %p is downloaded as %p', async (answer, expected) => {
    window.prompt.mockReturnValue(answer);
    await saveLayoutFile(layout);
    expect(names).toEqual(expected);
  });
