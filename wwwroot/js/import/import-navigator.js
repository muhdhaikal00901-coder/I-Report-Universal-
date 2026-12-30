/*
 * "Navigator" pre-import preview dialog.
 *
 * When the admin picks an .xlsx file and clicks "Import workbook", instead of
 * posting straight to the server, we first send the file to Import/PreviewFile,
 * which reads it (without saving anything) and returns the sheet names plus a
 * data sample. We show that in a modal modeled on Excel's Power Query
 * "Navigator" dialog: a sheet tree on the left, a data grid on the right, and
 * Load / Transform Data / Cancel actions. Only after the user clicks "Load"
 * does the real upload (to Import/Upload) happen.
 *
 * "Transform Data" navigates to a separate full page (Import/Transform) - the
 * same way Excel/Power Query opens a dedicated editor rather than an inline
 * panel. Since a <input type="file">'s File object can't survive a real page
 * navigation, we stash the workbook bytes plus the current sheet/column
 * selection in IndexedDB (see import-transform-storage.js) before navigating,
 * then pick that payload back up here when the admin returns, rebuild the
 * File, and reopen the Navigator exactly where they left off.
 *
 * If anything about the preview step fails (network error, old browser,
 * unexpected response), we fall back to submitting the form directly so the
 * import itself still works.
 */
(function () {
    "use strict";

    const form = document.getElementById("uploadForm");
    if (!form) return;

    const fileInput = document.getElementById("uploadFileInput");
    const submitBtn = document.getElementById("uploadSubmitBtn");
    const fieldsHost = document.getElementById("importSelectionFields");
    const previewUrl = form.dataset.previewUrl;
    const transformUrl = form.dataset.transformUrl;

    // Per-sheet UI state, keyed by sheet name.
    let sheets = [];
    let included = new Map();     // sheetName -> boolean
    let excludedCols = new Map(); // sheetName -> Set<columnName>
    let activeSheet = null;
    let fileName = "";

    let overlay = null;
    let leftListEl = null;
    let rightBodyEl = null;
    let footerCountEl = null;

    form.addEventListener("submit", function (event) {
        if (form.dataset.confirmed === "1") {
            // The user already went through (or skipped) the preview - let the
            // real submit happen.
            form.dataset.confirmed = "";
            return;
        }

        event.preventDefault();

        const file = fileInput && fileInput.files && fileInput.files[0];
        if (!file) {
            fileInput?.reportValidity?.();
            return;
        }

        runPreview(file);
    });

    // On load, check whether we're returning from the Transform Data page.
    // If so, resume the Navigator using the staged file + selections instead
    // of asking the admin to pick the file again.
    resumeFromTransformIfAny();

    async function resumeFromTransformIfAny() {
        if (!window.ImportTransformStorage) return;

        let payload;
        try {
            payload = await window.ImportTransformStorage.load();
        } catch (err) {
            return;
        }

        if (!payload || !payload.fileBytes || !payload.sheets) return;

        try {
            const file = new File([payload.fileBytes], payload.fileName, {
                type: payload.fileType || "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
            });

            // Programmatically re-attach the file to the <input type="file">
            // so the eventual real form submission still carries it.
            const dataTransfer = new DataTransfer();
            dataTransfer.items.add(file);
            if (fileInput) fileInput.files = dataTransfer.files;

            openNavigator(
                { fileName: payload.fileName, sheets: payload.sheets },
                payload.included,
                payload.excludedCols
            );
        } finally {
            await window.ImportTransformStorage.clear();
        }
    }

    async function runPreview(file) {
        setBusy(true, "Reading workbook…");

        try {
            const tokenInput = form.querySelector('input[name="__RequestVerificationToken"]');
            const body = new FormData();
            body.append("uploadFile", file);
            if (tokenInput) body.append("__RequestVerificationToken", tokenInput.value);

            const response = await fetch(previewUrl, { method: "POST", body: body });
            const data = await response.json();

            if (!response.ok || data.error) {
                alert(data.error || "Could not read that workbook. Importing it directly instead.");
                submitForReal();
                return;
            }

            if (!data.sheets || data.sheets.length === 0) {
                alert("That workbook does not contain any sheets with data.");
                setBusy(false);
                return;
            }

            openNavigator(data);
        } catch (err) {
            // Preview is a convenience, not a requirement - don't block the import.
            submitForReal();
        } finally {
            setBusy(false);
        }
    }

    function setBusy(isBusy, label) {
        if (!submitBtn) return;
        submitBtn.disabled = isBusy;
        submitBtn.textContent = isBusy ? (label || "Working…") : "Import workbook";
    }

    function submitForReal() {
        form.dataset.confirmed = "1";
        form.submit();
    }

    // ---- Modal construction -------------------------------------------------

    // restoredIncluded / restoredExcluded (optional) are plain objects
    // { sheetName: boolean } / { sheetName: string[] } used when resuming from
    // the Transform Data page, so previous selections aren't lost.
    function openNavigator(data, restoredIncluded, restoredExcluded) {
        fileName = data.fileName || "Workbook.xlsx";
        sheets = data.sheets.filter(s => s.columns && s.columns.length > 0);

        included = new Map(sheets.map(s => [
            s.name,
            restoredIncluded ? !!restoredIncluded[s.name] : true
        ]));

        excludedCols = new Map(sheets.map(s => [
            s.name,
            new Set((restoredExcluded && restoredExcluded[s.name]) || [])
        ]));

        activeSheet = sheets[0] ? sheets[0].name : null;

        overlay = document.createElement("div");
        overlay.className = "fixed inset-0 z-[200] flex items-center justify-center bg-slate-900/60 p-4";
        overlay.addEventListener("mousedown", function (e) {
            if (e.target === overlay) closeNavigator();
        });

        const dialog = document.createElement("div");
        dialog.className = "flex w-full max-w-5xl flex-col overflow-hidden rounded-2xl bg-white shadow-2xl";
        dialog.style.maxHeight = "90vh";
        overlay.appendChild(dialog);

        dialog.appendChild(buildHeader());
        dialog.appendChild(buildToolbar());

        const body = document.createElement("div");
        body.className = "flex flex-1 overflow-hidden border-t border-slate-200";
        dialog.appendChild(body);

        body.appendChild(buildLeftPanel());
        body.appendChild(buildRightPanel());

        dialog.appendChild(buildFooter());

        document.body.appendChild(overlay);
        document.addEventListener("keydown", onKeydown);

        renderLeftList();
        renderRightPanel();
    }

    function onKeydown(e) {
        if (e.key === "Escape") closeNavigator();
    }

    function closeNavigator() {
        document.removeEventListener("keydown", onKeydown);
        overlay?.remove();
        overlay = null;
    }

    function buildHeader() {
        const header = document.createElement("div");
        header.className = "flex items-start justify-between gap-4 px-6 py-4";

        const titleWrap = document.createElement("div");
        const title = document.createElement("h2");
        title.className = "text-2xl font-black text-slate-900";
        title.textContent = "Navigator";
        const subtitle = document.createElement("p");
        subtitle.className = "mt-1 text-xs text-slate-500";
        subtitle.textContent = fileName + " — choose which sheets to bring in before anything is imported.";
        titleWrap.appendChild(title);
        titleWrap.appendChild(subtitle);

        const closeBtn = document.createElement("button");
        closeBtn.type = "button";
        closeBtn.className = "rounded-lg px-2 py-1 text-xl leading-none text-slate-400 hover:bg-slate-100 hover:text-slate-600";
        closeBtn.textContent = "\u2715";
        closeBtn.setAttribute("aria-label", "Close");
        closeBtn.addEventListener("click", closeNavigator);

        header.appendChild(titleWrap);
        header.appendChild(closeBtn);
        return header;
    }

    function buildToolbar() {
        const bar = document.createElement("div");
        bar.className = "flex flex-wrap items-center gap-3 border-t border-slate-100 px-6 py-3";

        const searchWrap = document.createElement("div");
        searchWrap.className = "relative flex-1 min-w-[180px]";
        const search = document.createElement("input");
        search.type = "search";
        search.placeholder = "Search sheets";
        search.className = "w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm";
        search.addEventListener("input", function () {
            renderLeftList(search.value.trim().toLowerCase());
        });
        searchWrap.appendChild(search);

        const onlySelectedLabel = document.createElement("label");
        onlySelectedLabel.className = "flex items-center gap-2 text-xs font-semibold text-slate-500";
        const onlySelectedCb = document.createElement("input");
        onlySelectedCb.type = "checkbox";
        onlySelectedCb.className = "h-4 w-4 rounded border-slate-300";
        onlySelectedLabel.appendChild(onlySelectedCb);
        onlySelectedLabel.appendChild(document.createTextNode("Show only selected"));
        onlySelectedCb.addEventListener("change", function () {
            renderLeftList(search.value.trim().toLowerCase(), onlySelectedCb.checked);
        });

        bar.appendChild(searchWrap);
        bar.appendChild(onlySelectedLabel);
        return bar;
    }

    function buildLeftPanel() {
        const panel = document.createElement("div");
        panel.className = "w-72 shrink-0 overflow-y-auto border-r border-slate-200 bg-slate-50 p-2";

        const rootRow = document.createElement("div");
        rootRow.className = "flex items-center gap-2 px-2 py-2 text-sm font-bold text-slate-700";
        rootRow.innerHTML = "\uD83D\uDCC1";
        const rootLabel = document.createElement("span");
        rootLabel.textContent = ` ${fileName} [${sheets.length}]`;
        rootRow.appendChild(rootLabel);
        panel.appendChild(rootRow);

        leftListEl = document.createElement("div");
        leftListEl.className = "space-y-0.5";
        panel.appendChild(leftListEl);

        return panel;
    }

    function renderLeftList(filterText, onlySelected) {
        if (!leftListEl) return;
        leftListEl.innerHTML = "";

        sheets
            .filter(sheet => !filterText || sheet.name.toLowerCase().includes(filterText))
            .filter(sheet => !onlySelected || included.get(sheet.name))
            .forEach(sheet => leftListEl.appendChild(buildSheetRow(sheet)));

        updateFooterCount();
    }

    function buildSheetRow(sheet) {
        const row = document.createElement("div");
        const isActive = sheet.name === activeSheet;
        row.className = "flex items-center gap-2 rounded-lg px-2 py-2 text-sm cursor-pointer " +
            (isActive ? "bg-teal-100 text-teal-900" : "hover:bg-slate-100 text-slate-700");

        const checkbox = document.createElement("input");
        checkbox.type = "checkbox";
        checkbox.className = "h-4 w-4 shrink-0 rounded border-slate-300";
        checkbox.checked = !!included.get(sheet.name);
        checkbox.addEventListener("click", function (e) {
            e.stopPropagation();
            included.set(sheet.name, checkbox.checked);
            updateFooterCount();
        });

        const label = document.createElement("span");
        label.className = "flex-1 truncate";
        label.textContent = sheet.name;

        const tag = document.createElement("span");
        tag.className = "shrink-0 rounded-full px-2 py-0.5 text-[10px] font-bold " +
            (sheet.recognized ? "bg-teal-600 text-white" : "bg-slate-200 text-slate-600");
        tag.textContent = sheet.recognized ? "MAPPED" : "CUSTOM";

        row.appendChild(checkbox);
        row.appendChild(label);

        const excluded = excludedCols.get(sheet.name);
        if (excluded && excluded.size > 0) {
            const colTag = document.createElement("span");
            colTag.className = "shrink-0 rounded-full bg-amber-100 px-2 py-0.5 text-[10px] font-bold text-amber-700";
            colTag.textContent = excluded.size + " col hidden";
            row.appendChild(colTag);
        }

        row.appendChild(tag);

        row.addEventListener("click", function () {
            activeSheet = sheet.name;
            renderLeftList();
            renderRightPanel();
        });

        return row;
    }

    function buildRightPanel() {
        const panel = document.createElement("div");
        panel.className = "flex flex-1 flex-col overflow-hidden";

        const heading = document.createElement("div");
        heading.className = "flex items-center justify-between border-b border-slate-100 px-5 py-3";
        heading.id = "navigatorSheetHeading";
        panel.appendChild(heading);

        rightBodyEl = document.createElement("div");
        rightBodyEl.className = "flex-1 overflow-auto px-5 py-3";
        panel.appendChild(rightBodyEl);

        return panel;
    }

    function renderRightPanel() {
        const heading = document.getElementById("navigatorSheetHeading");
        const sheet = sheets.find(s => s.name === activeSheet);
        if (!heading || !rightBodyEl) return;

        heading.innerHTML = "";
        if (!sheet) {
            rightBodyEl.innerHTML = '<p class="text-sm text-slate-400">Select a sheet to preview it.</p>';
            return;
        }

        const title = document.createElement("h3");
        title.className = "text-lg font-bold text-slate-800";
        title.textContent = sheet.name;
        const meta = document.createElement("span");
        meta.className = "text-xs text-slate-400";
        const excluded = excludedCols.get(sheet.name) || new Set();
        meta.textContent = sheet.rowCount + " row(s), " + sheet.columnCount + " column(s)" +
            (sheet.truncated ? " — preview truncated" : "") +
            (excluded.size > 0 ? " — " + excluded.size + " column(s) hidden by Transform Data" : "");
        heading.appendChild(title);
        heading.appendChild(meta);

        rightBodyEl.innerHTML = "";
        rightBodyEl.appendChild(buildTable(sheet));
    }

    function buildTable(sheet) {
        const wrap = document.createElement("div");
        wrap.className = "overflow-auto rounded-xl border border-slate-200";

        const excluded = excludedCols.get(sheet.name) || new Set();
        const visibleColumns = sheet.columns
            .map((col, i) => ({ col, i }))
            .filter(c => !excluded.has(c.col));

        const table = document.createElement("table");
        table.className = "min-w-full border-collapse text-left text-xs";

        const thead = document.createElement("thead");
        const headRow = document.createElement("tr");
        visibleColumns.forEach(c => {
            const th = document.createElement("th");
            th.className = "sticky top-0 border-b border-slate-200 bg-slate-100 px-3 py-2 font-bold text-slate-600";
            th.textContent = c.col;
            headRow.appendChild(th);
        });
        thead.appendChild(headRow);
        table.appendChild(thead);

        const tbody = document.createElement("tbody");
        sheet.rows.forEach((rowValues, i) => {
            const tr = document.createElement("tr");
            tr.className = i % 2 === 0 ? "bg-white" : "bg-slate-50/60";
            visibleColumns.forEach(c => {
                const td = document.createElement("td");
                td.className = "whitespace-nowrap border-b border-slate-100 px-3 py-1.5 text-slate-600";
                td.textContent = rowValues[c.i] ?? "";
                tr.appendChild(td);
            });
            tbody.appendChild(tr);
        });
        table.appendChild(tbody);

        wrap.appendChild(table);
        return wrap;
    }

    function buildFooter() {
        const footer = document.createElement("div");
        footer.className = "flex flex-wrap items-center justify-between gap-3 border-t border-slate-200 px-6 py-4";

        footerCountEl = document.createElement("span");
        footerCountEl.className = "text-xs font-semibold text-slate-500";
        footer.appendChild(footerCountEl);

        const actions = document.createElement("div");
        actions.className = "flex items-center gap-2";

        const cancelBtn = pillButton("Cancel", "border border-slate-300 bg-white text-slate-700 hover:bg-slate-50");
        cancelBtn.addEventListener("click", closeNavigator);

        const transformBtn = pillButton("Transform Data", "border border-slate-300 bg-white text-slate-700 hover:bg-slate-50");
        transformBtn.addEventListener("click", goToTransformPage);

        const loadBtn = pillButton("Load", "bg-teal-700 text-white hover:bg-teal-800");
        loadBtn.addEventListener("click", confirmLoad);

        actions.appendChild(cancelBtn);
        actions.appendChild(transformBtn);
        actions.appendChild(loadBtn);
        footer.appendChild(actions);

        return footer;
    }

    function pillButton(text, classes) {
        const btn = document.createElement("button");
        btn.type = "button";
        btn.className = "rounded-xl px-5 py-2.5 text-sm font-bold transition " + classes;
        btn.textContent = text;
        return btn;
    }

    function updateFooterCount() {
        if (!footerCountEl) return;
        const total = sheets.length;
        const selected = sheets.filter(s => included.get(s.name)).length;
        footerCountEl.textContent = selected + " of " + total + " sheet(s) selected";
    }

    // Stashes the workbook + current selections and navigates to the
    // dedicated Transform Data page.
    async function goToTransformPage() {
        if (!transformUrl || !window.ImportTransformStorage) {
            alert("Transform Data is not available right now.");
            return;
        }

        const file = fileInput && fileInput.files && fileInput.files[0];
        if (!file) {
            alert("Select a workbook first.");
            return;
        }

        const includedObj = {};
        included.forEach((value, key) => { includedObj[key] = value; });

        const excludedObj = {};
        excludedCols.forEach((set, key) => { excludedObj[key] = Array.from(set); });

        try {
            const fileBytes = await file.arrayBuffer();
            await window.ImportTransformStorage.save({
                fileName: fileName,
                fileType: file.type,
                fileBytes: fileBytes,
                sheets: sheets,
                included: includedObj,
                excludedCols: excludedObj
            });

            closeNavigator();
            window.location.href = transformUrl;
        } catch (err) {
            alert("Could not open Transform Data. Please try again.");
        }
    }

    function confirmLoad() {
        const selectedSheets = sheets.filter(s => included.get(s.name)).map(s => s.name);
        if (selectedSheets.length === 0) {
            alert("Select at least one sheet to import.");
            return;
        }

        const excludeColumnsBySheet = {};
        excludedCols.forEach((set, sheetName) => {
            if (set.size > 0) excludeColumnsBySheet[sheetName] = Array.from(set);
        });

        fieldsHost.innerHTML = "";
        selectedSheets.forEach(name => {
            const input = document.createElement("input");
            input.type = "hidden";
            input.name = "includeSheets";
            input.value = name;
            fieldsHost.appendChild(input);
        });

        if (Object.keys(excludeColumnsBySheet).length > 0) {
            const input = document.createElement("input");
            input.type = "hidden";
            input.name = "excludeColumnsJson";
            input.value = JSON.stringify(excludeColumnsBySheet);
            fieldsHost.appendChild(input);
        }

        closeNavigator();
        submitForReal();
    }
})();
