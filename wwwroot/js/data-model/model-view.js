// ERD Model View for DataFlow Studio.
//
// Renders loaded datasets as draggable table cards on a canvas and lets the
// user define relationships between them two ways:
//   1. Click a column in one table, then a column in another - they link.
//   2. Drag from a column's connector dot onto a column in another table.
//
// Relationship lines are drawn as SVG bezier curves between the two column
// rows and follow the cards as they are dragged. Cardinality is inferred by
// checking whether each side's values are unique (1 / *), so a link reads as
// 1-*, 1-1 or *-*, and match quality is scored so a bad join is obvious
// before it is used.
//
// Self-contained: owns its own state, fetches its own data through the same
// ?handler=Dataset endpoint the rest of DataFlow Studio uses, and mounts into
// #dfModel. It deliberately does not reach into dataflow.js's internals.

(function() {
    'use strict';

    var CARD_W = 260;        // default/fallback card width - each table can override via t.w
    var CARD_W_MIN = 200;
    var CARD_W_MAX = 560;
    var ROW_H = 26;
    var HEAD_H = 40;

    var tables = [];        // { key, label, headers, rows, x, y, w, el }
    var links = [];         // { aKey, aCol, bKey, bCol, card, quality }
    var pending = null;     // first click of a click-to-link pair
    var svg = null, canvas = null;

    function esc(s) {
        return String(s == null ? '' : s).replace(/[&<>"']/g, function(c) {
            return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c];
        });
    }

    // --------------------------------------------------------- layout save
    // Power BI remembers exactly where you left every table (and how wide
    // it is) the next time you open Model View - it isn't re-arranged into
    // a fixed grid on every visit. This mirrors that: whenever a card is
    // moved, resized, expanded/collapsed or hidden, the layout is written
    // to localStorage, keyed by table, and restored the next time that
    // table is added to the canvas.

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
    var SHARED_PAGE = 'ModelView';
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

    var LAYOUT_KEY = 'mis_dataflow_modelview_layout_v1';

    function loadLayoutStore() {
        try {
            var raw = window.localStorage.getItem(LAYOUT_KEY);
            return raw ? JSON.parse(raw) : {};
        } catch (e) { return {}; }
    }

    var layoutStore = loadLayoutStore();
    var saveLayoutTimer = null;

    // Called from addTable, which is async and awaits sharedLoad() first, so
    // the shared arrangement is always in place before a card is positioned -
    // there is no race between the fetch and the first render.
    function adoptSharedStores() {
        var sharedLayout = sharedGet('mv:layout');
        if (sharedLayout && typeof sharedLayout === 'object') layoutStore = sharedLayout;

        var sharedLinkList = sharedGet('mv:links');
        if (Array.isArray(sharedLinkList)) savedLinks = sharedLinkList;
    }

    function persistLayoutStore() {
        try { window.localStorage.setItem(LAYOUT_KEY, JSON.stringify(layoutStore)); } catch (e) { /* ignore quota/availability errors */ }
        sharedSet('mv:layout', layoutStore);
    }

    /** Debounced save of the current canvas arrangement, called after any
     * change that should survive a reload (drag, resize, expand, hide). */
    function saveLayout() {
        tables.forEach(function(t) {
            layoutStore[t.key] = {
                x: t.x, y: t.y, w: t.w || CARD_W,
                expanded: !!t.expanded, hidden: !!t.hidden,
                hiddenCols: t.hiddenCols || {}
            };
        });
        clearTimeout(saveLayoutTimer);
        saveLayoutTimer = setTimeout(persistLayoutStore, 200);
    }

    /** Applies any saved layout for a table right after it is loaded, so it
     * reappears exactly where the user left it instead of the default grid. */
    function applySavedLayout(t) {
        var saved = layoutStore[t.key];
        if (!saved) return;
        if (typeof saved.x === 'number') t.x = saved.x;
        if (typeof saved.y === 'number') t.y = saved.y;
        if (typeof saved.w === 'number') t.w = Math.min(CARD_W_MAX, Math.max(CARD_W_MIN, saved.w));
        t.expanded = !!saved.expanded;
        t.hidden = !!saved.hidden;
        t.hiddenCols = saved.hiddenCols || {};
    }

    // ------------------------------------------------------- links save
    // Relationships are remembered too (like a .pbix keeps the model), so a
    // hand-made or edited relationship - or one you deleted - is still there
    // after a reload instead of being re-detected from scratch. Nothing is
    // written until the first load has finished (linksReady), otherwise the
    // empty list from the initial render would wipe what was saved.
    var LINKS_KEY = 'mis_dataflow_modelview_links_v1';
    var linksReady = false;

    function loadSavedLinks() {
        try {
            var raw = window.localStorage.getItem(LINKS_KEY);
            var parsed = raw ? JSON.parse(raw) : null;
            return Array.isArray(parsed) ? parsed : null;
        } catch (e) { return null; }
    }

    var savedLinks = loadSavedLinks();

    function saveLinks() {
        if (!linksReady) return;

        var payload = links.map(function(l) {
            return {
                aKey: l.aKey, aCol: l.aCol, aLabel: l.aLabel,
                bKey: l.bKey, bCol: l.bCol, bLabel: l.bLabel,
                cardinality: l.cardinality, quality: l.quality, matched: l.matched
            };
        });

        try {
            window.localStorage.setItem(LINKS_KEY, JSON.stringify(payload));
        } catch (e) { /* ignore quota/availability errors */ }

        sharedSet('mv:links', payload);
    }

    /** Re-creates the saved relationships whose two tables are both loaded. */
    function restoreSavedLinks() {
        var restored = 0;
        (savedLinks || []).forEach(function(sl) {
            var aT = tables.find(function(t) { return t.key === sl.aKey; });
            var bT = tables.find(function(t) { return t.key === sl.bKey; });
            if (!aT || !bT) return;
            if (aT.headers.indexOf(sl.aCol) === -1 || bT.headers.indexOf(sl.bCol) === -1) return;
            var dup = links.some(function(l) {
                return l.aKey === sl.aKey && l.aCol === sl.aCol && l.bKey === sl.bKey && l.bCol === sl.bCol;
            });
            if (dup) return;
            links.push({
                aKey: sl.aKey, aCol: sl.aCol, aLabel: aT.label,
                bKey: sl.bKey, bCol: sl.bCol, bLabel: bT.label,
                cardinality: sl.cardinality, quality: sl.quality, matched: sl.matched
            });
            restored++;
        });
        return restored;
    }

    // ------------------------------------------------------------ analysis
    /** Unique non-empty values for a column, used for cardinality + match scoring. */
    function colValues(t, col) {
        var i = t.headers.indexOf(col);
        if (i === -1) return [];
        return t.rows.map(function(r) {
            return Array.isArray(r) ? r[i] : r[col];
        }).filter(function(v) { return v !== null && v !== undefined && String(v).trim() !== ''; })
            .map(function(v) { return String(v).trim().toLowerCase(); });
    }

    function analyse(aT, aCol, bT, bCol) {
        var av = colValues(aT, aCol), bv = colValues(bT, bCol);
        var aSet = new Set(av), bSet = new Set(bv);
        var aUnique = aSet.size === av.length && av.length > 0;
        var bUnique = bSet.size === bv.length && bv.length > 0;
        var overlap = 0;
        aSet.forEach(function(v) { if (bSet.has(v)) overlap++; });
        var denom = Math.min(aSet.size, bSet.size) || 1;
        var quality = Math.round(overlap / denom * 100);
        return {
            cardinality: (aUnique ? '1' : '*') + ' — ' + (bUnique ? '1' : '*'),
            quality: quality,
            matched: overlap,
            distinctA: aSet.size,
            distinctB: bSet.size
        };
    }

    /** Suggests a likely join target by name similarity. */
    function suggestFor(tbl, col) {
        var norm = function(s) { return s.toLowerCase().replace(/[^a-z0-9]/g, ''); };
        var target = norm(col);
        var best = null;
        tables.forEach(function(t) {
            if (t.key === tbl.key) return;
            t.headers.forEach(function(h) {
                var n = norm(h);
                var score = n === target ? 100 : (n.indexOf(target) !== -1 || target.indexOf(n) !== -1 ? 60 : 0);
                if (score && (!best || score > best.score)) best = { table: t, col: h, score: score };
            });
        });
        return best;
    }

    // -------------------------------------------------------------- render
    var ICON_TABLE = '<svg width="13" height="13" viewBox="0 0 16 16" fill="none"><rect x="1" y="1" width="14" height="14" rx="1.5" stroke="currentColor" stroke-width="1.3"/><path d="M1 6h14M6 1v14" stroke="currentColor" stroke-width="1.3"/></svg>';
    var ICON_EYE = '<svg width="13" height="13" viewBox="0 0 16 16" fill="none"><path d="M1 8s2.7-5 7-5 7 5 7 5-2.7 5-7 5-7-5-7-5Z" stroke="currentColor" stroke-width="1.3"/><circle cx="8" cy="8" r="2" stroke="currentColor" stroke-width="1.3"/></svg>';
    var ICON_EYE_OFF = '<svg width="12" height="12" viewBox="0 0 16 16" fill="none"><path d="M1 8s2.7-5 7-5c1.4 0 2.6.4 3.7 1M15 8s-2.7 5-7 5c-1.4 0-2.6-.4-3.7-1" stroke="currentColor" stroke-width="1.3"/><path d="M2 2l12 12" stroke="currentColor" stroke-width="1.3"/></svg>';
    var ICON_MENU = '<svg width="13" height="13" viewBox="0 0 16 16" fill="currentColor"><circle cx="8" cy="3" r="1.4"/><circle cx="8" cy="8" r="1.4"/><circle cx="8" cy="13" r="1.4"/></svg>';
    var ICON_KEY = '<svg width="12" height="12" viewBox="0 0 16 16" fill="none"><circle cx="5" cy="8" r="3" stroke="currentColor" stroke-width="1.3"/><path d="M7.5 8H15M11.5 8v3M13.5 8v2" stroke="currentColor" stroke-width="1.3"/></svg>';
    var ICON_NUM = '<svg width="12" height="12" viewBox="0 0 16 16" fill="none"><text x="8" y="12" font-size="11" text-anchor="middle" fill="currentColor" font-family="Arial">#</text></svg>';
    var ICON_DATE = '<svg width="12" height="12" viewBox="0 0 16 16" fill="none"><rect x="1.5" y="2.5" width="13" height="12" rx="1.2" stroke="currentColor" stroke-width="1.2"/><path d="M1.5 6h13M5 1v3M11 1v3" stroke="currentColor" stroke-width="1.2"/></svg>';
    var ICON_TEXT = '<svg width="12" height="12" viewBox="0 0 16 16" fill="none"><text x="8" y="12" font-size="8.5" text-anchor="middle" fill="currentColor" font-family="Arial">Ab</text></svg>';

    function looksLikeKey(t, h) {
        var n = h.toLowerCase();
        return /(^|_)(key|id)$/.test(n.replace(/\s+/g, ''));
    }

    /** Sniffs a column's first non-empty value to pick a Power-BI-style type icon. */
    function colType(t, h) {
        var i = t.headers.indexOf(h);
        if (i === -1) return 'text';
        for (var r = 0; r < t.rows.length; r++) {
            var v = Array.isArray(t.rows[r]) ? t.rows[r][i] : t.rows[r][h];
            if (v === null || v === undefined || String(v).trim() === '') continue;
            if (!isNaN(v) && String(v).trim() !== '') return 'number';
            if (!isNaN(Date.parse(v)) && /\d{4}/.test(String(v))) return 'date';
            return 'text';
        }
        return 'text';
    }

    function colIconHtml(t, h) {
        if (looksLikeKey(t, h)) return '<span class="mv-col-icon mv-col-key" title="Key column">' + ICON_KEY + '</span>';
        var type = colType(t, h);
        var icon = type === 'number' ? ICON_NUM : type === 'date' ? ICON_DATE : ICON_TEXT;
        return '<span class="mv-col-icon" title="' + type + '">' + icon + '</span>';
    }

    var VISIBLE_ROWS = 8;

    function cardHtml(t) {
        var cols = t.headers.map(function(h) {
            return '<div class="mv-col' + (t.hiddenCols && t.hiddenCols[h] ? ' mv-col-hidden' : '') + '" data-mv-table="' + esc(t.key) + '" data-mv-col="' + esc(h) + '">' +
                colIconHtml(t, h) +
                '<span class="mv-col-name" title="' + esc(h) + '">' + esc(h) + '</span>' +
                '<button type="button" class="mv-col-hide" data-mv-hide="' + esc(h) + '" title="Hide from report view">' + (t.hiddenCols && t.hiddenCols[h] ? ICON_EYE_OFF : ICON_EYE) + '</button>' +
                '<span class="mv-dot" data-mv-handle="1"></span>' +
                '</div>';
        });
        var extra = cols.length - VISIBLE_ROWS;
        var shown = t.expanded ? cols : cols.slice(0, VISIBLE_ROWS);
        return '<div class="mv-card-head">' +
            '<span class="mv-card-icon">' + ICON_TABLE + '</span>' +
            '<span class="mv-card-title" title="' + esc(t.label) + '">' + esc(t.label) + '</span>' +
            '<span class="mv-card-meta">' + t.rows.length.toLocaleString() + '</span>' +
            '<button type="button" class="mv-card-eye" data-mv-table-hide="' + esc(t.key) + '" aria-label="Hide table" title="Hide table">' + ICON_EYE + '</button>' +
            '<span class="mv-card-menu-wrap">' +
            '<button type="button" class="mv-card-menu" data-mv-menu="' + esc(t.key) + '" aria-label="More options" title="More options">' + ICON_MENU + '</button>' +
            '<div class="mv-card-menu-dd" data-mv-menu-dd="' + esc(t.key) + '">' +
            '<button type="button" data-mv-remove="' + esc(t.key) + '" class="mv-danger">Remove from canvas</button>' +
            '</div>' +
            '</span>' +
            '</div>' +
            '<div class="mv-card-body">' + shown.join('') + '</div>' +
            (extra > 0 ? '<div class="mv-card-footer">' +
                '<button type="button" class="mv-card-expand" data-mv-expand="' + esc(t.key) + '">' +
                (t.expanded ? 'Collapse \u2303' : 'Expand \u2304 (' + extra + ' more)') +
                '</button>' +
                '</div>' : '') +
            '<span class="group absolute bottom-0 right-0 z-[3] h-3.5 w-3.5 cursor-nwse-resize" data-mv-resize="' + esc(t.key) + '" title="Drag to resize">' +
            '<span class="absolute bottom-[3px] right-[3px] h-[7px] w-[7px] rounded-br-sm border-b-2 border-r-2 border-slate-300 group-hover:border-teal-700"></span>' +
            '</span>';
    }

    function render() {
        if (!canvas) return;
        var shown = tables.filter(function(t) { return t.visible !== false; });
        if (!shown.length) {
            canvas.innerHTML = '<div class="mv-empty">' +
                (tables.length ? 'Canvas cleared - pick tables from Filter or Add table to show them again.' : 'Add a table to start building the model.') +
                '</div>';
            if (svg) svg = null;
            renderLinkList();
            return;
        }

        canvas.innerHTML = '<svg class="mv-svg"></svg>' + shown.map(function(t) {
            return '<div class="mv-card" data-mv-card="' + esc(t.key) + '" ' +
                'style="left:' + t.x + 'px; top:' + t.y + 'px; width:' + (t.w || CARD_W) + 'px;">' +
                cardHtml(t) + '</div>';
        }).join('');

        svg = canvas.querySelector('.mv-svg');
        shown.forEach(function(t) {
            t.el = canvas.querySelector('[data-mv-card="' + CSS.escape(t.key) + '"]');
            if (t.el && t.hidden) t.el.style.opacity = '.5';
        });

        wireCards();
        drawLinks();
        renderLinkList();
    }

    function colCentre(tableKey, col) {
        var t = tables.find(function(x) { return x.key === tableKey; });
        if (!t || t.visible === false) return null;
        var idx = t.headers.indexOf(col);
        if (idx === -1) return null;
        // A collapsed card only renders the first VISIBLE_ROWS columns - if
        // the linked column is further down, aim the line at the "Expand"
        // footer instead of a row that isn't actually on screen.
        var visRows = Math.min(t.headers.length, t.expanded ? t.headers.length : VISIBLE_ROWS);
        var rowIdx = (!t.expanded && idx >= VISIBLE_ROWS) ? visRows : idx;
        var y = t.y + HEAD_H + rowIdx * ROW_H + ROW_H / 2;
        return { x: t.x, xr: t.x + (t.w || CARD_W), y: y };
    }

    function drawLinks() {
        if (!svg) return;
        var w = canvas.scrollWidth, h = canvas.scrollHeight;
        svg.setAttribute('width', w); svg.setAttribute('height', h);
        svg.setAttribute('viewBox', '0 0 ' + w + ' ' + h);

        // Power BI draws relationship lines as plain gray connectors, not
        // colour-coded by join quality - quality still matters, so it moves
        // into a hover tooltip and the 1/* cardinality badges at each end.
        svg.innerHTML = links.map(function(l, i) {
            var a = colCentre(l.aKey, l.aCol), b = colCentre(l.bKey, l.bCol);
            if (!a || !b) return '';
            var aRight = a.x < b.x;
            var x1 = aRight ? a.xr : a.x, x2 = aRight ? b.x : b.xr;
            var dx = Math.max(40, Math.abs(x2 - x1) / 2);
            var c1 = aRight ? x1 + dx : x1 - dx, c2 = aRight ? x2 - dx : x2 + dx;
            var mx = (x1 + x2) / 2, my = (a.y + b.y) / 2;
            var sideA = l.cardinality.indexOf('1 —') === 0 ? '1' : '*';
            var sideB = l.cardinality.slice(-1) === '1' ? '1' : '*';
            var title = '<title>' + esc(l.aLabel) + '.' + esc(l.aCol) + ' ' + esc(l.cardinality) + ' ' +
                esc(l.bLabel) + '.' + esc(l.bCol) + ' \u2014 ' + l.quality + '% of values match</title>';
            return '<g class="mv-link-group" data-mv-link="' + i + '" data-mv-a="' + esc(l.aKey) + '" data-mv-b="' + esc(l.bKey) + '">' +
                title +
                '<path d="M' + x1 + ',' + a.y + ' C' + c1 + ',' + a.y + ' ' + c2 + ',' + b.y + ' ' + x2 + ',' + b.y + '" ' +
                'fill="none" stroke="transparent" stroke-width="14" class="mv-link-hit"/>' +
                '<path d="M' + x1 + ',' + a.y + ' C' + c1 + ',' + a.y + ' ' + c2 + ',' + b.y + ' ' + x2 + ',' + b.y + '" ' +
                'fill="none" stroke="#94a3b8" stroke-width="1.4" class="mv-link"/>' +
                '<circle cx="' + mx + '" cy="' + my + '" r="6" fill="#fff" stroke="#94a3b8" stroke-width="1"/>' +
                '<path d="M' + (mx - 2.5) + ',' + (my - 3) + ' L' + (mx + 2.5) + ',' + my + ' L' + (mx - 2.5) + ',' + (my + 3) + ' Z" class="mv-link-arrow"/>' +
                '<rect x="' + (x1 - (aRight ? 2 : 14)) + '" y="' + (a.y - 7) + '" width="14" height="14" rx="2" fill="#fff" stroke="#cbd5e1"/>' +
                '<text x="' + (x1 - (aRight ? 2 : 14) + 7) + '" y="' + (a.y + 3) + '" text-anchor="middle" class="mv-link-label">' + sideA + '</text>' +
                '<rect x="' + (x2 - (aRight ? 14 : 2)) + '" y="' + (b.y - 7) + '" width="14" height="14" rx="2" fill="#fff" stroke="#cbd5e1"/>' +
                '<text x="' + (x2 - (aRight ? 14 : 2) + 7) + '" y="' + (b.y + 3) + '" text-anchor="middle" class="mv-link-label">' + sideB + '</text>' +
                '</g>';
        }).join('');

        svg.querySelectorAll('.mv-link-group').forEach(function(g) {
            g.addEventListener('click', function(e) {
                e.stopPropagation();
                openRelationshipModal([parseInt(g.getAttribute('data-mv-link'), 10)]);
            });
        });
    }

    var relFilter = { q: '', strongOnly: false };

    function qTone(quality) {
        return quality >= 70 ? 'mv-q-good' : quality >= 40 ? 'mv-q-warn' : 'mv-q-bad';
    }

    function renderLinkList() {
        saveLinks();
        var host = document.getElementById('dfRelations');
        if (!host) return;

        if (!links.length) {
            host.innerHTML = '<p class="mv-rel-empty">Click a column, then a column in another table — or drag from a column\'s dot — to create a relationship.</p>';
            return;
        }

        var q = relFilter.q.trim().toLowerCase();
        var visible = links
            .map(function(l, i) { return { l: l, i: i }; })
            .filter(function(x) {
                if (relFilter.strongOnly && x.l.quality < 70) return false;
                if (!q) return true;
                var hay = (x.l.aLabel + ' ' + x.l.aCol + ' ' + x.l.bLabel + ' ' + x.l.bCol).toLowerCase();
                return hay.indexOf(q) !== -1;
            })
            .sort(function(a, b) { return b.l.quality - a.l.quality; });

        host.innerHTML =
            '<div class="mv-rel-toolbar">' +
            '<input type="text" class="mv-rel-search" id="mvRelSearch" placeholder="Search relationships…" value="' + esc(relFilter.q) + '">' +
            '<label class="mv-rel-toggle"><input type="checkbox" id="mvRelStrong"' + (relFilter.strongOnly ? ' checked' : '') + '> Strong only</label>' +
            '</div>' +
            '<div class="mv-rel-count">' + visible.length + ' of ' + links.length + ' relationship' + (links.length === 1 ? '' : 's') + '</div>' +
            '<div class="mv-rel-list">' +
            (visible.length ? visible.map(function(x) {
                var l = x.l, tone = qTone(l.quality);
                return '<div class="mv-rel-row" data-mv-rel-a="' + esc(l.aKey) + '" data-mv-rel-b="' + esc(l.bKey) + '" title="' +
                    esc(l.cardinality) + ' · ' + l.quality + '% of values match (' + l.matched + ' shared)">' +
                    '<span class="mv-rel-dot ' + tone + '"></span>' +
                    '<span class="mv-rel-text">' + esc(l.aLabel) + '.<b>' + esc(l.aCol) + '</b>' +
                    '<span class="mv-rel-arrow">&harr;</span>' +
                    esc(l.bLabel) + '.<b>' + esc(l.bCol) + '</b>' +
                    '</span>' +
                    '<span class="mv-rel-pct ' + tone + '">' + l.quality + '%</span>' +
                    '<button type="button" class="mv-rel-x" data-mv-unlink="' + x.i + '" aria-label="Delete">&times;</button>' +
                    '</div>';
            }).join('') : '<p class="mv-rel-empty">No relationships match this filter.</p>') +
            '</div>';

        host.querySelectorAll('[data-mv-unlink]').forEach(function(b) {
            b.onclick = function() {
                links.splice(parseInt(b.getAttribute('data-mv-unlink'), 10), 1);
                drawLinks(); renderLinkList();
            };
        });

        // Hovering a row highlights the two tables it connects, same as
        // hovering a card - makes it obvious which line on the canvas a
        // row in a 600-relationship list actually refers to.
        host.querySelectorAll('.mv-rel-row').forEach(function(row) {
            row.addEventListener('mouseenter', function() {
                var aKey = row.getAttribute('data-mv-rel-a'), bKey = row.getAttribute('data-mv-rel-b');
                canvas.querySelectorAll('.mv-card').forEach(function(c) {
                    var key = c.getAttribute('data-mv-card');
                    c.classList.toggle('mv-card-related', key === aKey || key === bKey);
                });
            });
            row.addEventListener('mouseleave', function() {
                canvas.querySelectorAll('.mv-card').forEach(function(c) { c.classList.remove('mv-card-related'); });
            });
        });

        var search = document.getElementById('mvRelSearch');
        if (search) {
            search.addEventListener('input', function() {
                relFilter.q = search.value;
                var pos = search.selectionStart;
                renderLinkList();
                var again = document.getElementById('mvRelSearch');
                if (again) { again.focus(); again.setSelectionRange(pos, pos); }
            });
        }
        var strong = document.getElementById('mvRelStrong');
        if (strong) strong.addEventListener('change', function() { relFilter.strongOnly = strong.checked; renderLinkList(); });
    }

    // ------------------------------------------------------------ linking
    function clearPending() {
        pending = null;
        canvas.querySelectorAll('.mv-col-sel').forEach(function(e) { e.classList.remove('mv-col-sel'); });
        canvas.querySelectorAll('.mv-col-hint').forEach(function(e) { e.classList.remove('mv-col-hint'); });
        setHint('');
    }

    function setHint(msg) {
        var el = document.getElementById('mvHint');
        if (el) el.textContent = msg;
    }

    function tryLink(aKey, aCol, bKey, bCol) {
        if (aKey === bKey) { setHint('Pick columns from two different tables.'); return; }
        var dup = links.some(function(l) {
            return (l.aKey === aKey && l.aCol === aCol && l.bKey === bKey && l.bCol === bCol) ||
                (l.aKey === bKey && l.aCol === bCol && l.bKey === aKey && l.bCol === aCol);
        });
        if (dup) { setHint('That relationship already exists.'); return; }

        var aT = tables.find(function(t) { return t.key === aKey; });
        var bT = tables.find(function(t) { return t.key === bKey; });
        var info = analyse(aT, aCol, bT, bCol);
        links.push({
            aKey: aKey, aCol: aCol, aLabel: aT.label,
            bKey: bKey, bCol: bCol, bLabel: bT.label,
            cardinality: info.cardinality, quality: info.quality, matched: info.matched
        });
        drawLinks(); renderLinkList();
        setHint(info.quality >= 70
            ? 'Linked (' + info.cardinality + ', ' + info.quality + '% match).'
            : 'Linked, but only ' + info.quality + '% of values match — check these are the right columns.');
    }

    // ------------------------------------------------------ edit modal
    // Clicking an existing relationship (its line, or either connected
    // column) opens this modal: pick different columns on either side,
    // override the cardinality, Delete it, or Cancel without changes.
    var relModal = { candidates: [], active: -1, selA: null, selB: null };

    function ensureModalDom() {
        if (document.getElementById('mvRelModalOverlay')) return;
        var wrap = document.createElement('div');
        wrap.id = 'mvRelModalOverlay';
        wrap.className = 'mv-rel-modal-overlay';
        wrap.innerHTML =
            '<div class="mv-rel-modal" role="dialog" aria-modal="true">' +
            '<div class="mv-rel-modal-head">' +
            '<h3>Edit relationship</h3>' +
            '<button type="button" id="mvRelModalClose" class="mv-card-x" aria-label="Close">&times;</button>' +
            '</div>' +
            '<div id="mvRelModalChooser" class="mv-rel-modal-chooser"></div>' +
            '<div class="mv-rel-modal-body">' +
            '<div class="mv-rel-modal-col">' +
            '<div class="mv-rel-modal-tbl" id="mvRelModalATitle"></div>' +
            '<div class="mv-rel-modal-collist" id="mvRelModalAList"></div>' +
            '</div>' +
            '<div class="mv-rel-modal-mid">' +
            '<label for="mvRelModalCard">Cardinality</label>' +
            '<select id="mvRelModalCard">' +
            '<option value="1 — 1">1 — 1 (one to one)</option>' +
            '<option value="1 — *">1 — * (one to many)</option>' +
            '<option value="* — 1">* — 1 (many to one)</option>' +
            '<option value="* — *">* — * (many to many)</option>' +
            '</select>' +
            '<div class="mv-rel-modal-quality" id="mvRelModalQuality"></div>' +
            '</div>' +
            '<div class="mv-rel-modal-col">' +
            '<div class="mv-rel-modal-tbl" id="mvRelModalBTitle"></div>' +
            '<div class="mv-rel-modal-collist" id="mvRelModalBList"></div>' +
            '</div>' +
            '</div>' +
            '<div class="mv-rel-modal-foot">' +
            '<button type="button" id="mvRelModalDelete" class="mv-btn mv-rel-modal-danger">Delete</button>' +
            '<span class="mv-rel-modal-spacer"></span>' +
            '<button type="button" id="mvRelModalCancel" class="mv-btn">Cancel</button>' +
            '<button type="button" id="mvRelModalSave" class="mv-btn mv-btn-primary">Add</button>' +
            '</div>' +
            '</div>';
        document.body.appendChild(wrap);

        wrap.addEventListener('click', function(e) { if (e.target === wrap) closeRelationshipModal(); });
        document.getElementById('mvRelModalClose').onclick = closeRelationshipModal;
        document.getElementById('mvRelModalCancel').onclick = closeRelationshipModal;
        document.addEventListener('keydown', function(e) {
            if (e.key === 'Escape' && wrap.classList.contains('mv-open')) closeRelationshipModal();
        });

        document.getElementById('mvRelModalDelete').onclick = function() {
            if (relModal.active < 0) return;
            var l = links[relModal.active];
            links.splice(relModal.active, 1);
            drawLinks(); renderLinkList();
            closeRelationshipModal();
            setHint('Deleted the relationship between ' + l.aLabel + ' and ' + l.bLabel + '.');
        };

        document.getElementById('mvRelModalSave').onclick = function() {
            if (relModal.active < 0 || !relModal.selA || !relModal.selB) return;
            var l = links[relModal.active];
            var dup = links.some(function(other, i) {
                if (i === relModal.active) return false;
                return (other.aKey === l.aKey && other.aCol === relModal.selA && other.bKey === l.bKey && other.bCol === relModal.selB) ||
                    (other.aKey === l.bKey && other.aCol === relModal.selB && other.bKey === l.aKey && other.bCol === relModal.selA);
            });
            if (dup) { setHint('That relationship already exists.'); return; }

            var aT = tables.find(function(t) { return t.key === l.aKey; });
            var bT = tables.find(function(t) { return t.key === l.bKey; });
            var info = analyse(aT, relModal.selA, bT, relModal.selB);
            l.aCol = relModal.selA; l.bCol = relModal.selB;
            l.quality = info.quality; l.matched = info.matched;
            l.cardinality = document.getElementById('mvRelModalCard').value; // manual choice wins over the auto-detected one
            drawLinks(); renderLinkList();
            closeRelationshipModal();
            setHint('Relationship updated (' + l.cardinality + ').');
        };
    }

    function closeRelationshipModal() {
        var el = document.getElementById('mvRelModalOverlay');
        if (el) el.classList.remove('mv-open');
    }

    function renderModalChooser() {
        var host = document.getElementById('mvRelModalChooser');
        if (relModal.candidates.length < 2) { host.innerHTML = ''; host.style.display = 'none'; return; }
        host.style.display = '';
        host.innerHTML = '<div class="mv-rel-modal-chooser-label">This column is in ' + relModal.candidates.length + ' relationships — pick one:</div>' +
            relModal.candidates.map(function(i) {
                var l = links[i];
                return '<button type="button" class="mv-rel-modal-chooser-item" data-idx="' + i + '">' +
                    esc(l.aLabel) + '.' + esc(l.aCol) + ' \u2194 ' + esc(l.bLabel) + '.' + esc(l.bCol) + '</button>';
            }).join('');
        host.querySelectorAll('.mv-rel-modal-chooser-item').forEach(function(btn) {
            btn.addEventListener('click', function() { loadModalLink(parseInt(btn.getAttribute('data-idx'), 10)); });
        });
    }

    function renderModalColList(hostId, t, selectedCol, side) {
        var host = document.getElementById(hostId);
        host.innerHTML = t.headers.map(function(h) {
            return '<div class="mv-rel-modal-colrow' + (h === selectedCol ? ' mv-sel' : '') + '" data-col="' + esc(h) + '">' +
                colIconHtml(t, h) + '<span>' + esc(h) + '</span>' +
                '</div>';
        }).join('');
        host.querySelectorAll('.mv-rel-modal-colrow').forEach(function(row) {
            row.addEventListener('click', function() {
                host.querySelectorAll('.mv-rel-modal-colrow').forEach(function(r) { r.classList.remove('mv-sel'); });
                row.classList.add('mv-sel');
                if (side === 'A') relModal.selA = row.getAttribute('data-col');
                else relModal.selB = row.getAttribute('data-col');
            });
        });
    }

    function loadModalLink(idx) {
        relModal.active = idx;
        var l = links[idx];
        relModal.selA = l.aCol; relModal.selB = l.bCol;
        var aT = tables.find(function(t) { return t.key === l.aKey; });
        var bT = tables.find(function(t) { return t.key === l.bKey; });
        document.getElementById('mvRelModalATitle').textContent = l.aLabel;
        document.getElementById('mvRelModalBTitle').textContent = l.bLabel;
        renderModalColList('mvRelModalAList', aT, l.aCol, 'A');
        renderModalColList('mvRelModalBList', bT, l.bCol, 'B');
        document.getElementById('mvRelModalCard').value = l.cardinality;
        document.getElementById('mvRelModalQuality').textContent =
            l.quality + '% of values match (' + l.matched + ' shared) when auto-detected.';
        renderModalChooser();
    }

    function openRelationshipModal(candidateIndices) {
        if (!candidateIndices.length) return;
        ensureModalDom();
        relModal.candidates = candidateIndices;
        loadModalLink(candidateIndices[0]);
        document.getElementById('mvRelModalOverlay').classList.add('mv-open');
    }

    function wireCards() {
        // --- column click: two-step linking -------------------------------
        canvas.querySelectorAll('.mv-col').forEach(function(colEl) {
            colEl.addEventListener('click', function(e) {
                if (e.target.hasAttribute('data-mv-handle') || e.target.closest('.mv-col-hide')) return;
                var key = colEl.getAttribute('data-mv-table');
                var col = colEl.getAttribute('data-mv-col');
                if (!pending) {
                    // Already connected? Clicking it manages the existing
                    // relationship(s) instead of starting a new one - matches
                    // clicking the line itself.
                    var existing = links.map(function(l, i) { return i; }).filter(function(i) {
                        var l = links[i];
                        return (l.aKey === key && l.aCol === col) || (l.bKey === key && l.bCol === col);
                    });
                    if (existing.length) { openRelationshipModal(existing); return; }

                    pending = { key: key, col: col };
                    colEl.classList.add('mv-col-sel');
                    // Highlight the most likely counterpart to save hunting for it.
                    var s = suggestFor(tables.find(function(t) { return t.key === key; }), col);
                    if (s) {
                        var hint = canvas.querySelector('[data-mv-table="' + CSS.escape(s.table.key) + '"][data-mv-col="' + CSS.escape(s.col) + '"]');
                        if (hint) hint.classList.add('mv-col-hint');
                    }
                    setHint('Now click a column in another table to link ' + col + '.');
                } else {
                    tryLink(pending.key, pending.col, key, col);
                    clearPending();
                }
            });
        });

        // --- drag from the connector dot ----------------------------------
        canvas.querySelectorAll('[data-mv-handle]').forEach(function(dot) {
            dot.addEventListener('mousedown', function(e) {
                e.preventDefault(); e.stopPropagation();
                var from = dot.closest('.mv-col');
                var aKey = from.getAttribute('data-mv-table');
                var aCol = from.getAttribute('data-mv-col');
                from.classList.add('mv-col-sel');

                var ghost = document.createElementNS('http://www.w3.org/2000/svg', 'path');
                ghost.setAttribute('class', 'mv-ghost');
                ghost.setAttribute('fill', 'none');
                ghost.setAttribute('stroke', '#0f766e');
                ghost.setAttribute('stroke-width', '2');
                ghost.setAttribute('stroke-dasharray', '5 4');
                svg.appendChild(ghost);

                var start = colCentre(aKey, aCol);
                function move(ev) {
                    var r = canvas.getBoundingClientRect();
                    var mx = ev.clientX - r.left + canvas.scrollLeft;
                    var my = ev.clientY - r.top + canvas.scrollTop;
                    var sx = mx > start.xr ? start.xr : start.x;
                    var dx = Math.max(40, Math.abs(mx - sx) / 2);
                    ghost.setAttribute('d', 'M' + sx + ',' + start.y + ' C' + (mx > sx ? sx + dx : sx - dx) + ',' + start.y +
                        ' ' + (mx > sx ? mx - dx : mx + dx) + ',' + my + ' ' + mx + ',' + my);
                }
                function up(ev) {
                    document.removeEventListener('mousemove', move);
                    document.removeEventListener('mouseup', up);
                    ghost.remove();
                    from.classList.remove('mv-col-sel');
                    var target = document.elementFromPoint(ev.clientX, ev.clientY);
                    var col = target && target.closest ? target.closest('.mv-col') : null;
                    if (col) tryLink(aKey, aCol, col.getAttribute('data-mv-table'), col.getAttribute('data-mv-col'));
                }
                document.addEventListener('mousemove', move);
                document.addEventListener('mouseup', up);
            });
        });

        // --- card dragging -------------------------------------------------
        // Freely repositionable, like a Power BI model-view table: drag from
        // the header, drop anywhere on the canvas. The position is saved so
        // it's still there the next time this table is added to the canvas.
        canvas.querySelectorAll('.mv-card-head').forEach(function(head) {
            head.addEventListener('mousedown', function(e) {
                if (e.target.closest('[data-mv-remove], [data-mv-table-hide], [data-mv-menu], .mv-card-menu-dd')) return;
                e.preventDefault();
                var card = head.closest('.mv-card');
                var t = tables.find(function(x) { return x.key === card.getAttribute('data-mv-card'); });
                var sx = e.clientX, sy = e.clientY, ox = t.x, oy = t.y;
                var moved = false;
                card.classList.add('mv-card-drag');
                function move(ev) {
                    moved = true;
                    t.x = Math.max(0, ox + ev.clientX - sx);
                    t.y = Math.max(0, oy + ev.clientY - sy);
                    card.style.left = t.x + 'px';
                    card.style.top = t.y + 'px';
                    drawLinks();
                }
                function up() {
                    document.removeEventListener('mousemove', move);
                    document.removeEventListener('mouseup', up);
                    card.classList.remove('mv-card-drag');
                    if (moved) saveLayout();
                }
                document.addEventListener('mousemove', move);
                document.addEventListener('mouseup', up);
            });
        });

        // --- card resizing ---------------------------------------------------
        // Drag the bottom-right handle to widen/narrow a table, the same way
        // Power BI lets you resize a table box in Model view. Height simply
        // follows the row count / expand state, same as before.
        canvas.querySelectorAll('[data-mv-resize]').forEach(function(handle) {
            handle.addEventListener('mousedown', function(e) {
                e.preventDefault(); e.stopPropagation();
                var card = handle.closest('.mv-card');
                var t = tables.find(function(x) { return x.key === card.getAttribute('data-mv-card'); });
                var sx = e.clientX, ow = t.w || CARD_W;
                function move(ev) {
                    t.w = Math.min(CARD_W_MAX, Math.max(CARD_W_MIN, ow + (ev.clientX - sx)));
                    card.style.width = t.w + 'px';
                    drawLinks();
                }
                function up() {
                    document.removeEventListener('mousemove', move);
                    document.removeEventListener('mouseup', up);
                    saveLayout();
                }
                document.addEventListener('mousemove', move);
                document.addEventListener('mouseup', up);
            });
        });

        canvas.querySelectorAll('[data-mv-remove]').forEach(function(b) {
            b.onclick = function() {
                var key = b.getAttribute('data-mv-remove');
                tables = tables.filter(function(t) { return t.key !== key; });
                links = links.filter(function(l) { return l.aKey !== key && l.bKey !== key; });
                delete layoutStore[key];
                persistLayoutStore();
                render();
            };
        });

        // --- per-column hide toggle (cosmetic, mirrors "Hide from report") -
        canvas.querySelectorAll('[data-mv-hide]').forEach(function(b) {
            b.addEventListener('click', function(e) {
                e.stopPropagation();
                var colEl = b.closest('.mv-col');
                var t = tables.find(function(x) { return x.key === colEl.getAttribute('data-mv-table'); });
                var h = b.getAttribute('data-mv-hide');
                t.hiddenCols = t.hiddenCols || {};
                t.hiddenCols[h] = !t.hiddenCols[h];
                render();
                saveLayout();
            });
        });

        // --- whole-table eye toggle (cosmetic) -----------------------------
        canvas.querySelectorAll('[data-mv-table-hide]').forEach(function(b) {
            b.addEventListener('click', function(e) {
                e.stopPropagation();
                var t = tables.find(function(x) { return x.key === b.getAttribute('data-mv-table-hide'); });
                t.hidden = !t.hidden;
                var card = t.el;
                if (card) card.style.opacity = t.hidden ? '.5' : '';
                saveLayout();
            });
        });

        // --- overflow ("...") menu ------------------------------------------
        canvas.querySelectorAll('[data-mv-menu]').forEach(function(b) {
            b.addEventListener('click', function(e) {
                e.stopPropagation();
                var dd = canvas.querySelector('[data-mv-menu-dd="' + CSS.escape(b.getAttribute('data-mv-menu')) + '"]');
                var wasOpen = dd.classList.contains('mv-open');
                canvas.querySelectorAll('.mv-card-menu-dd').forEach(function(x) { x.classList.remove('mv-open'); });
                if (!wasOpen) dd.classList.add('mv-open');
            });
        });
        document.addEventListener('click', function() {
            canvas.querySelectorAll('.mv-card-menu-dd').forEach(function(x) { x.classList.remove('mv-open'); });
        });

        // --- expand / collapse a card past its first rows -------------------
        canvas.querySelectorAll('[data-mv-expand]').forEach(function(b) {
            b.addEventListener('click', function(e) {
                e.stopPropagation();
                var t = tables.find(function(x) { return x.key === b.getAttribute('data-mv-expand'); });
                t.expanded = !t.expanded;
                render();
                saveLayout();
            });
        });

        // --- hover a card: highlight it and everything it's linked to, the
        // way Power BI boxes related tables when one is selected ------------
        canvas.querySelectorAll('.mv-card').forEach(function(card) {
            card.addEventListener('mouseenter', function() {
                var key = card.getAttribute('data-mv-card');
                var related = {};
                related[key] = true;
                links.forEach(function(l) {
                    if (l.aKey === key) related[l.bKey] = true;
                    if (l.bKey === key) related[l.aKey] = true;
                });
                canvas.querySelectorAll('.mv-card').forEach(function(c) {
                    c.classList.toggle('mv-card-related', !!related[c.getAttribute('data-mv-card')]);
                });
            });
            card.addEventListener('mouseleave', function() {
                canvas.querySelectorAll('.mv-card').forEach(function(c) { c.classList.remove('mv-card-related'); });
            });
        });
    }

    // ---------------------------------------------------------------- load
    async function addTable(key, label) {
        var existing = tables.find(function(t) { return t.key === key; });
        if (existing) {
            if (existing.visible === false) {
                existing.visible = true;
                render();
                setHint((label || key) + ' shown again.');
            } else {
                setHint('That table is already on the canvas.');
            }
            return;
        }
        setHint('Loading ' + label + '…');
        await sharedLoad();
        adoptSharedStores();
        try {
            var res = await fetch('?handler=Dataset&key=' + encodeURIComponent(key), {
                headers: { Accept: 'application/json' }, cache: 'no-store'
            });
            if (!res.ok) throw new Error('HTTP ' + res.status);
            var data = await res.json();
            // Default placement cascades into a 3-column grid so new tables
            // never land exactly on top of each other - but if this table has
            // been positioned before, its saved spot (and size / expand /
            // hidden-column state) wins, exactly like reopening a .pbix.
            var col = tables.length % 3, row = Math.floor(tables.length / 3);
            var t = {
                key: key, label: label || key,
                headers: data.headers || [], rows: data.rows || [],
                x: 30 + col * (CARD_W + 70), y: 30 + row * 300,
                w: CARD_W,
                visible: true
            };
            applySavedLayout(t);
            tables.push(t);
            render();
            setHint(label + ' added.');
        } catch (err) {
            setHint('Could not load ' + label + ': ' + err.message);
        }
    }

    function init() {
        canvas = document.getElementById('dfModel');
        if (!canvas) return;
        canvas.classList.add('mv-canvas');

        var picker = document.getElementById('mvPicker');
        var addBtn = document.getElementById('mvAdd');
        if (addBtn && picker) {
            addBtn.onclick = function() {
                if (!picker.value) return;
                addTable(picker.value, picker.options[picker.selectedIndex].text);
            };
        }
        var clearBtn = document.getElementById('mvClear');
        if (clearBtn) clearBtn.onclick = function() {
            // Empty the canvas view only - the loaded table data and every
            // relationship (auto-detected or hand-made) stay in memory, so
            // picking tables again via Filter/Add table brings them straight
            // back with their relationships intact, no re-detection needed.
            tables.forEach(function(t) { t.visible = false; });
            clearPending();
            render();
            setHint('Canvas cleared. Nothing was deleted - pick tables to show them again.');
        };

        var autoBtn = document.getElementById('mvAuto');
        function autoDetect(silent) {
            // Link every pair of identically-named columns across tables -
            // but a column name shared by many tables (Id, FY, remarks...)
            // is usually just a naming convention, not a deliberate join,
            // so it needs a much higher match rate before it counts. With
            // dozens of tables loaded this is what keeps the list to real
            // relationships instead of hundreds of coincidental matches.
            var FANOUT_LIMIT = 4;      // tables sharing a name beyond this are "generic"
            var MIN_QUALITY = 45;      // normal minimum match %
            var MIN_QUALITY_GENERIC = 75; // minimum match % once a name is generic

            var namesToTables = {};
            tables.forEach(function(t) {
                t.headers.forEach(function(h) {
                    var key = h.toLowerCase();
                    (namesToTables[key] = namesToTables[key] || {})[t.key] = true;
                });
            });

            // Row counters and period columns exist in almost every table, so
            // equal values say nothing (AutoLinkService skips the same names).
            var NEVER_KEYS = ['id', 'no', 'fy', 'fiscal_year', 'month', 'year', 'status', 'date'];

            var made = 0;
            tables.forEach(function(a) {
                a.headers.forEach(function(h) {
                    if (NEVER_KEYS.indexOf(h.toLowerCase()) !== -1) return;
                    var fanout = Object.keys(namesToTables[h.toLowerCase()] || {}).length;
                    var minQ = fanout > FANOUT_LIMIT ? MIN_QUALITY_GENERIC : MIN_QUALITY;
                    tables.forEach(function(b) {
                        if (b.key <= a.key) return;
                        if (b.headers.indexOf(h) === -1) return;
                        var dup = links.some(function(l) {
                            return (l.aKey === a.key && l.aCol === h && l.bKey === b.key && l.bCol === h);
                        });
                        if (dup) return;
                        var info = analyse(a, h, b, h);
                        if (info.quality < minQ) return;
                        links.push({
                            aKey: a.key, aCol: h, aLabel: a.label,
                            bKey: b.key, bCol: h, bLabel: b.label,
                            cardinality: info.cardinality, quality: info.quality, matched: info.matched
                        });
                        made++;
                    });
                });
            });
            drawLinks(); renderLinkList();
            if (!silent) setHint(made ? 'Detected ' + made + ' relationship(s) from matching column names.' : 'No confident column-name matches found.');
            return made;
        }
        if (autoBtn) autoBtn.onclick = function() { autoDetect(false); };

        function allDatasets() {
            return (window.MIS_DATAFLOW && window.MIS_DATAFLOW.datasets) || [];
        }

        /** Shows exactly the given list of datasets ({key,label}) and hides
         * everything else - it does NOT delete anything. Tables already
         * loaded are just flipped visible again (no re-fetch); tables not
         * in the list are hidden, not removed, so their relationships stay
         * intact for next time. Used for the initial "everything" load and
         * for the filter panel's Apply. */
        async function showOnly(list) {
            var want = {};
            list.forEach(function(d) { want[d.key] = true; });
            for (var i = 0; i < list.length; i++) {
                await addTable(list[i].key, list[i].label);
            }
            tables.forEach(function(t) { if (!want[t.key]) t.visible = false; });
            if (!list.length) { render(); setHint('Canvas cleared. Nothing was deleted - pick tables to show them again.'); return; }
            var made = 0;
            await sharedLoad();
            adoptSharedStores();
            if (!linksReady && savedLinks) {
                restoreSavedLinks();
            } else {
                made = autoDetect(true);
            }
            linksReady = true;
            render();
            setHint(list.length + ' table' + (list.length === 1 ? '' : 's') + ' shown' +
                (made ? ', ' + made + ' new relationship(s) detected.' : '.'));
        }

        // --- Filter panel: choose exactly which datasets should be on the
        // canvas, then rebuild it (clear + reload + auto-connect) in one go.
        var filterBtn = document.getElementById('mvFilterBtn');
        var filterPanel = document.getElementById('mvFilterPanel');
        var filterSearch = document.getElementById('mvFilterSearch');
        var filterAllBtn = document.getElementById('mvFilterAll');
        var filterNoneBtn = document.getElementById('mvFilterNone');
        var filterList = document.getElementById('mvFilterList');
        var filterApply = document.getElementById('mvFilterApply');
        var filterCountEl = document.getElementById('mvFilterCount');
        var filterSelCountEl = document.getElementById('mvFilterSelCount');

        function filterChecks() {
            return filterList ? Array.prototype.slice.call(filterList.querySelectorAll('.mv-filter-check')) : [];
        }
        function updateFilterCounts() {
            var checks = filterChecks();
            var n = checks.filter(function(c) { return c.checked; }).length;
            if (filterCountEl) filterCountEl.textContent = n === checks.length ? '' : '(' + n + ')';
            if (filterSelCountEl) filterSelCountEl.textContent = n + ' of ' + checks.length + ' selected';
        }
        if (filterList) {
            filterList.addEventListener('change', function(e) {
                if (e.target.classList.contains('mv-filter-check')) updateFilterCounts();
            });
            updateFilterCounts();
        }
        if (filterBtn && filterPanel) {
            filterBtn.addEventListener('click', function(e) {
                e.stopPropagation();
                var open = filterPanel.classList.toggle('mv-open');
                filterBtn.setAttribute('aria-expanded', open ? 'true' : 'false');
                if (open && filterSearch) filterSearch.focus();
            });
            filterPanel.addEventListener('click', function(e) { e.stopPropagation(); });
            document.addEventListener('click', function() {
                filterPanel.classList.remove('mv-open');
                filterBtn.setAttribute('aria-expanded', 'false');
            });
        }
        if (filterSearch) {
            filterSearch.addEventListener('input', function() {
                var q = filterSearch.value.trim().toLowerCase();
                filterList.querySelectorAll('.mv-filter-item').forEach(function(item) {
                    var label = item.getAttribute('data-mv-filter-label') || '';
                    item.classList.toggle('mv-filter-hide', q !== '' && label.indexOf(q) === -1);
                });
            });
        }
        if (filterAllBtn) {
            filterAllBtn.addEventListener('click', function() {
                filterChecks().forEach(function(c) {
                    if (!c.closest('.mv-filter-item').classList.contains('mv-filter-hide')) c.checked = true;
                });
                updateFilterCounts();
            });
        }
        if (filterNoneBtn) {
            filterNoneBtn.addEventListener('click', function() {
                filterChecks().forEach(function(c) {
                    if (!c.closest('.mv-filter-item').classList.contains('mv-filter-hide')) c.checked = false;
                });
                updateFilterCounts();
            });
        }
        if (filterApply) {
            filterApply.addEventListener('click', function() {
                var chosen = filterChecks().filter(function(c) { return c.checked; })
                    .map(function(c) { return { key: c.value, label: c.getAttribute('data-mv-filter-name') || c.value }; });
                filterPanel.classList.remove('mv-open');
                filterBtn.setAttribute('aria-expanded', 'false');
                showOnly(chosen);
            });
        }

        canvas.addEventListener('click', function(e) {
            if (pending && !e.target.closest('.mv-col')) clearPending();
        });

        render();
        showOnly(allDatasets());
    }

    // Read-only view of the model for other scripts (Report View uses the
    // relationships to pull in fields from related tables).
    window.MIS_MODEL = {
        getLinks: function() {
            return links.map(function(l) {
                return {
                    aKey: l.aKey, aCol: l.aCol, aLabel: l.aLabel,
                    bKey: l.bKey, bCol: l.bCol, bLabel: l.bLabel,
                    cardinality: l.cardinality
                };
            });
        }
    };

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
    else init();
})();
