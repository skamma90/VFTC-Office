// Files for the Blazor app: pick an Excel workbook (and, where the browser allows, save back over it) and download
// made files. Picked files stay here, by id, until .NET reads or writes them.

const picked = new Map();
let nextId = 1;

const excelTypes = [{
    description: "Excel Workbook",
    accept: {
        "application/vnd.ms-excel.sheet.macroEnabled.12": [".xlsm"],
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet": [".xlsx"],
    },
}];

/** Chrome / Edge on https or localhost: the File System Access API can write back to a picked file. */
export function supportsWriteBack() {
    return typeof window.showOpenFilePicker === "function" && window.isSecureContext;
}

/** Returns { id, name, writable } or null if the user cancelled. */
export async function pickExcel(wantWriteBack) {
    if (wantWriteBack && supportsWriteBack()) {
        try {
            const [handle] = await window.showOpenFilePicker({ types: excelTypes, multiple: false });
            const id = String(nextId++);
            picked.set(id, { handle, file: await handle.getFile() });
            return { id, name: handle.name, writable: true };
        } catch (err) {
            if (err && err.name === "AbortError") return null;
            // Fall through to the plain file input.
        }
    }
    const file = await pickWithInput(".xlsx,.xlsm");
    if (!file) return null;
    const id = String(nextId++);
    picked.set(id, { handle: null, file });
    return { id, name: file.name, writable: false };
}

function pickWithInput(accept) {
    return new Promise((resolve) => {
        const input = document.createElement("input");
        input.type = "file";
        input.accept = accept;
        input.style.display = "none";
        let settled = false;
        const finish = (file) => {
            if (settled) return;
            settled = true;
            input.remove();
            resolve(file);
        };
        input.addEventListener("change", () => finish(input.files && input.files[0] ? input.files[0] : null));
        input.addEventListener("cancel", () => finish(null));
        document.body.appendChild(input);
        input.click();
    });
}

/** The picked file's bytes, streamed to .NET. */
export async function readPicked(id) {
    const entry = picked.get(id);
    if (!entry) throw new Error("file not found");
    return new Uint8Array(await entry.file.arrayBuffer());
}

/** Saves bytes (a .NET stream) over the picked file. False if that isn't possible or permission was refused. */
export async function writePicked(id, streamRef) {
    const entry = picked.get(id);
    if (!entry || !entry.handle) return false;
    const opts = { mode: "readwrite" };
    if ((await entry.handle.queryPermission(opts)) !== "granted" &&
        (await entry.handle.requestPermission(opts)) !== "granted") {
        return false;
    }
    const buffer = await streamRef.arrayBuffer();
    const writable = await entry.handle.createWritable();
    await writable.write(buffer);
    await writable.close();
    entry.file = await entry.handle.getFile();
    return true;
}

/** Downloads bytes (a .NET stream) as a file. */
export async function download(fileName, contentType, streamRef) {
    const buffer = await streamRef.arrayBuffer();
    const url = URL.createObjectURL(new Blob([buffer], { type: contentType }));
    const a = document.createElement("a");
    a.href = url;
    a.download = fileName;
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 10000);
}
