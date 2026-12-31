const DEFAULT_NAME = "layout.json";

const download = (json, name) => {
  const href = URL.createObjectURL(new Blob([json], { type: "application/json" }));
  const link = document.createElement("a");
  link.href = href;
  link.download = name;
  document.body.appendChild(link);
  link.click();
  document.body.removeChild(link);
  URL.revokeObjectURL(href);
}

// Asks for the directory and the name if the browser has a save dialog for pages (Chromium).
// Others ask only for the name, the directory depends on the download settings of the browser.
export const saveLayoutFile = async (layout) => {
  const json = JSON.stringify(layout, null, 2);

  if (window.showSaveFilePicker) {
    let file = null;
    try {
      file = await window.showSaveFilePicker({
        suggestedName: DEFAULT_NAME,
        types: [{ description: "Layout", accept: { "application/json": [".json"] } }],
      });
    } catch (error) {
      if (error.name === "AbortError") {
        return;
      }
      // The dialog can be blocked, e.g. in an embedded page
      console.log("Save dialog is not available: ", error);
    }

    if (file) {
      const stream = await file.createWritable();
      await stream.write(json);
      await stream.close();
      return;
    }
  }

  const answer = window.prompt("Save layout as", DEFAULT_NAME);
  if (answer === null) {
    return;
  }
  const name = answer.trim() || DEFAULT_NAME;
  download(json, /\.json$/i.test(name) ? name : name + ".json");
}
