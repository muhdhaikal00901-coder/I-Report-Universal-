// DataFlow Studio: loads a chosen dataset from SQL (via the page's JSON
// endpoint) and drives the tabs, table preview and model view.
(() => {
    const source = window.MIS_DATAFLOW || { datasets: [] };

    const state = {
        key: "",
        label: "",
        headers: [],
        rows: [],
        originalRows: [],
        steps: [],
        combine: null,
        relations: [],
        selected: null,
        charts: {},
        viewStep: null,          // null = show the result of every step; n = result after the first n steps
        report: [],              // Report View items (visuals + slicers) for the loaded dataset
        reportCharts: {},
        reportToken: 0,
        showProfile: true,       // column quality / distribution under each header
        loadedDatasets: new Map()
    };

    const $ = id => document.getElementById(id);

    function escapeHtml(value) {
        return String(value ?? "").replace(/[&<>"']/g, character => ({
            "&": "&amp;",
            "<": "&lt;",
            ">": "&gt;",
            '"': "&quot;",
            "'": "&#39;"
        })[character]);
    }

    // ==================================================================
    //  Power Query parity additions
    //
    //  Everything below was added so the Query Editor behaves like Power
    //  Query / Power BI dataflows rather than a fixed list of transforms:
    //    - a menu on every column header (sort, filter by value, rename,
    //      type, split, remove...) - the way people actually drive Power Query
    //    - column quality + distribution profiling under each header
    //    - ~20 more transform types (unpivot, pivot, split, extract, index,
    //      conditional column, date parts, multi-aggregation group by...)
    //    - editing a step after it was added, undo/redo, refresh from SQL,
    //      and a read-only script of the whole query (Advanced Editor)
    //  All of it runs on the SAME engine: a step is a plain object, transform()
    //  replays the list, and nothing is cached - exactly as before.
    // ==================================================================

    // data type: what a column holds, judged from its values. Power Query
    // stamps a type on every column; this infers one, because the rows come
    // back from SQL as plain JSON with no type attached.
    const DATE_LIKE = /^\s*(\d{4}[-/]\d{1,2}[-/]\d{1,2}|\d{1,2}[-/]\d{1,2}[-/]\d{4})([ T]\d{1,2}:\d{2})?/;

    function isBlankValue(value) {
        return value === null || value === undefined || String(value).trim() === "";
    }

    function parseDate(value) {
        if (value instanceof Date) return isNaN(value) ? null : value;
        if (isBlankValue(value)) return null;
        const text = String(value).trim();
        if (!DATE_LIKE.test(text)) return null;
        const parsed = new Date(text.replace(/\//g, "-").replace(" ", "T"));
        return isNaN(parsed) ? null : parsed;
    }

    function columnType(rows, column) {
        let numbers = 0;
        let dates = 0;
        let booleans = 0;
        let filled = 0;

        for (const row of rows) {
            const value = row[column];
            if (isBlankValue(value)) continue;
            filled++;
            if (toNumber(value) !== null) numbers++;
            else if (parseDate(value)) dates++;
            const text = String(value).trim().toLowerCase();
            if (text === "true" || text === "false" || text === "yes" || text === "no") booleans++;
            if (filled >= 400) break;
        }

        if (!filled) return "text";
        if (booleans === filled) return "bool";
        if (numbers / filled >= 0.85) return "number";
        if (dates / filled >= 0.85) return "date";
        return "text";
    }

    // badge: the little data-type chip drawn in each column header. Tailwind
    // classes only - these are all in the built site.css.
    const TYPE_BADGE = {
        number: { text: "123", tone: "bg-blue-100 text-blue-700" },
        date: { text: "CAL", tone: "bg-teal-100 text-teal-700" },
        bool: { text: "T/F", tone: "bg-emerald-100 text-emerald-700" },
        text: { text: "ABC", tone: "bg-slate-200 text-slate-600" }
    };

    // profile: valid / empty counts, distinct and unique counts, plus the top
    // values - Power Query's "Column quality" and "Column distribution".
    function columnProfile(rows, column) {
        const counts = new Map();
        let empty = 0;

        rows.forEach(row => {
            const value = row[column];
            if (isBlankValue(value)) { empty++; return; }
            const key = String(value);
            counts.set(key, (counts.get(key) || 0) + 1);
        });

        const sorted = [...counts.entries()].sort((a, b) => b[1] - a[1]);

        return {
            total: rows.length,
            empty,
            valid: rows.length - empty,
            distinct: counts.size,
            unique: sorted.filter(entry => entry[1] === 1).length,
            top: sorted
        };
    }

    // statistics: the numbers Power Query shows in "Column statistics".
    function columnStats(rows, column) {
        const numbers = rows.map(row => toNumber(row[column])).filter(number => number !== null);
        if (!numbers.length) return null;
        const sum = numbers.reduce((total, number) => total + number, 0);
        const sortedNumbers = [...numbers].sort((a, b) => a - b);
        const middle = Math.floor(sortedNumbers.length / 2);
        return {
            count: numbers.length,
            sum,
            average: sum / numbers.length,
            min: sortedNumbers[0],
            max: sortedNumbers[sortedNumbers.length - 1],
            median: sortedNumbers.length % 2
                ? sortedNumbers[middle]
                : (sortedNumbers[middle - 1] + sortedNumbers[middle]) / 2
        };
    }

    function getColumns(rows) {
        if (rows.length) {
            return Object.keys(rows[0]);
        }

        return state.headers;
    }

    function toNumber(value) {
        if (value === null || value === undefined || value === "") {
            return null;
        }

        const number = Number(String(value).replace(/,/g, ""));
        return Number.isFinite(number) ? number : null;
    }

    function formatValue(value) {
        if (typeof value === "number") {
            return value.toLocaleString();
        }

        return escapeHtml(value);
    }

    function setStatus(message) {
        $("dfStatus").textContent = message;
    }

    function setEnabled(id, enabled) {
        const element = $(id);

        if (!element) {
            return;
        }

        element.disabled = !enabled;
        element.classList.toggle("cursor-not-allowed", !enabled);
    }

    function setControls(enabled) {
        [
            "dfType",
            "dfColumn",
            "dfAddTransform",
            "dfReset",
            "dfExport",
            "dfOpenMerge",
            "dfOpenAppend",
            "dfClearCombine",
            "dfRefresh",
            "dfScript"
        ].forEach(id => setEnabled(id, enabled));

        // Undo and Redo follow the history, not the dataset.
        updateHistoryButtons();
    }

    function getSelectedDataset() {
        const key = $("dfDataset").value;
        return source.datasets.find(dataset => dataset.key === key);
    }

    async function fetchDataset(key) {
        if (!key) {
            throw new Error("A dataset is required.");
        }

        if (state.loadedDatasets.has(key)) {
            return state.loadedDatasets.get(key);
        }

        const response = await fetch(
            `?handler=Dataset&key=${encodeURIComponent(key)}`,
            {
                headers: { Accept: "application/json" },
                cache: "no-store"
            }
        );

        if (!response.ok) {
            const error = await response.json().catch(() => ({}));
            throw new Error(error.message || `Unable to load dataset. HTTP ${response.status}`);
        }

        const data = await response.json();
        const normalized = {
            key: data.key,
            headers: data.headers || [],
            rows: (data.rows || []).map(row => ({ ...row }))
        };

        state.loadedDatasets.set(key, normalized);
        return normalized;
    }

    async function loadDataset(key) {
        if (!key) {
            clearCurrentDataset();
            return;
        }

        setStatus("Loading dataset from SQL…");
        $("dfLoadDataset").disabled = true;

        try {
            const data = await fetchDataset(key);
            const metadata = getSelectedDataset();

            state.key = data.key;
            state.label = metadata?.label || key;
            state.headers = data.headers;
            state.rows = data.rows.map(row => ({ ...row }));
            state.originalRows = data.rows.map(row => ({ ...row }));
            state.steps = await loadSteps(key);
            state.viewStep = null;
            state.combine = null;
            state.relations = [];
            state.selected = null;
            history.past.length = 0;
            history.future.length = 0;
            editingStep = null;
            $("dfCancelEdit").classList.add("hidden");

            populateColumns();
            state.report = (await loadReport(key)) || defaultReport(transform());
            setControls(true);
            updateTransformUi();
            render();

            setStatus(`Loaded ${state.rows.length.toLocaleString()} rows from SQL`);
        } catch (error) {
            clearCurrentDataset(false);
            $("dfTable").innerHTML = `
                <div class="p-10 text-center text-red-500">
                    ${escapeHtml(error.message)}
                </div>`;
            setStatus("SQL dataset load failed");
        } finally {
            $("dfLoadDataset").disabled = !$("dfDataset").value;
        }
    }

    function clearCurrentDataset(resetSelector = true) {
        if (resetSelector) {
            $("dfDataset").value = "";
        }

        state.key = "";
        state.label = "";
        state.headers = [];
        state.rows = [];
        state.originalRows = [];
        state.steps = [];
        state.viewStep = null;
        state.report = [];
        state.combine = null;
        state.relations = [];
        state.selected = null;

        setControls(false);
        render();
        setStatus("Select a SQL dataset to begin");
    }

    function fillSelect(select, options) {
        if (!select) {
            return;
        }

        const previous = select.value;

        select.innerHTML = options
            .map(option => `<option value="${escapeHtml(option)}">${escapeHtml(option)}</option>`)
            .join("");

        if (previous && options.includes(previous)) {
            select.value = previous;
        }
    }

    // Column pickers always reflect the query as it currently stands (after
    // rename / remove / add-column steps), like Power Query's column list.
    function refreshColumnPickers(rows) {
        const columns = getColumns(rows);
        fillSelect($("dfColumn"), columns);
        fillSelect($("dfColumn2"), columns);
    }

    function populateColumns() {
        refreshColumnPickers(transform(state.viewStep));
    }

    function datasetOptions(includeCurrent = true) {
        return source.datasets
            .filter(dataset => includeCurrent || dataset.key !== state.key)
            .map(dataset => `
                <option value="${escapeHtml(dataset.key)}">
                    ${escapeHtml(dataset.label)} — ${dataset.rowCount.toLocaleString()} rows
                </option>`)
            .join("");
    }

    function populateMergeDatasets() {
        $("dfMergeDataset").innerHTML = `
            <option value="">-- Select secondary query --</option>
            ${datasetOptions(false)}
        `;
    }

    function populateAppendDatasets() {
        const options = `
            <option value="">-- Select query --</option>
            ${datasetOptions(true)}
        `;

        $("dfAppendFirst").innerHTML = options;
        $("dfAppendSecond").innerHTML = options;
        $("dfAppendThird").innerHTML = options;

        $("dfAppendFirst").value = state.key;
    }

    function populateMergeColumns() {
        const columns = getColumns(state.rows);

        $("dfPrimaryColumn").innerHTML = columns
            .map(column => `<option value="${escapeHtml(column)}">${escapeHtml(column)}</option>`)
            .join("");

        $("dfMergeColumn").innerHTML = "<option value=\"\">-- Select column --</option>";
        $("dfMergeColumnInfo").textContent = "Select a secondary query first.";
    }

    async function loadMergeDataset(key) {
        if (!key) {
            $("dfMergeColumn").innerHTML = "<option value=\"\">-- Select column --</option>";
            $("dfMergeColumnInfo").textContent = "Select a secondary query first.";
            updateCombineValidation();
            return;
        }

        try {
            const data = await fetchDataset(key);
            const columns = data.headers.length ? data.headers : getColumns(data.rows);

            $("dfMergeColumn").innerHTML = columns
                .map(column => `<option value="${escapeHtml(column)}">${escapeHtml(column)}</option>`)
                .join("");

            $("dfMergeColumnInfo").textContent = `${data.rows.length.toLocaleString()} rows · ${columns.length.toLocaleString()} columns loaded from SQL.`;
            await refreshMergePreview();
        } catch (error) {
            $("dfMergeColumnInfo").textContent = error.message;
        }

        updateCombineValidation();
    }

    function getDatasetLabel(key) {
        return source.datasets.find(dataset => dataset.key === key)?.label || key;
    }

    function mergeRows(leftRows, rightRows, leftColumn, rightColumn, joinKind) {
        const rightMap = new Map();

        rightRows.forEach(row => {
            const key = String(row[rightColumn] ?? "");

            if (!rightMap.has(key)) {
                rightMap.set(key, []);
            }

            rightMap.get(key).push(row);
        });

        const rightColumns = getColumns(rightRows);
        const rightValueColumns = rightColumns.filter(column => column !== rightColumn);
        const output = [];
        const matchedRightKeys = new Set();

        for (const leftRow of leftRows) {
            const key = String(leftRow[leftColumn] ?? "");
            const matches = rightMap.get(key) || [];

            if (matches.length) {
                matchedRightKeys.add(key);
            }

            if (joinKind === "leftAnti") {
                if (!matches.length) {
                    output.push({ ...leftRow });
                }
                continue;
            }

            if (joinKind === "rightAnti") {
                continue;
            }

            if (!matches.length) {
                if (joinKind === "left" || joinKind === "full") {
                    const row = { ...leftRow };
                    rightValueColumns.forEach(column => {
                        row[`${column}_joined`] = null;
                    });
                    output.push(row);
                }
                continue;
            }

            matches.forEach(rightRow => {
                const merged = { ...leftRow };

                rightValueColumns.forEach(column => {
                    const outputColumn = Object.prototype.hasOwnProperty.call(merged, column)
                        ? `${column}_joined`
                        : column;

                    merged[outputColumn] = rightRow[column];
                });

                output.push(merged);
            });
        }

        if (joinKind === "right" || joinKind === "full" || joinKind === "rightAnti") {
            rightRows.forEach(rightRow => {
                const key = String(rightRow[rightColumn] ?? "");
                const isMatched = matchedRightKeys.has(key);

                if (joinKind === "rightAnti" && isMatched) {
                    return;
                }

                if ((joinKind === "right" || joinKind === "full") && isMatched) {
                    return;
                }

                const outputRow = {};
                const leftColumns = getColumns(leftRows);

                leftColumns.forEach(column => {
                    outputRow[column] = column === leftColumn
                        ? rightRow[rightColumn]
                        : null;
                });

                rightValueColumns.forEach(column => {
                    outputRow[Object.prototype.hasOwnProperty.call(outputRow, column)
                        ? `${column}_joined`
                        : column] = rightRow[column];
                });

                output.push(outputRow);
            });
        }

        return output;
    }

    async function getMergePreviewRows() {
        const rightKey = $("dfMergeDataset").value;
        const rightColumn = $("dfMergeColumn").value;
        const leftColumn = $("dfPrimaryColumn").value;

        if (!rightKey || !leftColumn || !rightColumn) {
            return [];
        }

        const rightData = await fetchDataset(rightKey);
        const rows = mergeRows(
            state.rows,
            rightData.rows,
            leftColumn,
            rightColumn,
            $("dfMergeKind").value
        );

        return rows;
    }

    async function refreshMergePreview() {
        const preview = $("dfMergePreview");
        const counter = $("dfMergeMatchCount");

        if (!$("dfMergeDataset").value || !$("dfMergeColumn").value) {
            preview.innerHTML = "Select a secondary query and matching columns to preview the merge.";
            counter.textContent = "No preview";
            return;
        }

        preview.innerHTML = `
            <div class="flex items-center gap-2 py-3 text-slate-400">
                <span class="h-3 w-3 animate-spin rounded-full border-2 border-slate-300 border-t-teal-600"></span>
                Calculating preview…
            </div>`;

        try {
            const rows = await getMergePreviewRows();
            const columns = getColumns(rows);

            counter.textContent = `${rows.length.toLocaleString()} result rows`;

            if (!rows.length) {
                preview.innerHTML = `
                    <div class="py-6 text-center text-slate-400">
                        No rows are returned by this join configuration.
                    </div>`;
                return;
            }

            preview.innerHTML = `
                <table class="min-w-full border-collapse text-[11px]">
                    <thead>
                        <tr>
                            ${columns.slice(0, 8).map(column => `
                                <th class="whitespace-nowrap border-b px-3 py-2 text-left font-bold text-slate-600">
                                    ${escapeHtml(column)}
                                </th>
                            `).join("")}
                        </tr>
                    </thead>
                    <tbody>
                        ${rows.slice(0, 5).map(row => `
                            <tr>
                                ${columns.slice(0, 8).map(column => `
                                    <td class="whitespace-nowrap border-b border-slate-100 px-3 py-2 text-slate-500">
                                        ${formatValue(row[column])}
                                    </td>
                                `).join("")}
                            </tr>
                        `).join("")}
                    </tbody>
                </table>`;
        } catch (error) {
            counter.textContent = "Preview failed";
            preview.innerHTML = `<div class="py-5 text-red-500">${escapeHtml(error.message)}</div>`;
        }
    }

    async function refreshAppendPreview() {
        const firstKey = $("dfAppendFirst").value;
        const secondKey = $("dfAppendSecond").value;
        const thirdKey = $("dfAppendThird").value;
        const preview = $("dfAppendPreview");

        if (!firstKey || !secondKey) {
            $("dfAppendColumnCount").textContent = "—";
            preview.textContent = "Select at least two tables to preview the append operation.";
            return;
        }

        try {
            const keys = [firstKey, secondKey];

            if ($("dfAppendMode").value === "three" && thirdKey) {
                keys.push(thirdKey);
            }

            const datasets = await Promise.all(keys.map(fetchDataset));
            const columnSets = datasets.map(dataset => new Set(dataset.headers.length ? dataset.headers : getColumns(dataset.rows)));
            const allColumns = [...new Set(columnSets.flatMap(set => [...set]))];
            const commonColumns = allColumns.filter(column => columnSets.every(set => set.has(column)));

            $("dfAppendColumnCount").textContent = `${allColumns.length} output columns · ${commonColumns.length} common`;

            preview.innerHTML = `
                <div class="space-y-2">
                    ${datasets.map((dataset, index) => {
                const label = index === 0
                    ? "First table"
                    : index === 1
                        ? "Second table"
                        : "Additional table";

                return `
                            <div class="flex items-center gap-3 rounded-lg bg-slate-50 px-3 py-2">
                                <span class="w-20 text-[10px] font-black uppercase tracking-wider text-slate-400">
                                    ${label}
                                </span>
                                <span class="text-xs font-bold text-slate-700">
                                    ${escapeHtml(getDatasetLabel(dataset.key))}
                                </span>
                                <span class="ml-auto text-[10px] text-slate-400">
                                    ${dataset.rows.length.toLocaleString()} rows
                                </span>
                            </div>`;
            }).join("")}
                    <div class="border-t border-slate-100 pt-2 text-[10px] leading-4 text-slate-400">
                        Append aligns columns by column name. Columns missing from a table are returned as null for that table's rows.
                    </div>
                </div>`;
        } catch (error) {
            preview.innerHTML = `<div class="py-5 text-red-500">${escapeHtml(error.message)}</div>`;
        }
    }

    async function buildAppendRows(keys) {
        const datasets = await Promise.all(keys.map(fetchDataset));
        const columns = [
            ...new Set(
                datasets.flatMap(dataset => getColumns(dataset.rows))
            )
        ];

        return datasets.flatMap(dataset =>
            dataset.rows.map(row => {
                const output = {};

                columns.forEach(column => {
                    output[column] = Object.prototype.hasOwnProperty.call(row, column)
                        ? row[column]
                        : null;
                });

                return output;
            })
        );
    }

    async function confirmMerge() {
        const secondaryKey = $("dfMergeDataset").value;
        const primaryColumn = $("dfPrimaryColumn").value;
        const secondaryColumn = $("dfMergeColumn").value;

        if (!secondaryKey || !primaryColumn || !secondaryColumn) {
            return;
        }

        const secondary = await fetchDataset(secondaryKey);
        const result = mergeRows(
            state.rows,
            secondary.rows,
            primaryColumn,
            secondaryColumn,
            $("dfMergeKind").value
        );

        state.combine = {
            type: "merge",
            primaryDataset: state.key,
            secondaryDataset: secondaryKey,
            primaryColumn,
            secondaryColumn,
            joinKind: $("dfMergeKind").value,
            fuzzy: $("dfFuzzyMatch").checked
        };

        state.rows = result;
        state.headers = getColumns(result);
        state.viewStep = null;
        closeCombineModal();
        render();
        setStatus(`Merge applied: ${result.length.toLocaleString()} result rows`);
    }

    async function confirmAppend() {
        const keys = [
            $("dfAppendFirst").value,
            $("dfAppendSecond").value
        ];

        if ($("dfAppendMode").value === "three") {
            keys.push($("dfAppendThird").value);
        }

        if (keys.some(key => !key) || new Set(keys).size !== keys.length) {
            return;
        }

        const result = await buildAppendRows(keys);

        state.combine = {
            type: "append",
            datasets: keys
        };

        state.rows = result;
        state.headers = getColumns(result);
        state.viewStep = null;
        closeCombineModal();
        render();
        setStatus(`Append applied: ${result.length.toLocaleString()} result rows`);
    }

    function openCombineModal(mode) {
        if (!state.key) {
            return;
        }

        $("dfCombineModal").classList.remove("hidden");
        $("dfCombineModal").setAttribute("aria-hidden", "false");

        const primary = source.datasets.find(dataset => dataset.key === state.key);
        $("dfPrimaryName").textContent = primary ? primary.label : state.key;

        populateMergeDatasets();
        populateAppendDatasets();
        populateMergeColumns();

        switchCombineMode(mode);
    }

    function closeCombineModal() {
        $("dfCombineModal").classList.add("hidden");
        $("dfCombineModal").setAttribute("aria-hidden", "true");
    }

    function switchCombineMode(mode) {
        const merge = mode === "merge";

        $("dfMergePanel").classList.toggle("hidden", !merge);
        $("dfAppendPanel").classList.toggle("hidden", merge);

        $("dfMergeTab").className = merge
            ? "border-b-2 border-teal-600 px-1 pb-3 text-teal-700"
            : "border-b-2 border-transparent px-1 pb-3 text-slate-500 hover:text-slate-900";

        $("dfAppendTab").className = !merge
            ? "border-b-2 border-teal-600 px-1 pb-3 text-teal-700"
            : "border-b-2 border-transparent px-1 pb-3 text-slate-500 hover:text-slate-900";

        $("dfCombineTitle").textContent = merge
            ? "Merge Queries"
            : "Append Queries";

        $("dfCombineSubtitle").textContent = merge
            ? "Combine two queries by matching one or more columns."
            : "Combine tables vertically by stacking their rows.";

        $("dfCombineIcon").innerHTML = merge
            ? '<svg class="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M4 5h5l6 7h5M4 19h5l6-7"/></svg>'
            : '<svg class="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="4" y="4" width="16" height="6" rx="1"/><rect x="4" y="14" width="16" height="6" rx="1"/></svg>';

        updateCombineValidation();

    }

    function updateCombineValidation() {
        const mergeVisible = !$("dfMergePanel").classList.contains("hidden");
        let valid = false;
        let message = "Select the required queries and columns.";

        if (mergeVisible) {
            valid = Boolean(
                $("dfMergeDataset").value &&
                $("dfPrimaryColumn").value &&
                $("dfMergeColumn").value
            );

            if (valid) {
                message = "Ready to merge the selected queries.";
            }
        } else {
            const keys = [
                $("dfAppendFirst").value,
                $("dfAppendSecond").value
            ];

            if ($("dfAppendMode").value === "three") {
                keys.push($("dfAppendThird").value);
            }

            valid = keys.every(Boolean) && new Set(keys).size === keys.length;

            if (valid) {
                message = "Ready to append the selected queries.";
            }
        }

        $("dfCombineValidation").textContent = message;
        $("dfConfirmCombine").disabled = !valid;
    }

    function clearCombine() {
        state.combine = null;
        state.rows = state.originalRows.map(row => ({ ...row }));
        state.headers = state.originalRows.length
            ? Object.keys(state.originalRows[0])
            : state.headers;

        populateColumns();
        render();
        setStatus("Combine operation cleared");
    }

    function transform(limit) {
        let rows = state.rows.map(row => ({ ...row }));

        for (const step of (limit == null ? state.steps : state.steps.slice(0, limit))) {
            if (step.type === "filter") {
                rows = rows.filter(row => {
                    const actual = row[step.column];
                    const expected = step.value;
                    const actualText = String(actual ?? "").toLowerCase();
                    const expectedText = String(expected ?? "").toLowerCase();

                    // text operators
                    if (step.operator === "contains") return actualText.includes(expectedText);
                    if (step.operator === "notContains") return !actualText.includes(expectedText);
                    if (step.operator === "startsWith") return actualText.startsWith(expectedText);
                    if (step.operator === "endsWith") return actualText.endsWith(expectedText);
                    if (step.operator === "equals") return String(actual ?? "") === String(expected ?? "");
                    if (step.operator === "notEquals") return String(actual ?? "") !== String(expected ?? "");
                    if (step.operator === "isBlank") return isBlankValue(actual);
                    if (step.operator === "isNotBlank") return !isBlankValue(actual);

                    // "is one of": a comma-separated list, as Power Query's
                    // "is in" filter produces.
                    if (step.operator === "in" || step.operator === "notIn") {
                        const wanted = String(expected ?? "")
                            .split(",")
                            .map(part => part.trim().toLowerCase())
                            .filter(Boolean);
                        const hit = wanted.includes(actualText.trim());
                        return step.operator === "in" ? hit : !hit;
                    }

                    const actualNumber = toNumber(actual);
                    const expectedNumber = toNumber(expected);

                    if (step.operator === "between") {
                        const upper = toNumber(step.value2);
                        if (actualNumber === null || expectedNumber === null || upper === null) return false;
                        return actualNumber >= expectedNumber && actualNumber <= upper;
                    }

                    if (actualNumber === null || expectedNumber === null) {
                        return false;
                    }

                    if (step.operator === "gt") return actualNumber > expectedNumber;
                    if (step.operator === "lt") return actualNumber < expectedNumber;
                    if (step.operator === "gte") return actualNumber >= expectedNumber;
                    if (step.operator === "lte") return actualNumber <= expectedNumber;

                    return true;
                });
            }

            // filter by value: the tick-box list in a column header menu.
            if (step.type === "filterValues") {
                const wanted = new Set((step.values || []).map(value => String(value)));
                rows = rows.filter(row => {
                    const value = row[step.column];
                    const key = isBlankValue(value) ? "" : String(value);
                    const hit = wanted.has(key);
                    return step.exclude ? !hit : hit;
                });
            }

            // sort: one column, or several (added from the header menu with
            // "Add as secondary sort").
            if (step.type === "sort" && Array.isArray(step.by) && step.by.length) {
                rows.sort((left, right) => {
                    for (const level of step.by) {
                        const leftNumber = toNumber(left[level.column]);
                        const rightNumber = toNumber(right[level.column]);
                        let comparison = leftNumber !== null && rightNumber !== null
                            ? leftNumber - rightNumber
                            : String(left[level.column] ?? "").localeCompare(String(right[level.column] ?? ""));
                        if (level.direction === "desc") comparison = -comparison;
                        if (comparison !== 0) return comparison;
                    }
                    return 0;
                });
            }

            if (step.type === "sort" && !Array.isArray(step.by)) {
                rows.sort((left, right) => {
                    const leftNumber = toNumber(left[step.column]);
                    const rightNumber = toNumber(right[step.column]);

                    let comparison;

                    if (leftNumber !== null && rightNumber !== null) {
                        comparison = leftNumber - rightNumber;
                    } else {
                        comparison = String(left[step.column] ?? "")
                            .localeCompare(String(right[step.column] ?? ""));
                    }

                    return step.direction === "desc"
                        ? -comparison
                        : comparison;
                });
            }

            // group by: one or more key columns and one or more
            // aggregations, like Power Query's Group By dialog. The older
            // single-aggregation shape ({column, value, fn}) still works.
            if (step.type === "aggregate") {
                const keys = Array.isArray(step.columns) && step.columns.length
                    ? step.columns
                    : [step.column];
                const aggs = Array.isArray(step.aggs) && step.aggs.length
                    ? step.aggs
                    : [{ fn: step.fn, column: step.value, name: `${step.fn}_${step.value}` }];

                const groups = new Map();

                rows.forEach(row => {
                    const key = keys.map(column => String(row[column] ?? "")).join("\u0001");
                    if (!groups.has(key)) groups.set(key, []);
                    groups.get(key).push(row);
                });

                rows = [...groups.values()].map(group => {
                    const output = {};
                    keys.forEach(column => { output[column] = group[0][column]; });

                    aggs.forEach(agg => {
                        const name = agg.name || `${agg.fn}_${agg.column || "rows"}`;
                        if (agg.fn === "countRows") { output[name] = group.length; return; }

                        const numbers = group
                            .map(row => toNumber(row[agg.column]))
                            .filter(number => number !== null);

                        let result;
                        if (agg.fn === "sum") result = numbers.reduce((total, number) => total + number, 0);
                        else if (agg.fn === "avg") result = numbers.length ? numbers.reduce((total, number) => total + number, 0) / numbers.length : 0;
                        else if (agg.fn === "min") result = numbers.length ? Math.min(...numbers) : 0;
                        else if (agg.fn === "max") result = numbers.length ? Math.max(...numbers) : 0;
                        else if (agg.fn === "distinct") result = new Set(group.map(row => String(row[agg.column] ?? ""))).size;
                        else result = group.length;

                        output[name] = Math.round(result * 10000) / 10000;
                    });

                    return output;
                });
            }

            // unpivot: turn the chosen columns into Attribute / Value pairs -
            // the single most useful Power Query step for Excel sheets with a
            // column per month.
            if (step.type === "unpivot") {
                const targets = (step.columns || []).filter(Boolean);
                if (targets.length) {
                    const keep = getColumns(rows).filter(column => !targets.includes(column));
                    const attributeName = step.newName || "Attribute";
                    const valueName = step.newName2 || "Value";
                    const output = [];

                    rows.forEach(row => {
                        targets.forEach(column => {
                            if (step.dropBlanks && isBlankValue(row[column])) return;
                            const entry = {};
                            keep.forEach(other => { entry[other] = row[other]; });
                            entry[attributeName] = column;
                            entry[valueName] = row[column];
                            output.push(entry);
                        });
                    });

                    rows = output;
                }
            }

            // pivot: the reverse - values of one column become columns.
            if (step.type === "pivot") {
                const keep = getColumns(rows).filter(column => column !== step.column && column !== step.column2);
                const headers = [...new Set(rows.map(row => String(row[step.column] ?? "")))];
                const groups = new Map();

                rows.forEach(row => {
                    const key = keep.map(column => String(row[column] ?? "")).join("\u0001");
                    if (!groups.has(key)) groups.set(key, []);
                    groups.get(key).push(row);
                });

                rows = [...groups.values()].map(group => {
                    const output = {};
                    keep.forEach(column => { output[column] = group[0][column]; });

                    headers.forEach(header => {
                        const matching = group.filter(row => String(row[step.column] ?? "") === header);
                        const numbers = matching.map(row => toNumber(row[step.column2])).filter(number => number !== null);

                        let result;
                        if (step.fn === "count") result = matching.length;
                        else if (step.fn === "avg") result = numbers.length ? numbers.reduce((total, number) => total + number, 0) / numbers.length : null;
                        else if (step.fn === "min") result = numbers.length ? Math.min(...numbers) : null;
                        else if (step.fn === "max") result = numbers.length ? Math.max(...numbers) : null;
                        else result = numbers.length ? numbers.reduce((total, number) => total + number, 0) : null;

                        output[header] = result === null ? null : Math.round(result * 10000) / 10000;
                    });

                    return output;
                });
            }

            // split column by a delimiter, into Name.1, Name.2, ...
            if (step.type === "splitColumn") {
                const delimiter = step.value === "" ? " " : (step.value ?? " ");
                let widest = 1;

                const parts = rows.map(row => {
                    const pieces = String(row[step.column] ?? "").split(delimiter);
                    widest = Math.max(widest, pieces.length);
                    return pieces;
                });

                const limit = step.keep === "first" ? 1 : widest;

                rows = rows.map((row, index) => {
                    const copy = { ...row };
                    delete copy[step.column];
                    for (let part = 0; part < limit; part++) {
                        copy[`${step.column}.${part + 1}`] = parts[index][part] ?? null;
                    }
                    return copy;
                });
            }

            // extract: text before / after / between, first or last characters,
            // or the length. Power Query's Extract menu.
            if (step.type === "extract") {
                const name = step.newName || step.column;
                rows = rows.map(row => {
                    const text = String(row[step.column] ?? "");
                    let result = text;
                    const count = Math.max(0, Math.floor(Number(step.value) || 0));

                    if (step.convert === "first") result = text.slice(0, count);
                    else if (step.convert === "last") result = count ? text.slice(-count) : "";
                    else if (step.convert === "length") result = text.length;
                    else if (step.convert === "before") {
                        const at = text.indexOf(String(step.value ?? ""));
                        result = at < 0 ? "" : text.slice(0, at);
                    } else if (step.convert === "after") {
                        const needle = String(step.value ?? "");
                        const at = text.indexOf(needle);
                        result = at < 0 ? "" : text.slice(at + needle.length);
                    } else if (step.convert === "between") {
                        const from = text.indexOf(String(step.value ?? ""));
                        const to = text.lastIndexOf(String(step.value2 ?? ""));
                        result = from < 0 || to < 0 || to <= from ? "" : text.slice(from + String(step.value ?? "").length, to);
                    }

                    return { ...row, [name]: result };
                });
            }

            // date parts: year, month, quarter and so on, as new columns.
            if (step.type === "datePart") {
                const months = ["January", "February", "March", "April", "May", "June",
                    "July", "August", "September", "October", "November", "December"];
                const days = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];
                const name = step.newName || `${step.column} ${step.convert}`;

                rows = rows.map(row => {
                    const date = parseDate(row[step.column]);
                    let result = null;

                    if (date) {
                        if (step.convert === "year") result = date.getFullYear();
                        else if (step.convert === "month") result = date.getMonth() + 1;
                        else if (step.convert === "monthName") result = months[date.getMonth()];
                        else if (step.convert === "quarter") result = "Q" + (Math.floor(date.getMonth() / 3) + 1);
                        else if (step.convert === "day") result = date.getDate();
                        else if (step.convert === "weekday") result = days[date.getDay()];
                        else if (step.convert === "yearMonth") result = date.getFullYear() + "-" + String(date.getMonth() + 1).padStart(2, "0");
                    }

                    return { ...row, [name]: result };
                });
            }

            // index column: 1, 2, 3 ... (Power Query's Add Index Column).
            if (step.type === "index") {
                const start = Number(step.value);
                const from = isNaN(start) ? 1 : start;
                const name = step.newName || "Index";
                rows = rows.map((row, position) => ({ ...row, [name]: from + position }));
            }

            // conditional column: if <column> <operator> <value> then X else Y.
            if (step.type === "conditional" && step.newName) {
                rows = rows.map(row => {
                    const actual = row[step.column];
                    const actualText = String(actual ?? "").toLowerCase();
                    const expectedText = String(step.value ?? "").toLowerCase();
                    const actualNumber = toNumber(actual);
                    const expectedNumber = toNumber(step.value);
                    let hit = false;

                    if (step.operator === "contains") hit = actualText.includes(expectedText);
                    else if (step.operator === "equals") hit = String(actual ?? "") === String(step.value ?? "");
                    else if (step.operator === "notEquals") hit = String(actual ?? "") !== String(step.value ?? "");
                    else if (step.operator === "isBlank") hit = isBlankValue(actual);
                    else if (step.operator === "isNotBlank") hit = !isBlankValue(actual);
                    else if (actualNumber !== null && expectedNumber !== null) {
                        if (step.operator === "gt") hit = actualNumber > expectedNumber;
                        else if (step.operator === "lt") hit = actualNumber < expectedNumber;
                        else if (step.operator === "gte") hit = actualNumber >= expectedNumber;
                        else if (step.operator === "lte") hit = actualNumber <= expectedNumber;
                    }

                    return { ...row, [step.newName]: hit ? (step.thenValue ?? "") : (step.elseValue ?? "") };
                });
            }

            // round a numeric column to N decimals.
            if (step.type === "round") {
                const places = Math.max(0, Math.floor(Number(step.value) || 0));
                const factor = Math.pow(10, places);
                rows = rows.map(row => {
                    const number = toNumber(row[step.column]);
                    return number === null ? row : { ...row, [step.column]: Math.round(number * factor) / factor };
                });
            }

            // duplicate a column, keeping the original.
            if (step.type === "duplicateColumn") {
                const name = step.newName || `${step.column} - Copy`;
                rows = rows.map(row => ({ ...row, [name]: row[step.column] }));
            }

            // keep only the chosen columns (Power Query's "Remove Other Columns").
            if (step.type === "keepColumns") {
                const keep = (step.columns || []).filter(Boolean);
                if (keep.length) {
                    rows = rows.map(row => {
                        const output = {};
                        keep.forEach(column => { output[column] = row[column]; });
                        return output;
                    });
                }
            }

            // keep or remove a range of rows.
            if (step.type === "keepRange" || step.type === "removeRange") {
                const from = Math.max(1, Math.floor(Number(step.value) || 1)) - 1;
                const count = Math.max(0, Math.floor(Number(step.value2) || 0));
                rows = step.type === "keepRange"
                    ? rows.slice(from, from + (count || rows.length))
                    : [...rows.slice(0, from), ...rows.slice(from + (count || 1))];
            }

            // keep the LAST n rows.
            if (step.type === "bottomN") {
                const count = Math.max(0, Math.floor(Number(step.value) || 0));
                rows = count ? rows.slice(-count) : rows;
            }

            // fill up: the opposite of fill down.
            if (step.type === "fillUp") {
                let next = null;
                for (let index = rows.length - 1; index >= 0; index--) {
                    const value = rows[index][step.column];
                    if (isBlankValue(value)) rows[index] = { ...rows[index], [step.column]: next };
                    else next = value;
                }
            }

            // remove rows the column could not be read as a number - Power
            // Query's "Remove Errors" after a type change.
            if (step.type === "removeErrors") {
                rows = rows.filter(row => isBlankValue(row[step.column]) || toNumber(row[step.column]) !== null);
            }

            if (step.type === "removeColumn") {
                rows = rows.map(row => {
                    const copy = { ...row };
                    delete copy[step.column];
                    return copy;
                });
            }

            if (step.type === "dedupe" || step.type === "dedupeAll") {
                const seen = new Set();
                rows = rows.filter(row => {
                    const id = step.type === "dedupe"
                        ? String(row[step.column] ?? "")
                        : JSON.stringify(row);
                    if (seen.has(id)) return false;
                    seen.add(id);
                    return true;
                });
            }

            if (step.type === "removeBlanks") {
                rows = rows.filter(row => String(row[step.column] ?? "").trim() !== "");
            }

            if (step.type === "fillDown") {
                let last = null;
                rows = rows.map(row => {
                    const value = row[step.column];
                    if (value === null || value === undefined || String(value).trim() === "") {
                        return { ...row, [step.column]: last };
                    }
                    last = value;
                    return row;
                });
            }

            if (step.type === "replace") {
                rows = rows.map(row => {
                    const text = String(row[step.column] ?? "");

                    // "part" replaces the text wherever it appears in the cell;
                    // the default still replaces only a whole-cell match, as
                    // Power Query does.
                    if (step.mode === "part") {
                        const find = String(step.value ?? "");
                        if (!find) return row;
                        return { ...row, [step.column]: text.split(find).join(String(step.newName ?? "")) };
                    }

                    return text.trim() === String(step.value ?? "").trim()
                        ? { ...row, [step.column]: step.newName }
                        : row;
                });
            }

            if (step.type === "convert") {
                rows = rows.map(row => {
                    const value = row[step.column];
                    let next = value;

                    if (step.convert === "number") next = toNumber(value);
                    else if (step.convert === "integer") {
                        const number = toNumber(value);
                        next = number === null ? null : Math.round(number);
                    }
                    else if (step.convert === "text") next = value === null || value === undefined ? "" : String(value);
                    else if (step.convert === "upper") next = String(value ?? "").toUpperCase();
                    else if (step.convert === "lower") next = String(value ?? "").toLowerCase();
                    else if (step.convert === "proper") next = String(value ?? "").toLowerCase()
                        .replace(/(^|[\s\-/])(\w)/g, (all, lead, letter) => lead + letter.toUpperCase());
                    else if (step.convert === "trim") next = String(value ?? "").trim();
                    else if (step.convert === "clean") next = String(value ?? "").replace(/\s+/g, " ").trim();
                    else if (step.convert === "date") {
                        const date = parseDate(value);
                        next = date ? date.toISOString().slice(0, 10) : null;
                    }
                    else if (step.convert === "percent") {
                        const number = toNumber(value);
                        next = number === null ? null : Math.round(number * 1000) / 10;
                    }

                    return { ...row, [step.column]: next };
                });
            }

            if (step.type === "topN") {
                const count = Math.max(0, Math.floor(Number(step.value) || 0));
                rows = rows.slice(0, count);
            }

            if (step.type === "addColumn" && step.newName) {
                rows = rows.map(row => {
                    const a = row[step.column];
                    const b = row[step.column2];
                    let result = null;

                    if (step.calc === "concat") {
                        result = `${a ?? ""}${b ?? ""}`;
                    } else if (step.calc === "concatSpace") {
                        result = `${a ?? ""} ${b ?? ""}`.trim();
                    } else if (step.calc === "concatDash") {
                        result = `${a ?? ""} - ${b ?? ""}`;
                    } else {
                        const x = toNumber(a);
                        const y = toNumber(b);

                        if (x !== null && y !== null) {
                            if (step.calc === "add") result = x + y;
                            if (step.calc === "subtract") result = x - y;
                            if (step.calc === "multiply") result = x * y;
                            if (step.calc === "divide") result = y === 0 ? null : x / y;
                            // percent of: A as a percentage of B, the most
                            // common custom column on a target vs actual sheet.
                            if (step.calc === "percentOf") result = y === 0 ? null : (x / y) * 100;
                            if (step.calc === "difference") result = x - y;
                            if (step.calc === "percentChange") result = y === 0 ? null : ((x - y) / Math.abs(y)) * 100;
                            if (result !== null) result = Math.round(result * 10000) / 10000;
                        }
                    }

                    return { ...row, [step.newName]: result };
                });
            }

            if (step.type === "rename" && step.newName) {
                rows = rows.map(row =>
                    Object.fromEntries(
                        Object.entries(row).map(([key, value]) => [
                            key === step.column ? step.newName : key,
                            value
                        ])
                    )
                );
            }
        }

        return rows;
    }

    function render() {
        const rows = transform(state.viewStep);
        const columns = getColumns(rows);
        const numericColumns = [];
        let total = 0;
        let numericCount = 0;

        rows.forEach(row => {
            columns.forEach(column => {
                const number = toNumber(row[column]);

                if (number !== null) {
                    total += number;
                    numericCount++;

                    if (!numericColumns.includes(column)) {
                        numericColumns.push(column);
                    }
                }
            });
        });

        $("dfRows").textContent = rows.length.toLocaleString();
        $("dfSales").textContent = total.toLocaleString(undefined, {
            maximumFractionDigits: 2
        });
        $("dfUnits").textContent = numericColumns.length.toLocaleString();
        $("dfAvg").textContent = (numericCount ? total / numericCount : 0)
            .toLocaleString(undefined, {
                maximumFractionDigits: 2
            });

        renderTable(rows, columns);
        renderSteps();
        renderDatasetInfo();
        renderCombineSummary();
        refreshColumnPickers(rows);
        renderReport(state.viewStep == null ? rows : transform());

        if (isReportVisible()) {
            renderReportView();
        }
    }

    // ------------------------------------------------------------------
    //  Preview table: column header menus and column profiling
    //
    //  In Power Query the header is the main control: a caret opens sort,
    //  filter-by-value and the column transforms, and a quality bar under it
    //  shows how much of the column is filled. Both are built here.
    // ------------------------------------------------------------------
    const PREVIEW_LIMIT = 1000;

    function renderTable(rows, columns) {
        if (!rows.length) {
            $("dfTable").innerHTML = `
                <div class="p-10 text-center text-slate-400">
                    No rows match the current transforms.
                </div>`;
            return;
        }

        const profiles = {};
        const types = {};
        columns.forEach(column => {
            types[column] = columnType(rows, column);
            if (state.showProfile) profiles[column] = columnProfile(rows, column);
        });

        // profile row: the quality bar and value distribution under each
        // header, drawn only when "Column profile" is on (it costs a pass
        // over every row). Power Query calls these Column quality and
        // Column distribution.
        const profileRow = state.showProfile
            ? `<tr>${columns.map(column => {
                const profile = profiles[column];
                const validPercent = profile.total ? (profile.valid / profile.total) * 100 : 0;
                const biggest = profile.top.length ? profile.top[0][1] : 1;

                // bar: one block per distinct value, tallest = most common
                const bars = profile.top.slice(0, 12).map(entry => {
                    const height = Math.max(2, Math.round((entry[1] / biggest) * 24));
                    return `<i class="block w-1.5 rounded bg-teal-100"
                               style="height:${height}px"
                               title="${escapeHtml(entry[0])} — ${entry[1].toLocaleString()} row(s)"></i>`;
                }).join("");

                return `
                    <td class="border-b border-slate-200 bg-white px-4 pb-3 pt-2 align-top">
                        <div class="flex h-1.5 w-full overflow-hidden rounded bg-slate-100">
                            <i class="block h-2 bg-teal-600" style="width:${validPercent.toFixed(1)}%"></i>
                            <i class="block h-2 bg-slate-300" style="width:${(100 - validPercent).toFixed(1)}%"></i>
                        </div>
                        <div class="mt-1 whitespace-nowrap text-[10px] font-semibold text-slate-500">
                            ${Math.round(validPercent)}% filled &middot; ${profile.empty.toLocaleString()} empty &middot;
                            ${profile.distinct.toLocaleString()} distinct
                        </div>
                        <div class="mt-1 flex items-end gap-1" style="height:26px">${bars}</div>
                    </td>`;
            }).join("")}</tr>`
            : "";

        $("dfTable").innerHTML = `
            <table class="min-w-full text-sm">
                <thead class="sticky top-0 bg-slate-50">
                    <tr>
                        ${columns.map(column => {
                            const badge = TYPE_BADGE[types[column]];
                            return `
                            <th class="whitespace-nowrap border-b px-4 py-3 text-left font-black">
                                <span class="mr-2 inline-flex h-4 items-center justify-center rounded px-1 text-[10px] font-black ${badge.tone}"
                                      title="Data type: ${types[column]}">${badge.text}</span>
                                ${escapeHtml(column)}
                                <button type="button"
                                        class="ml-2 inline-flex h-5 w-5 items-center justify-center rounded text-[10px] font-black text-slate-500 hover:bg-slate-200 hover:text-slate-900"
                                        data-df-colmenu="${escapeHtml(column)}"
                                        aria-haspopup="true" aria-expanded="false"
                                        title="Column menu — sort, filter and transform">&#9662;</button>
                            </th>`;
                        }).join("")}
                    </tr>
                    ${profileRow}
                </thead>
                <tbody>
                    ${rows.slice(0, PREVIEW_LIMIT).map(row => `
                        <tr class="border-b border-slate-100 hover:bg-slate-50">
                            ${columns.map(column => `
                                <td class="whitespace-nowrap px-4 py-2 text-slate-600">
                                    ${formatValue(row[column])}
                                </td>
                            `).join("")}
                        </tr>
                    `).join("")}
                </tbody>
            </table>
            ${rows.length > PREVIEW_LIMIT
                ? `<div class="p-3 text-xs text-slate-400">Showing first ${PREVIEW_LIMIT.toLocaleString()} rows of ${rows.length.toLocaleString()}.</div>`
                : ""}`;

        $("dfTable").querySelectorAll("[data-df-colmenu]").forEach(button => {
            button.onclick = event => {
                event.stopPropagation();
                openColumnMenu(button.dataset.dfColmenu, button, rows, types[button.dataset.dfColmenu]);
            };
        });
    }

    // ---------------- column header menu ----------------
    let openMenu = null;

    function closeColumnMenu() {
        if (!openMenu) return;
        openMenu.element.remove();
        if (openMenu.button) openMenu.button.setAttribute("aria-expanded", "false");
        openMenu = null;
    }

    document.addEventListener("click", event => {
        if (openMenu && !openMenu.element.contains(event.target)) closeColumnMenu();
    });

    document.addEventListener("keydown", event => {
        if (event.key === "Escape") closeColumnMenu();
    });

    function pushStep(step, message) {
        rememberSteps();
        const at = state.viewStep == null ? state.steps.length : state.viewStep;
        state.steps.splice(at, 0, step);
        state.viewStep = at + 1 >= state.steps.length ? null : at + 1;
        saveSteps();
        render();
        setStatus(message || `Step added: ${describeStep(step)}`);
    }

    function openColumnMenu(column, button, rows, type) {
        closeColumnMenu();

        const profile = columnProfile(rows, column);
        const stats = type === "number" ? columnStats(rows, column) : null;
        const values = profile.top.slice(0, 500);

        // menu: built with the same Tailwind classes the rest of the page
        // uses. Position and max-height are inline styles because they are
        // worked out from where the header button actually is.
        const item = "flex w-full items-center gap-2 rounded px-3 py-2 text-left text-xs font-semibold text-slate-700 hover:bg-slate-100";
        const itemDanger = "flex w-full items-center gap-2 rounded px-3 py-2 text-left text-xs font-semibold text-red-600 hover:bg-slate-100";
        const head = "px-3 pb-2 pt-2 text-[10px] font-black uppercase tracking-wider text-slate-400";

        const element = document.createElement("div");
        element.className = "fixed flex w-72 flex-col overflow-hidden rounded-xl border border-slate-300 bg-white text-xs shadow-2xl";
        element.style.zIndex = "9000";
        element.style.maxHeight = "70vh";
        element.innerHTML = `
            <!-- menu: sort this column -->
            <div class="border-b border-slate-200 p-1">
                <div class="${head}">${escapeHtml(column)} &middot; ${type}</div>
                    <button type="button" class="${item}" data-act="sortAsc">&uarr;&nbsp; Sort ascending</button>
                <button type="button" class="${item}" data-act="sortDesc">&darr;&nbsp; Sort descending</button>
            </div>
            <!-- menu: column transforms -->
            <div class="border-b border-slate-200 p-1">
                <button type="button" class="${item}" data-act="rename">Rename…</button>
                <button type="button" class="${item}" data-act="duplicate">Duplicate column</button>
                <button type="button" class="${item}" data-act="groupBy">Group by this column</button>
                <button type="button" class="${item}" data-act="fillDown">Fill down</button>
                <button type="button" class="${item}" data-act="trim">Trim spaces</button>
                <button type="button" class="${item}" data-act="split">Split by delimiter…</button>
                ${type === "date" ? `<button type="button" class="${item}" data-act="year">Add year column</button>` : ""}
                ${type === "number" ? `<button type="button" class="${item}" data-act="round">Round…</button>` : ""}
                <button type="button" class="${itemDanger}" data-act="remove">Remove column</button>
                <button type="button" class="${itemDanger}" data-act="keepOnly">Remove other columns</button>
            </div>
            ${stats ? `
            <!-- menu: column statistics, numeric columns only -->
            <div class="border-b border-slate-200 p-1">
                <div class="${head}">Statistics</div>
                <div class="px-3 pb-2 leading-5 text-slate-600">
                    Sum ${stats.sum.toLocaleString(undefined, { maximumFractionDigits: 2 })}<br>
                    Average ${stats.average.toLocaleString(undefined, { maximumFractionDigits: 2 })}<br>
                    Min ${stats.min.toLocaleString()} &middot; Max ${stats.max.toLocaleString()}<br>
                    Median ${stats.median.toLocaleString(undefined, { maximumFractionDigits: 2 })}
                </div>
            </div>` : ""}
            <!-- menu: filter by value, the tick-box list as in Excel -->
            <div class="flex min-w-0 flex-col gap-2 border-b border-slate-200 p-3">
                <div class="text-[10px] font-black uppercase tracking-wider text-slate-400">Filter by value</div>
                <input type="search" data-df-search placeholder="Search values…"
                       class="w-full rounded border border-slate-300 px-2 py-1.5 text-xs" />
                <label class="flex cursor-pointer items-center gap-2 rounded px-1 py-1 font-bold text-slate-700 hover:bg-slate-100">
                    <input type="checkbox" data-df-all checked />
                    <span class="min-w-0 flex-1 truncate">(Select all)</span>
                    <span class="text-[10px] text-slate-400">${profile.distinct.toLocaleString()}</span>
                </label>
                <div data-df-values class="overflow-y-auto rounded border border-slate-200 p-1" style="max-height:190px">
                    ${values.map(entry => `
                        <label class="flex cursor-pointer items-center gap-2 rounded px-1 py-1 text-slate-600 hover:bg-slate-100"
                               data-df-text="${escapeHtml(entry[0].toLowerCase())}">
                            <input type="checkbox" value="${escapeHtml(entry[0])}" checked />
                            <span class="min-w-0 flex-1 truncate" title="${escapeHtml(entry[0])}">${escapeHtml(entry[0])}</span>
                            <span class="text-[10px] text-slate-400">${entry[1].toLocaleString()}</span>
                        </label>`).join("")}
                    ${profile.empty ? `
                        <label class="flex cursor-pointer items-center gap-2 rounded px-1 py-1 text-slate-600 hover:bg-slate-100" data-df-text="(blank)">
                            <input type="checkbox" value="" checked />
                            <span class="min-w-0 flex-1 truncate">(blank)</span>
                            <span class="text-[10px] text-slate-400">${profile.empty.toLocaleString()}</span>
                        </label>` : ""}
                </div>
                ${profile.distinct > values.length
                    ? `<div class="text-[10px] text-slate-400">Showing the ${values.length} most common of ${profile.distinct.toLocaleString()} values.</div>`
                    : ""}
            </div>
            <!-- menu: footer buttons -->
            <div class="flex gap-2 border-t border-slate-200 bg-slate-50 p-3">
                <!-- button: Cancel -->
                <button type="button" data-act="cancel"
                        class="flex-1 rounded border border-slate-300 bg-white px-3 py-1.5 text-xs font-bold text-slate-600 hover:bg-slate-100">Cancel</button>
                <!-- button: Apply filter -->
                <button type="button" data-act="applyFilter"
                        class="flex-1 rounded bg-teal-600 px-3 py-1.5 text-xs font-bold text-white hover:bg-teal-700">Apply filter</button>
            </div>`;

        document.body.appendChild(element);

        // keep the menu on screen next to its header button
        const box = button.getBoundingClientRect();
        const width = 268;
        element.style.left = Math.max(8, Math.min(box.left, window.innerWidth - width - 8)) + "px";
        element.style.top = Math.min(box.bottom + 6, window.innerHeight - 80) + "px";

        button.setAttribute("aria-expanded", "true");
        openMenu = { element, button, column };

        const search = element.querySelector("[data-df-search]");
        const list = element.querySelector("[data-df-values]");
        const all = element.querySelector("[data-df-all]");

        search.oninput = () => {
            const needle = search.value.trim().toLowerCase();
            list.querySelectorAll("[data-df-text]").forEach(label => {
                label.style.display = !needle || label.dataset.dfText.includes(needle) ? "" : "none";
            });
        };

        all.onchange = () => {
            list.querySelectorAll('input[type="checkbox"]').forEach(box2 => {
                if (box2.closest("label").style.display !== "none") box2.checked = all.checked;
            });
        };

        element.querySelectorAll("[data-act]").forEach(item => {
            item.onclick = () => {
                const act = item.dataset.act;

                if (act === "cancel") { closeColumnMenu(); return; }

                if (act === "applyFilter") {
                    const picked = [...list.querySelectorAll('input[type="checkbox"]')]
                        .filter(box2 => box2.checked)
                        .map(box2 => box2.value);
                    const total = list.querySelectorAll('input[type="checkbox"]').length;
                    closeColumnMenu();

                    if (!picked.length) { setStatus("Pick at least one value to keep."); return; }
                    if (picked.length === total) { setStatus("Every value is kept — no filter added."); return; }

                    pushStep({ type: "filterValues", column, values: picked, exclude: false });
                    return;
                }

                closeColumnMenu();

                if (act === "sortAsc") pushStep({ type: "sort", column, direction: "asc" });
                else if (act === "sortDesc") pushStep({ type: "sort", column, direction: "desc" });
                else if (act === "remove") pushStep({ type: "removeColumn", column });
                else if (act === "duplicate") pushStep({ type: "duplicateColumn", column, newName: column + " - Copy" });
                else if (act === "fillDown") pushStep({ type: "fillDown", column });
                else if (act === "trim") pushStep({ type: "convert", column, convert: "trim" });
                else if (act === "year") pushStep({ type: "datePart", column, convert: "year", newName: column + " Year" });
                else if (act === "keepOnly") pushStep({ type: "keepColumns", columns: [column] });
                else if (act === "rename") {
                    const name = window.prompt("New name for \"" + column + "\":", column);
                    if (name && name.trim() && name.trim() !== column) {
                        pushStep({ type: "rename", column, newName: name.trim() });
                    }
                } else if (act === "split") {
                    const delimiter = window.prompt("Split \"" + column + "\" by which character?", ",");
                    if (delimiter !== null) pushStep({ type: "splitColumn", column, value: delimiter });
                } else if (act === "round") {
                    const places = window.prompt("Round \"" + column + "\" to how many decimals?", "0");
                    if (places !== null) pushStep({ type: "round", column, value: places });
                } else if (act === "groupBy") {
                    $("dfType").value = "aggregate";
                    updateTransformUi();
                    $("dfColumn").value = column;
                    $("dfType").scrollIntoView({ behavior: "smooth", block: "center" });
                    setStatus("Choose what to summarise, then add the step.");
                }
            };
        });
    }

    const CALC_SYMBOL = {
        concat: "&", concatSpace: "& ' ' &", concatDash: "& ' - ' &",
        add: "+", subtract: "-", multiply: "x", divide: "/",
        percentOf: "% of", difference: "-", percentChange: "% change vs"
    };
    const OPERATOR_SYMBOL = {
        contains: "contains", notContains: "does not contain",
        startsWith: "starts with", endsWith: "ends with",
        equals: "=", notEquals: "<>", gt: ">", lt: "<", gte: ">=", lte: "<=",
        between: "between", isBlank: "is blank", isNotBlank: "is not blank",
        in: "is one of", notIn: "is not one of"
    };

    function describeStep(step) {
        // a step the user renamed keeps its own label, as in Power Query
        if (step.label) return step.label;

        switch (step.type) {
            case "filterValues": {
                const shown = (step.values || []).slice(0, 3).join(", ");
                const more = (step.values || []).length > 3 ? ` +${step.values.length - 3} more` : "";
                return `${step.exclude ? "Exclude" : "Keep"} in ${step.column}: ${shown}${more}`;
            }
            case "unpivot": return `Unpivot ${(step.columns || []).length} column(s) to ${step.newName || "Attribute"} / ${step.newName2 || "Value"}`;
            case "pivot": return `Pivot ${step.column} using ${step.fn || "sum"}(${step.column2})`;
            case "splitColumn": return `Split ${step.column} by "${step.value}"`;
            case "extract": return `Extract ${step.convert} from ${step.column}`;
            case "datePart": return `Add ${step.convert} of ${step.column}`;
            case "index": return `Add index column from ${step.value || 1}`;
            case "conditional": return `Add ${step.newName} = if ${step.column} ${OPERATOR_SYMBOL[step.operator] || step.operator} ${step.value}`;
            case "round": return `Round ${step.column} to ${step.value} decimals`;
            case "duplicateColumn": return `Duplicate ${step.column}`;
            case "keepColumns": return `Keep ${(step.columns || []).length} column(s)`;
            case "keepRange": return `Keep rows ${step.value} to ${Number(step.value) + Number(step.value2) - 1}`;
            case "removeRange": return `Remove ${step.value2} row(s) from row ${step.value}`;
            case "bottomN": return `Keep last ${step.value} rows`;
            case "fillUp": return `Fill up ${step.column}`;
            case "removeErrors": return `Remove errors in ${step.column}`;
        }

        if (step.type === "sort" && Array.isArray(step.by)) {
            return "Sort " + step.by.map(level => `${level.column} ${level.direction === "desc" ? "desc" : "asc"}`).join(", ");
        }

        if (step.type === "aggregate" && Array.isArray(step.aggs)) {
            const keys = (step.columns || [step.column]).join(", ");
            return `Group by ${keys}: ${step.aggs.map(agg => agg.fn === "countRows" ? "count rows" : `${agg.fn}(${agg.column})`).join(", ")}`;
        }

        switch (step.type) {
            case "filter": return `Filter ${step.column} ${OPERATOR_SYMBOL[step.operator] || step.operator} ${step.value}`;
            case "sort": return `Sort ${step.column} ${step.direction === "desc" ? "descending" : "ascending"}`;
            case "aggregate": return `Group by ${step.column}: ${step.fn}(${step.value})`;
            case "rename": return `Rename ${step.column} to ${step.newName}`;
            case "removeColumn": return `Remove column ${step.column}`;
            case "dedupe": return `Remove duplicates in ${step.column}`;
            case "dedupeAll": return "Remove duplicate rows";
            case "removeBlanks": return `Remove blank rows in ${step.column}`;
            case "fillDown": return `Fill down ${step.column}`;
            case "replace": return `Replace "${step.value}" with "${step.newName}" in ${step.column}`;
            case "convert": return `Convert ${step.column} to ${step.convert}`;
            case "topN": return `Keep first ${step.value} rows`;
            case "addColumn": return `Add column ${step.newName} = ${step.column} ${CALC_SYMBOL[step.calc] || "?"} ${step.column2}`;
            default: return `${step.type} · ${step.column}`;
        }
    }


    // ------------------------------------------------------------------
    // Shared store
    //
    // This used to live in localStorage alone, which meant a pipeline or a
    // relationship someone built was invisible to everyone else, gone when
    // the browser cache was cleared, and absent on any other machine. It now
    // goes to /api/report-edits - the same generic page+element JSON store
    // report-editor.js and element-controls.js already use, so there is no
    // new table and no migration.
    //
    // Reads are open to any signed-in user; writes are admin-only server
    // side. A non-admin therefore still gets a working local copy (the POST
    // is refused and localStorage carries it), while the shared version an
    // admin saved is what everyone opens by default.
    // ------------------------------------------------------------------
    var SHARED_API = '/api/report-edits';
    var SHARED_PAGE = 'DataFlowStudio';
    var sharedCache = null;
    var sharedPromise = null;

    function sharedLoad() {
        if (sharedPromise) return sharedPromise;
        sharedPromise = fetch(SHARED_API + '?page=' + encodeURIComponent(SHARED_PAGE), {
            headers: { Accept: 'application/json' }, cache: 'no-store'
        })
            .then(function (r) { return r.ok ? r.json() : {}; })
            .then(function (d) { sharedCache = d || {}; return sharedCache; })
            .catch(function () { sharedCache = {}; return sharedCache; });
        return sharedPromise;
    }

    function sharedGet(id) {
        var row = sharedCache && sharedCache[id];
        return row && Object.prototype.hasOwnProperty.call(row, 'v') ? row.v : null;
    }

    function sharedSet(id, value) {
        if (sharedCache) sharedCache[id] = { v: value };
        // Fire and forget. A 403 just means this user is not an admin, and
        // their local copy below is already saved.
        try {
            fetch(SHARED_API, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ page: SHARED_PAGE, elementId: id, payload: { v: value } })
            }).catch(function () { });
        } catch (e) { }
    }

    // Applied steps are remembered per dataset (Power Query keeps its query
    // in the .pbix; this is the browser equivalent). Skipped while a
    // merge/append is active because those steps refer to combined columns.
    const STEPS_PREFIX = "mis_dataflow_steps_v1:";

    function localSteps(key) {
        try {
            const parsed = JSON.parse(window.localStorage.getItem(STEPS_PREFIX + key) || "[]");
            return Array.isArray(parsed) ? parsed : [];
        } catch (error) {
            return [];
        }
    }

    // The shared copy wins when there is one, so everybody opens the pipeline
    // an administrator curated rather than whatever their own browser last
    // happened to hold.
    async function loadSteps(key) {
        await sharedLoad();

        const shared = sharedGet("df:steps:" + key);
        if (Array.isArray(shared)) return shared;

        return localSteps(key);
    }

    function saveSteps() {
        if (!state.key || state.combine) {
            return;
        }

        try {
            if (state.steps.length) {
                window.localStorage.setItem(STEPS_PREFIX + state.key, JSON.stringify(state.steps));
            } else {
                window.localStorage.removeItem(STEPS_PREFIX + state.key);
            }
        } catch (error) { /* storage unavailable - the shared copy below still saves */ }

        sharedSet("df:steps:" + state.key, state.steps);
    }

    // ------------------------------------------------------------------
    //  Undo / redo over the step list
    //
    //  Power Query has no undo of its own - deleting the wrong step is final.
    //  Here every change to state.steps goes through rememberSteps() first,
    //  so Undo puts the whole list back.
    // ------------------------------------------------------------------
    const history = { past: [], future: [] };
    const HISTORY_LIMIT = 50;

    function snapshotSteps() {
        return JSON.parse(JSON.stringify(state.steps));
    }

    function rememberSteps() {
        history.past.push(snapshotSteps());
        if (history.past.length > HISTORY_LIMIT) history.past.shift();
        history.future.length = 0;
        updateHistoryButtons();
    }

    function updateHistoryButtons() {
        const undo = $("dfUndo");
        const redo = $("dfRedo");
        if (undo) undo.disabled = !history.past.length;
        if (redo) redo.disabled = !history.future.length;
    }

    function undoSteps() {
        if (!history.past.length) return;
        history.future.push(snapshotSteps());
        state.steps = history.past.pop();
        state.viewStep = null;
        saveSteps();
        render();
        updateHistoryButtons();
        setStatus("Undo");
    }

    function redoSteps() {
        if (!history.future.length) return;
        history.past.push(snapshotSteps());
        state.steps = history.future.pop();
        state.viewStep = null;
        saveSteps();
        render();
        updateHistoryButtons();
        setStatus("Redo");
    }

    // ------------------------------------------------------------------
    //  Query script (Power Query's Advanced Editor, read-only)
    //
    //  The steps written out in order, so the whole query can be read,
    //  copied into a ticket, or checked by somebody who did not build it.
    // ------------------------------------------------------------------
    function buildScript() {
        const lines = [];
        lines.push(`let`);
        lines.push(`    Source = Sql.Database("${state.label || state.key}"),`);

        if (state.combine) {
            lines.push(`    ${state.combine.type === "merge" ? "MergedQueries" : "AppendedQueries"} = ${getCombineDescription()},`);
        }

        state.steps.forEach((step, index) => {
            const last = index === state.steps.length - 1;
            lines.push(`    Step${index + 1} = ${describeStep(step)}${last ? "" : ","}`);
        });

        lines.push(`in`);
        lines.push(`    ${state.steps.length ? "Step" + state.steps.length : "Source"}`);
        return lines.join("\n");
    }

    function showScript() {
        const existing = document.getElementById("dfScriptModal");
        if (existing) existing.remove();

        const wrap = document.createElement("div");
        wrap.id = "dfScriptModal";
        wrap.className = "fixed inset-0 flex items-center justify-center bg-slate-900/60 p-4";
        wrap.style.zIndex = "9500";
        wrap.innerHTML = `
            <!-- modal: the whole query written out, read-only -->
            <div class="flex w-full max-w-4xl flex-col gap-4 rounded-2xl bg-white p-6 shadow-2xl" style="max-height:86vh">
                <div class="flex items-start justify-between gap-4">
                    <div>
                        <div class="text-xs font-black uppercase tracking-wider text-teal-600">Query script</div>
                        <div class="mt-1 text-xl font-black text-slate-950">${escapeHtml(state.label || "Query")}</div>
                        <p class="mt-1 text-xs text-slate-400">Every applied step in order. Read-only — edit steps in the Applied Steps list.</p>
                    </div>
                    <div class="flex gap-2">
                        <!-- button: Copy the script -->
                        <button type="button" data-df-copy
                                class="rounded-lg border border-slate-200 bg-white px-3 py-2 text-xs font-bold text-slate-700 hover:bg-slate-50">Copy</button>
                        <!-- button: Close -->
                        <button type="button" data-df-close aria-label="Close"
                                class="h-8 w-8 rounded-lg border border-slate-200 bg-white text-base font-bold text-slate-700 hover:bg-slate-50">&times;</button>
                    </div>
                </div>
                <!-- script: the generated step list -->
                <pre class="overflow-y-auto whitespace-pre-wrap break-words rounded-xl bg-slate-950 p-4 font-mono text-xs leading-5 text-slate-300"
                     style="max-height:60vh">${escapeHtml(buildScript())}</pre>
            </div>`;

        document.body.appendChild(wrap);
        wrap.onclick = event => { if (event.target === wrap) wrap.remove(); };
        wrap.querySelector("[data-df-close]").onclick = () => wrap.remove();
        wrap.querySelector("[data-df-copy]").onclick = () => {
            const text = buildScript();
            if (navigator.clipboard) navigator.clipboard.writeText(text).catch(() => { });
            setStatus("Query script copied");
        };
    }

    // refresh: pull the dataset from SQL again, keeping every applied step -
    // Power BI's Refresh. The cached copy is dropped first so new imported
    // rows actually arrive.
    async function refreshDataset() {
        if (!state.key) return;

        const key = state.key;
        const keptSteps = snapshotSteps();
        state.loadedDatasets.delete(key);
        setStatus("Refreshing from SQL…");

        try {
            const data = await fetchDataset(key);
            state.rows = data.rows.map(row => ({ ...row }));
            state.originalRows = data.rows.map(row => ({ ...row }));
            state.headers = data.headers;
            state.steps = keptSteps;
            state.viewStep = null;
            state.combine = null;
            populateColumns();
            render();
            setStatus(`Refreshed — ${state.rows.length.toLocaleString()} rows, ${keptSteps.length} step(s) reapplied`);
        } catch (error) {
            setStatus("Refresh failed: " + error.message);
        }
    }

    function isReportVisible() {
        const section = document.querySelector('[data-df-view="report"]');
        return Boolean(section) && !section.classList.contains("hidden");
    }

    function renderSteps() {
        if (!state.steps.length && !state.combine) {
            $("dfSteps").innerHTML = `
                <div class="p-2 text-xs text-slate-400">
                    No applied steps.
                </div>`;
            return;
        }

        const items = [];
        const active = state.viewStep == null ? state.steps.length : state.viewStep;
        const offset = state.combine ? 2 : 1;

        if (state.combine) {
            items.push(`
                <div data-view-step="0" class="cursor-pointer rounded-xl border border-teal-100 bg-teal-50 p-2 text-xs ${active === 0 ? "ring-1 ring-teal-300" : ""}" title="Show the data right after this step">
                    <div class="flex items-center gap-2">
                        <span class="flex h-6 w-6 items-center justify-center rounded-lg bg-teal-600 font-black text-white">
                            1
                        </span>
                        <span class="flex-1 font-bold text-teal-800">
                            ${state.combine.type === "merge" ? "Merged Queries" : "Appended Queries"}
                        </span>
                    </div>
                    <div class="mt-2 pl-8 text-[10px] leading-4 text-teal-700">
                        ${escapeHtml(getCombineDescription())}
                    </div>
                </div>`);
        }

        state.steps.forEach((step, index) => {
            const applied = index < active;
            const current = index === active - 1;
            const last = index === state.steps.length - 1;

            items.push(`
                <div class="flex items-center gap-1 rounded-xl p-2 text-xs ${current ? "bg-teal-50 ring-1 ring-teal-200" : "bg-slate-50"} ${applied ? "" : "opacity-50"}">
                    <button data-view-step="${index + 1}" type="button" class="flex min-w-0 flex-1 items-center gap-2 text-left" title="Show the data after this step">
                        <span class="flex h-6 w-6 shrink-0 items-center justify-center rounded-lg bg-amber-100 font-black text-amber-700">
                            ${index + offset}
                        </span>
                        <span class="min-w-0 flex-1 break-words">
                            ${escapeHtml(describeStep(step))}
                        </span>
                    </button>
                    <button data-edit-step="${index}" type="button" title="Edit this step's settings" class="px-1 font-black text-slate-400 hover:text-teal-600">&#9881;</button>
                    <button data-rename-step="${index}" type="button" title="Rename this step" class="px-1 font-black text-slate-400 hover:text-teal-600">&#9998;</button>
                    <button data-move-up="${index}" type="button" ${index === 0 ? "disabled" : ""} title="Move step up" class="px-1 font-black text-slate-400 hover:text-teal-600 disabled:opacity-30">&uarr;</button>
                    <button data-move-down="${index}" type="button" ${last ? "disabled" : ""} title="Move step down" class="px-1 font-black text-slate-400 hover:text-teal-600 disabled:opacity-30">&darr;</button>
                    <button data-remove="${index}" type="button" title="Delete step" class="px-1 font-black text-slate-400 hover:text-red-500">&times;</button>
                </div>`);
        });

        const host = $("dfSteps");
        host.innerHTML = items.join("");

        const changed = message => {
            state.viewStep = null;
            saveSteps();
            render();
            setStatus(message);
        };

        host.querySelectorAll("[data-view-step]").forEach(element => {
            element.onclick = () => {
                const n = Number(element.dataset.viewStep);
                state.viewStep = n >= state.steps.length ? null : n;
                render();
            };
        });

        host.querySelectorAll("[data-remove]").forEach(button => {
            button.onclick = () => {
                rememberSteps();
                state.steps.splice(Number(button.dataset.remove), 1);
                changed("Step removed");
            };
        });

        host.querySelectorAll("[data-move-up]").forEach(button => {
            button.onclick = () => {
                rememberSteps();
                const i = Number(button.dataset.moveUp);
                [state.steps[i - 1], state.steps[i]] = [state.steps[i], state.steps[i - 1]];
                changed("Step moved up");
            };
        });

        host.querySelectorAll("[data-move-down]").forEach(button => {
            button.onclick = () => {
                rememberSteps();
                const i = Number(button.dataset.moveDown);
                [state.steps[i + 1], state.steps[i]] = [state.steps[i], state.steps[i + 1]];
                changed("Step moved down");
            };
        });

        // edit: load the step back into the Add Transform panel, which then
        // saves over it instead of adding another - Power Query's gear icon.
        host.querySelectorAll("[data-edit-step]").forEach(button => {
            button.onclick = () => beginEditStep(Number(button.dataset.editStep));
        });

        // rename: a step can carry its own label, as in Power Query.
        host.querySelectorAll("[data-rename-step]").forEach(button => {
            button.onclick = () => {
                const index = Number(button.dataset.renameStep);
                const step = state.steps[index];
                const label = window.prompt("Name for this step:", describeStep(step));
                if (label === null) return;
                rememberSteps();
                if (label.trim()) step.label = label.trim(); else delete step.label;
                changed("Step renamed");
            };
        });
    }

    function getCombineDescription() {
        if (!state.combine) {
            return "None";
        }

        if (state.combine.type === "append") {
            return `Append ${state.combine.datasets.length} SQL queries.`;
        }

        return `${getDatasetLabel(state.combine.secondaryDataset)} on ${state.combine.primaryColumn} = ${state.combine.secondaryColumn} · ${state.combine.joinKind}`;
    }

    function renderCombineSummary() {
        $("dfCombineSummary").textContent = state.combine
            ? state.combine.type === "merge"
                ? "Merge Queries"
                : "Append Queries"
            : "None";

        setEnabled("dfClearCombine", Boolean(state.combine));
    }

    function renderDatasetInfo() {
        $("dfDatasetInfo").innerHTML = state.key
            ? `<b>${escapeHtml(state.label)}</b><br>${state.originalRows.length.toLocaleString()} rows loaded from SQL<br>${state.headers.length.toLocaleString()} columns`
            : "No dataset selected.";

        $("dfSourceDataset").textContent = state.label || "None";
        $("dfPreviewSubtitle").textContent = state.key
            ? `SQL dataset: ${state.label}${state.viewStep != null ? ` · showing result after step ${state.viewStep} (click the last step to see everything)` : ""}`
            : "Select a dataset to load its SQL rows.";
        $("dfReportSource").textContent = state.key
            ? `Source: ${state.label} · SQL Server / imported Excel data`
            : "Load a SQL dataset to generate visuals.";
    }



    function renderReport(rows) {
        const columns = getColumns(rows);

        $("dfReportTable").innerHTML = rows
            .slice(0, 20)
            .map(row => `
                <tr>
                    ${columns.map(column => `
                        <td class="border-b border-slate-100 px-3 py-2 text-xs">
                            ${formatValue(row[column])}
                        </td>
                    `).join("")}
                </tr>`).join("");
    }

    function exportCsv() {
        const rows = transform();
        const columns = getColumns(rows);
        const csv = [
            columns.join(","),
            ...rows.map(row =>
                columns
                    .map(column => `"${String(row[column] ?? "").replaceAll('"', '""')}"`)
                    .join(",")
            )
        ].join("\n");

        const anchor = document.createElement("a");
        anchor.href = URL.createObjectURL(
            new Blob([csv], { type: "text/csv;charset=utf-8" })
        );
        anchor.download = `MIS-${(state.label || "DataFlow").replace(/[^a-z0-9]+/gi, "-")}.csv`;
        anchor.click();
        URL.revokeObjectURL(anchor.href);
    }

    // ------------------------------------------------------------------
    //  Add Transform panel
    //
    //  One panel drives every step type: fieldsByType says which inputs a
    //  type needs, and the rest are hidden. editingStep !== null means the
    //  panel is editing an existing step rather than adding a new one.
    // ------------------------------------------------------------------
    let editingStep = null;

    const FIELDS_BY_TYPE = {
        filter: ["column", "operator", "value", "value2"],
        filterValues: ["column", "value"],
        sort: ["column", "direction"],
        aggregate: ["column", "column2", "agg"],
        pivot: ["column", "column2", "agg"],
        unpivot: ["columns", "name", "name2"],
        rename: ["column", "name"],
        removeColumn: ["column"],
        keepColumns: ["columns"],
        duplicateColumn: ["column", "name"],
        dedupe: ["column"],
        dedupeAll: [],
        removeBlanks: ["column"],
        removeErrors: ["column"],
        fillDown: ["column"],
        fillUp: ["column"],
        replace: ["column", "value", "name", "mode"],
        convert: ["column", "convert"],
        round: ["column", "value"],
        splitColumn: ["column", "value"],
        extract: ["column", "convert", "value", "value2", "name"],
        datePart: ["column", "convert", "name"],
        index: ["value", "name"],
        conditional: ["column", "operator", "value", "then", "else", "name"],
        topN: ["value"],
        bottomN: ["value"],
        keepRange: ["value", "value2"],
        removeRange: ["value", "value2"],
        addColumn: ["column", "column2", "calc", "name"]
    };

    // Which choices the "Convert to" picker offers depends on the step: a
    // type change, an extraction and a date part all reuse the same control.
    const CONVERT_OPTIONS = {
        convert: [
            ["number", "Number (decimal)"], ["integer", "Whole number"], ["text", "Text"],
            ["date", "Date"], ["percent", "Fraction to percent"],
            ["upper", "UPPERCASE"], ["lower", "lowercase"], ["proper", "Capitalise Each Word"],
            ["trim", "Trim spaces"], ["clean", "Clean (collapse spaces)"]
        ],
        extract: [
            ["first", "First N characters"], ["last", "Last N characters"],
            ["length", "Text length"], ["before", "Text before delimiter"],
            ["after", "Text after delimiter"], ["between", "Text between delimiters"]
        ],
        datePart: [
            ["year", "Year"], ["quarter", "Quarter"], ["month", "Month number"],
            ["monthName", "Month name"], ["yearMonth", "Year-Month"],
            ["day", "Day of month"], ["weekday", "Day name"]
        ]
    };

    function setConvertOptions(type) {
        const options = CONVERT_OPTIONS[type] || CONVERT_OPTIONS.convert;
        const previous = $("dfConvert").value;
        $("dfConvert").innerHTML = options
            .map(([value, label]) => `<option value="${value}">${label}</option>`)
            .join("");
        if (options.some(option => option[0] === previous)) $("dfConvert").value = previous;
    }

    // The multi-column picker (unpivot, keep columns) is filled from the
    // query as it currently stands.
    function renderColumnChecklist(selected) {
        const columns = getColumns(transform(state.viewStep));
        const picked = new Set(selected || []);
        $("dfColumnsList").innerHTML = columns.map(column => `
            <label class="flex items-center gap-2 px-1 py-1 text-xs text-slate-600">
                <input type="checkbox" value="${escapeHtml(column)}" ${picked.has(column) ? "checked" : ""}>
                <span class="min-w-0 flex-1 truncate" title="${escapeHtml(column)}">${escapeHtml(column)}</span>
            </label>`).join("");
    }

    function pickedColumns() {
        return [...$("dfColumnsList").querySelectorAll('input[type="checkbox"]')]
            .filter(box => box.checked)
            .map(box => box.value);
    }

    function updateTransformUi() {
        const type = $("dfType").value;
        const fields = FIELDS_BY_TYPE[type] || ["column"];
        const show = (id, on) => $(id).classList.toggle("hidden", !on);

        show("dfColumnWrap", fields.includes("column"));
        show("dfColumn2Wrap", fields.includes("column2"));
        show("dfColumnsWrap", fields.includes("columns"));
        show("dfOperatorWrap", fields.includes("operator"));
        show("dfValueWrap", fields.includes("value"));
        show("dfValue2Wrap", fields.includes("value2"));
        show("dfDirectionWrap", fields.includes("direction"));
        show("dfAggWrap", fields.includes("agg"));
        show("dfConvertWrap", fields.includes("convert"));
        show("dfCalcWrap", fields.includes("calc"));
        show("dfRenameWrap", fields.includes("name"));
        show("dfName2Wrap", fields.includes("name2"));
        show("dfModeWrap", fields.includes("mode"));
        show("dfThenWrap", fields.includes("then"));
        show("dfElseWrap", fields.includes("else"));

        if (fields.includes("columns")) renderColumnChecklist(pickedColumns());
        if (fields.includes("convert")) setConvertOptions(type);

        $("dfColumnLabel").textContent =
            type === "aggregate" ? "Group by column"
            : type === "pivot" ? "Column to pivot (becomes headers)"
            : type === "addColumn" ? "First column (A)" : "Column";

        $("dfColumn2Label").textContent =
            type === "aggregate" ? "Value column"
            : type === "pivot" ? "Value column" : "Second column (B)";

        $("dfValueLabel").textContent =
            type === "replace" ? "Find value"
            : type === "topN" || type === "bottomN" ? "Number of rows"
            : type === "keepRange" || type === "removeRange" ? "First row number"
            : type === "round" ? "Decimal places"
            : type === "splitColumn" ? "Delimiter"
            : type === "index" ? "Start number"
            : type === "extract" ? "Characters / delimiter" : "Value";

        $("dfValue2Label").textContent =
            type === "filter" ? "Upper value (between)"
            : type === "extract" ? "Second delimiter"
            : "Number of rows";

        $("dfNewNameLabel").textContent =
            type === "replace" ? "Replace with"
            : type === "addColumn" || type === "conditional" || type === "index" ? "New column name"
            : type === "unpivot" ? "Attribute column name"
            : type === "extract" || type === "datePart" || type === "duplicateColumn" ? "New column name (blank = replace)"
            : "New name";

        $("dfValue").placeholder =
            type === "topN" || type === "bottomN" ? "e.g. 100"
            : type === "splitColumn" ? "e.g. , or -"
            : type === "round" ? "e.g. 2" : "Value...";

        $("dfAddTransform").textContent = editingStep === null ? "+ Add Transform" : "Save changes to step";

        if (type === "aggregate" || type === "pivot") {
            const rows = transform(state.viewStep);
            const numericColumn = getColumns(rows).find(column =>
                rows.some(row => toNumber(row[column]) !== null)
            );
            if (numericColumn && !$("dfColumn2").value) $("dfColumn2").value = numericColumn;
        }
    }

    // Reads the panel into a step object. Used by both Add and Save.
    function readStepFromPanel() {
        const type = $("dfType").value;
        const step = {
            type,
            column: $("dfColumn").value,
            column2: $("dfColumn2").value,
            operator: $("dfOperator").value,
            value: $("dfValue").value,
            value2: $("dfValue2").value,
            direction: $("dfDirection").value,
            fn: $("dfAgg").value,
            convert: $("dfConvert").value,
            calc: $("dfCalc").value,
            mode: $("dfMode").value,
            thenValue: $("dfThen").value,
            elseValue: $("dfElse").value,
            newName: $("dfNewName").value.trim(),
            newName2: $("dfNewName2").value.trim()
        };

        if (FIELDS_BY_TYPE[type] && FIELDS_BY_TYPE[type].includes("columns")) {
            step.columns = pickedColumns();
        }

        if (type === "aggregate") {
            step.value = step.column2;
        }

        return step;
    }

    // Returns an error message, or null when the step is usable.
    function validateStep(step) {
        const type = step.type;
        const needsColumn = !["dedupeAll", "topN", "bottomN", "index", "keepRange", "removeRange", "unpivot", "keepColumns"].includes(type);

        if (needsColumn && !step.column) return "Choose a column first.";
        if ((type === "rename" || type === "addColumn" || type === "conditional") && !step.newName) return "Enter a name first.";
        if ((type === "addColumn" || type === "aggregate" || type === "pivot") && !step.column2) return "Choose the second column first.";
        if ((type === "topN" || type === "bottomN") && !(Number(step.value) >= 1)) return "Enter how many rows to keep (1 or more).";
        if ((type === "unpivot" || type === "keepColumns") && !(step.columns || []).length) return "Tick at least one column.";
        if (type === "splitColumn" && step.value === "") return "Enter the delimiter to split on.";
        if ((type === "keepRange" || type === "removeRange") && !(Number(step.value) >= 1)) return "Enter the first row number (1 or more).";
        return null;
    }

    // edit: put an existing step back into the panel.
    function beginEditStep(index) {
        const step = state.steps[index];
        if (!step) return;

        editingStep = index;
        $("dfType").value = step.type;
        updateTransformUi();

        if (step.column) $("dfColumn").value = step.column;
        if (step.column2) $("dfColumn2").value = step.column2;
        if (step.operator) $("dfOperator").value = step.operator;
        if (step.direction) $("dfDirection").value = step.direction;
        if (step.fn) $("dfAgg").value = step.fn;
        if (step.convert) $("dfConvert").value = step.convert;
        if (step.calc) $("dfCalc").value = step.calc;
        if (step.mode) $("dfMode").value = step.mode;

        $("dfValue").value = step.value ?? "";
        $("dfValue2").value = step.value2 ?? "";
        $("dfThen").value = step.thenValue ?? "";
        $("dfElse").value = step.elseValue ?? "";
        $("dfNewName").value = step.newName ?? "";
        $("dfNewName2").value = step.newName2 ?? "";

        if (step.columns) renderColumnChecklist(step.columns);

        $("dfCancelEdit").classList.remove("hidden");
        $("dfAddTransform").textContent = "Save changes to step";
        $("dfType").scrollIntoView({ behavior: "smooth", block: "center" });
        setStatus(`Editing step ${index + 1}: ${describeStep(step)}`);
    }

    function cancelEditStep() {
        editingStep = null;
        $("dfCancelEdit").classList.add("hidden");
        updateTransformUi();
        setStatus("Edit cancelled");
    }

    function addTransform() {
        const step = readStepFromPanel();
        const problem = validateStep(step);

        if (problem) {
            setStatus(problem);
            return;
        }

        rememberSteps();

        // saving an edit replaces the step in place and keeps its own label
        if (editingStep !== null && state.steps[editingStep]) {
            const label = state.steps[editingStep].label;
            if (label) step.label = label;
            state.steps[editingStep] = step;
            const index = editingStep;
            cancelEditStep();
            state.viewStep = null;
            saveSteps();
            render();
            setStatus(`Step ${index + 1} updated: ${describeStep(step)}`);
            return;
        }

        // Like Power Query: a step added while an earlier step is selected is
        // inserted right after it instead of at the end.
        const at = state.viewStep == null ? state.steps.length : state.viewStep;
        state.steps.splice(at, 0, step);
        state.viewStep = at + 1 >= state.steps.length ? null : at + 1;

        saveSteps();
        render();
        setStatus(`Step added: ${describeStep(step)}`);
    }

    // ------------------------------------------------------------------
    // Report View
    // ------------------------------------------------------------------
    // Visuals and slicers are built from a fields pane, filtered by the
    // slicers, and can use fields from tables related in Model View
    // (shown as "Table > Column"). The report is remembered per dataset.
    const REPORT_PREFIX = "mis_dataflow_report_v1:";
    const REL_SEP = " \u25B8 ";
    const PALETTE = ["#0f766e", "#2563eb", "#f59e0b", "#dc2626", "#7c3aed", "#0891b2", "#65a30d", "#db2777", "#475569", "#ea580c"];
    const AGG_NAMES = { sum: "Sum", avg: "Average", count: "Count", distinct: "Distinct count", min: "Min", max: "Max" };
    const TYPE_NAMES = { bar: "Column", hbar: "Bar", line: "Line", pie: "Pie", doughnut: "Doughnut", card: "Card", table: "Table" };

    function newVisual(options) {
        return {
            id: "v" + Date.now().toString(36) + Math.random().toString(36).slice(2, 6),
            title: "",
            ...options
        };
    }

    function localReport(key) {
        try {
            const parsed = JSON.parse(window.localStorage.getItem(REPORT_PREFIX + key) || "null");
            return Array.isArray(parsed) ? parsed : null;
        } catch (error) {
            return null;
        }
    }

    async function loadReport(key) {
        await sharedLoad();

        const shared = sharedGet("df:report:" + key);
        if (Array.isArray(shared)) return shared;

        return localReport(key);
    }

    function saveReport() {
        if (!state.key) {
            return;
        }

        try {
            window.localStorage.setItem(REPORT_PREFIX + state.key, JSON.stringify(state.report));
        } catch (error) { /* storage unavailable - the shared copy below still saves */ }

        sharedSet("df:report:" + state.key, state.report);
    }

    function defaultReport(rows) {
        const columns = getColumns(rows);
        const isRowId = column => /^(id|no)$|_(id|no)$/i.test(column);
        const isText = column => rows.some(row => !isBlank(row[column]) && toNumber(row[column]) === null);
        const distinct = column => new Set(rows.map(row => String(row[column] ?? "").trim())).size;

        // A useful category repeats: more than one value, fewer than the rows.
        const texts = columns.filter(isText);
        const cat = texts.find(column => distinct(column) > 1 && distinct(column) < rows.length)
            || texts[0] || columns[0];
        const val = columns.find(column => column !== cat && !isRowId(column) && !isText(column)
            && rows.some(row => toNumber(row[column]) !== null));

        if (!cat || !rows.length) {
            return [];
        }

        const agg = val ? "sum" : "count";

        return [
            newVisual({ type: "bar", cat, val: val || cat, agg, top: 15, width: "half" }),
            newVisual({ type: "doughnut", cat, val: val || cat, agg, top: 8, width: "half" })
        ];
    }

    const normKey = value => String(value ?? "").trim().toLowerCase();
    const isBlank = value => value === null || value === undefined || String(value).trim() === "";

    // Relationships come from Model View (window.MIS_MODEL). Only the ones
    // that touch the loaded dataset matter here; one relationship per
    // related table is used (the first one).
    function relatedLinks() {
        const model = window.MIS_MODEL;
        const links = model && model.getLinks ? model.getLinks() : [];
        const seen = new Set();
        const out = [];

        links.forEach(link => {
            let localCol, remoteKey, remoteCol, remoteLabel;

            if (link.aKey === state.key) {
                localCol = link.aCol; remoteKey = link.bKey; remoteCol = link.bCol; remoteLabel = link.bLabel;
            } else if (link.bKey === state.key) {
                localCol = link.bCol; remoteKey = link.aKey; remoteCol = link.aCol; remoteLabel = link.aLabel;
            } else {
                return;
            }

            if (seen.has(remoteKey)) {
                return;
            }

            seen.add(remoteKey);
            out.push({ localCol, remoteKey, remoteCol, remoteLabel });
        });

        return out;
    }

    // Adds "Table > Column" fields to each row by looking the row's key up
    // in the related table - a left join on the Model View relationship.
    async function enrichRows(rows, refs) {
        const needed = new Map();

        refs.forEach(ref => {
            if (ref && ref.includes(REL_SEP)) {
                const [label, column] = ref.split(REL_SEP);
                if (!needed.has(label)) {
                    needed.set(label, new Set());
                }
                needed.get(label).add(column);
            }
        });

        if (!needed.size) {
            return rows;
        }

        const enriched = rows.map(row => ({ ...row }));
        const rels = relatedLinks();

        for (const [label, columns] of needed) {
            const rel = rels.find(item => item.remoteLabel === label);

            if (!rel) {
                continue;
            }

            let remote;

            try {
                remote = await fetchDataset(rel.remoteKey);
            } catch (error) {
                continue;
            }

            const lookup = new Map();

            remote.rows.forEach(remoteRow => {
                const key = normKey(remoteRow[rel.remoteCol]);

                if (key !== "" && !lookup.has(key)) {
                    lookup.set(key, remoteRow);
                }
            });

            enriched.forEach(row => {
                const match = lookup.get(normKey(row[rel.localCol]));
                columns.forEach(column => {
                    row[label + REL_SEP + column] = match ? match[column] : null;
                });
            });
        }

        return enriched;
    }

    function aggregateValues(values, how) {
        if (how === "count") {
            return values.filter(value => !isBlank(value)).length;
        }

        if (how === "distinct") {
            return new Set(values.filter(value => !isBlank(value)).map(String)).size;
        }

        const numbers = values.map(toNumber).filter(number => number !== null);

        if (!numbers.length) {
            return 0;
        }

        if (how === "avg") return numbers.reduce((a, b) => a + b, 0) / numbers.length;
        if (how === "min") return Math.min(...numbers);
        if (how === "max") return Math.max(...numbers);

        return numbers.reduce((a, b) => a + b, 0);
    }

    const round2 = number => Math.round(number * 100) / 100;

    function groupVisual(rows, visual) {
        const groups = new Map();

        rows.forEach(row => {
            const key = isBlank(row[visual.cat]) ? "(blank)" : String(row[visual.cat]);

            if (!groups.has(key)) {
                groups.set(key, []);
            }

            groups.get(key).push(row[visual.val]);
        });

        let entries = [...groups].map(([label, values]) => [label, round2(aggregateValues(values, visual.agg))]);

        if (visual.type === "line") {
            entries.sort((a, b) => a[0].localeCompare(b[0], undefined, { numeric: true }));
        } else {
            entries.sort((a, b) => b[1] - a[1]);
        }

        const total = entries.length;
        const top = Math.max(1, Number(visual.top) || 15);

        return { entries: entries.slice(0, top), total };
    }

    function destroyReportCharts() {
        Object.values(state.reportCharts).forEach(chart => chart.destroy());
        state.reportCharts = {};
    }

    function setReportControls(enabled) {
        ["rvAdd", "rvAddSlicer"].forEach(id => {
            const element = $(id);
            if (element) {
                element.disabled = !enabled;
            }
        });
    }

    function fieldOptionsHtml(localLabel, localFields, relatedGroups, selected) {
        const option = field => {
            const shown = field.includes(REL_SEP) ? field.split(REL_SEP)[1] : field;
            return `<option value="${escapeHtml(field)}"${field === selected ? " selected" : ""}>${escapeHtml(shown)}</option>`;
        };

        return `<optgroup label="${escapeHtml(localLabel)}">${localFields.map(option).join("")}</optgroup>` +
            relatedGroups.map(group =>
                `<optgroup label="${escapeHtml(group.label + " (related)")}">${group.fields.map(option).join("")}</optgroup>`
            ).join("");
    }

    function fillFieldPicker(id, localFields, relatedGroups) {
        const select = $(id);

        if (!select) {
            return;
        }

        const previous = select.value;
        select.innerHTML = fieldOptionsHtml(state.label || "Fields", localFields, relatedGroups, previous);
    }

    function visualSubtitle(visual) {
        if (visual.type === "card") {
            return `${AGG_NAMES[visual.agg] || visual.agg} of ${visual.val.replace(REL_SEP, ".")}`;
        }

        return `${TYPE_NAMES[visual.type] || visual.type} · ${AGG_NAMES[visual.agg] || visual.agg} of ${visual.val.replace(REL_SEP, ".")} by ${visual.cat.replace(REL_SEP, ".")}`;
    }

    function visualBodyHtml(visual, rows) {
        const missing = [visual.type === "card" ? null : visual.cat, visual.val]
            .filter(Boolean)
            .filter(field => rows.length && !(field in rows[0]));

        if (missing.length) {
            return `<div class="p-6 text-center text-xs text-amber-600">Field not found in the current query: ${escapeHtml(missing.join(", "))}. Remove this visual or restore the column.</div>`;
        }

        if (!rows.length) {
            return `<div class="p-6 text-center text-xs text-slate-400">No rows match the current slicers.</div>`;
        }

        if (visual.type === "card") {
            const value = round2(aggregateValues(rows.map(row => row[visual.val]), visual.agg));
            return `<div class="flex h-[140px] items-center justify-center text-4xl font-black text-slate-900">${escapeHtml(value.toLocaleString(undefined, { maximumFractionDigits: 2 }))}</div>`;
        }

        const grouped = groupVisual(rows, visual);
        const note = grouped.total > grouped.entries.length
            ? `<div class="mt-2 text-[10px] text-slate-400">Showing top ${grouped.entries.length} of ${grouped.total.toLocaleString()} categories.</div>`
            : "";

        if (visual.type === "table") {
            return `<div class="max-h-[300px] overflow-auto">
                    <table class="min-w-full text-xs">
                        <thead class="sticky top-0 bg-slate-50"><tr>
                            <th class="border-b px-3 py-2 text-left font-black">${escapeHtml(visual.cat.replace(REL_SEP, "."))}</th>
                            <th class="border-b px-3 py-2 text-right font-black">${escapeHtml((AGG_NAMES[visual.agg] || visual.agg) + " of " + visual.val.replace(REL_SEP, "."))}</th>
                        </tr></thead>
                        <tbody>${grouped.entries.map(([label, value]) => `
                            <tr class="border-b border-slate-100"><td class="px-3 py-1.5 text-slate-600">${escapeHtml(label)}</td><td class="px-3 py-1.5 text-right font-semibold">${escapeHtml(value.toLocaleString())}</td></tr>`).join("")}
                        </tbody>
                    </table>
                </div>${note}`;
        }

        return `<div class="h-[300px]"><canvas id="rvChart_${escapeHtml(visual.id)}"></canvas></div>${note}`;
    }

    function drawVisualChart(visual, rows) {
        const canvas = document.getElementById("rvChart_" + visual.id);

        if (!canvas || !window.Chart || !rows.length) {
            return;
        }

        const { entries } = groupVisual(rows, visual);
        const labels = entries.map(entry => entry[0]);
        const data = entries.map(entry => entry[1]);
        const circular = visual.type === "pie" || visual.type === "doughnut";
        const seriesName = `${AGG_NAMES[visual.agg] || visual.agg} of ${visual.val.replace(REL_SEP, ".")}`;

        state.reportCharts[visual.id] = new Chart(canvas, {
            type: visual.type === "hbar" ? "bar" : visual.type,
            data: {
                labels,
                datasets: [{
                    label: seriesName,
                    data,
                    backgroundColor: circular ? labels.map((_, i) => PALETTE[i % PALETTE.length]) : PALETTE[0],
                    borderColor: visual.type === "line" ? PALETTE[0] : undefined,
                    tension: 0.25
                }]
            },
            options: {
                indexAxis: visual.type === "hbar" ? "y" : "x",
                responsive: true,
                maintainAspectRatio: false,
                plugins: { legend: { display: circular, position: "right" } }
            }
        });
    }

    function renderSlicerCards(slicers, rows) {
        const host = $("rvSlicers");

        host.innerHTML = slicers.map(slicer => {
            const selected = new Set(slicer.selected || []);
            const values = [...new Set(rows.map(row => isBlank(row[slicer.field]) ? "(blank)" : String(row[slicer.field])))]
                .sort((a, b) => a.localeCompare(b, undefined, { numeric: true }))
                .slice(0, 200);

            return `
                <div class="data-card w-56 overflow-hidden" data-rv-slicer="${escapeHtml(slicer.id)}">
                    <div class="flex items-center gap-2 border-b bg-slate-50 px-3 py-2">
                        <span class="flex-1 truncate text-xs font-black" title="${escapeHtml(slicer.field)}">${escapeHtml(slicer.field.replace(REL_SEP, "."))}</span>
                        <button type="button" data-rv-act="clear-slicer" data-rv-id="${escapeHtml(slicer.id)}" class="text-[10px] font-bold text-slate-400 hover:text-teal-600">Clear</button>
                        <button type="button" data-rv-act="remove" data-rv-id="${escapeHtml(slicer.id)}" class="font-black text-slate-400 hover:text-red-500" title="Remove slicer">&times;</button>
                    </div>
                    <div class="max-h-44 overflow-auto p-2">
                        ${values.map(value => `
                            <label class="flex cursor-pointer items-center gap-2 rounded px-1 py-0.5 text-xs hover:bg-slate-50">
                                <input type="checkbox" data-rv-slicer-value="${escapeHtml(value)}" data-rv-id="${escapeHtml(slicer.id)}" ${selected.has(value) ? "checked" : ""}>
                                <span class="truncate">${escapeHtml(value)}</span>
                            </label>`).join("")}
                    </div>
                </div>`;
        }).join("");
    }

    function applySlicers(rows, slicers) {
        return slicers.reduce((current, slicer) => {
            if (!slicer.selected || !slicer.selected.length) {
                return current;
            }

            const allowed = new Set(slicer.selected);
            return current.filter(row => allowed.has(isBlank(row[slicer.field]) ? "(blank)" : String(row[slicer.field])));
        }, rows);
    }

    async function renderReportView() {
        const token = ++state.reportToken;
        destroyReportCharts();

        const canvasHost = $("rvCanvas");
        const slicerHost = $("rvSlicers");

        if (!canvasHost || !slicerHost) {
            return;
        }

        if (!state.key) {
            slicerHost.innerHTML = "";
            canvasHost.innerHTML = `<div class="data-card p-10 text-center text-sm text-slate-400 lg:col-span-2">Load a dataset in the Query Editor to build a report.</div>`;
            setReportControls(false);
            return;
        }

        setReportControls(true);

        const baseRows = transform();
        const localFields = getColumns(baseRows);
        const relatedGroups = [];

        for (const rel of relatedLinks()) {
            try {
                const remote = await fetchDataset(rel.remoteKey);
                relatedGroups.push({
                    label: rel.remoteLabel,
                    fields: remote.headers.map(header => rel.remoteLabel + REL_SEP + header)
                });
            } catch (error) { /* related table unavailable - skip its fields */ }

            if (token !== state.reportToken) {
                return;
            }
        }

        fillFieldPicker("rvCat", localFields, relatedGroups);
        fillFieldPicker("rvVal", localFields, relatedGroups);
        fillFieldPicker("rvSlicerField", localFields, relatedGroups);

        const refs = new Set();
        state.report.forEach(item => {
            if (item.type === "slicer") {
                refs.add(item.field);
            } else {
                refs.add(item.cat);
                refs.add(item.val);
            }
        });

        const rows = await enrichRows(baseRows, [...refs]);

        if (token !== state.reportToken) {
            return;
        }

        const slicers = state.report.filter(item => item.type === "slicer");
        const visuals = state.report.filter(item => item.type !== "slicer");
        const filtered = applySlicers(rows, slicers);

        renderSlicerCards(slicers, rows);

        if (!visuals.length) {
            canvasHost.innerHTML = `<div class="data-card p-10 text-center text-sm text-slate-400 lg:col-span-2">No visuals yet. Choose fields in the Add Visual panel.</div>`;
            return;
        }

        canvasHost.innerHTML = visuals.map((visual, index) => `
            <div class="data-card overflow-hidden ${visual.width === "full" ? "lg:col-span-2" : ""}">
                <div class="flex items-center gap-1 border-b bg-slate-50 px-4 py-2.5">
                    <div class="min-w-0 flex-1">
                        <div class="truncate text-sm font-black">${escapeHtml(visual.title || visual.val.replace(REL_SEP, ".") + " by " + (visual.type === "card" ? "total" : visual.cat.replace(REL_SEP, ".")))}</div>
                        <div class="truncate text-[10px] text-slate-400">${escapeHtml(visualSubtitle(visual))}</div>
                    </div>
                    <button type="button" data-rv-act="left" data-rv-id="${escapeHtml(visual.id)}" ${index === 0 ? "disabled" : ""} class="px-1 font-black text-slate-400 hover:text-teal-600 disabled:opacity-30" title="Move earlier">&larr;</button>
                    <button type="button" data-rv-act="right" data-rv-id="${escapeHtml(visual.id)}" ${index === visuals.length - 1 ? "disabled" : ""} class="px-1 font-black text-slate-400 hover:text-teal-600 disabled:opacity-30" title="Move later">&rarr;</button>
                    <button type="button" data-rv-act="width" data-rv-id="${escapeHtml(visual.id)}" class="px-1 text-xs font-black text-slate-400 hover:text-teal-600" title="Toggle half / full width">&harr;</button>
                    <button type="button" data-rv-act="remove" data-rv-id="${escapeHtml(visual.id)}" class="px-1 font-black text-slate-400 hover:text-red-500" title="Remove visual">&times;</button>
                </div>
                <div class="p-4">${visualBodyHtml(visual, filtered)}</div>
            </div>`).join("");

        visuals.forEach(visual => {
            if (!["card", "table"].includes(visual.type)) {
                drawVisualChart(visual, filtered);
            }
        });
    }

    function reportChanged() {
        saveReport();
        renderReportView();
    }

    function addVisual() {
        const type = $("rvType").value;
        const visual = newVisual({
            type,
            title: $("rvTitle").value.trim(),
            cat: $("rvCat").value,
            val: $("rvVal").value,
            agg: $("rvAgg").value,
            top: Number($("rvTop").value) || 15,
            width: $("rvWidth").value
        });

        if (type !== "card" && !visual.cat) {
            setStatus("Choose an axis / category field.");
            return;
        }

        if (!visual.val) {
            setStatus("Choose a values field.");
            return;
        }

        state.report.push(visual);
        $("rvTitle").value = "";
        reportChanged();
        setStatus("Visual added");
    }

    function addSlicer() {
        const field = $("rvSlicerField").value;

        if (!field) {
            return;
        }

        if (state.report.some(item => item.type === "slicer" && item.field === field)) {
            setStatus("There is already a slicer for that field.");
            return;
        }

        state.report.push(newVisual({ type: "slicer", field, selected: [] }));
        reportChanged();
        setStatus("Slicer added");
    }

    function moveVisual(id, direction) {
        const visualIndexes = state.report
            .map((item, index) => item.type === "slicer" ? -1 : index)
            .filter(index => index >= 0);
        const position = visualIndexes.findIndex(index => state.report[index].id === id);
        const target = position + direction;

        if (position < 0 || target < 0 || target >= visualIndexes.length) {
            return;
        }

        const a = visualIndexes[position];
        const b = visualIndexes[target];
        [state.report[a], state.report[b]] = [state.report[b], state.report[a]];
    }

    function wireReportControls() {
        const canvasHost = $("rvCanvas");
        const slicerHost = $("rvSlicers");

        if (!canvasHost || !slicerHost) {
            return;
        }

        const onAction = event => {
            const button = event.target.closest("[data-rv-act]");

            if (!button) {
                return;
            }

            const id = button.dataset.rvId;
            const item = state.report.find(entry => entry.id === id);

            if (!item) {
                return;
            }

            switch (button.dataset.rvAct) {
                case "remove":
                    state.report = state.report.filter(entry => entry.id !== id);
                    break;
                case "left":
                    moveVisual(id, -1);
                    break;
                case "right":
                    moveVisual(id, 1);
                    break;
                case "width":
                    item.width = item.width === "full" ? "half" : "full";
                    break;
                case "clear-slicer":
                    item.selected = [];
                    break;
                default:
                    return;
            }

            reportChanged();
        };

        canvasHost.onclick = onAction;
        slicerHost.onclick = onAction;

        slicerHost.onchange = event => {
            const box = event.target.closest("[data-rv-slicer-value]");

            if (!box) {
                return;
            }

            const slicer = state.report.find(entry => entry.id === box.dataset.rvId);

            if (!slicer) {
                return;
            }

            const selected = new Set(slicer.selected || []);

            if (box.checked) {
                selected.add(box.dataset.rvSlicerValue);
            } else {
                selected.delete(box.dataset.rvSlicerValue);
            }

            slicer.selected = [...selected];
            reportChanged();
        };

        $("rvType").onchange = () => {
            const type = $("rvType").value;
            $("rvCatWrap").classList.toggle("hidden", type === "card");
            $("rvTopWrap").classList.toggle("hidden", type === "card");
        };

        $("rvAdd").onclick = addVisual;
        $("rvAddSlicer").onclick = addSlicer;
        $("rvResetReport").onclick = () => {
            if (!state.key) {
                return;
            }

            state.report = defaultReport(transform());

            try {
                window.localStorage.removeItem(REPORT_PREFIX + state.key);
            } catch (error) { /* ignore */ }

            renderReportView();
            setStatus("Report reset to defaults");
        };
    }

    $("dfDataset").onchange = () => {
        const hasSelection = Boolean($("dfDataset").value);
        $("dfLoadDataset").disabled = !hasSelection;
        setStatus(hasSelection
            ? "Ready to load selected SQL dataset"
            : "Select a SQL dataset to begin");
    };

    $("dfLoadDataset").onclick = () => loadDataset($("dfDataset").value);
    $("dfType").onchange = updateTransformUi;
    $("dfAddTransform").onclick = addTransform;
    $("dfExport").onclick = exportCsv;

    // toolbar: refresh, undo/redo, column profile and the query script
    $("dfRefresh").onclick = refreshDataset;
    $("dfUndo").onclick = undoSteps;
    $("dfRedo").onclick = redoSteps;
    $("dfScript").onclick = showScript;
    $("dfCancelEdit").onclick = cancelEditStep;

    $("dfProfileToggle").onchange = () => {
        state.showProfile = $("dfProfileToggle").checked;
        render();
        setStatus(state.showProfile ? "Column profile on" : "Column profile off");
    };

    $("dfOpenMerge").onclick = () => openCombineModal("merge");
    $("dfOpenAppend").onclick = () => openCombineModal("append");
    $("dfCloseCombine").onclick = closeCombineModal;
    $("dfCancelCombine").onclick = closeCombineModal;
    $("dfMergeTab").onclick = () => switchCombineMode("merge");
    $("dfAppendTab").onclick = () => switchCombineMode("append");

    $("dfMergeDataset").onchange = () => loadMergeDataset($("dfMergeDataset").value);
    $("dfPrimaryColumn").onchange = () => refreshMergePreview();
    $("dfMergeColumn").onchange = () => refreshMergePreview();
    $("dfMergeKind").onchange = () => refreshMergePreview();
    $("dfFuzzyMatch").onchange = updateCombineValidation;
    $("dfRefreshMergePreview").onclick = refreshMergePreview;

    $("dfAppendMode").onchange = () => {
        const three = $("dfAppendMode").value === "three";
        $("dfAppendThirdWrap").classList.toggle("hidden", !three);
        refreshAppendPreview();
        updateCombineValidation();
    };

    ["dfAppendFirst", "dfAppendSecond", "dfAppendThird"].forEach(id => {
        $(id).onchange = () => {
            refreshAppendPreview();
            updateCombineValidation();
        };
    });

    $("dfConfirmCombine").onclick = async () => {
        try {
            $("dfConfirmCombine").disabled = true;

            if (!$("dfMergePanel").classList.contains("hidden")) {
                await confirmMerge();
            } else {
                await confirmAppend();
            }
        } catch (error) {
            setStatus(error.message);
            updateCombineValidation();
        }
    };

    $("dfClearCombine").onclick = clearCombine;

    $("dfReset").onclick = () => {
        rememberSteps();
        editingStep = null;
        $("dfCancelEdit").classList.add("hidden");
        state.steps = [];
        state.viewStep = null;
        saveSteps();
        state.combine = null;
        state.rows = state.originalRows.map(row => ({ ...row }));
        state.headers = state.originalRows.length
            ? Object.keys(state.originalRows[0])
            : state.headers;

        populateColumns();
        render();
        setStatus("Transforms and combine operation reset");
    };

    document.querySelectorAll(".df-tab").forEach(button => {
        button.onclick = () => {
            const view = button.dataset.dfTab;

            document.querySelectorAll("[data-df-view]").forEach(section => {
                section.classList.toggle("hidden", section.dataset.dfView !== view);
            });

            document.querySelectorAll(".df-tab").forEach(tab => {
                tab.className = "df-tab rounded-xl px-4 py-2 text-sm font-bold " +
                    (tab === button
                        ? "bg-slate-950 text-white"
                        : "text-slate-500 hover:bg-slate-100");
            });

            if (view === "report") {
                render();
            }
        };
    });

    document.addEventListener("keydown", event => {
        if (event.key === "Escape" && !$("dfCombineModal").classList.contains("hidden")) {
            closeCombineModal();
        }
    });

    wireReportControls();
    $("dfProfileToggle").checked = state.showProfile;
    updateTransformUi();
    updateHistoryButtons();
    render();

})();
