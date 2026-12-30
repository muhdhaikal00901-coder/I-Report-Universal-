/*
 * Shared storage for handing an in-progress import off between:
 *   - Import/Index (where the file is picked and the Navigator preview lives)
 *   - Import/Transform (a full page, navigated to via "Transform Data")
 *
 * A <input type="file">'s File object cannot survive a real page navigation,
 * so when "Transform Data" is clicked we stash the workbook bytes plus the
 * current sheet/column preview state in IndexedDB (sessionStorage is too
 * small for anything but tiny workbooks), navigate to the Transform page,
 * let the admin edit column selection there, then navigate back. Index picks
 * the payload back up, rebuilds a File via the DataTransfer trick, and
 * reopens the Navigator modal already in the state the admin left it in.
 *
 * Exposed as window.ImportTransformStorage.
 */
(function () {
    "use strict";

    const DB_NAME = "MISImportStaging";
    const STORE_NAME = "pending";
    const KEY = "current";

    function openDb() {
        return new Promise((resolve, reject) => {
            const request = indexedDB.open(DB_NAME, 1);
            request.onupgradeneeded = function () {
                request.result.createObjectStore(STORE_NAME);
            };
            request.onsuccess = function () { resolve(request.result); };
            request.onerror = function () { reject(request.error); };
        });
    }

    async function withStore(mode, fn) {
        const db = await openDb();
        try {
            return await new Promise((resolve, reject) => {
                const tx = db.transaction(STORE_NAME, mode);
                const store = tx.objectStore(STORE_NAME);
                const result = fn(store);
                tx.oncomplete = function () { resolve(result); };
                tx.onerror = function () { reject(tx.error); };
            });
        } finally {
            db.close();
        }
    }

    // payload: { fileName, fileType, fileBytes: ArrayBuffer, sheets, included: object, excludedCols: object }
    async function save(payload) {
        await withStore("readwrite", store => store.put(payload, KEY));
    }

    async function load() {
        return withStore("readonly", store => {
            return new Promise((resolve, reject) => {
                const req = store.get(KEY);
                req.onsuccess = function () { resolve(req.result || null); };
                req.onerror = function () { reject(req.error); };
            });
        });
    }

    async function clear() {
        await withStore("readwrite", store => store.delete(KEY));
    }

    window.ImportTransformStorage = { save, load, clear };
})();
