// Universal report editor.
//
// Rides on the existing "Edit" toggle (body.layout-edit-mode) so the
// page stays read-only until editing is switched on deliberately.
//
// In edit mode every element on the page is selectable. Clicking one opens a
// property panel whose controls depend on what was clicked:
//
//   text     - edit the words inline, size, weight, colour, alignment
//   chart    - title, type, axis titles, legend, grid, stacking, padding
//   table    - edit any cell or header inline, hide columns, alignment,
//              row striping, compact mode
//   TILE     - caption, value, status colour override
//   any      - background, text colour, padding, corner radius, hide
//
// Edits are stored server-side (ReportEdits table, /api/report-edits), so a
// change made by one administrator is seen by every user. Reading is open to
// any signed-in user; saving and resetting require the Admin role.

(function() {
    'use strict';

    // Edits live on the server so every user sees the same report. The
    // in-memory cache is filled once on load; writes go straight to the API
    // and update the cache, so the UI stays responsive without a round trip
    // for every keystroke.
    var cache = {};
    var API = '/api/report-edits';

    function pagePath() { return window.location.pathname; }

    // ------------------------------------------------ login-session state
    var SID = document.body.getAttribute('data-login-id') || 'anon';
    var CAN_SAVE = document.body.getAttribute('data-can-save') === '1';   // Admin only
    var HIST_KEY = 'MIS-ed-hist:' + SID;
    var LOCAL_PREFIX = 'MIS-ed-local:' + SID + ':';

    function clearEditorState() {
        try {
            for (var i = localStorage.length - 1; i >= 0; i--) {
                var k = localStorage.key(i);
                if (k && k.indexOf('MIS-ed-') === 0) localStorage.removeItem(k);
            }
        } catch (e) { }
    }

    function purgeStaleState() {
        try {
            for (var i = localStorage.length - 1; i >= 0; i--) {
                var k = localStorage.key(i);
                if (k && k.indexOf('MIS-ed-') === 0 && k.indexOf(':' + SID) === -1) localStorage.removeItem(k);
            }
        } catch (e) { }
    }

    // Non-admins keep edits as a personal draft for this login session.
    function localMap(page) {
        try { return JSON.parse(localStorage.getItem(LOCAL_PREFIX + page) || '{}') || {}; }
        catch (e) { return {}; }
    }
    function localPut(page, id, payload) {
        var m = localMap(page);
        if (payload == null) delete m[id]; else m[id] = payload;
        try { localStorage.setItem(LOCAL_PREFIX + page, JSON.stringify(m)); } catch (e) { }
    }
    function mergeLocal() {
        if (CAN_SAVE) return;
        var m = localMap(pagePath());
        Object.keys(m).forEach(function(k) { cache[k] = m[k]; });
    }

    function loadFromServer() {
        return fetch(API + '?page=' + encodeURIComponent(pagePath()), {
            headers: { Accept: 'application/json' }, cache: 'no-store'
        })
            .then(function(r) { return r.ok ? r.json() : {}; })
            .then(function(d) { cache = d || {}; mergeLocal(); return cache; })
            .catch(function() { cache = {}; mergeLocal(); return cache; });
    }

    function load() { return cache; }

    // True while an undo or redo is writing its records back. The step says
    // "Undo" once; a "Saved for everyone" bubble per record written would
    // talk over it.
    // True while an undo or redo is writing its records back. Read when the
    // call is made, not when the response lands, so it is passed down as
    // `quiet` rather than checked inside the callback.
    var replaying = false;

    function persistFor(page, elementId, payload, quiet) {
        if (!CAN_SAVE) {
            localPut(page, elementId, payload);
            if (!quiet) note('Kept for this session (only an administrator can save for everyone)');
            return Promise.resolve();
        }
        return fetch(API, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ page: page, elementId: elementId, payload: payload })
        }).then(function(r) {
            if (r.status === 403) note('Only an administrator can save report edits.');
            else if (!r.ok) note('Could not save that change.');
            else if (!replaying) note('Saved for everyone');
        }).catch(function() { note('Could not reach the server to save.'); });
    }

    function persist(elementId, payload, quiet) { return persistFor(pagePath(), elementId, payload, quiet); }

    function resetOnServer(elementId) {
        if (!CAN_SAVE) {
            if (elementId) localPut(pagePath(), elementId, null);
            else { try { localStorage.removeItem(LOCAL_PREFIX + pagePath()); } catch (e) { } }
            return Promise.resolve();
        }
        var url = API + '/reset?page=' + encodeURIComponent(pagePath()) +
            (elementId ? '&elementId=' + encodeURIComponent(elementId) : '');
        return fetch(url, { method: 'POST' });
    }

    // Small transient confirmation - silent saving leaves the user guessing
    // whether anything happened. Visibility is driven by opacity/translate
    // classes (toggled below) rather than a single "on" class name, since
    // Tailwind has no bespoke .ed-note-on rule to hook into.
    var noteTimer = null;
    var NOTE_HIDDEN = ['opacity-0', 'translate-y-2', 'pointer-events-none'];
    var NOTE_SHOWN = ['opacity-100', 'translate-y-0'];
    function note(msg) {
        var n = document.getElementById('edNote');
        if (!n) {
            n = document.createElement('div');
            n.id = 'edNote';
            n.className = 'fixed bottom-5 left-1/2 z-[10000] -translate-x-1/2 rounded-full ' +
                'bg-slate-900 px-4 py-2 text-xs font-medium text-white shadow-lg transition-all duration-200 ' +
                NOTE_HIDDEN.join(' ');
            document.body.appendChild(n);
        }
        n.textContent = msg;
        n.classList.remove.apply(n.classList, NOTE_HIDDEN);
        n.classList.add.apply(n.classList, NOTE_SHOWN);
        clearTimeout(noteTimer);
        noteTimer = setTimeout(function() {
            n.classList.remove.apply(n.classList, NOTE_SHOWN);
            n.classList.add.apply(n.classList, NOTE_HIDDEN);
        }, 1800);
    }

    function isEdit() { return document.body.classList.contains('layout-edit-mode'); }

    // Stable-ish identity for an element: an explicit id wins, otherwise a
    // path of tag+index from the body, which survives re-renders of the same
    // server markup.
    // Path of tag:index steps from `root` down to `el`.
    function pathFrom(root, el) {
        var parts = [], n = el;
        while (n && n !== root) {
            var p = n.parentElement;
            if (!p) break;
            parts.unshift(n.tagName + ':' + Array.prototype.indexOf.call(p.children, n));
            n = p;
        }
        return parts.join('>');
    }

    // Identity for an element. Anchored to the nearest dashboard widget where
    // possible (widget ids are stable), so an edit survives changes elsewhere
    // on the page; falls back to a path from <body>.
    function idOf(el) {
        if (el.dataset.edId) return el.dataset.edId;
        var id;
        if (el.id) {
            id = '#' + el.id;
        } else {
            var w = el.closest('[data-widget-id]');
            id = w ? 'w:' + w.getAttribute('data-widget-id') + '|' + pathFrom(w, el)
                : pathFrom(document.body, el);
        }
        el.dataset.edId = id;
        return id;
    }

    // Follow a saved path back to its element. Every step checks the tag, so
    // if the page structure changed the edit is skipped rather than landing on
    // the wrong element.
    function walk(root, path) {
        if (!path) return root;
        var n = root, parts = path.split('>');
        for (var i = 0; i < parts.length; i++) {
            var k = parts[i].lastIndexOf(':');
            var tag = parts[i].slice(0, k), idx = +parts[i].slice(k + 1);
            n = n && n.children[idx];
            if (!n || n.tagName !== tag) return null;
        }
        return n;
    }

    // ----------------------------------------------------------- history
    // Every change records the element's previous and next state, so undo
    // restores exactly what was there rather than guessing. Hiding an
    // element is just another state change, which is why "bring back the
    // thing I deleted" needs no special case.
    //
    // A step is either a single {id, before, after} or a batch
    // {items:[{id, before, after}, ...]}. The batch form exists because one
    // gesture in element-controls.js (drop a card, nudge a size) can write
    // several records at once - a geometry, an order list for the container
    // it left and one for the container it landed in. Without batching,
    // undoing one drag would take four presses.
    var past = [];
    var future = [];
    var group = null;           // open batch, or null
    var MAX_HISTORY = 500;      // effectively "the whole login session"

    function loadHistory() {
        try {
            var h = JSON.parse(localStorage.getItem(HIST_KEY) || 'null');
            if (h) { past = h.past || []; future = h.future || []; }
        } catch (e) { past = []; future = []; }
    }

    function saveHistory() {
        for (; ;) {
            try {
                localStorage.setItem(HIST_KEY, JSON.stringify({ past: past, future: future }));
                return;
            } catch (e) {
                if (past.length <= 1) return;   // storage full: drop the oldest step
                past.shift();
            }
        }
    }

    function pushStep(step) {
        past.push(step);
        if (past.length > MAX_HISTORY) past.shift();
        future.length = 0;
        saveHistory();
        updateButtons();
    }

    function record(id, before, after) {
        if (JSON.stringify(before) === JSON.stringify(after)) return;
        var entry = { id: id, before: clone(before), after: clone(after) };

        if (group) {
            // Same element touched twice inside one gesture: keep the state it
            // started from, take the state it ended at. Otherwise undo would
            // only wind back the last of the two writes.
            for (var i = 0; i < group.length; i++) {
                if (group[i].id === id) { group[i].after = entry.after; return; }
            }
            group.push(entry);
            return;
        }

        pushStep({ page: pagePath(), id: id, before: entry.before, after: entry.after });
    }

    function clone(v) {
        return v == null ? null : JSON.parse(JSON.stringify(v));
    }

    // One gesture = one undo step. beginGroup/endGroup are called by
    // element-controls.js around a drag, a resize, a nudge or a tidy.
    function beginGroup() {
        if (!group) group = [];
    }

    function endGroup() {
        var g = group;
        group = null;
        if (!g || !g.length) return;
        if (g.length === 1) {
            pushStep({ page: pagePath(), id: g[0].id, before: g[0].before, after: g[0].after });
            return;
        }
        pushStep({ page: pagePath(), items: g });
    }

    function snapshot(id) {
        var v = cache[id];
        return v ? JSON.parse(JSON.stringify(v)) : null;
    }

    // Resolves an id on a freshly loaded page. The data-ed-id attribute only
    // exists once idOf has run in this session, so relying on it alone meant
    // most saved edits could not be found - and never reapplied - after reload.
    function elementFor(id) {
        var hit = elementForRaw(id);
        // Saved edits must only ever land on page content. An old edit whose
        // body-path now resolves inside the sidebar or top bar is ignored.
        if (hit && hit.closest && hit.closest('#appSidebar, .topbar')) return null;
        return hit;
    }

    function elementForRaw(id) {
        var el = document.querySelector('[data-ed-id="' + CSS.escape(id) + '"]');
        if (el) return el;
        if (id.charAt(0) === '#') return document.getElementById(id.slice(1));
        if (id.indexOf('w:') === 0) {
            var bar = id.indexOf('|');
            var w = document.querySelector('[data-widget-id="' + CSS.escape(id.slice(2, bar)) + '"]');
            return w ? walk(w, id.slice(bar + 1)) : null;
        }
        // Legacy position-only key (saved before the element had a real id).
        // If it now lands on, or inside, an element that has its own id, the
        // key is stale - that element is saved under '#id' instead - so skip
        // it rather than paint an old edit onto the wrong element.
        var found = walk(document.body, id);
        if (found && (found.id || found.closest(
            '[id^="TILE-"], [id^="kpi-stat-"], [id^="metric-TILE-"], #dashHeaderActions, #itperfHeaderActions'))) {
            return null;
        }
        return found;
    }

    // What an element looked like before the first edit, so undoing that edit
    // has something real to return to.
    var origText = {};              // id -> original text
    var origCells = {};             // id -> { "row,col": original cell text }
    var origChart = new WeakMap();  // canvas -> { type, data, options }

    // Every way a card renders its headline figure: the Main dashboard's own
    // tiles, the shared KPI partial, and a card built in the visual builder.
    var VALUE_PARTS = '.pb-TILE-val, .kd-stat-value, [data-card-value]';

    function lockValue(el) {
        el.querySelectorAll(VALUE_PARTS).forEach(function(part) {
            part.setAttribute('contenteditable', 'false');
            part.classList.add('ed-locked');
            part.title = 'Calculated - set this with the formula below, not by typing';
        });
    }

    function unlockValue(el) {
        el.querySelectorAll(VALUE_PARTS).forEach(function(part) {
            part.removeAttribute('contenteditable');
            part.classList.remove('ed-locked');
            part.removeAttribute('title');
        });
    }

    function rememberText(el) {
        var id = idOf(el);
        if (!(id in origText)) origText[id] = el.textContent;
    }

    function captureChart(ch) {
        var cv = ch.canvas;
        if (origChart.has(cv)) return;
        try {
            origChart.set(cv, {
                type: ch.config.type,
                data: JSON.parse(JSON.stringify(ch.config.data)),
                options: JSON.parse(JSON.stringify(ch.config.options || {}))
            });
        } catch (e) { /* un-cloneable options: undo keeps current look */ }
    }

    function resetChart(el) {
        var ch = chartOf(el);
        if (!ch) return;
        var o = origChart.get(ch.canvas);
        if (!o) return;
        var cv = ch.canvas;
        ch.destroy();
        var fresh = new Chart(cv, {
            type: o.type,
            data: JSON.parse(JSON.stringify(o.data)),
            options: JSON.parse(JSON.stringify(o.options))
        });
        ownOpts.add(fresh);
    }

    // Each element's designed font sizes, captured the first time it is sized
    // so a later slider move scales from the original design rather than
    // compounding on the last value.
    var baseSizes = new WeakMap();

    function baseSizeMap(el) {
        var map = baseSizes.get(el);
        if (map) return map;

        map = { self: parseFloat(getComputedStyle(el).fontSize) || 16, kids: [] };
        el.querySelectorAll('*').forEach(function(kid) {
            map.kids.push([kid, parseFloat(getComputedStyle(kid).fontSize) || 0]);
        });

        baseSizes.set(el, map);
        return map;
    }

    // A TILE holds a 30px figure, a 10.5px label and an 8.5px status flag.
    // The old .ed-inh-size rule forced every child to inherit ONE size, which
    // threw that hierarchy away and made an edited card read as a paragraph.
    // Scaling each child by the same ratio honours the slider and keeps the
    // design the card was built with.
    function applyFontSize(el, px) {
        var map = baseSizeMap(el);

        if (!px) {
            el.style.removeProperty('font-size');
            map.kids.forEach(function(pair) { pair[0].style.removeProperty('font-size'); });
            return;
        }

        var ratio = px / (map.self || 16);
        el.style.setProperty('font-size', px + 'px', 'important');

        map.kids.forEach(function(pair) {
            if (!pair[1]) return;
            pair[0].style.setProperty('font-size', (pair[1] * ratio).toFixed(2) + 'px', 'important');
        });
    }

    // Only the properties the editor itself sets - clearing all inline style
    // would also wipe the card sizes saved by drag/resize.
    var ED_STYLES = ['font-size', 'font-weight', 'font-style', 'text-decoration', 'font-family',
        'letter-spacing', 'text-transform', 'color', 'background', 'text-align',
        'padding', 'border-radius'];

    function restore(id, state) {
        var el = elementFor(id);
        if (state == null) delete cache[id]; else cache[id] = state;
        var cfg = state || {};

        if (el) {
            if (chartOf(el)) {
                // Charts: back to the original chart, then reapply this state.
                var box = el.closest('.kd-panel, section, .pb-chart, .dash-widget') || el;
                box.classList.remove('ed-hidden');
                box.style.removeProperty('background');
                box.style.removeProperty('border-radius');
                resetChart(el);
            } else {
                ED_STYLES.forEach(function(p) { el.style.removeProperty(p); });
                applyFontSize(el, 0);
                el.classList.remove('ed-hidden', 'rpt-ed-compact', 'rpt-ed-stripe',
                    'ed-inh-size', 'ed-inh-family', 'ed-inh-weight');
                el.querySelectorAll('tr').forEach(function(tr) {
                    Array.prototype.forEach.call(tr.children, function(cell) { cell.style.display = ''; });
                });
                if (id in origText && cfg.text == null) el.textContent = origText[id];
                var oc = origCells[id];
                if (oc) {
                    var tbl = el.tagName === 'TABLE' ? el : el.querySelector('table');
                    Object.keys(oc).forEach(function(k) {
                        var rc = k.split(',');
                        var tr = tbl && tbl.querySelectorAll('tr')[+rc[0]];
                        var td = tr && tr.children[+rc[1]];
                        if (td) td.textContent = (cfg.cells && cfg.cells[k] != null) ? cfg.cells[k] : oc[k];
                    });
                }
            }
            // Always reapply - even an empty state - so undoing a first edit
            // actually resets the element instead of silently doing nothing.
            applyTo(el, cfg);
        }
        // Size and arrangement belong to element-controls.js - it owns the
        // grid spans and the order lists, so it has to put them back. Without
        // this the record would be rewritten on the server but the page would
        // not move.
        if (window.ElementControls && window.ElementControls.restore) {
            window.ElementControls.restore(id, state || null);
        }
        // Undoing back to "no edit at all" has to remove the record, not save
        // an empty one - otherwise the element is clean but the page still
        // reports a saved change for it.
        if (!state || Object.keys(state).length === 0) {
            delete cache[id];
            resetOnServer(id);
        } else {
            persist(id, state, replaying);
        }
        updateButtons();
    }

    // which = 'before' for undo, 'after' for redo. A batched step is replayed
    // in the order it was recorded, so a reorder lands before the sizes that
    // the same gesture gave the cards it moved.
    function applyStep(step, which, verb) {
        var items = step.items || [{ id: step.id, before: step.before, after: step.after }];

        if (!step.page || step.page === pagePath()) {
            replaying = true;
            try {
                items.forEach(function(it) { restore(it.id, it[which]); });
            } finally {
                replaying = false;
            }
            if (window.ElementControls && window.ElementControls.settle) {
                window.ElementControls.settle();
            }
            note(verb);
            updateButtons();
            return;
        }

        Promise.all(items.map(function(it) {
            return persistFor(step.page, it.id, it[which] || {}, true);
        })).then(function() {
            note(verb + ' done on ' + step.page + ' - open that page to see it');
        });
        updateButtons();
    }

    function undo() {
        endGroup();                 // never leave a half-open gesture behind
        var step = past.pop();
        if (!step) { note('Nothing to undo'); return; }
        future.push(step);
        saveHistory();
        applyStep(step, 'before', 'Undo');
    }

    function redo() {
        endGroup();
        var step = future.pop();
        if (!step) { note('Nothing to redo'); return; }
        past.push(step);
        saveHistory();
        applyStep(step, 'after', 'Redo');
    }

    function updateButtons() {
        var u = document.getElementById('edUndo');
        var r = document.getElementById('edRedo');
        var h = document.getElementById('edHideSel');
        if (u) u.disabled = past.length === 0;
        if (r) r.disabled = future.length === 0;
        // Hide acts on the selected item, so it is only live while one is selected.
        if (h) h.disabled = !sel;
    }

    function hideSelected() {
        if (!sel) { note('Select an item first'); return; }
        var target = sel;
        patch(target, { hidden: true });
        close();
        note('Hidden - use Undo or Show all to bring it back');
    }

    // Shared look for every history-bar icon button: mirrors the existing
    // "Edit" button (rounded-xl border bg-white shadow-sm) so the bar
    // reads as part of the same toolbar rather than a bolted-on widget.
    var HIST_BTN = 'inline-flex h-9 w-9 items-center justify-center rounded-lg text-slate-600 ' +
        'hover:bg-slate-100 disabled:cursor-not-allowed disabled:opacity-30 disabled:hover:bg-transparent';

    function buildHistoryBar() {
        if (document.getElementById('edHistory')) return;
        var bar = document.createElement('div');
        bar.id = 'edHistory';
        bar.className = 'inline-flex items-center gap-0.5 rounded-xl border border-slate-200 ' +
            'bg-white p-1 shadow-sm';
        // SVG icons rather than Unicode arrows: a glyph depends on the chosen
        // font having it, and the font picker can switch to one that does not.
        var svg = function(d) {
            return '<svg viewBox="0 0 24 24" width="17" height="17" fill="none" stroke="currentColor" ' +
                'stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">' + d + '</svg>';
        };
        bar.innerHTML =
            '<button type="button" id="edUndo" class="' + HIST_BTN + '" title="Undo (Ctrl+Z)" aria-label="Undo">' +
            svg('<path d="M9 14 4 9l5-5"/><path d="M4 9h10.5a5.5 5.5 0 0 1 0 11H11"/>') + '</button>' +
            '<button type="button" id="edRedo" class="' + HIST_BTN + '" title="Redo (Ctrl+Y)" aria-label="Redo">' +
            svg('<path d="m15 14 5-5-5-5"/><path d="M20 9H9.5a5.5 5.5 0 0 0 0 11H13"/>') + '</button>' +
            '<span class="mx-1 h-5 w-px bg-slate-200" aria-hidden="true"></span>' +
            '<button type="button" id="edHideSel" class="' + HIST_BTN + '" title="Hide selected item (Delete)" aria-label="Hide selected">' +
            svg('<path d="M9.9 4.24A9.1 9.1 0 0 1 12 4c6.5 0 10 8 10 8a17.9 17.9 0 0 1-2.16 3.19"/>' +
                '<path d="M6.61 6.61A17.9 17.9 0 0 0 2 12s3.5 8 10 8a9.7 9.7 0 0 0 5.39-1.61"/>' +
                '<path d="M14.12 14.12a3 3 0 1 1-4.24-4.24"/><path d="m2 2 20 20"/>') + '</button>' +
            '<button type="button" id="edShowAll" class="' + HIST_BTN + '" title="Show all hidden items" aria-label="Show all hidden">' +
            svg('<path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12Z"/><circle cx="12" cy="12" r="3"/>') + '</button>';
        // Sits in the topbar beside the Edit/Done button: always in view while
        // editing, and never covered by page content. Falls back to the body
        // only if the topbar button is missing.
        var anchor = document.getElementById('editLayoutBtn');
        if (anchor && anchor.parentNode) {
            bar.classList.add('ml-2');
            anchor.parentNode.insertBefore(bar, anchor.nextSibling);
        }
        else document.body.appendChild(bar);

        // Previously a plain CSS rule (`.ed-hist { display: none }`, shown
        // only under `body.layout-edit-mode`) kept the bar out of the way
        // outside edit mode. Tailwind has no ancestor-class selector for
        // that, so a MutationObserver on body's class list drives the same
        // hidden/inline-flex toggle here instead.
        // Inline style rather than a "hidden" utility class: Tailwind's
        // .hidden and the bar's own .inline-flex have equal specificity, so
        // which one wins depends on stylesheet order, not class-list order -
        // an inline style always wins unambiguously.
        var syncVisibility = function() { bar.style.display = isEdit() ? '' : 'none'; };
        syncVisibility();
        new MutationObserver(syncVisibility).observe(document.body, { attributes: true, attributeFilter: ['class'] });

        bar.querySelector('#edUndo').onclick = function(e) { e.stopPropagation(); undo(); };
        bar.querySelector('#edRedo').onclick = function(e) { e.stopPropagation(); redo(); };
        bar.querySelector('#edHideSel').onclick = function(e) {
            e.stopPropagation();
            hideSelected();
        };
        bar.querySelector('#edShowAll').onclick = function(e) {
            e.stopPropagation();
            var n = 0;
            document.querySelectorAll('.ed-hidden').forEach(function(el) {
                var owner = el.dataset.edOwner ? elementFor(el.dataset.edOwner) : null;
                patch(owner || el, { hidden: false });
                el.classList.remove('ed-hidden');
                n++;
            });
            note(n ? n + ' item(s) shown again' : 'Nothing is hidden');
        };
        updateButtons();
    }

    function patch(el, props) {
        var id = idOf(el);
        // Record the untouched text before the first text change, whatever
        // route the change came through, so undo always has a target.
        if (props.text != null) rememberText(el);
        var before = snapshot(id);

        cache[id] = Object.assign(cache[id] || {}, props);
        applyTo(el, cache[id]);
        persist(id, cache[id]);

        record(id, before, snapshot(id));
    }

    // ------------------------------------------------------- apply saved
    function applyTo(el, cfg) {
        if (!cfg) return;

        // A chart's text lives on its canvas, so font settings go to Chart.js
        // (see applyChart) and box settings go to the chart's panel. Applying
        // them as CSS to the canvas had no visible effect, and padding on a
        // canvas also distorts Chart.js sizing.
        if (chartOf(el)) {
            var box = el.closest('.kd-panel, section, .pb-chart, .dash-widget') || el;
            box.classList.toggle('ed-hidden', !!cfg.hidden);
            // The hide record belongs to the chart element, but the hiding is
            // shown on its wrapper. Link them, so Show / Show-all act on the
            // record that actually holds the hidden state - otherwise the chart
            // is re-hidden on the next reload.
            if (box !== el) box.dataset.edOwner = idOf(el);
            if (cfg.bg) box.style.background = cfg.bg;
            if (cfg.radius != null) box.style.borderRadius = cfg.radius + 'px';
            applyChart(el, cfg);
            return;
        }
        if (cfg.text != null && !el.querySelector('table, canvas')) el.textContent = cfg.text;
        if (cfg.calc) applyTileCalc(el, cfg.calc);
        // A class rather than display:none - a display:none element cannot be
        // clicked, so there was no way to select it again and bring it back.
        el.classList.toggle('ed-hidden', !!cfg.hidden);
        // The typography system sets font-size, weight and family with
        // !important across ~37 rules, and a plain inline style loses to
        // that. setProperty(..., 'important') is what actually wins, so the
        // slider has a visible effect. applyFontSize also scales the element's
        // children, which is what keeps a card's figure larger than its label.
        applyFontSize(el, cfg.fontSize);
        if (cfg.weight) el.style.setProperty('font-weight', cfg.weight, 'important');
        if (cfg.bold != null) {
            el.style.setProperty('font-weight', cfg.bold ? '700' : (cfg.weight || '400'), 'important');
        }
        if (cfg.italic != null) el.style.fontStyle = cfg.italic ? 'italic' : 'normal';
        // underline and strike-through share text-decoration, so build one value
        if (cfg.underline != null || cfg.strike != null) {
            var deco = [];
            if (cfg.underline) deco.push('underline');
            if (cfg.strike) deco.push('line-through');
            el.style.textDecoration = deco.length ? deco.join(' ') : 'none';
        }
        if (cfg.font) el.style.setProperty('font-family', cfg.font, 'important');
        if (cfg.spacing != null) el.style.letterSpacing = cfg.spacing + 'px';
        if (cfg.upper != null) el.style.textTransform = cfg.upper ? 'uppercase' : 'none';
        // A TILE or panel holds its own styled children; without this the
        // container changes but the visible text inside does not.
        // One class PER property: editing only the font size must not touch
        // the children's family or weight (and vice versa), so each setting
        // forces inheritance of just its own CSS property.
        el.classList.toggle('ed-inh-family', !!cfg.font);
        el.classList.toggle('ed-inh-weight', !!(cfg.bold || cfg.weight));
        if (cfg.colour) el.style.color = cfg.colour;
        if (cfg.bg) el.style.background = cfg.bg;
        if (cfg.align) el.style.textAlign = cfg.align;
        if (cfg.pad != null) el.style.padding = cfg.pad + 'px';
        if (cfg.radius != null) el.style.borderRadius = cfg.radius + 'px';
        if (cfg.compact != null) el.classList.toggle('rpt-ed-compact', !!cfg.compact);
        if (cfg.stripe != null) el.classList.toggle('rpt-ed-stripe', !!cfg.stripe);
        if (cfg.hideCols) {
            cfg.hideCols.forEach(function(ci) {
                el.querySelectorAll('tr').forEach(function(tr) {
                    var c = tr.children[ci];
                    if (c) c.style.display = 'none';
                });
            });
        }
        if (cfg.cells) {
            Object.keys(cfg.cells).forEach(function(k) {
                var rc = k.split(',');
                var tr = el.querySelectorAll('tr')[+rc[0]];
                var td = tr && tr.children[+rc[1]];
                if (td) td.textContent = cfg.cells[k];
            });
        }
        if (cfg.chart || chartOf(el)) applyChart(el, cfg);
    }

    function applyAll() {
        var all = load();
        Object.keys(all).forEach(function(id) {
            var el = elementFor(id);
            if (!el) return;
            el.dataset.edId = id;
            if (all[id] && all[id].text != null) rememberText(el);
            applyTo(el, all[id]);
        });
    }

    // ----------------------------------------------------------- charts
    function chartOf(el) {
        if (typeof Chart === 'undefined' || !Chart.getChart) return null;
        var cv = el.tagName === 'CANVAS' ? el : el.querySelector('canvas');
        return cv ? Chart.getChart(cv) : null;
    }

    // ------------------------------------------------------ data binding
    // Lets a chart be re-pointed at any dataset in the database: pick the
    // dataset, the column for the X axis, the column for the Y axis and how
    // to aggregate it. Rows come from /ChartData/DataJson, i.e. straight from
    // SQL Server - nothing is typed in or invented.
    var dsCache = {};
    function jsonGet(url) {
        return fetch(url, { headers: { Accept: 'application/json' }, cache: 'no-store' })
            .then(function(r) { return r.ok ? r.json() : null; })
            .catch(function() { return null; });
    }
    function listDatasets() {
        return jsonGet('/ChartData/ListJson').then(function(d) { return d || []; });
    }
    function getData(key) {
        if (!dsCache[key]) {
            dsCache[key] = jsonGet('/ChartData/DataJson?key=' + encodeURIComponent(key))
                .then(function(d) { return d || { headers: [], rows: [] }; });
        }
        return dsCache[key];
    }
    function hdrs(d) { return d.headers || d.Headers || []; }
    function rowsOf(d) { return d.rows || d.Rows || []; }
    function cellOf(d, row, col) {
        return Array.isArray(row) ? row[hdrs(d).indexOf(col)] : row[col];
    }
    function toNum(v) {
        if (v == null) return NaN;
        return parseFloat(String(v).replace(/[,\s%]/g, '').replace(/^RM/i, ''));
    }
    function fyColOf(d) {
        return hdrs(d).filter(function(h) { return /^(fiscal_?year|fy)$/i.test(h); })[0] || null;
    }
    function aggregate(arr, how) {
        if (!arr.length) return 0;
        if (how === 'count') return arr.length;
        if (how === 'min') return Math.min.apply(null, arr);
        if (how === 'max') return Math.max.apply(null, arr);
        var s = arr.reduce(function(a, b) { return a + b; }, 0);
        return how === 'avg' ? Math.round(s / arr.length * 100) / 100 : Math.round(s * 100) / 100;
    }

    // ------------------------------------------------ formula builder
    // A calculation the person builds by choosing variables (dataset columns)
    // and the action between them (add, subtract, multiply, divide, percent
    // of) from dropdowns, instead of typing. Tiles use it for their number;
    // charts offer it as a selectable "Formula" value on the Y axis, worked
    // out separately for every X group. Steps run left to right.
    var F_OPS = [['+', 'Add  (+)'], ['-', 'Subtract  (\u2212)'], ['*', 'Multiply  (\u00d7)'],
    ['/', 'Divide  (\u00f7)'], ['pct', 'Percent of  (A as % of B)']];
    var F_SYM = { '+': '+', '-': '\u2212', '*': '\u00d7', '/': '\u00f7', 'pct': 'as % of' };
    var F_AGGS = [['sum', 'Sum'], ['avg', 'Average'], ['count', 'Count'], ['min', 'Minimum'], ['max', 'Maximum']];
    var F_NUM = '__number', F_ROWS = '__count';
    var F_SEL = 'rounded-md border border-slate-300 bg-white px-1.5 py-1 text-xs text-slate-700 ' +
        'focus:border-teal-500 focus:outline-none focus:ring-1 focus:ring-teal-500';

    function cloneJson(o) { return JSON.parse(JSON.stringify(o)); }

    function newFormula() {
        return {
            name: '', format: 'number', decimals: 2,
            steps: [{ agg: 'sum', v: '' }, { op: '/', agg: 'sum', v: '' }]
        };
    }

    function formulaComplete(f) {
        return !!(f && f.steps && f.steps.length >= 1 && f.steps.every(function(s) {
            return s.v && (s.v !== F_NUM || (s.n !== '' && s.n != null && !isNaN(+s.n)));
        }));
    }

    function aggLabel(a) {
        var m = F_AGGS.filter(function(x) { return x[0] === a; })[0];
        return m ? m[1] : 'Sum';
    }

    function termLabel(s) {
        if (s.v === F_NUM) return String(s.n);
        if (s.v === F_ROWS) return 'Count of rows';
        return aggLabel(s.agg) + ' of ' + s.v;
    }

    function describeFormula(f) {
        return f.steps.map(function(s, i) {
            return (i ? ' ' + F_SYM[s.op] + ' ' : '') + termLabel(s);
        }).join('');
    }

    function fmtNum(x) {
        if (typeof x !== 'number' || !isFinite(x)) return 'n/a';
        return (Math.round(x * 100) / 100).toLocaleString('en-US');
    }

    function termValue(s, rows, d) {
        if (s.v === F_NUM) return +s.n || 0;
        if (s.v === F_ROWS) return rows.length;
        var i, n, v;
        if (s.agg === 'count') {
            n = 0;
            for (i = 0; i < rows.length; i++) {
                v = cellOf(d, rows[i], s.v);
                if (v != null && String(v).trim() !== '') n++;
            }
            return n;
        }
        var sum = 0, cnt = 0, mn = Infinity, mx = -Infinity;
        for (i = 0; i < rows.length; i++) {
            n = toNum(cellOf(d, rows[i], s.v));
            if (isNaN(n)) continue;
            sum += n; cnt++;
            if (n < mn) mn = n;
            if (n > mx) mx = n;
        }
        if (!cnt) return 0;
        if (s.agg === 'min') return mn;
        if (s.agg === 'max') return mx;
        return s.agg === 'avg' ? sum / cnt : sum;
    }

    // Returns the final number and the step-by-step working shown to the reader.
    function evalFormula(f, rows, d) {
        var work = [], acc = null;
        f.steps.forEach(function(s, i) {
            var val = termValue(s, rows, d);
            if (s.v !== F_NUM) work.push(termLabel(s) + ' = ' + fmtNum(val));
            if (i === 0) { acc = val; return; }
            var prev = acc;
            if (s.op === '+') acc = prev + val;
            else if (s.op === '-') acc = prev - val;
            else if (s.op === '*') acc = prev * val;
            else if (s.op === '/') acc = val === 0 ? NaN : prev / val;
            else if (s.op === 'pct') acc = val === 0 ? NaN : prev / val * 100;
            work.push(fmtNum(prev) + ' ' + F_SYM[s.op] + ' ' + fmtNum(val) + ' = ' +
                (isFinite(acc) ? fmtNum(acc) : 'cannot divide by zero'));
        });
        return { value: acc, work: work };
    }

    function formatResult(v, f) {
        if (typeof v !== 'number' || !isFinite(v)) return 'n/a';
        var dec = f.decimals != null ? +f.decimals : 2;
        if (f.format === 'whole') dec = 0;
        var t = v.toLocaleString('en-US', { minimumFractionDigits: dec, maximumFractionDigits: dec });
        if (f.format === 'percent') return t + '%';
        if (f.format === 'money') return 'RM ' + t;
        return t;
    }

    function rowsForFy(d, fy) {
        var rows = rowsOf(d);
        var fyc = fyColOf(d);
        if (fy && fyc) {
            var want = String(fy).replace('/', '').toUpperCase();
            rows = rows.filter(function(r) {
                return String(cellOf(d, r, fyc) || '').replace('/', '').toUpperCase() === want;
            });
        }
        return rows;
    }

    // ---- tiles: the formula result replaces the number shown on the tile
    var dsLabels = null;
    function datasetLabel(key) {
        if (!dsLabels) {
            dsLabels = listDatasets().then(function(list) {
                var m = {};
                list.forEach(function(x) { m[x.key || x.Key] = x.label || x.Label || x.key || x.Key; });
                return m;
            });
        }
        return dsLabels.then(function(m) { return m[key] || key; });
    }

    function computeTile(calc) {
        return getData(calc.key).then(function(d) {
            var rows = rowsForFy(d, calc.fy);
            var r = evalFormula(calc, rows, d);
            return { value: r.value, text: formatResult(r.value, calc), work: r.work, rows: rows.length };
        });
    }

    function applyTileCalc(el, calc) {
        if (!calc || !calc.key || !formulaComplete(calc)) return;
        Promise.all([computeTile(calc), datasetLabel(calc.key)]).then(function(res) {
            var r = res[0];
            var tgt = el.querySelector('.pb-TILE-val, .kd-stat-value, [data-card-value]');
            if (!tgt) return;
            var unit = tgt.querySelector('.kd-stat-unit'); if (unit) unit.style.display = 'none';
            var empty = tgt.querySelector('.kd-stat-empty'); if (empty) empty.style.display = 'none';
            var texts = Array.prototype.filter.call(tgt.childNodes, function(n) { return n.nodeType === 3; });
            if (texts.length) {
                texts[0].nodeValue = r.text;
                texts.slice(1).forEach(function(n) { n.nodeValue = ''; });
            } else {
                tgt.insertBefore(document.createTextNode(r.text), tgt.firstChild);
            }
            el.dataset.calcSource = 'Dataset: ' + res[1] + (calc.fy ? ', fiscal year ' + calc.fy : ', all years') +
                ' (' + r.rows + ' rows used).';
            el.dataset.calcDesc = describeFormula(calc);
            el.dataset.calcWork = r.work.join('\n') + '\nResult: ' + r.text;
            // The tile is editable while selected; keep its "original text" in step
            // so changing the formula is not mistaken for the person typing.
            if (el.classList.contains('ed-typing')) origText[idOf(el)] = el.textContent;
            refreshExplain(el);
        });
    }

    // ---- the dropdown-based builder shared by tiles and charts
    function mountFormula(host, f, vars, onChange, opts) {
        opts = opts || {};
        var previewText = '';

        function selectHtml(attr, i, options, cur, cls) {
            return '<select data-f="' + attr + '" data-i="' + i + '" class="' + cls + '">' +
                options.map(function(o) {
                    return '<option value="' + esc(String(o[0])).replace(/"/g, '&quot;') + '"' +
                        (String(cur == null ? '' : cur) === String(o[0]) ? ' selected' : '') + '>' + esc(String(o[1])) + '</option>';
                }).join('') + '</select>';
        }

        function varOptions(s) {
            var list = [['', 'Choose a variable...']].concat(vars.map(function(v) { return [v, v]; }));
            list.push([F_ROWS, '(count of rows)'], [F_NUM, 'A number...']);
            if (s.v && !list.some(function(o) { return o[0] === s.v; })) list.push([s.v, s.v + ' (not in this dataset)']);
            return list;
        }

        function render() {
            var h = '<div class="mt-1 space-y-2">';
            f.steps.forEach(function(s, i) {
                var isNum = s.v === F_NUM;
                h += '<div class="rounded-md border border-slate-200 bg-slate-50 p-2">' +
                    '<div class="flex items-center gap-1">' +
                    (i === 0
                        ? '<span class="w-28 shrink-0 text-[11px] font-semibold text-slate-500">Start with</span>'
                        : selectHtml('op', i, F_OPS, s.op, F_SEL + ' w-28 shrink-0')) +
                    (isNum ? '<span class="flex-1"></span>' : selectHtml('agg', i, F_AGGS, s.agg, F_SEL + ' flex-1')) +
                    (i > 0 ? '<button type="button" data-f="del" data-i="' + i + '" title="Remove this step" ' +
                        'class="rounded-full px-1.5 text-base leading-none text-slate-400 hover:bg-slate-200 hover:text-slate-700">&times;</button>' : '') +
                    '</div><div class="mt-1 flex items-center gap-1">' +
                    selectHtml('v', i, varOptions(s), s.v, F_SEL + ' min-w-0 flex-1') +
                    (isNum ? '<input type="number" step="any" data-f="n" data-i="' + i + '" value="' +
                        (s.n == null ? '' : esc(String(s.n))) + '" placeholder="0" class="' + F_SEL + ' w-20">' : '') +
                    '</div></div>';
            });
            h += '</div><button type="button" data-f="add" class="mt-2 rounded-md border border-slate-300 px-2 py-1 ' +
                'text-xs text-slate-600 hover:bg-slate-100">+ Add step</button>';
            if (opts.name) {
                h += '<label class="mt-2 flex flex-col gap-1 text-xs font-medium text-slate-600"><span>Formula name (shown in the list and legend)</span>' +
                    '<input type="text" data-f="name" value="' + esc(f.name || '').replace(/"/g, '&quot;') + '" placeholder="e.g. Achievement %" class="' + F_SEL + '"></label>';
            }
            if (opts.format) {
                h += '<div class="mt-2 flex items-end gap-2"><label class="flex flex-1 flex-col gap-1 text-xs font-medium text-slate-600"><span>Show result as</span>' +
                    selectHtml('format', 0, [['number', 'Number'], ['percent', 'Number with % sign'], ['money', 'Money (RM)'], ['whole', 'Whole number']], f.format, F_SEL) +
                    '</label><label class="flex w-24 flex-col gap-1 text-xs font-medium text-slate-600"><span>Decimals</span>' +
                    selectHtml('decimals', 0, [[0, '0'], [1, '1'], [2, '2'], [3, '3']], f.decimals, F_SEL) + '</label></div>';
            }
            if (opts.preview) {
                h += '<div data-f-preview class="mt-2 whitespace-pre-wrap rounded-md bg-teal-50 px-2 py-1.5 text-xs leading-snug text-teal-900"></div>';
            }
            host.innerHTML = h;
            setPreview(previewText);

            host.querySelectorAll('[data-f]').forEach(function(c) {
                var key = c.getAttribute('data-f');
                var i = +c.getAttribute('data-i');
                if (key === 'add') {
                    c.onclick = function() { f.steps.push({ op: '*', agg: 'sum', v: '' }); render(); onChange(); };
                } else if (key === 'del') {
                    c.onclick = function() { f.steps.splice(i, 1); render(); onChange(); };
                } else {
                    c.addEventListener('change', function() {
                        if (key === 'op' || key === 'agg') f.steps[i][key] = c.value;
                        else if (key === 'n') f.steps[i].n = c.value;
                        else if (key === 'v') {
                            f.steps[i].v = c.value;
                            if (c.value === F_NUM && f.steps[i].n == null) f.steps[i].n = '';
                            render();
                        }
                        else if (key === 'decimals') f.decimals = +c.value;
                        else f[key] = c.value;       // name, format
                        onChange();
                    });
                }
            });
        }

        function setPreview(t) {
            previewText = t || '';
            var pv = host.querySelector('[data-f-preview]');
            if (pv) pv.textContent = previewText;
        }

        render();
        return { setPreview: setPreview };
    }

    // ---- the TILE panel: dataset + fiscal year + builder, saved as cfg.calc
    function wireTileFormula(p, el) {
        var host = p.querySelector('[data-formula-host="tile"]');
        if (!host) return;
        var saved = (load()[idOf(el)] || {}).calc;
        var state = saved ? cloneJson(saved) : newFormula();
        if (!state.key) state.key = '';
        if (state.fy == null) state.fy = '';

        var LBL = 'flex flex-col gap-1 py-1 text-xs font-medium text-slate-600';
        host.innerHTML =
            '<label class="' + LBL + '"><span>Dataset</span><select data-t="key" class="' + TEXT_CLS + '">' +
            '<option value="">Choose a dataset...</option></select></label>' +
            '<label class="' + LBL + '"><span>Fiscal year</span><select data-t="fy" class="' + TEXT_CLS + '">' +
            '<option value="">All years</option></select></label>' +
            '<div data-t="mount" class="text-xs text-slate-400">Choose a dataset first.</div>' +
            '<button type="button" data-t="clear" class="mt-2 rounded-md border border-slate-300 px-2 py-1 text-xs ' +
            'text-slate-600 hover:bg-slate-100">Use the original number</button>';

        var ksel = host.querySelector('[data-t="key"]'), fsel = host.querySelector('[data-t="fy"]');
        var mountEl = host.querySelector('[data-t="mount"]');
        var handle = null;

        function save() {
            patch(el, { calc: cloneJson(state) });
            preview();
        }

        function preview() {
            if (!handle) return;
            if (!state.key || !formulaComplete(state)) {
                handle.setPreview('Choose every variable (or number) to see the result.');
                return;
            }
            computeTile(state).then(function(r) {
                handle.setPreview('Result: ' + r.text + '\n' + r.work.join('\n'));
            });
        }

        function load2(key) {
            if (!key) { mountEl.innerHTML = 'Choose a dataset first.'; handle = null; return Promise.resolve(); }
            return getData(key).then(function(d) {
                fsel.innerHTML = '<option value="">All years</option>';
                var fyc = fyColOf(d);
                if (fyc) {
                    Array.from(new Set(rowsOf(d).map(function(r) { return cellOf(d, r, fyc); })
                        .filter(Boolean))).sort().forEach(function(v) { fsel.add(new Option(v, v)); });
                }
                fsel.disabled = !fyc;
                fsel.value = state.fy || '';
                handle = mountFormula(mountEl, state, hdrs(d), save, { format: true, preview: true });
                preview();
            });
        }

        listDatasets().then(function(list) {
            list.forEach(function(d) {
                var k = d.key || d.Key;
                ksel.add(new Option(d.label || d.Label || k, k));
            });
            if (state.key) { ksel.value = state.key; load2(state.key); }
        });

        ksel.onchange = function() {
            state.key = ksel.value;
            state.fy = '';
            state.steps.forEach(function(s) { if (s.v !== F_NUM) s.v = ''; });
            load2(state.key).then(function() { if (state.key) save(); });
        };
        fsel.onchange = function() { state.fy = fsel.value; save(); };
        host.querySelector('[data-t="clear"]').onclick = function() {
            var id = idOf(el);
            var before = snapshot(id);
            var cfg = Object.assign({}, cache[id] || {});
            delete cfg.calc;
            cache[id] = cfg;
            record(id, before, snapshot(id));
            persist(id, cfg).then(function() { location.reload(); });
        };
    }

    function bindChart(el, b) {
        // Y can be a formula the person built (see the formula builder above).
        var useF = b.y === '__formula';
        if (useF && !formulaComplete(b.formula)) return Promise.resolve();
        return getData(b.key).then(function(d) {
            var ch = chartOf(el);
            if (!ch) return;
            var rows = rowsForFy(d, b.fy);
            // Group by the X column in the order values first appear, which
            // keeps month/date sequences in their natural order.
            var groups = new Map();
            rows.forEach(function(r) {
                var k = String(cellOf(d, r, b.x) == null ? '' : cellOf(d, r, b.x)).trim() || '(blank)';
                if (!groups.has(k)) groups.set(k, []);
                if (useF) { groups.get(k).push(r); return; }
                if (b.y === '__count') { groups.get(k).push(1); return; }
                var n = toNum(cellOf(d, r, b.y));
                if (!isNaN(n)) groups.get(k).push(n);
            });
            var labels = Array.from(groups.keys()).slice(0, 60);
            var how = b.y === '__count' ? 'count' : (b.agg || 'sum');
            var values = labels.map(function(k) {
                if (!useF) return aggregate(groups.get(k), how);
                var v = evalFormula(b.formula, groups.get(k), d).value;
                return (typeof v === 'number' && isFinite(v)) ? Math.round(v * 100) / 100 : null;
            });

            var ds = ch.data.datasets[0] || {};
            ds.data = values;
            ds.label = useF ? (b.formula.name || describeFormula(b.formula))
                : b.y === '__count' ? 'Count of rows' : (how + ' of ' + b.y);
            var round = ['pie', 'doughnut', 'polarArea'].indexOf(ch.config.type) !== -1;
            var pal = ['#4f46e5', '#0891b2', '#7c3aed', '#059669', '#d97706', '#db2777', '#0f766e', '#be123c'];
            if (round) ds.backgroundColor = labels.map(function(_, i) { return pal[i % pal.length]; });
            ch.data.labels = labels;
            ch.data.datasets = [ds];
            ch.update();
            if (sel === el) open(el);   // refresh the panel's data table
        });
    }

    // Charts whose options have been detached from shared objects. The
    // Dashboard builds its three charts from one shared `base`/`axes` object,
    // so without this, editing one chart's legend or axis edits all three.
    var ownOpts = new WeakSet();

    function ensureOwnOptions(ch) {
        if (ownOpts.has(ch)) return;
        var o = ch.options;
        if (o.plugins) o.plugins = JSON.parse(JSON.stringify(o.plugins));
        if (o.scales) o.scales = JSON.parse(JSON.stringify(o.scales));
        ownOpts.add(ch);
    }

    // Chart.js 4 cannot switch type on a live chart: setting config.type and
    // calling update() does nothing useful. The chart is rebuilt on the same
    // canvas with the same data and options instead.
    function rebuild(ch, type) {
        var cv = ch.canvas;
        var data = JSON.parse(JSON.stringify(ch.config.data));
        var opts = ch.config.options;
        var round = type === 'pie' || type === 'doughnut' || type === 'polarArea';
        var palette = ['#4f46e5', '#0891b2', '#7c3aed', '#059669', '#d97706', '#db2777', '#0f766e', '#be123c'];
        data.datasets.forEach(function(d, i) {
            // Round charts colour each point; axis charts colour each series.
            if (round) {
                d.backgroundColor = (data.labels || []).map(function(_, k) { return palette[k % palette.length]; });
            } else if (Array.isArray(d.backgroundColor)) {
                d.backgroundColor = palette[i % palette.length];
                d.borderColor = palette[i % palette.length];
            }
        });
        ch.destroy();
        var fresh = new Chart(cv, { type: type, data: data, options: opts });
        ownOpts.add(fresh);
        return fresh;
    }

    function fontOf(cfg) {
        var f = {};
        if (cfg.fontSize) f.size = +cfg.fontSize;
        if (cfg.bold != null) f.weight = cfg.bold ? '700' : '400';
        if (cfg.italic != null) f.style = cfg.italic ? 'italic' : 'normal';
        if (cfg.font) f.family = cfg.font;
        return f;
    }

    function applyChart(el, all) {
        var cfg = all.chart || {};
        var ch = chartOf(el);
        if (!ch) return;
        captureChart(ch);

        if (cfg.type && cfg.type !== ch.config.type) ch = rebuild(ch, cfg.type);
        ensureOwnOptions(ch);

        var o = ch.options;
        o.plugins = o.plugins || {};

        // Appearance controls act on the chart's own drawn text - CSS cannot
        // reach text rendered onto a canvas.
        var font = fontOf(all);
        var hasFont = Object.keys(font).length > 0;
        var colour = all.colour || null;

        if (cfg.title != null) {
            o.plugins.title = {
                display: !!cfg.title, text: cfg.title,
                font: Object.assign({ size: 13, weight: '600' }, font)
            };
            if (colour) o.plugins.title.color = colour;
        }
        if (cfg.legend) {
            o.plugins.legend = o.plugins.legend || {};
            o.plugins.legend.display = cfg.legend !== 'none';
            if (cfg.legend !== 'none') o.plugins.legend.position = cfg.legend;
        }
        if (hasFont || colour) {
            o.plugins.legend = o.plugins.legend || {};
            o.plugins.legend.labels = o.plugins.legend.labels || {};
            if (hasFont) o.plugins.legend.labels.font = Object.assign({}, o.plugins.legend.labels.font, font);
            if (colour) o.plugins.legend.labels.color = colour;
        }
        if (cfg.pad != null) { o.layout = o.layout || {}; o.layout.padding = +cfg.pad; }

        ['x', 'y'].forEach(function(ax) {
            if (!o.scales || !o.scales[ax]) return;
            var sc = o.scales[ax];
            var t = ax === 'x' ? cfg.xTitle : cfg.yTitle;
            if (t != null) sc.title = { display: !!t, text: t, font: font, color: colour || undefined };
            if (cfg.grid != null) {
                sc.grid = sc.grid || {};
                sc.grid.display = cfg.grid === 'both' || cfg.grid === ax;
            }
            if (cfg.stack != null) sc.stacked = !!cfg.stack;
            if (hasFont || colour) {
                sc.ticks = sc.ticks || {};
                if (hasFont) sc.ticks.font = Object.assign({}, sc.ticks.font, font);
                if (colour) sc.ticks.color = colour;
            }
        });

        // Series (axis charts) or slices (round charts) switched on and off.
        if (cfg.hideSeries) {
            ch.data.datasets.forEach(function(_, i) {
                ch.setDatasetVisibility(i, cfg.hideSeries.indexOf(i) === -1);
            });
        }
        if (cfg.hidePoints) {
            (ch.data.labels || []).forEach(function(_, i) {
                var want = cfg.hidePoints.indexOf(i) === -1;
                if (ch.getDataVisibility(i) !== want) ch.toggleDataVisibility(i);
            });
        }

        ch.update();
        if (cfg.bind && cfg.bind.key && cfg.bind.x && cfg.bind.y) bindChart(el, cfg.bind);
    }

    // ------------------------------------------------------------ panel
    var sel = null;

    function kindOf(el) {
        if (el.querySelector('canvas') || el.tagName === 'CANVAS') return 'chart';
        if (el.tagName === 'TABLE' || el.querySelector('table')) return 'table';
        if (el.classList.contains('pb-TILE') || el.classList.contains('kd-stat')) return 'TILE';
        // Cards built in the visual builder (_DashboardWidget.cshtml) are a
        // plain div, so they used to fall through to 'block' and open the
        // generic panel - a card you made yourself could not be edited the way
        // a built-in one could. All three kinds carry data-card-status.
        if (el.hasAttribute('data-card-status')) return 'TILE';
        if (el.children.length === 0 || /^(H1|H2|H3|H4|SPAN|P|DIV|TD|TH|LABEL)$/.test(el.tagName)
            && !el.querySelector('div,table,canvas')) return 'text';
        return 'block';
    }

    // Slid in from the right as a fixed drawer. Closed state lives off-screen
    // (translate-x-full) rather than display:none, so the transition is
    // visible instead of an instant pop.
    var PANEL_BASE = 'fixed inset-y-0 right-0 z-[9999] flex w-[340px] max-w-[92vw] flex-col ' +
        'overflow-y-auto border-l border-slate-200 bg-white shadow-2xl transition-transform duration-200 ' +
        'translate-x-full';

    function panel() {
        var p = document.getElementById('edPanel');
        if (p) return p;
        p = document.createElement('div');
        p.id = 'edPanel';
        p.className = PANEL_BASE;
        document.body.appendChild(p);
        p.addEventListener('click', function(e) { e.stopPropagation(); });
        return p;
    }

    // Shared control styling, injected into whichever tag field() wraps
    // rather than repeated at every call site (there are ~30 of them below).
    var TEXT_CLS = 'w-full rounded-md border border-slate-300 px-2 py-1.5 text-sm text-slate-700 ' +
        'focus:border-teal-500 focus:outline-none focus:ring-1 focus:ring-teal-500';
    var RANGE_CLS = 'w-full accent-teal-600';
    var COLOR_CLS = 'h-8 w-full cursor-pointer rounded-md border border-slate-300 p-0.5';

    // Bold/italic/underline/strike/uppercase toggle buttons. FMT_OFF/FMT_ON
    // are swapped wholesale (not just an "on" class) both at render time and
    // by wire()'s click handler below, since Tailwind has no bare .on hook.
    var FMT_OFF = 'flex h-8 w-8 items-center justify-center rounded-md border border-slate-200 ' +
        'text-sm text-slate-600 hover:bg-slate-100';
    var FMT_ON = 'flex h-8 w-8 items-center justify-center rounded-md border border-teal-600 ' +
        'bg-teal-600 text-sm text-white hover:bg-teal-700';
    var FMT_GLYPH = { bold: '<b>B</b>', italic: '<i>I</i>', underline: '<u>U</u>', strike: '<s>S</s>', upper: 'AA' };

    function styleControl(html) {
        if (/<select/.test(html)) return html.replace('<select', '<select class="' + TEXT_CLS + '"');
        if (/type="range"/.test(html)) return html.replace('<input', '<input class="' + RANGE_CLS + '"');
        if (/type="color"/.test(html)) return html.replace('<input', '<input class="' + COLOR_CLS + '"');
        if (/<input/.test(html)) return html.replace('<input', '<input class="' + TEXT_CLS + '"');
        return html;
    }

    function field(label, html) {
        return '<label class="flex flex-col gap-1 py-2 text-xs font-medium text-slate-600">' +
            '<span>' + label + '</span>' + styleControl(html) + '</label>';
    }

    // A read-only fact shown in the panel - a value the user can look at but
    // not type into. Used for the KPI's formula/dataset explanation, which
    // is computed server-side (LiveKpiScoringService) and must not drift
    // from what actually produced the number on screen.
    function roBlock(label, value) {
        return '<div class="mt-2">' +
            '<div class="text-[11px] font-medium text-slate-500">' + label + '</div>' +
            '<div class="mt-0.5 rounded-md border border-slate-100 bg-slate-50 px-2 py-1.5 ' +
            'text-xs leading-snug text-slate-600">' + (value ? esc(value) : '\u2014') + '</div></div>';
    }

    // An editable explanation box for a headline tile. "auto" is the text the
    // page generated from live data; "saved" is the person's own wording (if
    // any). Auto text is kept on the element so an unchanged box is not stored.
    function explainBox(label, key, auto, saved, minRows) {
        auto = auto || '';
        var val = saved != null ? saved : auto;
        var rows = Math.min(14, Math.max(minRows, val.split('\n').length + 1));
        return '<div class="mt-2"><div class="text-[11px] font-medium text-slate-500">' + label + '</div>' +
            '<textarea data-ed-explain="' + key + '" data-auto="' + esc(auto).replace(/"/g, '&quot;') + '" rows="' + rows + '" ' +
            'class="mt-0.5 w-full resize-y rounded-md border border-slate-300 bg-white px-2 py-1.5 text-xs ' +
            'leading-snug text-slate-700 focus:border-teal-500 focus:outline-none focus:ring-1 focus:ring-teal-500" ' +
            'style="white-space:pre-wrap">' + esc(val) + '</textarea></div>';
    }

    function esc(s) {
        var d = document.createElement('div');
        d.textContent = s;
        return d.innerHTML;
    }

    // What actually produced the number on a KPI/summary card - the thing
    // the "TILE" panel was missing entirely (it only ever showed font
    // controls). Two cases:
    //   - a real KPI card: kpi.Basis etc. were written onto the element as
    //     data-kpi-* attributes when the page rendered (see Dashboard/*.cshtml),
    //     straight from LiveKpiScoringService - so this is the exact same
    //     explanation the server computed, not a guess made in JS.
    //   - a computed summary TILE (headline card, workbook metric): there is
    //     no single formula, but the "N records / rows where X" explanation
    //     is already printed on the card's own footer - just not shown here.
    function TILEDataSection(el) {
        var host = el.closest('[data-kpi-basis]');
        if (host) {
            var html = sub('Where this number comes from');
            var live = host.getAttribute('data-kpi-live') === 'true';
            html += roBlock('KPI #' + host.getAttribute('data-kpi-id') +
                ' \u2014 ' + (live ? 'live, computed from current data' : 'no live data yet - last known snapshot'),
                host.getAttribute('data-kpi-basis'));
            var kc = (load()[idOf(el)] || {}).calc;
            if (kc && el.dataset.calcDesc) html += roBlock('Your own formula is showing on this card', el.dataset.calcDesc + '\n' + (el.dataset.calcWork || ''));
            var focus = host.getAttribute('data-kpi-focus');
            if (focus) html += roBlock('Focus area', focus);
            var target = host.getAttribute('data-kpi-target');
            if (target) html += roBlock('Target', target);
            var weight = host.getAttribute('data-kpi-weight');
            if (weight) html += roBlock('Weight in overall score', weight);
            var priority = host.getAttribute('data-kpi-priority');
            if (priority) html += roBlock('Priority group', priority);
            return html;
        }

        // Headline tile that declares how it was built (data-tile-* written by
        // the page from the same variables that produced the number).
        var tile = el.closest('[data-tile-formula]');
        if (tile) {
            var tcfg = load()[idOf(el)] || {};
            var saved = tcfg.explain || {};
            var aSource = tile.getAttribute('data-tile-source'), aFormula = tile.getAttribute('data-tile-formula');
            var aCalc = tile.getAttribute('data-tile-calc'), aRule = tile.getAttribute('data-tile-rule');
            // A formula the person chose replaces the built-in explanation.
            if (tcfg.calc && el.dataset.calcWork) {
                aSource = el.dataset.calcSource;
                aFormula = 'Your own formula: ' + el.dataset.calcDesc;
                aCalc = el.dataset.calcWork;
                aRule = (aRule ? aRule + '\n' : '') + '(The colour and status word on the tile still follow the rule above, not your formula.)';
            }
            var h3 = sub('Where this number comes from');
            h3 += '<div class="mt-2 text-[11px] leading-snug text-slate-400">You can edit these boxes. ' +
                'Your wording is saved for everyone and will not update by itself when the numbers change.</div>';
            h3 += explainBox('Data source', 'source', aSource, saved.source, 3);
            h3 += explainBox('How it is calculated', 'formula', aFormula, saved.formula, 3);
            h3 += explainBox('Working with today\'s numbers', 'calc', aCalc, saved.calc, 4);
            h3 += explainBox('Colour rule', 'rule', aRule, saved.rule, 4);
            h3 += '<button type="button" data-ed-explain-reset="1" class="mt-2 rounded-md border border-slate-300 ' +
                'px-2 py-1 text-xs text-slate-600 hover:bg-slate-100">Restore automatic text</button>';
            return h3;
        }

        var foot = el.querySelector('.kd-stat-foot, .pb-TILE-note, [data-card-foot]');
        var html2 = sub('Where this number comes from');
        html2 += roBlock('This is a computed summary, not a single scored KPI',
            foot ? foot.textContent.trim() : 'No dataset explanation was printed on this card.');
        return html2;
    }

    // A small section header used repeatedly (chart data, series/slice
    // lists, table columns, appearance) to break the panel into scannable
    // groups.
    function sub(text) {
        return '<div class="mt-4 border-t border-slate-100 pt-3 text-[11px] font-semibold ' +
            'uppercase tracking-wide text-slate-400">' + text + '</div>';
    }

    // A checkbox row shared by series/slice toggles, table-column toggles,
    // and the stripe/compact/edit-cells switches.
    function chk(inputHtml, label) {
        return '<label class="flex items-center gap-2 py-1 text-sm text-slate-600">' +
            inputHtml.replace('<input', '<input class="h-4 w-4 rounded accent-teal-600"') +
            ' ' + label + '</label>';
    }

    function open(el) {
        if (el.dataset && el.dataset.edOwner) {
            var owner = elementFor(el.dataset.edOwner);
            if (owner) el = owner;
        }
        sel = el;
        updateButtons();
        document.querySelectorAll('.ed-sel').forEach(function(x) { x.classList.remove('ed-sel'); });
        el.classList.add('ed-sel');

        var p = panel();
        var kind = kindOf(el);

        // Only the selected element is editable, and only while in edit mode.
        document.querySelectorAll('.ed-typing').forEach(function(x) {
            x.removeAttribute('contenteditable');
            x.classList.remove('ed-typing');
            unlockValue(x);
        });
        if ((kindOf(el) === 'text' || kindOf(el) === 'TILE') && !el.querySelector('table, canvas')) {
            rememberText(el);
            el.setAttribute('contenteditable', 'true');
            el.classList.add('ed-typing');

            // The figure itself is locked, on every kind of card.
            //
            // Making the whole tile editable put a caret in the number as well
            // as the label, so the headline figure on a committee dashboard
            // could be typed over by hand - and once typed it was stored as
            // literal text that no longer moved when the data moved. A number
            // that has stopped tracking its source while still looking live is
            // worse than a wrong one: nobody has any reason to doubt it.
            //
            // The value changes through the calculation in this panel, or
            // through the import. Not with a keyboard.
            lockValue(el);
            if (!el.__edTextWired) {
                el.__edTextWired = true;
                el.addEventListener('blur', function() {
                    // A card is built from four nested parts - label, figure,
                    // status flag, footnote. Saving its textContent would be
                    // applied back as textContent, which collapses all four
                    // into one run of plain text and destroys the card. Only a
                    // plain text element is safe to store this way.
                    if (kindOf(el) === 'TILE') return;

                    var id = idOf(el);
                    var txt = el.textContent.trim();
                    var prev = (load()[id] || {}).text;
                    var base = prev != null ? prev : (origText[id] || '').trim();
                    if (txt !== base) patch(el, { text: txt });   // no history entry for a no-op
                });
            }
        }
        var cfg = load()[idOf(el)] || {};
        var ch = chartOf(el);

        var html = '<div class="sticky top-0 z-10 flex items-center justify-between border-b ' +
            'border-slate-200 bg-slate-50 px-4 py-3 text-xs font-bold uppercase tracking-wider text-slate-500">' +
            '<span>' + kind + '</span>' +
            '<button type="button" data-ed="close" aria-label="Close" ' +
            'class="rounded-full p-1 text-lg leading-none text-slate-400 hover:bg-slate-200 hover:text-slate-700">&times;</button></div>' +
            '<div class="flex-1 px-4 pb-4">';

        if (kind === 'text' || kind === 'TILE') {
            // The element itself becomes editable so the caret sits in the
            // real text - a textarea in the panel gives no indication of
            // where you are in the sentence.
            html += '<div class="mt-2 rounded-md bg-slate-50 p-2 text-xs italic text-slate-400">' +
                'Click the text on the page to place your cursor and type.</div>';
        }

        if (kind === 'TILE') {
            html += sub('Your own formula') +
                '<div class="mt-1 text-[11px] leading-snug text-slate-400">Choose a dataset, then pick the variables and the action ' +
                'between them (add, subtract, multiply, divide, percent of). The result replaces the number on this tile. ' +
                'The colour and status word still follow the original rule.</div>' +
                '<div data-formula-host="tile"></div>';
            html += '<div data-explain-host="1">' + TILEDataSection(el) + '</div>';
        }

        if (kind === 'chart' && ch) {
            var c = cfg.chart || {};
            var host = el.closest('.kd-panel, section');
            var h2 = host && host.querySelector('h2');
            html += field('Chart title', '<input type="text" data-ed="c.title" value="' + (c.title || '') +
                '" placeholder="' + ((h2 && h2.textContent.trim()) || 'none') + '">');
            html += field('Type', '<select data-ed="c.type">' +
                ['bar', 'line', 'doughnut', 'pie', 'radar', 'polarArea'].map(function(t) {
                    return '<option value="' + t + '"' + (ch.config.type === t ? ' selected' : '') + '>' + t + '</option>';
                }).join('') + '</select>');
            // Show what the axis currently plots as placeholder text. A bare
            // empty box reads as "no data", when it actually means "no custom
            // label set" - the chart is already drawing real values.
            var labs = (ch.data.labels || []);
            var xHint = labs.length ? (labs[0] + ' \u2026 ' + labs[labs.length - 1] + ' (' + labs.length + ')')
                : 'categories';
            var dsNames = (ch.data.datasets || []).map(function(d) { return d.label; })
                .filter(Boolean).join(', ');
            var yHint = dsNames || 'values';

            html += field('X axis title',
                '<input type="text" data-ed="c.xTitle" value="' + (c.xTitle || '') +
                '" placeholder="' + xHint + '">');
            html += field('Y axis title',
                '<input type="text" data-ed="c.yTitle" value="' + (c.yTitle || '') +
                '" placeholder="' + yHint + '">');

            // State plainly where the numbers come from, so an empty label box
            // is never mistaken for missing data.
            var pts = (ch.data.datasets && ch.data.datasets[0] && ch.data.datasets[0].data) || [];
            html += '<div class="mt-2 rounded-md bg-slate-50 p-2 text-xs italic text-slate-400">' +
                'Plotting <b class="not-italic font-semibold text-slate-600">' + pts.length +
                '</b> value(s) from the database' + (dsNames ? ' &middot; ' + dsNames : '') +
                '.<br>These boxes only add a label to the axis.</div>';

            // The chart's actual plotted values, straight from the chart
            // instance - i.e. exactly what came back from the database.
            var sets = ch.data.datasets || [];
            var round = ch.config.type === 'pie' || ch.config.type === 'doughnut' || ch.config.type === 'polarArea';
            var fmtv = function(v) {
                if (v == null || v === '') return '\u2014';
                var n = Number(v);
                return isNaN(n) ? String(v) : n.toLocaleString(undefined, { maximumFractionDigits: 2 });
            };
            html += sub('Data (' + labs.length + ' points \u00b7 ' + sets.length + ' series)');
            html += '<div class="mt-2 max-h-40 overflow-auto rounded-md border border-slate-200 text-xs">' +
                '<table class="w-full border-collapse"><thead><tr class="bg-slate-50">' +
                '<th class="border-b border-slate-200 px-2 py-1 text-left font-semibold text-slate-500">' +
                (round ? 'Slice' : 'Label') + '</th>' +
                sets.map(function(d) {
                    return '<th class="border-b border-slate-200 px-2 py-1 text-left font-semibold text-slate-500">' +
                        (d.label || 'Value') + '</th>';
                }).join('') +
                '</tr></thead><tbody>' +
                labs.map(function(l, i) {
                    return '<tr><td class="border-b border-slate-100 px-2 py-1 text-slate-600">' + l + '</td>' +
                        sets.map(function(d) {
                            return '<td class="border-b border-slate-100 px-2 py-1 text-slate-600">' +
                                fmtv((d.data || [])[i]) + '</td>';
                        }).join('') + '</tr>';
                }).join('') + '</tbody></table></div>';

            // Round charts toggle slices; axis charts toggle whole series.
            if (round) {
                var hp = c.hidePoints || [];
                html += sub('Slices shown') + '<div class="mt-1 max-h-40 space-y-0.5 overflow-auto pr-1">' +
                    labs.map(function(l, i) {
                        return chk('<input type="checkbox" data-ed="point" data-i="' + i + '"' +
                            (hp.indexOf(i) === -1 ? ' checked' : '') + '>', l);
                    }).join('') + '</div>';
            } else if (sets.length) {
                var hs = c.hideSeries || [];
                html += sub('Series shown') + '<div class="mt-1 max-h-40 space-y-0.5 overflow-auto pr-1">' +
                    sets.map(function(d, i) {
                        return chk('<input type="checkbox" data-ed="series" data-i="' + i + '"' +
                            (hs.indexOf(i) === -1 ? ' checked' : '') + '>', d.label || ('Series ' + (i + 1)));
                    }).join('') + '</div>';
            }
            var bd = c.bind || {};
            html += sub('Data from database');
            html += field('Dataset', '<select data-bind="key"><option value="">Original chart data</option></select>');
            html += field('X axis \u2014 category column', '<select data-bind="x" disabled><option>Pick a dataset first</option></select>');
            html += field('Y axis \u2014 value column', '<select data-bind="y" disabled><option>Pick a dataset first</option></select>');
            html += field('Aggregate', '<select data-bind="agg">' +
                [['sum', 'Sum'], ['avg', 'Average'], ['count', 'Count'], ['min', 'Minimum'], ['max', 'Maximum']]
                    .map(function(a) { return '<option value="' + a[0] + '"' + (bd.agg === a[0] ? ' selected' : '') + '>' + a[1] + '</option>'; })
                    .join('') + '</select>');
            html += field('Fiscal year', '<select data-bind="fy" disabled><option value="">All years</option></select>');
            html += sub('Your own formula (Y axis)') +
                '<div class="mt-1 text-[11px] leading-snug text-slate-400">Choose variables and actions. Once every step is filled in, ' +
                'it appears in the Y-axis list under "Formula" and is worked out for each X group. Each variable has its own ' +
                'Sum / Average / Count, so the Aggregate box above is ignored for a formula.</div>' +
                '<div data-formula-host="chart"><div class="mt-1 text-xs text-slate-400">Pick a dataset first.</div></div>';

            html += field('Legend', '<select data-ed="c.legend">' +
                ['top', 'bottom', 'left', 'right', 'none'].map(function(t) {
                    return '<option value="' + t + '"' + (c.legend === t ? ' selected' : '') + '>' + t + '</option>';
                }).join('') + '</select>');
            html += field('Grid', '<select data-ed="c.grid">' +
                ['both', 'y', 'x', 'none'].map(function(t) {
                    return '<option value="' + t + '"' + (c.grid === t ? ' selected' : '') + '>' + t + '</option>';
                }).join('') + '</select>');
            html += chk('<input type="checkbox" data-ed="c.stack"' + (c.stack ? ' checked' : '') + '>', 'Stack series');
            html += field('Chart padding', '<input type="range" min="0" max="48" step="2" data-ed="c.pad" value="' +
                (c.pad != null ? c.pad : 8) + '">');
        }

        if (kind === 'table') {
            // Every table on the page is a dataset. Listing them all lets the
            // user retarget the column list without hunting for the right
            // panel first.
            var allTables = Array.prototype.slice.call(document.querySelectorAll('table'));
            var mine = el.tagName === 'TABLE' ? el : el.querySelector('table');
            var chosen = allTables.indexOf(mine);

            html += sub('Dataset');
            html += '<select class="mt-1 ' + TEXT_CLS + '" data-ed="dataset">' + allTables.map(function(t, i) {
                var host = t.closest('.kd-panel, section, .dash-widget');
                var h = host && host.querySelector('h2, h3, .kd-panel-head h2');
                var rows = t.querySelectorAll('tbody tr').length;
                var cols = t.querySelectorAll('thead th').length;
                var name = (h ? h.textContent.trim() : '') || ('Table ' + (i + 1));
                return '<option value="' + i + '"' + (i === chosen ? ' selected' : '') + '>' +
                    name + '  (' + rows + ' rows, ' + cols + ' cols)</option>';
            }).join('') + '</select>';

            var tbl = allTables[chosen] || mine;
            var heads = tbl ? tbl.querySelectorAll('thead th') : [];
            html += sub('Columns (' + heads.length + ')') + '<div class="mt-1 max-h-56 space-y-1 overflow-auto pr-1">';
            Array.prototype.forEach.call(heads, function(th, i) {
                var hidden = (cfg.hideCols || []).indexOf(i) !== -1;
                // Real values for this column, read from the rendered rows.
                var vals = [];
                (tbl ? tbl.querySelectorAll('tbody tr') : []).forEach(function(tr) {
                    var cell = tr.children[i];
                    var v = cell ? cell.textContent.trim() : '';
                    if (v) vals.push(v);
                });
                var distinct = new Set(vals).size;
                var sample = vals.length ? vals[0] : '\u2014';
                if (sample.length > 22) sample = sample.slice(0, 21) + '\u2026';
                html += '<label class="flex flex-col gap-0.5 rounded-md border border-slate-100 px-2 py-1.5">' +
                    '<span class="flex items-center gap-2 text-sm text-slate-600">' +
                    '<input type="checkbox" class="h-4 w-4 rounded accent-teal-600" data-ed="col" data-i="' + i + '"' +
                    (hidden ? '' : ' checked') + '> <span class="font-medium text-slate-700">' +
                    (th.textContent.trim() || ('Col ' + (i + 1))) + '</span></span>' +
                    '<span class="pl-6 text-[10px] text-slate-400">' + vals.length + ' values \u00b7 ' + distinct +
                    ' distinct \u00b7 e.g. ' + sample + '</span></label>';
            });
            html += '</div>';
            html += '<div class="mt-2 flex gap-3 text-xs font-medium text-teal-600">' +
                '<button type="button" data-ed="colsAll" class="hover:underline">Show all</button>' +
                '<button type="button" data-ed="colsNone" class="hover:underline">Hide all</button></div>';
            html += chk('<input type="checkbox" data-ed="cells"' +
                (el.dataset.edCells === '1' ? ' checked' : '') + '>', 'Edit cell values');
            html += chk('<input type="checkbox" data-ed="stripe"' +
                (cfg.stripe ? ' checked' : '') + '>', 'Row striping');
            html += chk('<input type="checkbox" data-ed="compact"' +
                (cfg.compact ? ' checked' : '') + '>', 'Compact rows');
        }

        // Shared appearance controls
        html += sub('Appearance');
        html += field('Font size', '<input type="range" min="9" max="48" step="1" data-ed="fontSize" value="' +
            (cfg.fontSize || parseInt(getComputedStyle(el).fontSize, 10)) + '">');
        // Formatting toggles read faster than a weight dropdown, and match
        // what people expect from any editor.
        var fmtBtn = function(key, label, active) {
            return '<button type="button" data-ed="' + key + '" class="' + (active ? FMT_ON : FMT_OFF) +
                '" title="' + label + '">' + FMT_GLYPH[key] + '</button>';
        };
        html += '<div class="flex flex-col gap-1 py-2 text-xs font-medium text-slate-600">' +
            '<span>Format</span><div class="flex gap-1">' +
            fmtBtn('bold', 'Bold', cfg.bold) + fmtBtn('italic', 'Italic', cfg.italic) +
            fmtBtn('underline', 'Underline', cfg.underline) + fmtBtn('strike', 'Strikethrough', cfg.strike) +
            fmtBtn('upper', 'Uppercase', cfg.upper) + '</div></div>';

        html += field('Font', '<select data-ed="font">' +
            [['', 'Default'],
            ["'Inter', sans-serif", 'Inter'],
            ["'Segoe UI', sans-serif", 'Segoe UI'],
            ["'IBM Plex Sans', sans-serif", 'IBM Plex Sans'],
            ["'Roboto', sans-serif", 'Roboto'],
            ["'Source Sans 3', sans-serif", 'Source Sans 3'],
            ['Arial, sans-serif', 'Arial'],
            ['Tahoma, sans-serif', 'Tahoma'],
            ["'Times New Roman', serif", 'Times New Roman']].map(function(f) {
                return '<option value="' + f[0] + '"' + (cfg.font === f[0] ? ' selected' : '') + '>' + f[1] + '</option>';
            }).join('') + '</select>');

        html += field('Letter spacing', '<input type="range" min="-2" max="6" step="0.5" data-ed="spacing" value="' +
            (cfg.spacing != null ? cfg.spacing : 0) + '">');
        html += field('Align', '<select data-ed="align">' +
            ['', 'left', 'center', 'right'].map(function(a) {
                return '<option value="' + a + '"' + (cfg.align === a ? ' selected' : '') + '>' + (a || 'default') + '</option>';
            }).join('') + '</select>');
        html += field('Text colour', '<input type="color" data-ed="colour" value="' + (cfg.colour || '#334155') + '">');
        html += field('Background', '<input type="color" data-ed="bg" value="' + (cfg.bg || '#ffffff') + '">');
        html += field('Padding', '<input type="range" min="0" max="40" step="2" data-ed="pad" value="' +
            (cfg.pad != null ? cfg.pad : 12) + '">');
        html += field('Corner radius', '<input type="range" min="0" max="28" step="2" data-ed="radius" value="' +
            (cfg.radius != null ? cfg.radius : 12) + '">');

        html += '<div class="mt-4 flex gap-2 border-t border-slate-100 pt-3">' +
            '<button type="button" data-ed="hide" class="flex-1 rounded-md bg-amber-50 px-3 py-2 ' +
            'text-sm font-medium text-amber-700 hover:bg-amber-100">' + (cfg.hidden ? 'Show' : 'Hide') + '</button>' +
            '<button type="button" data-ed="reset" class="flex-1 rounded-md bg-red-50 px-3 py-2 ' +
            'text-sm font-medium text-red-600 hover:bg-red-100">Reset</button></div>';
        html += '</div>';   // closes the .flex-1.px-4.pb-4 wrapper opened in the header

        p.innerHTML = html;
        p.classList.remove('translate-x-full');
        wire(p, el, kind);
        if (kind === 'chart') wireBinding(p, el, (cfg.chart || {}).bind || {});
        if (kind === 'TILE') wireTileFormula(p, el);
    }

    // The editable explanation boxes of a tile (data source / formula / working / colour rule).
    function wireExplain(root, el) {
        root.querySelectorAll('[data-ed-explain]').forEach(function(ta) {
            ta.addEventListener('change', function() {
                var id = idOf(el);
                var next = Object.assign({}, (load()[id] || {}).explain || {});
                var key = ta.getAttribute('data-ed-explain');
                var auto = ta.getAttribute('data-auto') || '';
                // Same as the automatic text = not an override, so it keeps updating.
                if (ta.value.trim() === auto.trim()) delete next[key]; else next[key] = ta.value;
                patch(el, { explain: next });
            });
        });
        var exReset = root.querySelector('[data-ed-explain-reset]');
        if (exReset) exReset.onclick = function() {
            patch(el, { explain: {} });
            note('Automatic text restored');
            open(el);
        };
    }

    // Re-draw the explanation boxes after the tile's formula changed (only if that tile's panel is open).
    function refreshExplain(el) {
        var host = document.querySelector('#edPanel [data-explain-host]');
        if (!host || sel !== el) return;
        host.innerHTML = TILEDataSection(el);
        wireExplain(host, el);
    }

    function wire(p, el, kind) {
        wireExplain(p, el);

        p.querySelectorAll('[data-ed]').forEach(function(inp) {
            var key = inp.getAttribute('data-ed');

            if (key === 'close') { inp.onclick = close; return; }
            if (key === 'hide') {
                inp.onclick = function() {
                    var now = !!(load()[idOf(el)] || {}).hidden;
                    patch(el, { hidden: !now });
                    note(now ? 'Shown again' : 'Hidden - still visible faded while editing');
                    close();
                };
                return;
            }
            if (key === 'reset') {
                inp.onclick = function() {
                    var id = idOf(el);
                    var before = snapshot(id);
                    delete cache[id];
                    record(id, before, null);      // Reset can be undone too
                    resetOnServer(id).then(function() { location.reload(); });
                };
                return;
            }
            if (['bold', 'italic', 'underline', 'strike', 'upper'].indexOf(key) !== -1) {
                inp.onclick = function(e) {
                    e.stopPropagation();
                    var cur = (load()[idOf(el)] || {})[key];
                    var next = !cur;
                    inp.className = next ? FMT_ON : FMT_OFF;
                    var o = {}; o[key] = next; patch(el, o);
                };
                return;
            }
            if (key === 'series' || key === 'point') {
                inp.onchange = function() {
                    var prop = key === 'series' ? 'hideSeries' : 'hidePoints';
                    var cur = (load()[idOf(el)] || {}).chart || {};
                    var list = (cur[prop] || []).slice();
                    var i = +inp.getAttribute('data-i');
                    var at = list.indexOf(i);
                    if (inp.checked && at !== -1) list.splice(at, 1);
                    if (!inp.checked && at === -1) list.push(i);
                    var chart = Object.assign({}, cur); chart[prop] = list;
                    patch(el, { chart: chart });
                };
                return;
            }
            if (key === 'dataset') {
                // Switching dataset re-opens the panel against that table, so
                // its own saved column state is shown rather than this one's.
                inp.onchange = function() {
                    var t = document.querySelectorAll('table')[+inp.value];
                    if (!t) return;
                    open(t.closest('.kd-panel, section, .dash-widget') || t);
                };
                return;
            }
            if (key === 'colsAll' || key === 'colsNone') {
                inp.onclick = function(e) {
                    e.stopPropagation();
                    var tbl = el.tagName === 'TABLE' ? el : el.querySelector('table');
                    var n = tbl ? tbl.querySelectorAll('thead th').length : 0;
                    var hide = [];
                    if (key === 'colsNone') { for (var i = 1; i < n; i++) hide.push(i); }
                    el.querySelectorAll('tr').forEach(function(tr) {
                        Array.prototype.forEach.call(tr.children, function(cc) { cc.style.display = ''; });
                    });
                    patch(el, { hideCols: hide });
                    open(el);
                };
                return;
            }
            if (key === 'col') {
                inp.onchange = function() {
                    var cfg = load()[idOf(el)] || {};
                    var hide = (cfg.hideCols || []).slice();
                    var i = +inp.getAttribute('data-i');
                    var at = hide.indexOf(i);
                    if (inp.checked && at !== -1) hide.splice(at, 1);
                    if (!inp.checked && at === -1) hide.push(i);
                    // Re-show everything first so unticking restores the column.
                    el.querySelectorAll('tr').forEach(function(tr) {
                        Array.prototype.forEach.call(tr.children, function(c) { c.style.display = ''; });
                    });
                    patch(el, { hideCols: hide });
                };
                return;
            }
            if (key === 'cells') {
                inp.onchange = function() {
                    el.dataset.edCells = inp.checked ? '1' : '0';
                    var tbl = el.tagName === 'TABLE' ? el : el.querySelector('table');
                    if (!tbl) return;
                    tbl.querySelectorAll('td, th').forEach(function(cell) {
                        cell.setAttribute('contenteditable', inp.checked ? 'true' : 'false');
                        cell.classList.toggle('ed-cell', inp.checked);
                        if (inp.checked && !cell.__edWired) {
                            cell.__edWired = true;
                            cell.addEventListener('focus', function() {
                                var tr0 = cell.parentElement;
                                var r0 = Array.prototype.indexOf.call(tbl.querySelectorAll('tr'), tr0);
                                var c0 = Array.prototype.indexOf.call(tr0.children, cell);
                                var oid = idOf(el);
                                origCells[oid] = origCells[oid] || {};
                                if (!((r0 + ',' + c0) in origCells[oid])) origCells[oid][r0 + ',' + c0] = cell.textContent.trim();
                            });
                            cell.addEventListener('blur', function() {
                                var tr = cell.parentElement;
                                var r = Array.prototype.indexOf.call(tbl.querySelectorAll('tr'), tr);
                                var ci = Array.prototype.indexOf.call(tr.children, cell);
                                var cfg = load()[idOf(el)] || {};
                                var cells = Object.assign({}, cfg.cells || {});
                                cells[r + ',' + ci] = cell.textContent.trim();
                                patch(el, { cells: cells });
                            });
                        }
                    });
                };
                return;
            }

            var ev = (inp.type === 'range' || inp.type === 'text' || inp.tagName === 'TEXTAREA')
                ? 'input' : 'change';
            inp.addEventListener(ev, function() {
                var val = inp.type === 'checkbox' ? inp.checked : inp.value;
                if (key.indexOf('c.') === 0) {
                    var cfg = load()[idOf(el)] || {};
                    var chart = Object.assign({}, cfg.chart || {});
                    chart[key.slice(2)] = val;
                    patch(el, { chart: chart });
                    // A type change rebuilds the chart; refresh the panel so it
                    // reflects the new chart (axes appear or disappear).
                    if (key === 'c.type') setTimeout(function() { open(el); }, 0);
                } else {
                    var o = {}; o[key] = val; patch(el, o);
                }
            });
        });
    }

    function wireBinding(p, el, b) {
        var ks = p.querySelector('[data-bind="key"]');
        if (!ks) return;
        var xs = p.querySelector('[data-bind="x"]'), ys = p.querySelector('[data-bind="y"]');
        var as = p.querySelector('[data-bind="agg"]'), fs = p.querySelector('[data-bind="fy"]');
        var fhost = p.querySelector('[data-formula-host="chart"]');
        var fstate = b.formula ? cloneJson(b.formula) : newFormula();
        var curVars = [];

        // The Y list: the dataset's variables, plus the person's formula once complete.
        function fillY(hs) {
            var cur = ys.value;
            ys.innerHTML = '';
            ys.add(new Option('(count of rows)', '__count'));
            hs.forEach(function(h) { ys.add(new Option(h, h)); });
            if (formulaComplete(fstate)) {
                var g = document.createElement('optgroup');
                g.label = 'Formula (your own calculation)';
                g.appendChild(new Option((fstate.name || 'Formula') + ' = ' + describeFormula(fstate), '__formula'));
                ys.appendChild(g);
            }
            if (cur && Array.prototype.some.call(ys.options, function(o) { return o.value === cur; })) ys.value = cur;
        }

        function fillCols(key, keep) {
            return getData(key).then(function(d) {
                var hs = hdrs(d);
                curVars = hs;
                xs.innerHTML = ''; ys.innerHTML = '';
                hs.forEach(function(h) { xs.add(new Option(h, h)); });
                fillY(hs);
                xs.disabled = ys.disabled = !hs.length;
                fs.innerHTML = '<option value="">All years</option>';
                var fyc = fyColOf(d);
                if (fyc) {
                    Array.from(new Set(rowsOf(d).map(function(r) { return cellOf(d, r, fyc); })
                        .filter(Boolean))).sort().forEach(function(v) { fs.add(new Option(v, v)); });
                }
                fs.disabled = !fyc;
                if (keep) {
                    if (keep.x) xs.value = keep.x;
                    if (keep.y) ys.value = keep.y;
                    if (keep.fy) fs.value = keep.fy;
                }
                as.disabled = ys.value === '__formula';
                if (fhost) mountFormula(fhost, fstate, hs, onFormulaChange, { name: true });
            });
        }

        function commit() {
            if (!ks.value || !xs.value || !ys.value) return;
            if (ys.value === '__formula' && !formulaComplete(fstate)) return;
            as.disabled = ys.value === '__formula';
            var cur = (load()[idOf(el)] || {}).chart || {};
            var chart = Object.assign({}, cur, {
                bind: { key: ks.value, x: xs.value, y: ys.value, agg: as.value, fy: fs.value, formula: cloneJson(fstate) }
            });
            patch(el, { chart: chart });
        }

        // Keep a half-built formula so it is still there next time the panel opens.
        function saveDraft() {
            if (!ks.value) return;
            var id = idOf(el);
            var cfg = cache[id] = cache[id] || {};
            var chart = Object.assign({}, cfg.chart || {});
            chart.bind = Object.assign({}, chart.bind || { key: ks.value }, { formula: cloneJson(fstate) });
            cfg.chart = chart;
            persist(id, cfg);
        }

        function onFormulaChange() {
            fillY(curVars);
            if (ys.value === '__formula') commit(); else saveDraft();
        }

        listDatasets().then(function(list) {
            list.forEach(function(d) {
                var k = d.key || d.Key, l = d.label || d.Label || k;
                ks.add(new Option(l, k));
            });
            if (b.key) { ks.value = b.key; fillCols(b.key, b); }
        });

        ks.onchange = function() {
            if (!ks.value) {
                // Back to the chart's original server-rendered data.
                var id = idOf(el);
                var before = snapshot(id);
                var cfg = Object.assign({}, cache[id] || {});
                var chart = Object.assign({}, cfg.chart || {});
                delete chart.bind;
                cfg.chart = chart; cache[id] = cfg;
                record(id, before, snapshot(id));
                persist(id, cfg).then(function() { location.reload(); });
                return;
            }
            // New dataset = new variables, so clear the formula's variable choices.
            fstate.steps.forEach(function(s) { if (s.v !== F_NUM) s.v = ''; });
            fillCols(ks.value, null).then(commit);
        };
        [xs, ys, as, fs].forEach(function(s) { s.onchange = commit; });
    }

    function close() {
        document.querySelectorAll('.ed-typing').forEach(function(x) {
            x.removeAttribute('contenteditable');
            x.classList.remove('ed-typing');
            unlockValue(x);
        });
        var p = document.getElementById('edPanel');
        if (p) p.classList.add('translate-x-full');
        document.querySelectorAll('.ed-sel').forEach(function(x) { x.classList.remove('ed-sel'); });
        sel = null;
        updateButtons();
    }

    // ------------------------------------------------------------- init
    function bindShortcuts() {
        document.addEventListener('keydown', function(e) {
            if (!isEdit()) return;
            // Leave the browser's own undo alone while typing in a field.
            var t = e.target;
            if (t && (t.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(t.tagName))) return;
            if (e.key === 'Delete' && sel) { e.preventDefault(); hideSelected(); return; }
            if (!(e.ctrlKey || e.metaKey)) return;

            var k = e.key.toLowerCase();
            if (k === 'z' && !e.shiftKey) { e.preventDefault(); undo(); return; }
            if (k === 'y' || (k === 'z' && e.shiftKey)) { e.preventDefault(); redo(); return; }

            // Formatting shortcuts act on whatever is currently selected.
            if (!sel) return;
            var map = { b: 'bold', i: 'italic', u: 'underline' };
            if (map[k]) {
                e.preventDefault();
                var prop = map[k];
                var cur = (load()[idOf(sel)] || {})[prop];
                var o = {}; o[prop] = !cur;
                patch(sel, o);
                var btn = document.querySelector('#edPanel [data-ed="' + prop + '"]');
                if (btn) btn.className = !cur ? FMT_ON : FMT_OFF;
            }
        });
    }

    // ------------------------------------------------- shared with element-controls
    // Drag, resize, nudge and tidy live in element-controls.js and used to
    // write straight to the server, which is why Undo stayed greyed out no
    // matter how many cards had been moved. They now report every write here,
    // and the two modules keep one shared view of each record so neither
    // overwrites the other's half of it.
    window.ReportEditorHistory = {
        begin: beginGroup,
        end: endGroup,
        record: function(id, before, after) { record(id, before, after); },
        get: function(id) { return clone(cache[id]); },
        sync: function(id, payload) {
            if (payload == null) delete cache[id]; else cache[id] = payload;
        }
    };

    // element-controls.js already looks for this; without it the two modules
    // raise two separate toasts for the same action.
    window.ReportEditorNote = note;

    if (window.__ED_TEST__) {
        window.__edTest = {
            patch: function(el, p) { patch(el, p); }, undo: undo, redo: redo,
            idOf: idOf, elementFor: elementFor, applyAll: applyAll,
            cache: function() { return cache; }
        };
    }

    function init() {
        purgeStaleState();
        loadHistory();
        buildHistoryBar();
        bindShortcuts();

        // Logging out ends the session: forget edit mode, history and drafts.
        document.addEventListener('click', function(e) {
            var a = e.target.closest && e.target.closest('a[href*="/Login/Logout"]');
            if (a) clearEditorState();
        }, true);

        // Another tab of the same login changed the history: stay in step.
        window.addEventListener('storage', function(e) {
            if (e.key === HIST_KEY) { loadHistory(); updateButtons(); }
        });

        loadFromServer().then(function() {
            applyAll();
            setTimeout(applyAll, 120);
            setTimeout(applyAll, 600);
        });

        document.addEventListener('click', function(e) {
            if (!isEdit()) return;
            if (e.target.closest('#edPanel')) return;
            if (e.target.closest('.topbar')) return;          // leave the toolbar alone
            if (e.target.closest('#appSidebar')) return;      // never edit the navigation sidebar
            if (e.target.isContentEditable) return;           // typing in a cell

            var el = e.target.closest(
                '.pb-TILE, .kd-stat, .kd-panel, section, .rpt-fx-bar, table, canvas, ' +
                'h1, h2, h3, h4, p, .kd-title, .kd-eyebrow, .pb-TILE-cap, .pb-rail-head, ' +
                // The status word on a card. A span, so it needs naming
                // explicitly - the bare "div" at the end of this list never
                // matches it, which left it as the one piece of card text
                // you could not click into.
                '.kd-stat-flag, .pb-TILE-flag, .kd-stat-label, ' +
                // Same three parts on a builder-made card.
                '[data-card-status], [data-card-flag], ' +
                'div');
            if (!el || el === document.body) return;

            // A wrapper holding several charts would make querySelector pick the
            // first one - which is how clicking the trend line opened the
            // doughnut's settings. Narrow to the single chart under the click.
            if (el.querySelectorAll('canvas').length > 1) {
                var direct = e.target.closest('canvas');
                var one = direct || (function(n) {
                    while (n && n !== el) {
                        if (n.querySelectorAll && n.querySelectorAll('canvas').length === 1) return n;
                        n = n.parentElement;
                    }
                    return null;
                })(e.target);
                if (one) el = one;
            }

            e.preventDefault();
            e.stopPropagation();
            open(el);
        }, true);

        var btn = document.getElementById('editLayoutBtn');
        if (btn) btn.addEventListener('click', function() {
            setTimeout(function() { if (!isEdit()) close(); }, 0);
        });

    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
    else init();
})();


/* ============================================================================
   Edit-mode banner + page reset.

   Lives in this file rather than its own because everything it needs is here
   already: the /api/report-edits endpoint, the page key, the can-save flag and
   the body.layout-edit-mode class. A separate module would have re-declared
   all four and then had to be kept in step with them.

   Two problems it solves, both confusion rather than missing features:

   1. A card behaves three different ways depending on a mode nothing on the
      page announces. In view mode a click cross-filters and the expand icon
      opens a modal; in edit mode the same card drags, resizes and its text is
      typable. The card looks identical either way, and the only cue was the
      Edit button itself - which is off-screen once you scroll. Presenting to a
      room while unknowingly in edit mode is how a layout gets wrecked live.

   2. Edits save silently, permanently, and for everyone, and nothing said a
      page carried any. The page-wide reset endpoint has existed all along with
      no UI, so the only route back to defaults was resetting elements one at a
      time - which nobody would do before a meeting.
   ============================================================================ */
(function() {
    'use strict';

    var API = '/api/report-edits';
    var bar = null;

    function pageKey() {
        return (location.pathname || '/').replace(/\/+$/, '') || '/';
    }

    function editing() {
        return document.body.classList.contains('layout-edit-mode');
    }

    function adminCanSave() {
        var root = document.querySelector('[data-can-save]');
        return !!root && root.getAttribute('data-can-save') === '1';
    }

    function countEdits() {
        return fetch(API + '?page=' + encodeURIComponent(pageKey()), {
            headers: { Accept: 'application/json' }, cache: 'no-store'
        })
            .then(function(r) { return r.ok ? r.json() : {}; })
            .then(function(d) { return Object.keys(d || {}).length; })
            .catch(function() { return 0; });
    }

    function resetPage() {
        // Blunt on purpose: this is irreversible and applies to everyone, not
        // just the person clicking.
        if (!window.confirm(
            'Reset this page for everyone?\n\n' +
            'All saved layout, sizing and text changes on this page will be ' +
            'removed and it will go back to its default appearance. ' +
            'This cannot be undone.')) {
            return;
        }
        fetch(API + '/reset?page=' + encodeURIComponent(pageKey()), { method: 'POST' })
            .then(function() { location.reload(); })
            .catch(function() { window.alert('Could not reach the server to reset this page.'); });
    }

    function build() {
        if (bar) return bar;
        bar = document.createElement('div');
        bar.id = 'editModeBar';
        bar.className = 'em-bar';
        bar.setAttribute('role', 'status');
        bar.innerHTML =
            '<span class="em-dot" aria-hidden="true"></span>' +
            '<span class="em-text">Editing layout</span>' +
            '<span class="em-note">Changes save for everyone</span>' +
            '<span class="em-count"></span>' +
            '<button type="button" class="em-reset">Reset page</button>';
        bar.querySelector('.em-reset').addEventListener('click', resetPage);
        document.body.appendChild(bar);
        return bar;
    }

    function refreshBanner() {
        var on = editing();
        document.body.classList.toggle('em-on', on);

        if (!on) {
            if (bar) bar.classList.remove('em-bar-on');
            return;
        }

        var b = build();
        b.classList.add('em-bar-on');
        // Only an administrator's changes persist for everyone, so only an
        // administrator is offered the page-wide reset.
        b.querySelector('.em-reset').style.display = adminCanSave() ? '' : 'none';

        var count = b.querySelector('.em-count');
        count.textContent = '';
        countEdits().then(function(n) {
            count.textContent = n === 0
                ? 'No saved changes on this page'
                : n + (n === 1 ? ' saved change' : ' saved changes') + ' on this page';
        });
    }

    function start() {
        refreshBanner();
        new MutationObserver(refreshBanner).observe(document.body, {
            attributes: true, attributeFilter: ['class']
        });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', start);
    } else {
        start();
    }
})();
