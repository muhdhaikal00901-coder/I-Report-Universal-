// Report analytics layer for the MIS dashboard pages.
//
// Adds the interaction patterns people expect from a BI report - slicers,
// cross-filtering, sortable columns, in-cell data bars, CSV export - on top
// of the server-rendered tables and Chart.js visuals that are already on the
// page. Everything here is client-side and additive: it reads the DOM that
// Razor produced and enhances it. Remove this file and the pages still work.
//
// Opts in automatically for any table inside .dash-widget with a
// data-widget-id, so new tables are picked up with no extra wiring.

(function () {
    'use strict';

    var state = { filters: {}, search: '' };
    var registry = [];   // { widget, table, headers, rows }
    window.__rptRegistry = registry;   // read by the global filter panel below

    // ----------------------------------------------------------------- utils
    function textOf(cell) { return (cell.textContent || '').trim(); }

    function isNumericLike(v) {
        if (!v) return false;
        var cleaned = v.replace(/[,\s%]/g, '').replace(/^RM/i, '');
        return cleaned !== '' && !isNaN(parseFloat(cleaned)) && isFinite(cleaned);
    }

    function toNumber(v) {
        if (!v) return NaN;
        return parseFloat(v.replace(/[,\s%]/g, '').replace(/^RM/i, ''));
    }

    /** A column is a good slicer candidate when it has few repeated values. */
    function slicerCandidates(headers, rows) {
        var out = [];
        headers.forEach(function (h, i) {
            var vals = rows.map(function (r) { return r.cells[i] ? textOf(r.cells[i]) : ''; })
                           .filter(function (v) { return v !== ''; });
            if (vals.length === 0) return;
            var uniq = Array.from(new Set(vals));
            // Between 2 and 12 distinct values, and genuinely repeating -
            // that's a category, not a free-text or id column.
            if (uniq.length >= 2 && uniq.length <= 12 && uniq.length < vals.length * 0.6) {
                out.push({ header: h, index: i, values: uniq.sort() });
            }
        });
        return out.slice(0, 4);
    }

    // ------------------------------------------------------------- filtering
    function rowMatches(entry, row) {
        for (var key in state.filters) {
            var f = state.filters[key];
            if (f.widgetId !== entry.widget.getAttribute('data-widget-id')) continue;
            if (!f.values.length) continue;
            var cell = row.cells[f.index];
            if (!cell || f.values.indexOf(textOf(cell)) === -1) return false;
        }
        if (state.search) {
            var hay = Array.prototype.map.call(row.cells, textOf).join(' ').toLowerCase();
            if (hay.indexOf(state.search.toLowerCase()) === -1) return false;
        }
        return true;
    }

    function applyFilters() {
        registry.forEach(function (entry) {
            var shown = 0;
            entry.rows.forEach(function (row) {
                var ok = rowMatches(entry, row);
                row.style.display = ok ? '' : 'none';
                if (ok) shown++;
            });
            var counter = entry.widget.querySelector('.rpt-fx-count');
            if (counter) {
                counter.textContent = shown === entry.rows.length
                    ? entry.rows.length + ' rows'
                    : shown + ' of ' + entry.rows.length + ' rows';
                counter.classList.toggle('rpt-fx-count-active', shown !== entry.rows.length);
            }
            redrawBars(entry);
        });
    }

    // --------------------------------------------------------- data bars
    /** Subtle in-cell bars so magnitude reads at a glance, like a BI table. */
    function redrawBars(entry) {
        entry.numericCols.forEach(function (ci) {
            var visible = entry.rows.filter(function (r) { return r.style.display !== 'none'; });
            var nums = visible.map(function (r) { return toNumber(textOf(r.cells[ci])); })
                              .filter(function (n) { return !isNaN(n); });
            if (!nums.length) return;
            var max = Math.max.apply(null, nums.map(Math.abs));
            if (!max) return;
            visible.forEach(function (r) {
                var cell = r.cells[ci];
                if (!cell) return;
                var n = toNumber(textOf(cell));
                if (isNaN(n)) { cell.style.backgroundImage = ''; return; }
                var pct = Math.min(100, Math.abs(n) / max * 100);
                // Superseded by the per-column colour scales added below,
                // which convey the same magnitude without two overlapping
                // backgrounds fighting each other.
                void pct;
            });
        });
    }

    // ------------------------------------------------------------- sorting
    function wireSorting(entry) {
        var ths = entry.table.querySelectorAll('thead th');
        Array.prototype.forEach.call(ths, function (th, ci) {
            th.classList.add('rpt-fx-sortable');
            th.addEventListener('click', function (e) {
                e.stopPropagation();
                // On a collapsed table, open it rather than sorting rows
                // nobody can see yet.
                if (entry.host && entry.host.classList.contains('rpt-fx-collapsed')) {
                    entry.host.classList.remove('rpt-fx-collapsed');
                    if (entry.paint) entry.paint();
                    redrawBars(entry);
                    return;
                }
                var asc = th.getAttribute('data-sort') !== 'asc';
                Array.prototype.forEach.call(ths, function (o) { o.removeAttribute('data-sort'); });
                th.setAttribute('data-sort', asc ? 'asc' : 'desc');
                var body = entry.table.querySelector('tbody');
                entry.rows.slice().sort(function (a, b) {
                    var va = textOf(a.cells[ci] || {}), vb = textOf(b.cells[ci] || {});
                    var na = toNumber(va), nb = toNumber(vb);
                    var cmp = (!isNaN(na) && !isNaN(nb)) ? na - nb : va.localeCompare(vb);
                    return asc ? cmp : -cmp;
                }).forEach(function (r) { body.appendChild(r); });
            });
        });
    }

    // -------------------------------------------------------------- export
    function exportCsv(entry) {
        var lines = [entry.headers.map(csvCell).join(',')];
        entry.rows.filter(function (r) { return r.style.display !== 'none'; })
            .forEach(function (r) {
                lines.push(Array.prototype.map.call(r.cells, function (c) { return csvCell(textOf(c)); }).join(','));
            });
        var blob = new Blob([lines.join('\n')], { type: 'text/csv;charset=utf-8;' });
        var a = document.createElement('a');
        a.href = URL.createObjectURL(blob);
        a.download = (entry.widget.getAttribute('data-widget-id') || 'report') + '.csv';
        a.click();
        URL.revokeObjectURL(a.href);
    }
    function csvCell(v) {
        v = String(v == null ? '' : v);
        return /[",\n]/.test(v) ? '"' + v.replace(/"/g, '""') + '"' : v;
    }

    // ----------------------------------------------------------- toolbar UI
    function buildToolbar(entry) {
        var bar = document.createElement('div');
        bar.className = 'rpt-fx-bar';

        var left = document.createElement('div');
        left.className = 'rpt-fx-slicers';

        // Each slicer is a compact dropdown rather than a row of chips.
        // With four fiscal years, twelve months, five calendar years and
        // several metrics, chips wrapped onto three lines and buried the
        // table; a dropdown keeps the whole toolbar to one row.
        entry.slicers.forEach(function (sl) {
            var key = entry.widget.getAttribute('data-widget-id') + '::' + sl.index;

            var group = document.createElement('div');
            group.className = 'rpt-fx-dd';

            var btn = document.createElement('button');
            btn.type = 'button';
            btn.className = 'rpt-fx-dd-btn';

            var caption = document.createElement('span');
            caption.className = 'rpt-fx-dd-cap';
            caption.textContent = sl.header;
            btn.appendChild(caption);

            var badge = document.createElement('span');
            badge.className = 'rpt-fx-dd-badge';
            btn.appendChild(badge);

            var arrow = document.createElement('span');
            arrow.className = 'rpt-fx-dd-arrow';
            arrow.textContent = '\u25BE';
            btn.appendChild(arrow);

            var panel = document.createElement('div');
            panel.className = 'rpt-fx-dd-panel';

            function refreshBadge() {
                var f = state.filters[key];
                var n = f ? f.values.length : 0;
                badge.textContent = n ? n : 'All';
                badge.classList.toggle('rpt-fx-dd-badge-on', n > 0);
                btn.classList.toggle('rpt-fx-dd-btn-on', n > 0);
            }

            // "All" clears this slicer without hunting through checkboxes.
            var allRow = document.createElement('label');
            allRow.className = 'rpt-fx-dd-all';
            allRow.textContent = 'All';
            allRow.addEventListener('click', function (e) {
                e.stopPropagation();
                delete state.filters[key];
                panel.querySelectorAll('input[type=checkbox]').forEach(function (cb) { cb.checked = false; });
                refreshBadge();
                applyFilters();
            });
            panel.appendChild(allRow);

            sl.values.forEach(function (v) {
                var row = document.createElement('label');
                row.className = 'rpt-fx-dd-opt';
                row.title = v;

                var cb = document.createElement('input');
                cb.type = 'checkbox';
                cb.addEventListener('change', function () {
                    var f = state.filters[key] ||
                        (state.filters[key] = { widgetId: entry.widget.getAttribute('data-widget-id'), index: sl.index, values: [] });
                    var at = f.values.indexOf(v);
                    if (cb.checked && at === -1) f.values.push(v);
                    if (!cb.checked && at !== -1) f.values.splice(at, 1);
                    if (f.values.length === 0) delete state.filters[key];
                    refreshBadge();
                    applyFilters();
                });

                var txt = document.createElement('span');
                txt.textContent = v;

                row.appendChild(cb);
                row.appendChild(txt);
                row.addEventListener('click', function (e) { e.stopPropagation(); });
                panel.appendChild(row);
            });

            btn.addEventListener('click', function (e) {
                e.stopPropagation();
                var wasOpen = group.classList.contains('rpt-fx-dd-open');
                // Only one dropdown open at a time.
                document.querySelectorAll('.rpt-fx-dd-open').forEach(function (g) { g.classList.remove('rpt-fx-dd-open'); });
                if (!wasOpen) group.classList.add('rpt-fx-dd-open');
            });

            group.appendChild(btn);
            group.appendChild(panel);
            refreshBadge();
            left.appendChild(group);
        });

        var right = document.createElement('div');
        right.className = 'rpt-fx-actions';

        var count = document.createElement('span');
        count.className = 'rpt-fx-count';
        count.textContent = entry.rows.length + ' rows';
        right.appendChild(count);

        var search = document.createElement('input');
        search.type = 'search';
        search.placeholder = 'Search…';
        search.className = 'rpt-fx-search';
        search.addEventListener('input', function () { state.search = search.value; applyFilters(); });
        right.appendChild(search);

        var reset = document.createElement('button');
        reset.type = 'button';
        reset.className = 'rpt-fx-btn';
        reset.textContent = 'Reset';
        reset.addEventListener('click', function () {
            state.filters = {}; state.search = '';
            document.querySelectorAll('.rpt-fx-dd-panel input[type=checkbox]').forEach(function (cb) { cb.checked = false; });
            document.querySelectorAll('.rpt-fx-dd-badge').forEach(function (b) { b.textContent = 'All'; b.classList.remove('rpt-fx-dd-badge-on'); });
            document.querySelectorAll('.rpt-fx-dd-btn').forEach(function (b) { b.classList.remove('rpt-fx-dd-btn-on'); });
            document.querySelectorAll('.rpt-fx-search').forEach(function (s) { s.value = ''; });
            applyFilters();
        });
        right.appendChild(reset);

        var csv = document.createElement('button');
        csv.type = 'button';
        csv.className = 'rpt-fx-btn rpt-fx-btn-primary';
        csv.textContent = 'CSV';
        csv.addEventListener('click', function () { exportCsv(entry); });
        right.appendChild(csv);

        bar.appendChild(left);
        bar.appendChild(right);
        return bar;
    }


    // ------------------------------------------------------------ collapse
    /**
     * Tables start collapsed to their header row. Clicking that header row
     * toggles open/closed - no separate button.
     *
     * Only the header row is the hit target: making the whole table clickable
     * would collapse it whenever someone clicked a cell to read or select it.
     * Column sorting also lives on the header cells, so the toggle is bound to
     * the row while sorting stays on the individual <th> elements, and the
     * sort handler stops the event from bubbling up to the row.
     */
    function wireCollapse(entry, toolbar) {
        var host = entry.table.closest('.kd-table-wrap, .rpt-table-wrap, .table-scroll, .overflow-auto')
                   || entry.table.parentNode;
        host.classList.add('rpt-fx-collapsed');
        entry.host = host;

        toolbar.classList.add('rpt-fx-bar-toggle');

        // A real arrow button rather than a bare glyph. The lone \u25B8 read as
        // a stray character - or worse, as an empty dropdown - so it is now a
        // bordered control with a chevron that points DOWN when the table is
        // closed ("open this") and flips UP when it is open ("close this").
        var chev = document.createElement('button');
        chev.type = 'button';
        chev.className = 'rpt-fx-bar-chev';
        chev.innerHTML =
            '<svg viewBox="0 0 16 16" width="12" height="12" aria-hidden="true" focusable="false">' +
            '<path d="M3.5 6L8 10.5 12.5 6" fill="none" stroke="currentColor" stroke-width="2.2" ' +
            'stroke-linecap="round" stroke-linejoin="round"/></svg>';
        toolbar.insertBefore(chev, toolbar.firstChild);

        function paint() {
            var open = !host.classList.contains('rpt-fx-collapsed');
            var label = open ? 'Hide this table' : 'Show this table';
            toolbar.setAttribute('aria-expanded', open ? 'true' : 'false');
            toolbar.title = open ? 'Click to collapse this table' : 'Click to expand this table';
            chev.setAttribute('aria-expanded', open ? 'true' : 'false');
            chev.setAttribute('aria-label', label);
            chev.title = label;
        }
        entry.paint = paint;

        function toggle() {
            host.classList.toggle('rpt-fx-collapsed');
            paint();
            // Data bars scale to visible rows, so recompute once open.
            if (!host.classList.contains('rpt-fx-collapsed')) redrawBars(entry);
        }

        chev.addEventListener('click', function (e) {
            e.preventDefault();
            e.stopPropagation();
            toggle();
        });

        toolbar.addEventListener('click', function (e) {
            // The bar also holds the slicers, search, Reset and CSV. Only a
            // click on the bar itself toggles - clicks on those controls must
            // keep doing their own job. The arrow is the one button that is
            // allowed through, and it handles itself above.
            if (e.target.closest('button, input, select, label, a, .rpt-fx-dd')) return;

            toggle();
        });

        paint();
    }

    // The arrow's own styling is injected rather than written into
    // wwwroot/css/tailwind/partials/03-report-analytics.css, because that
    // partial is a BUILD input (npm run css:build -> wwwroot/css/site.css) and
    // the control has to look right on a checkout where nobody has run the CSS
    // build. The old rule rotated the glyph 90 degrees; these come later in the
    // cascade and win at equal specificity.
    function injectChevStyles() {
        if (document.getElementById('rptChevStyles')) return;
        var tag = document.createElement('style');
        tag.id = 'rptChevStyles';
        tag.textContent =
            '.rpt-fx-bar-chev{display:inline-flex;align-items:center;justify-content:center;' +
            'flex:0 0 auto;width:24px;height:24px;padding:0;margin-right:.15rem;' +
            'border:1px solid #cbd5e1;border-radius:7px;background:#fff;color:#0f766e;' +
            'cursor:pointer;transform:rotate(0deg);' +
            'transition:transform .18s ease,border-color .15s ease,background .15s ease}' +
            '.rpt-fx-bar-chev:hover{border-color:#0f766e;background:#f0fdfa}' +
            '.rpt-fx-bar-chev:focus-visible{outline:2px solid #0f766e;outline-offset:2px}' +
            '.rpt-fx-bar-chev svg{display:block}' +
            '.rpt-fx-bar-toggle[aria-expanded="true"] .rpt-fx-bar-chev{transform:rotate(180deg)}' +
            '@media (prefers-reduced-motion:reduce){.rpt-fx-bar-chev{transition:none}}';
        document.head.appendChild(tag);
    }
    injectChevStyles();

    // ----------------------------------------------------------------- init
    function initTable(widget, table) {
        var body = table.querySelector('tbody');
        if (!body) return;
        var rows = Array.prototype.slice.call(body.querySelectorAll('tr'));
        if (rows.length < 2) return;

        var headers = Array.prototype.map.call(table.querySelectorAll('thead th'), textOf);
        if (!headers.length) return;

        var numericCols = [];
        headers.forEach(function (h, i) {
            var sample = rows.slice(0, 12).map(function (r) { return r.cells[i] ? textOf(r.cells[i]) : ''; });
            var numeric = sample.filter(isNumericLike).length;
            if (numeric >= Math.max(2, sample.filter(Boolean).length * 0.7)) numericCols.push(i);
        });

        var entry = {
            widget: widget, table: table, headers: headers, rows: rows,
            numericCols: numericCols, slicers: slicerCandidates(headers, rows)
        };
        registry.push(entry);

        var toolbar = buildToolbar(entry);
        table.parentNode.insertBefore(toolbar, table);

        wireCollapse(entry, toolbar);
        wireSorting(entry);
        redrawBars(entry);
    }

        function init() {
        // Wire any dash-widget table that isn't wired yet. Runs on load AND
        // again whenever new tables appear (soft-navigation, or a widget the
        // user/admin just created and previewed) - see the observer below.
        document.querySelectorAll('.dash-widget[data-widget-id]').forEach(function (w) {
            var t = w.querySelector('table');
            if (t && !t.getAttribute('data-fx')) {
                t.setAttribute('data-fx', '1');
                initTable(w, t);
            }
        });
        // Let the global filter panel (if this page has one) refresh so a
        // newly added table's columns join the page-level filters too.
        // The hook below is assigned to THIS init further down, so calling it
        // from here recursed until the stack overflowed on every page load.
        // Only call it when something else has claimed it.
        if (typeof window.__rptRebuildGlobalFilters === 'function' &&
            window.__rptRebuildGlobalFilters !== init) {
            window.__rptRebuildGlobalFilters();
        }
    }

    // Exposed so other scripts (widget preview, soft-nav) can force a rescan.
    window.__rptScanTables = init;

    document.addEventListener('click', function () {
        document.querySelectorAll('.rpt-fx-dd-open').forEach(function (g) { g.classList.remove('rpt-fx-dd-open'); });
    });

    // Auto-detect tables added to the page after load. Any time a <table>
    // (or a container holding one) is inserted, rescan - debounced so a big
    // DOM swap only triggers one pass. This is what makes filters appear on
    // a brand-new table without a page refresh.
    var rescanTimer = null;
    function scheduleRescan() {
        if (rescanTimer) return;
        rescanTimer = setTimeout(function () { rescanTimer = null; init(); }, 120);
    }
    if (typeof MutationObserver !== 'undefined') {
        var observer = new MutationObserver(function (mutations) {
            for (var m = 0; m < mutations.length; m++) {
                var added = mutations[m].addedNodes;
                for (var n = 0; n < added.length; n++) {
                    var node = added[n];
                    if (node.nodeType !== 1) continue;
                    if (node.tagName === 'TABLE' ||
                        (node.querySelector && node.querySelector('table'))) {
                        scheduleRescan();
                        return;
                    }
                }
            }
        });
        observer.observe(document.body, { childList: true, subtree: true });
    }

        // Exposed so the table scanner can rebuild these when a new table appears.
    window.__rptRebuildGlobalFilters = init;

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
    else init();
})();

// =====================================================================
// Global filter panel (opt-in per page via <div id="rptGlobalFilters">).
//
// Page-level filtering rather than per-table: one set of controls applies
// across every table registered on the page at once, which is what makes a
// report feel like a single connected view instead of separate widgets.
//
// Columns are matched by NAME across tables, so selecting "FY2627" filters
// every table that has a fiscal_year column, and silently ignores those
// that do not.
// =====================================================================
(function () {
    'use strict';

    function textOf(c) { return (c.textContent || '').trim(); }

    function collectDimensions() {
        // Build a name -> values map across every registered table.
        var dims = {};
        (window.__rptRegistry || []).forEach(function (entry) {
            entry.headers.forEach(function (h, i) {
                var vals = entry.rows.map(function (r) { return r.cells[i] ? textOf(r.cells[i]) : ''; })
                                     .filter(Boolean);
                if (!vals.length) return;
                var uniq = Array.from(new Set(vals));
                // Same rule as the per-table slicers: a real category, not an id.
                if (uniq.length < 2 || uniq.length > 15 || uniq.length >= vals.length * 0.6) return;
                dims[h] = dims[h] || new Set();
                uniq.forEach(function (v) { dims[h].add(v); });
            });
        });
        return dims;
    }

    function applyGlobal(selections) {
        (window.__rptRegistry || []).forEach(function (entry) {
            var shown = 0;
            entry.rows.forEach(function (row) {
                var ok = true;
                Object.keys(selections).forEach(function (col) {
                    var picked = selections[col];
                    if (!picked.length) return;
                    var idx = entry.headers.indexOf(col);
                    if (idx === -1) return;          // table lacks this column - not filtered by it
                    var cell = row.cells[idx];
                    if (!cell || picked.indexOf(textOf(cell)) === -1) ok = false;
                });
                row.style.display = ok ? '' : 'none';
                if (ok) shown++;
            });
            var counter = entry.widget.querySelector('.rpt-fx-count');
            if (counter) {
                counter.textContent = shown === entry.rows.length
                    ? entry.rows.length + ' rows'
                    : shown + ' of ' + entry.rows.length + ' rows';
                counter.classList.toggle('rpt-fx-count-active', shown !== entry.rows.length);
            }
        });
    }

    function init() {
        var host = document.getElementById('rptGlobalFilters');
        if (!host) return;

        // Tables are wired on DOMContentLoaded too; wait a tick so the
        // registry is populated before reading dimensions from it.
        setTimeout(function () {
            var dims = collectDimensions();
            var selections = {};
            var names = Object.keys(dims).sort();
            if (!names.length) {
                host.innerHTML = '<p class="rpt-gf-empty">No filterable columns on this page.</p>';
                return;
            }

            host.innerHTML = '';
            names.forEach(function (col) {
                selections[col] = [];

                var wrap = document.createElement('div');
                wrap.className = 'rpt-gf-field';

                var lbl = document.createElement('label');
                lbl.className = 'rpt-gf-label';
                lbl.textContent = col.replace(/_/g, ' ');
                wrap.appendChild(lbl);

                var sel = document.createElement('select');
                sel.className = 'rpt-gf-select';
                var all = document.createElement('option');
                all.value = ''; all.textContent = 'All';
                sel.appendChild(all);
                Array.from(dims[col]).sort().forEach(function (v) {
                    var o = document.createElement('option');
                    o.value = v; o.textContent = v;
                    sel.appendChild(o);
                });
                sel.addEventListener('change', function () {
                    selections[col] = sel.value ? [sel.value] : [];
                    sel.classList.toggle('rpt-gf-select-on', !!sel.value);
                    applyGlobal(selections);
                });
                wrap.appendChild(sel);
                host.appendChild(wrap);
            });

            var reset = document.createElement('button');
            reset.type = 'button';
            reset.className = 'rpt-gf-reset';
            reset.textContent = 'Clear all filters';
            reset.addEventListener('click', function () {
                Object.keys(selections).forEach(function (k) { selections[k] = []; });
                host.querySelectorAll('select').forEach(function (s) {
                    s.value = ''; s.classList.remove('rpt-gf-select-on');
                });
                applyGlobal(selections);
            });
            host.appendChild(reset);
        }, 0);
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
    else init();
})();

// =====================================================================
// Row grouping with drill-down, plus per-column colour scales.
//
// Groups the table by a chosen text column: one summary row per group with
// its numeric columns aggregated, children hidden until the group is opened.
// Numeric cells are tinted on a per-column scale so magnitude reads at a
// glance across the row, the way a BI matrix visual does.
// =====================================================================
(function () {
    'use strict';

    // Distinct hue per numeric column so neighbouring measures stay readable.
    var HUES = [199, 152, 33, 262, 340, 175, 217, 291];

    function textOf(c) { return (c.textContent || '').trim(); }

    // Kept deliberately identical to DashboardWidgetService.TryParseNumber on
    // the server. The two used to disagree - this one stripped "RM", that one
    // did not - so the same cell could sort and shade correctly in a table
    // while contributing nothing at all to the card or chart built on the very
    // same column.
    var CURRENCY = /^(RM|MYR|USD|SGD|S\$|\$|\u20AC|\u00A3|\u00A5)\s*|\s*(RM|MYR|USD|SGD)$/gi;

    function num(v) {
        if (!v) return NaN;
        return parseFloat(
            String(v).replace(CURRENCY, '').replace(/[,\s%\u00A0]/g, '')
        );
    }

    // Does this column hold percentages or rates? Such a column must be
    // AVERAGED, never summed - two months at 90% and 80% is not 170% of
    // anything. Decided from the cells first (a literal % sign is the most
    // reliable signal there is) and only then from the header wording.
    var RATIO_HEADER = /%|percent|\bpct\b|\brate\b|\bratio\b|\bavg\b|average|uptime|achiev|compliance/i;

    function isRatioColumn(entry, ci) {
        var pct = 0, seen = 0;

        entry.rows.forEach(function (r) {
            if (r.classList.contains('rpt-grp-row')) return;
            var raw = textOf(r.cells[ci] || {});
            if (!raw) return;
            if (isNaN(num(raw))) return;
            seen++;
            if (raw.indexOf('%') !== -1) pct++;
        });

        if (seen > 0 && pct / seen >= 0.6) return true;
        // Underscores become spaces so "success_rate_pct" is read as words.
        return RATIO_HEADER.test((entry.headers[ci] || '').replace(/_/g, ' '));
    }
    // Shared with the totals row below, which is a separate block.
    window.__rptIsRatioColumn = isRatioColumn;

    function paintScales(entry) {
        var visible = entry.rows.filter(function (r) {
            return r.style.display !== 'none' && !r.classList.contains('rpt-grp-row');
        });
        entry.numericCols.forEach(function (ci, k) {
            var vals = visible.map(function (r) { return num(textOf(r.cells[ci] || {})); })
                              .filter(function (n) { return !isNaN(n); });
            if (!vals.length) return;
            var lo = Math.min.apply(null, vals), hi = Math.max.apply(null, vals);
            var span = hi - lo || 1;
            var hue = HUES[k % HUES.length];
            visible.forEach(function (r) {
                var cell = r.cells[ci];
                if (!cell) return;
                var n = num(textOf(cell));
                if (isNaN(n)) { cell.style.background = ''; return; }
                // 0.10 keeps the lightest cell visible without washing out text.
                var a = 0.10 + (n - lo) / span * 0.45;
                cell.style.background = 'hsla(' + hue + ',70%,52%,' + a.toFixed(3) + ')';
                cell.style.textAlign = 'right';
                cell.style.fontVariantNumeric = 'tabular-nums';
            });
        });
    }

    function ungroup(entry) {
        (entry.groupRows || []).forEach(function (r) { r.remove(); });
        entry.groupRows = [];
        entry.rows.forEach(function (r) {
            r.classList.remove('rpt-grp-child');
            r.style.display = '';
            var f = r.cells[0];
            if (f) f.style.paddingLeft = '';
        });
    }

    function group(entry, colIndex) {
        ungroup(entry);
        if (colIndex < 0) { paintScales(entry); return; }

        var body = entry.table.querySelector('tbody');
        var buckets = new Map();
        entry.rows.forEach(function (r) {
            var key = textOf(r.cells[colIndex] || {}) || '(blank)';
            if (!buckets.has(key)) buckets.set(key, []);
            buckets.get(key).push(r);
        });

        entry.groupRows = [];
        Array.from(buckets.keys()).sort().forEach(function (key) {
            var kids = buckets.get(key);
            var gr = document.createElement('tr');
            gr.className = 'rpt-grp-row';

            entry.headers.forEach(function (h, ci) {
                var td = document.createElement('td');
                if (ci === 0) {
                    td.className = 'rpt-grp-label';
                    td.innerHTML = '<span class="rpt-grp-tog">\u229E</span>' +
                                   '<span>' + key + '</span>' +
                                   '<span class="rpt-grp-n">' + kids.length + '</span>';
                } else if (entry.numericCols.indexOf(ci) !== -1) {
                    // Aggregate the measure across the group's rows.
                    var sum = kids.reduce(function (a, r) {
                        var n = num(textOf(r.cells[ci] || {}));
                        return a + (isNaN(n) ? 0 : n);
                    }, 0);
                    td.textContent = sum.toLocaleString(undefined, { maximumFractionDigits: 2 });
                    td.style.textAlign = 'right';
                    td.style.fontVariantNumeric = 'tabular-nums';
                }
                gr.appendChild(td);
            });

            body.insertBefore(gr, kids[0]);
            entry.groupRows.push(gr);

            kids.forEach(function (r) {
                r.classList.add('rpt-grp-child');
                r.style.display = 'none';
                if (r.cells[0]) r.cells[0].style.paddingLeft = '1.9rem';
            });

            gr.addEventListener('click', function () {
                var open = gr.classList.toggle('rpt-grp-open');
                gr.querySelector('.rpt-grp-tog').textContent = open ? '\u229F' : '\u229E';
                kids.forEach(function (r) { r.style.display = open ? '' : 'none'; });
                paintScales(entry);
            });
        });
        paintScales(entry);
    }

    function init() {
        setTimeout(function () {
            (window.__rptRegistry || []).forEach(function (entry) {
                var toolbar = entry.widget.querySelector('.rpt-fx-bar');
                if (!toolbar || toolbar.querySelector('.rpt-grp-pick')) return;

                // Only text columns with repeating values make sensible groups.
                var options = entry.headers.map(function (h, i) { return { h: h, i: i }; })
                    .filter(function (o) {
                        if (entry.numericCols.indexOf(o.i) !== -1) return false;
                        var vals = entry.rows.map(function (r) { return textOf(r.cells[o.i] || {}); }).filter(Boolean);
                        var u = new Set(vals).size;
                        return u >= 2 && u <= 20 && u < vals.length * 0.8;
                    });
                if (!options.length) { paintScales(entry); return; }

                var wrap = document.createElement('div');
                wrap.className = 'rpt-grp-pick';
                var lbl = document.createElement('span');
                lbl.className = 'rpt-fx-label';
                lbl.textContent = 'Group by';
                var sel = document.createElement('select');
                sel.className = 'rpt-fx-search rpt-grp-sel';
                var none = document.createElement('option');
                none.value = '-1'; none.textContent = 'None';
                sel.appendChild(none);
                options.forEach(function (o) {
                    var op = document.createElement('option');
                    op.value = o.i; op.textContent = o.h;
                    sel.appendChild(op);
                });
                sel.addEventListener('click', function (e) { e.stopPropagation(); });
                sel.addEventListener('change', function () { group(entry, parseInt(sel.value, 10)); });

                wrap.appendChild(lbl); wrap.appendChild(sel);
                var actions = toolbar.querySelector('.rpt-fx-actions');
                if (actions) toolbar.insertBefore(wrap, actions); else toolbar.appendChild(wrap);

                paintScales(entry);
            });
        }, 10);
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
    else init();
})();

// =====================================================================
// Totals row: a sticky footer over the rows currently VISIBLE, so filtering
// or grouping updates it rather than leaving a stale figure at the bottom.
//
// Each numeric column is SUMMED, except a percentage or rate column, which is
// AVERAGED and marked "avg" - adding 90% to 80% produces 170% of nothing.
// This row used to print sum / count under a cell labelled "Total", so every
// totals row in the application was a mean wearing the wrong label.
// =====================================================================
(function () {
    'use strict';

    function textOf(c) { return (c.textContent || '').trim(); }
    function num(v) {
        if (!v) return NaN;
        return parseFloat(String(v).replace(/[,\s%]/g, '').replace(/^RM/i, ''));
    }

    function build(entry) {
        if (!entry.numericCols || !entry.numericCols.length) return;

        var foot = entry.table.querySelector('tfoot');
        if (!foot) {
            foot = document.createElement('tfoot');
            entry.table.appendChild(foot);
        }
        foot.innerHTML = '';

        var tr = document.createElement('tr');
        tr.className = 'rpt-tot-row';
        entry.headers.forEach(function (h, ci) {
            var td = document.createElement('td');
            if (ci === 0) {
                td.textContent = 'Total';
                td.className = 'rpt-tot-label';
            } else if (entry.numericCols.indexOf(ci) !== -1) {
                var ratio = window.__rptIsRatioColumn(entry, ci);
                td.setAttribute('data-tot-col', ci);
                td.setAttribute('data-tot-mode', ratio ? 'avg' : 'sum');
                td.className = 'rpt-tot-val';
                td.title = ratio
                    ? 'Average of the visible rows'
                    : 'Sum of the visible rows';
            }
            tr.appendChild(td);
        });
        foot.appendChild(tr);
        entry.totalsRow = tr;
        refresh(entry);
    }

    function refresh(entry) {
        if (!entry.totalsRow) return;
        entry.totalsRow.querySelectorAll('[data-tot-col]').forEach(function (td) {
            var ci = parseInt(td.getAttribute('data-tot-col'), 10);
            var sum = 0, count = 0, any = false, pct = false;

            entry.rows.forEach(function (r) {
                if (r.style.display === 'none') return;
                if (r.classList.contains('rpt-grp-row')) return;

                var raw = textOf(r.cells[ci] || {});
                var n = num(raw);
                if (isNaN(n)) return;

                sum += n;
                count += 1;
                any = true;
                if (raw.indexOf('%') !== -1) pct = true;
            });

            if (!any) { td.textContent = ''; return; }

            // This row was labelled "Total" and printed sum / count - a mean
            // under a label that promised a total. Both halves are now true:
            // a plain measure is summed, a percentage column is averaged and
            // says so on the cell.
            var ratio = td.getAttribute('data-tot-mode') === 'avg';
            var value = ratio ? sum / count : sum;

            td.textContent = value.toLocaleString(undefined, { maximumFractionDigits: 2 })
                + (ratio ? (pct ? '%' : '') + ' avg' : '');
        });
    }

    function init() {
        // Opt-in per page: only pages carrying data-rpt-totals get a totals
        // footer. It suits a report page like IT Performance, but on pages of
        // mixed reference tables a "Total" under text-ish columns is noise.
        if (!document.querySelector('[data-rpt-totals]')) return;

        setTimeout(function () {
            (window.__rptRegistry || []).forEach(build);

            // Totals follow whatever is on screen: re-sum after any filter,
            // group expand or cross-filter changes row visibility.
            var scheduled = false;
            var obs = new MutationObserver(function () {
                if (scheduled) return;
                scheduled = true;
                setTimeout(function () {
                    scheduled = false;
                    (window.__rptRegistry || []).forEach(refresh);
                }, 60);
            });
            (window.__rptRegistry || []).forEach(function (e) {
                var body = e.table.querySelector('tbody');
                if (body) obs.observe(body, { attributes: true, subtree: true, attributeFilter: ['style'] });
            });
        }, 40);
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
    else init();
})();
