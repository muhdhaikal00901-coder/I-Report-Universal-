/*
 * "Navigator" delete dialog.
 *
 * Mirrors the look of the pre-import Navigator dialog (see import-navigator.js),
 * but instead of previewing a workbook that's about to be uploaded, it previews
 * the custom datasets that are already imported (via Import/PreviewExistingData)
 * so the admin can tick which ones to remove. Clicking "Delete" posts the
 * selected table names to Import/DeleteSelected and reloads the page.
 */
(function () {
    "use strict";

    const openBtn = document.getElementById("openDeleteNavigatorBtn");
    if (!openBtn) return;

    const previewUrl = openBtn.dataset.previewUrl;
    const deleteUrl = openBtn.dataset.deleteUrl;

    // Any anti-forgery token already rendered on the page is valid for other
    // POSTs in the same session - reuse whichever one is present.
    function getToken() {
        return document.querySelector('input[name="__RequestVerificationToken"]')?.value || "";
    }

    let sheets = [];
    let selected = new Map();  // tableName -> boolean
    let activeSheet = null;    // tableName
    let fileName = "Imported data";

    let overlay = null;
    let leftListEl = null;
    let rightBodyEl = null;
    let footerCountEl = null;
    let deleteBtn = null;

    openBtn.addEventListener("click", runPreview);

    async function runPreview() {
        setBusy(true, "Loading…");

        try {
            const response = await fetch(previewUrl, { method: "GET" });
            const data = await response.json();

            if (!response.ok || data.error) {
                alert(data.error || "Could not load the imported data.");
                return;
            }

            if (!data.sheets || data.sheets.length === 0) {
                alert("There is no imported custom data to delete.");
                return;
            }

            openNavigator(data);
        } catch (err) {
            alert("Could not load the imported data.");
        } finally {
            setBusy(false);
        }
    }

    function setBusy(isBusy, label) {
        openBtn.disabled = isBusy;
        openBtn.textContent = isBusy ? (label || "Working…") : "Delete data";
    }

    // ---- Modal construction -------------------------------------------------

    function openNavigator(data) {
        fileName = data.fileName || "Imported data";
        sheets = data.sheets.filter(s => s.tableName);
        selected = new Map(sheets.map(s => [s.tableName, false]));
        activeSheet = sheets[0] ? sheets[0].tableName : null;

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
        subtitle.textContent = fileName + " — choose which imported datasets to delete.";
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
        search.placeholder = "Search datasets";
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
            .filter(sheet => !onlySelected || selected.get(sheet.tableName))
            .forEach(sheet => leftListEl.appendChild(buildSheetRow(sheet)));

        updateFooterCount();
    }

    function buildSheetRow(sheet) {
        const row = document.createElement("div");
        const isActive = sheet.tableName === activeSheet;
        row.className = "flex items-center gap-2 rounded-lg px-2 py-2 text-sm cursor-pointer " +
            (isActive ? "bg-red-100 text-red-900" : "hover:bg-slate-100 text-slate-700");

        const checkbox = document.createElement("input");
        checkbox.type = "checkbox";
        checkbox.className = "h-4 w-4 shrink-0 rounded border-slate-300";
        checkbox.checked = !!selected.get(sheet.tableName);
        checkbox.addEventListener("click", function (e) {
            e.stopPropagation();
            selected.set(sheet.tableName, checkbox.checked);
            updateFooterCount();
        });

        const label = document.createElement("span");
        label.className = "flex-1 truncate";
        label.textContent = sheet.name;

        const tag = document.createElement("span");
        tag.className = "shrink-0 rounded-full bg-slate-200 px-2 py-0.5 text-[10px] font-bold text-slate-600";
        tag.textContent = sheet.rowCount + " rows";

        row.appendChild(checkbox);
        row.appendChild(label);
        row.appendChild(tag);

        row.addEventListener("click", function () {
            activeSheet = sheet.tableName;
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
        heading.id = "deleteNavigatorSheetHeading";
        panel.appendChild(heading);

        rightBodyEl = document.createElement("div");
        rightBodyEl.className = "flex-1 overflow-auto px-5 py-3";
        panel.appendChild(rightBodyEl);

        return panel;
    }

    function renderRightPanel() {
        const heading = document.getElementById("deleteNavigatorSheetHeading");
        const sheet = sheets.find(s => s.tableName === activeSheet);
        if (!heading || !rightBodyEl) return;

        heading.innerHTML = "";
        if (!sheet) {
            rightBodyEl.innerHTML = '<p class="text-sm text-slate-400">Select a dataset to preview it.</p>';
            return;
        }

        const title = document.createElement("h3");
        title.className = "text-lg font-bold text-slate-800";
        title.textContent = sheet.name;
        const meta = document.createElement("span");
        meta.className = "text-xs text-slate-400";
        meta.textContent = sheet.rowCount + " row(s), " + sheet.columnCount + " column(s)" +
            (sheet.truncated ? " — preview truncated" : "");
        heading.appendChild(title);
        heading.appendChild(meta);

        rightBodyEl.innerHTML = "";
        rightBodyEl.appendChild(buildTable(sheet));
    }

    function buildTable(sheet) {
        const wrap = document.createElement("div");
        wrap.className = "overflow-auto rounded-xl border border-slate-200";

        const table = document.createElement("table");
        table.className = "min-w-full border-collapse text-left text-xs";

        const thead = document.createElement("thead");
        const headRow = document.createElement("tr");

        sheet.columns.forEach(col => {
            const th = document.createElement("th");
            th.className = "sticky top-0 border-b border-slate-200 bg-slate-100 px-3 py-2 font-bold text-slate-600";
            th.textContent = col;
            headRow.appendChild(th);
        });
        thead.appendChild(headRow);
        table.appendChild(thead);

        const tbody = document.createElement("tbody");
        sheet.rows.forEach((rowValues, i) => {
            const tr = document.createElement("tr");
            tr.className = i % 2 === 0 ? "bg-white" : "bg-slate-50/60";
            rowValues.forEach(value => {
                const td = document.createElement("td");
                td.className = "whitespace-nowrap border-b border-slate-100 px-3 py-1.5 text-slate-600";
                td.textContent = value;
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

        deleteBtn = pillButton("Delete", "bg-red-600 text-white hover:bg-red-700");
        deleteBtn.addEventListener("click", confirmDelete);

        actions.appendChild(cancelBtn);
        actions.appendChild(deleteBtn);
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
        const count = sheets.filter(s => selected.get(s.tableName)).length;
        footerCountEl.textContent = count + " of " + total + " dataset(s) selected";
    }

    async function confirmDelete() {
        const selectedTables = sheets.filter(s => selected.get(s.tableName)).map(s => s.tableName);

        if (selectedTables.length === 0) {
            alert("Select at least one dataset to delete.");
            return;
        }

        if (!confirm(`Delete ${selectedTables.length} selected dataset(s)? This cannot be undone.`)) {
            return;
        }

        deleteBtn.disabled = true;
        deleteBtn.textContent = "Deleting…";

        try {
            const body = new FormData();
            selectedTables.forEach(name => body.append("tableNames", name));
            body.append("__RequestVerificationToken", getToken());

            const response = await fetch(deleteUrl, { method: "POST", body: body });
            const result = await response.json();

            if (!response.ok || result.error) {
                alert(result.error || "Delete failed. Please try again.");
                deleteBtn.disabled = false;
                deleteBtn.textContent = "Delete";
                return;
            }

            if (result.failed && result.failed.length > 0) {
                alert("Deleted " + result.deleted.length + " dataset(s). Could not delete: " + result.failed.join(", "));
            }

            closeNavigator();
            window.location.reload();
        } catch (err) {
            alert("Delete failed. Please try again.");
            deleteBtn.disabled = false;
            deleteBtn.textContent = "Delete";
        }
    }
})();
