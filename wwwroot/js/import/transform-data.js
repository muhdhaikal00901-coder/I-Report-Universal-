/*
 * Full-page "Transform Data" editor (Import/Transform).
 *
 * Reached by clicking "Transform Data" in the pre-import Navigator dialog.
 * The staged workbook bytes + sheet/column state were written to IndexedDB
 * by import-navigator.js before navigating here (see
 * import-transform-storage.js). This page:
 *
 *   - Loads that payload. If there isn't one (e.g. someone bookmarked the
 *     URL, or refreshed after already returning), it sends them back to
 *     Import/Index - there's nothing to transform.
 *   - Lays out three panes: a Query Settings pane on the left, the data
 *     grid in the center, and a Queries (sheet list) pane on the right -
 *     each table/sheet is treated as its own "query" the admin can switch
 *     between. There is no formula bar / query-language input anywhere on
 *     this page - column inclusion is driven entirely by the checkboxes in
 *     the grid header and the Applied Steps list, never by typed queries.
 *   - Shows every sheet's columns with a checkbox each. Columns are ticked
 *     (selected/included) by default - unticking one excludes it from the
 *     dataset that eventually gets imported.
 *   - "Close & Load" saves the updated selection back into IndexedDB and
 *     returns to Import/Index, where the Navigator reopens automatically
 *     with those choices already applied, ready for the real "Load".
 *   - "Cancel" discards any changes made on this page and returns to
 *     Import/Index with the Navigator's previous state intact.
 */
(function () {
    "use strict";

    const root = document.getElementById("transformDataRoot");
    if (!root) return;

    const indexUrl = root.dataset.indexUrl || "/Import";

    let payload = null;        // { fileName, fileType, fileBytes, sheets, included, excludedCols }
    let excludedCols = new Map(); // sheetName -> Set<columnName>, working copy
    let activeSheet = null;

    let queryListEl = null;
    let stepsListEl = null;
    let gridHeadEl = null;
    let gridBodyEl = null;
    let nameFieldEl = null;

    init();

    async function init() {
        if (!window.ImportTransformStorage) {
            goBack();
            return;
        }

        try {
            payload = await window.ImportTransformStorage.load();
        } catch (err) {
            payload = null;
        }

        if (!payload || !payload.fileBytes || !payload.sheets || payload.sheets.length === 0) {
            // Nothing staged (direct link, refresh after finishing, etc.) -
            // there's nothing to transform, so send the admin back.
            goBack();
            return;
        }

        // Requirement: every column starts ticked (selected) here, regardless
        // of anything excluded earlier in the Navigator - Transform Data is a
        // fresh "all columns in" starting point that the admin can then
        // narrow down.
        excludedCols = new Map(payload.sheets.map(s => [s.name, new Set()]));
        activeSheet = payload.sheets[0].name;

        renderPage();
    }

    function goBack() {
        window.location.href = indexUrl;
    }

    // ---- Column type detection (purely cosmetic - mirrors a spreadsheet's
    // ABC / 123 / calendar column-type badges; no data is reinterpreted) ---

    function detectColumnType(sheet, columnIndex) {
        const samples = sheet.rows
            .map(row => (row[columnIndex] ?? "").toString().trim())
            .filter(v => v.length > 0)
            .slice(0, 25);

        if (samples.length === 0) return "text";

        const isNumber = v => v.length > 0 && !isNaN(Number(v.replace(/,/g, "")));
        if (samples.every(isNumber)) return "number";

        const isDate = v => /\d/.test(v) && !isNaN(Date.parse(v));
        if (samples.every(isDate)) return "date";

        return "text";
    }

    function typeBadge(type) {
        const span = document.createElement("span");
        span.className = "shrink-0 rounded px-1 text-[10px] font-bold leading-4 " +
            (type === "number" ? "text-indigo-500" : type === "date" ? "text-teal-600" : "text-slate-400");
        span.textContent = type === "number" ? "123" : type === "date" ? "\u{1F4C5}" : "ABC";
        return span;
    }

    // ---- Page construction ---------------------------------------------

    function renderPage() {
        root.innerHTML = "";
        root.className = "flex h-[calc(100vh-8rem)] flex-col overflow-hidden rounded-2xl bg-white shadow-sm ring-1 ring-slate-200";

        root.appendChild(buildTopBar());

        const body = document.createElement("div");
        body.className = "flex flex-1 overflow-hidden border-t border-slate-200";
        root.appendChild(body);

        body.appendChild(buildSettingsPane());   // left
        body.appendChild(buildGridPane());       // center
        body.appendChild(buildQueriesPane());    // right

        root.appendChild(buildStatusBar());

        renderSteps();
        renderGrid();
        renderQueryList();
    }

    function buildTopBar() {
        const bar = document.createElement("div");
        bar.className = "flex items-center justify-between gap-3 px-6 py-4";

        const titleWrap = document.createElement("div");
        const title = document.createElement("h1");
        title.className = "text-2xl font-black text-slate-900";
        title.textContent = "Transform Data";
        const subtitle = document.createElement("p");
        subtitle.className = "mt-1 text-xs text-slate-500";
        subtitle.textContent = payload.fileName +
            " \u2014 every column starts selected; untick a column to leave it out of the import.";
        titleWrap.appendChild(title);
        titleWrap.appendChild(subtitle);

        const actions = document.createElement("div");
        actions.className = "flex items-center gap-2";

        const cancelBtn = pillButton("Cancel", "border border-slate-300 bg-white text-slate-700 hover:bg-slate-50");
        cancelBtn.addEventListener("click", function () { goBack(); });

        const doneBtn = pillButton("Close & Load", "bg-teal-700 text-white hover:bg-teal-800");
        doneBtn.addEventListener("click", saveAndReturn);

        actions.appendChild(cancelBtn);
        actions.appendChild(doneBtn);

        bar.appendChild(titleWrap);
        bar.appendChild(actions);
        return bar;
    }

    // ---- Left pane: Query Settings ---------------------------------------

    function buildSettingsPane() {
        const pane = document.createElement("div");
        pane.className = "flex w-72 shrink-0 flex-col overflow-y-auto border-r border-slate-200 bg-slate-50 px-4 py-4";

        const heading = document.createElement("div");
        heading.className = "flex items-center justify-between";
        const headingTitle = document.createElement("h2");
        headingTitle.className = "text-sm font-black uppercase tracking-wide text-slate-700";
        headingTitle.textContent = "Query Settings";
        heading.appendChild(headingTitle);
        pane.appendChild(heading);

        // Properties
        const propsLabel = document.createElement("div");
        propsLabel.className = "mt-5 text-xs font-black uppercase tracking-wide text-slate-500";
        propsLabel.textContent = "Properties";
        pane.appendChild(propsLabel);

        const nameLabel = document.createElement("label");
        nameLabel.className = "mt-2 block text-xs font-semibold text-slate-500";
        nameLabel.textContent = "Name";
        pane.appendChild(nameLabel);

        nameFieldEl = document.createElement("input");
        nameFieldEl.type = "text";
        nameFieldEl.disabled = true;
        nameFieldEl.className = "mt-1 w-full rounded-lg border border-slate-300 bg-white px-2.5 py-1.5 text-sm text-slate-700 disabled:bg-slate-100";
        pane.appendChild(nameFieldEl);

        // Applied steps
        const stepsLabel = document.createElement("div");
        stepsLabel.className = "mt-6 text-xs font-black uppercase tracking-wide text-slate-500";
        stepsLabel.textContent = "Applied Steps";
        pane.appendChild(stepsLabel);

        stepsListEl = document.createElement("div");
        stepsListEl.className = "mt-2 space-y-0.5";
        pane.appendChild(stepsListEl);

        return pane;
    }

    function renderSteps() {
        if (!stepsListEl) return;
        stepsListEl.innerHTML = "";
        nameFieldEl.value = activeSheet || "";

        const excluded = excludedCols.get(activeSheet) || new Set();

        stepsListEl.appendChild(stepRow("Source", false, null));
        stepsListEl.appendChild(stepRow("Navigation", false, null));
        stepsListEl.appendChild(stepRow(
            "Selected Columns",
            true,
            excluded.size > 0 ? resetActiveSheetColumns : null
        ));
    }

    function stepRow(label, isActive, onReset) {
        const row = document.createElement("div");
        row.className = "flex items-center justify-between gap-2 rounded-lg px-2 py-1.5 text-sm " +
            (isActive ? "bg-teal-100 font-bold text-teal-900" : "text-slate-600");

        const left = document.createElement("span");
        left.className = "flex items-center gap-2";

        if (onReset) {
            const resetBtn = document.createElement("button");
            resetBtn.type = "button";
            resetBtn.className = "text-slate-400 hover:text-red-600";
            resetBtn.title = "Reset column selection for this sheet";
            resetBtn.textContent = "\u2715";
            resetBtn.addEventListener("click", onReset);
            left.appendChild(resetBtn);
        } else {
            const spacer = document.createElement("span");
            spacer.className = "inline-block w-2.5";
            left.appendChild(spacer);
        }

        const text = document.createElement("span");
        text.textContent = label;
        left.appendChild(text);

        row.appendChild(left);

        if (!isActive) {
            const gear = document.createElement("span");
            gear.className = "text-slate-300";
            gear.textContent = "\u2699";
            row.appendChild(gear);
        }

        return row;
    }

    function resetActiveSheetColumns() {
        excludedCols.set(activeSheet, new Set());
        renderSteps();
        renderGrid();
        renderQueryList();
    }

    // ---- Right pane: Queries (one per sheet) -----------------------------

    function buildQueriesPane() {
        const pane = document.createElement("div");
        pane.className = "flex w-64 shrink-0 flex-col overflow-y-auto border-l border-slate-200 bg-slate-50 px-3 py-4";

        const heading = document.createElement("div");
        heading.className = "px-1 text-sm font-black text-slate-700";
        heading.textContent = `Queries [${payload.sheets.length}]`;
        pane.appendChild(heading);

        queryListEl = document.createElement("div");
        queryListEl.className = "mt-3 space-y-0.5";
        pane.appendChild(queryListEl);

        return pane;
    }

    function renderQueryList() {
        if (!queryListEl) return;
        queryListEl.innerHTML = "";

        payload.sheets.forEach(sheet => {
            const isActive = sheet.name === activeSheet;
            const row = document.createElement("div");
            row.className = "flex cursor-pointer items-center gap-2 rounded-lg px-2 py-2 text-sm " +
                (isActive ? "bg-teal-100 font-bold text-teal-900" : "text-slate-700 hover:bg-slate-100");

            const icon = document.createElement("span");
            icon.className = "shrink-0 text-slate-400";
            icon.textContent = "\u229E"; // small table/grid glyph
            row.appendChild(icon);

            const label = document.createElement("span");
            label.className = "flex-1 truncate";
            label.textContent = sheet.name;
            row.appendChild(label);

            const excluded = excludedCols.get(sheet.name);
            if (excluded && excluded.size > 0) {
                const tag = document.createElement("span");
                tag.className = "shrink-0 rounded-full bg-amber-100 px-1.5 py-0.5 text-[10px] font-bold text-amber-700";
                tag.textContent = excluded.size + " hidden";
                row.appendChild(tag);
            }

            row.addEventListener("click", function () {
                activeSheet = sheet.name;
                renderSteps();
                renderGrid();
                renderQueryList();
            });

            queryListEl.appendChild(row);
        });
    }

    // ---- Center pane: the data grid --------------------------------------

    function buildGridPane() {
        const pane = document.createElement("div");
        pane.className = "flex flex-1 flex-col overflow-hidden bg-white";

        const toolbar = document.createElement("div");
        toolbar.id = "transformGridToolbar";
        toolbar.className = "flex flex-wrap items-center justify-between gap-3 border-b border-slate-100 px-5 py-3";
        pane.appendChild(toolbar);

        const scrollWrap = document.createElement("div");
        scrollWrap.className = "flex-1 overflow-auto";
        pane.appendChild(scrollWrap);

        const table = document.createElement("table");
        table.className = "min-w-full border-collapse text-left text-xs";

        gridHeadEl = document.createElement("thead");
        gridBodyEl = document.createElement("tbody");
        table.appendChild(gridHeadEl);
        table.appendChild(gridBodyEl);
        scrollWrap.appendChild(table);

        return pane;
    }

    function renderGrid() {
        const sheet = payload.sheets.find(s => s.name === activeSheet);
        const toolbar = document.getElementById("transformGridToolbar");
        if (!sheet || !toolbar || !gridHeadEl || !gridBodyEl) return;

        const excluded = excludedCols.get(sheet.name) || new Set();

        // Toolbar
        toolbar.innerHTML = "";
        const meta = document.createElement("span");
        meta.className = "text-xs font-semibold text-slate-500";
        meta.textContent = sheet.name + " \u2014 " + sheet.rowCount + " row(s), " + sheet.columnCount + " column(s)" +
            (sheet.truncated ? " (preview truncated)" : "");
        toolbar.appendChild(meta);

        const quickActions = document.createElement("div");
        quickActions.className = "flex items-center gap-2";

        const selectAllBtn = smallButton("Select all columns");
        selectAllBtn.addEventListener("click", function () {
            excludedCols.set(sheet.name, new Set());
            renderSteps();
            renderGrid();
            renderQueryList();
        });

        const deselectAllBtn = smallButton("Deselect all columns");
        deselectAllBtn.addEventListener("click", function () {
            excludedCols.set(sheet.name, new Set(sheet.columns));
            renderSteps();
            renderGrid();
            renderQueryList();
        });

        quickActions.appendChild(selectAllBtn);
        quickActions.appendChild(deselectAllBtn);
        toolbar.appendChild(quickActions);

        // Header row
        gridHeadEl.innerHTML = "";
        const headRow = document.createElement("tr");

        const cornerTh = document.createElement("th");
        cornerTh.className = "sticky top-0 w-10 border-b border-r border-slate-200 bg-slate-100";
        headRow.appendChild(cornerTh);

        sheet.columns.forEach((col, colIndex) => {
            const type = detectColumnType(sheet, colIndex);
            const isIncluded = !excluded.has(col);

            const th = document.createElement("th");
            th.className = "sticky top-0 border-b border-slate-200 bg-slate-100 px-2 py-2 font-bold text-slate-600" +
                (isIncluded ? "" : " opacity-40");

            const wrap = document.createElement("div");
            wrap.className = "flex items-center gap-1.5";

            const cb = document.createElement("input");
            cb.type = "checkbox";
            cb.className = "h-3.5 w-3.5 shrink-0 rounded border-slate-300";
            cb.checked = isIncluded;
            cb.addEventListener("change", function () {
                if (cb.checked) excluded.delete(col); else excluded.add(col);
                excludedCols.set(sheet.name, excluded);
                renderSteps();
                renderGrid();
                renderQueryList();
            });
            wrap.appendChild(cb);
            wrap.appendChild(typeBadge(type));

            const label = document.createElement("span");
            label.className = "flex-1 truncate";
            label.textContent = col;
            wrap.appendChild(label);

            const caret = document.createElement("span");
            caret.className = "shrink-0 text-slate-400";
            caret.textContent = "\u25BE";
            wrap.appendChild(caret);

            th.appendChild(wrap);
            headRow.appendChild(th);
        });

        gridHeadEl.appendChild(headRow);

        // Body rows
        gridBodyEl.innerHTML = "";
        sheet.rows.forEach((rowValues, rowIndex) => {
            const tr = document.createElement("tr");
            tr.className = rowIndex % 2 === 0 ? "bg-white" : "bg-slate-50/60";

            const numTd = document.createElement("td");
            numTd.className = "sticky left-0 border-b border-r border-slate-100 bg-slate-50 px-2 py-1.5 text-right text-slate-400";
            numTd.textContent = String(rowIndex + 1);
            tr.appendChild(numTd);

            sheet.columns.forEach((col, colIndex) => {
                const isIncluded = !excluded.has(col);
                const td = document.createElement("td");
                td.className = "whitespace-nowrap border-b border-slate-100 px-3 py-1.5 text-slate-600" +
                    (isIncluded ? "" : " opacity-40");
                td.textContent = rowValues[colIndex] ?? "";
                tr.appendChild(td);
            });

            gridBodyEl.appendChild(tr);
        });
    }

    // ---- Status bar --------------------------------------------------------

    function buildStatusBar() {
        const sheetCount = payload.sheets.length;
        const totalRows = payload.sheets.reduce((sum, s) => sum + (s.rowCount || 0), 0);

        const bar = document.createElement("div");
        bar.className = "flex items-center justify-between border-t border-slate-200 bg-slate-50 px-6 py-2 text-xs font-semibold text-slate-500";

        const left = document.createElement("span");
        left.textContent = sheetCount + " table(s), " + totalRows + " row(s) total";

        const right = document.createElement("span");
        right.textContent = "Sheet inclusion is unchanged here \u2014 use the Navigator to pick which sheets to import.";

        bar.appendChild(left);
        bar.appendChild(right);
        return bar;
    }

    function smallButton(text) {
        const btn = document.createElement("button");
        btn.type = "button";
        btn.className = "rounded-lg border border-slate-300 bg-white px-3 py-1.5 text-xs font-semibold text-slate-600 hover:bg-slate-50";
        btn.textContent = text;
        return btn;
    }

    function pillButton(text, classes) {
        const btn = document.createElement("button");
        btn.type = "button";
        btn.className = "rounded-xl px-5 py-2.5 text-sm font-bold transition " + classes;
        btn.textContent = text;
        return btn;
    }

    async function saveAndReturn() {
        const excludedObj = {};
        excludedCols.forEach((set, name) => { excludedObj[name] = Array.from(set); });

        try {
            await window.ImportTransformStorage.save({
                fileName: payload.fileName,
                fileType: payload.fileType,
                fileBytes: payload.fileBytes,
                sheets: payload.sheets,
                included: payload.included,
                excludedCols: excludedObj
            });
        } catch (err) {
            alert("Could not save your changes. Please try again.");
            return;
        }

        goBack();
    }
})();
