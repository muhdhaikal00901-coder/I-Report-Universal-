/*
    element-controls.js - ONE move/resize implementation for every page.

    Why this exists
    ---------------
    Moving and resizing was implemented three separate times, and no two
    agreed on behaviour or on where the result was kept:

      dashboard-widgets.js  HTML5 dragstart reordering + CSS-native resize,
                            widgets only, order kept per grid.
      model-view.js         mousedown drag with nwse-resize handles, model
                            tables only, saved to localStorage.
      report-editor.js      text and styling only, saved server-side to
                            /api/report-edits and shared by everyone.

    This module is the standard. Every element that can be moved or resized
    now goes through here, on every page, with one save format and one
    store: the same server-side /api/report-edits the report editor uses.

    How moving works now
    --------------------
    Dragging used to be a free translate() with an overlap check: a card
    could be pushed anywhere, and a move that would land on top of another
    card was simply REFUSED. That left two problems - a card could be parked
    in empty space with a hole behind it, and the only answer to "put this
    chart where that one is" was "you can't".

    A move is now a REORDER of the real layout, the way Power BI and every
    dashboard tool behaves:

      - the card lifts out and follows the cursor;
      - a dashed slot shows where it will land;
      - everything else slides out of the way, in flow, and closes the gap
        the card left behind - so there is never an empty cell and never
        two cards on top of each other;
      - drop, and the card takes that slot.

    Hold SHIFT while dropping onto a card to SWAP the two outright instead
    of inserting - the dragged card takes that card's place and that card
    takes the dragged card's old place.

    A card can also be dragged into a different row or column on the same
    page (for example from the top chart row into the table row below);
    both containers are re-saved.

    EMPTY CELLS AND AUTO-TIDY
    -------------------------
    A grid row that is not completely used up leaves a visible hole - seven
    tiles in a four-column grid leaves one empty cell on the second row, and
    a card that was made narrow leaves the rest of its track blank. Those
    holes are now first-class:

      - every empty cell is measured and drawn as a dashed "Drop here" ghost
        while Edit is on, so it is obvious that the space can be used;
      - dragging a card onto a ghost drops it INTO that cell and widens it to
        fill the cell exactly, instead of pushing it to the end of the row;
      - after every drop the container is TIDIED: any remaining hole is
        closed by pulling a later card back into it, and a ragged last row is
        evened out so the cards finish flush with the right-hand edge.

    Width is therefore measured in COLUMNS, not pixels. Dragging the resize
    grip sideways snaps to whole columns (so a card always fills what it
    occupies and never leaves a sliver of blank track); dragging it down is
    still free pixels. Legacy records that stored a pixel width are read and
    converted to the nearest column count on the way in.

    "Tidy layout" in the bottom-right corner of edit mode runs the same pass
    by hand, over every container on the page.

    Storage
    -------
      per CARD      {"geom":{"span":2,"h":320}}   its size - span = columns
      per CONTAINER {"order":["w:main-trend", "#TILE-uptime", ...]}

    Saves MERGE rather than replace: report-editor.js writes font/colour/text
    into the same per-card record, so a blind whole-object POST from here
    would erase its work. The container record is this file's own - a
    container is never one of the per-card targets, so the two can never
    collide. Order lists written by the old dashboard-widgets.js (bare
    widget ids under the same "grid:N" key) are still read correctly.
*/
(function() {
    'use strict';

    var API = '/api/report-edits';
    var EDIT_MODE = 'layout-edit-mode';     // set on <body>, same as report-editor
    var MIN_W = 80;
    var MIN_H = 48;
    var GRID = 8;                           // resize snaps to this
    var NUDGE = 8;                          // px per Alt+arrow resize step
    var NUDGE_BIG = 32;                     // px with Shift held
    var THRESHOLD = 5;                      // px of movement before a click becomes a drag
    var FLIP_MS = 170;                      // how long the other cards take to slide
    var ROW_TOL = 14;                       // tops within this count as the same row
    var EDGE = 64;                          // auto-scroll band at the top/bottom of the window
    var EDGE_STEP = 16;
    var TIDY_PASSES = 24;                   // safety stop for the packing loop

    // What can be moved and resized. Adding a page means adding its
    // container here - not writing another drag implementation.
    var TARGETS = [
        '.pb-TILE',            // Main dashboard tiles
        '.kd-stat',            // stat cards on the five workbook dashboards
        '.kd-panel',           // chart and table panels
        '.dash-widget',        // visual-builder widgets
        '[data-mv-table]',     // model-view tables
        '[data-elem]'          // explicit opt-in for anything else
    ].join(',');

    var cache = {};            // elementId / containerId -> full payload
    var canSave = false;

    // ---------------------------------------------------------------
    // Identity
    //
    // idOf() must match report-editor.js or the two modules write to
    // different records for the same element and neither sees the other.
    // keyOf() is this file's own, and is used for ORDER lists - it has to
    // survive the element being moved, which a DOM path cannot.
    // ---------------------------------------------------------------

    function pagePath() {
        return (location.pathname || '/').replace(/\/+$/, '') || '/';
    }

    function idOf(el) {
        if (el.id) return '#' + el.id;

        var widget = el.closest('[data-widget-id]');
        if (widget) return 'w:' + widget.getAttribute('data-widget-id') + '|' + pathWithin(widget, el);

        return pathWithin(document.body, el);
    }

    // tag:index steps from a root down to el. Only used when an element has
    // no id of its own; every card the dashboards render does have one.
    function pathWithin(root, el) {
        var parts = [];
        var node = el;
        while (node && node !== root) {
            var parent = node.parentNode;
            if (!parent) break;
            var same = [];
            for (var i = 0; i < parent.children.length; i++) {
                if (parent.children[i].tagName === node.tagName) same.push(parent.children[i]);
            }
            parts.unshift(node.tagName.toLowerCase() + ':' + same.indexOf(node));
            node = parent;
        }
        return parts.join('>');
    }

    // A card's name inside an order list. Must not depend on where the card
    // currently sits - that is the one thing a reorder changes.
    function keyOf(el) {
        var wid = el.getAttribute('data-widget-id');
        if (wid) return 'w:' + wid;
        if (el.id) return '#' + el.id;
        return null;            // no stable name - reorders in-session only
    }

    function cssEsc(v) {
        if (window.CSS && CSS.escape) return CSS.escape(v);
        return String(v).replace(/["\\]/g, '\\$&');
    }

    // Tolerant on purpose: "w:x" and "#x" are what this file writes, a bare
    // "x" is what dashboard-widgets.js used to write.
    function findByKey(k) {
        if (!k) return null;
        if (k.indexOf('w:') === 0) {
            return document.querySelector('[data-widget-id="' + cssEsc(k.slice(2)) + '"]');
        }
        if (k.charAt(0) === '#') return document.getElementById(k.slice(1));
        return document.querySelector('[data-widget-id="' + cssEsc(k) + '"]')
            || document.getElementById(k);
    }

    // A container holding cards. Keeps the old "grid:N" key for grids so
    // orders saved by dashboard-widgets.js keep working.
    function containerKey(c) {
        if (c.id) return '#' + c.id;

        if (c.classList.contains('dash-widget-grid')) {
            var grids = document.querySelectorAll('.dash-widget-grid');
            for (var i = 0; i < grids.length; i++) {
                if (grids[i] === c) return 'grid:' + i;
            }
        }
        return 'zone:' + pathWithin(document.body, c);
    }

    // ---------------------------------------------------------------
    // Load / save
    // ---------------------------------------------------------------

    function load() {
        return fetch(API + '?page=' + encodeURIComponent(pagePath()), {
            headers: { Accept: 'application/json' }, cache: 'no-store'
        })
            .then(function(r) { return r.ok ? r.json() : {}; })
            .then(function(d) { cache = d || {}; return cache; })
            .catch(function() { cache = {}; return cache; });
    }

    // ---------------------------------------------------------------
    // Undo history
    //
    // report-editor.js owns the Undo/Redo buttons and the history stack.
    // Moving and resizing used to bypass it entirely - the change was saved
    // for everyone but no step was ever recorded, so both buttons stayed
    // disabled however many cards had been dragged. Every write from this
    // file now reports itself, and one gesture is wrapped in a group so it
    // takes one press to undo rather than one per record written.
    // ---------------------------------------------------------------

    function hist() { return window.ReportEditorHistory || null; }

    function openGesture() { var h = hist(); if (h) h.begin(); }
    function closeGesture() { var h = hist(); if (h) h.end(); }

    function gesture(fn) {
        openGesture();
        try { return fn(); }
        finally { closeGesture(); }
    }

    // The freshest payload for an id. report-editor.js writes font, colour
    // and text into the same record, so merging onto a stale local copy would
    // throw its half away.
    function current(id) {
        var h = hist();
        var shared = h && h.get ? h.get(id) : null;
        return shared || cache[id] || {};
    }

    function same(a, b) {
        return JSON.stringify(a == null ? null : a) === JSON.stringify(b == null ? null : b);
    }

    // quiet = write without a toast. Tidy can touch several cards at once and
    // four stacked "Saved for everyone" bubbles say less than one.
    function post(id, payload, okMsg, quiet) {
        var before = current(id);
        before = Object.keys(before).length ? JSON.parse(JSON.stringify(before)) : null;

        cache[id] = payload;

        var h = hist();
        if (h) {
            h.sync(id, payload);
            if (!same(before, payload)) h.record(id, before, payload);
        }

        if (!canSave) {
            if (!quiet) note('Kept for this session (only an administrator can save for everyone)');
            return Promise.resolve();
        }

        return fetch(API, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ page: pagePath(), elementId: id, payload: payload })
        }).then(function(r) {
            if (r.status === 403) note('Only an administrator can save layout changes.');
            else if (!r.ok) note('Could not save that change.');
            else if (!quiet) note(okMsg || 'Saved for everyone');
        }).catch(function() { note('Could not reach the server to save.'); });
    }

    function saveGeom(el, geom, quiet) {
        var id = idOf(el);
        var next = Object.assign({}, current(id));
        if (geom) next.geom = geom; else delete next.geom;
        return post(id, next, 'Size saved for everyone', quiet);
    }

    function saveOrder(container, quiet) {
        if (!container) return Promise.resolve();

        var keys = itemsIn(container).map(keyOf);
        if (keys.some(function(k) { return !k; })) {
            if (!quiet) note('Arranged for this view only - these cards have no saved id.');
            return Promise.resolve();
        }

        var id = containerKey(container);
        return post(id, Object.assign({}, current(id), { order: keys }), 'Arrangement saved for everyone', quiet);
    }

    function note(msg) {
        // Reuse the report editor's toast when it is on the page, so the two
        // modules do not stack two different confirmations on one action.
        if (window.ReportEditorNote) { window.ReportEditorNote(msg); return; }
        var bar = document.getElementById('elemCtlNote');
        if (!bar) {
            bar = document.createElement('div');
            bar.id = 'elemCtlNote';
            bar.className = 'elem-note';
            document.body.appendChild(bar);
        }
        bar.textContent = msg;
        bar.classList.add('is-on');
        clearTimeout(bar._t);
        bar._t = setTimeout(function() { bar.classList.remove('is-on'); }, 2200);
    }

    // ---------------------------------------------------------------
    // Styles for the pieces this file invents
    //
    // Injected rather than written into the Tailwind partial: the partials
    // are a BUILD input (npm run css:build -> wwwroot/css/site.css), and the
    // empty-cell ghosts have to work on a checkout where nobody has run the
    // CSS build. Everything else this file needs is already in
    // partials/16-element-controls.css.
    // ---------------------------------------------------------------

    function injectStyles() {
        if (document.getElementById('elemCtlStyles')) return;
        var css =
            '.elem-gap{position:absolute;z-index:1;pointer-events:none;box-sizing:border-box;' +
            'display:flex;align-items:center;justify-content:center;border-radius:14px;' +
            'border:2px dashed rgba(13,148,136,.45);background:rgba(13,148,136,.05);' +
            'opacity:0;transition:opacity .15s ease,background .15s ease,border-color .15s ease}' +
            'body.layout-edit-mode .elem-gap{opacity:1}' +
            'body.elem-dragging .elem-gap{border-color:rgba(13,148,136,.8);background:rgba(13,148,136,.1)}' +
            '.elem-gap.is-hot{border-style:solid;border-color:#0f766e;background:rgba(13,148,136,.2)}' +
            '.elem-gap b{font-size:11px;font-weight:700;letter-spacing:.07em;text-transform:uppercase;' +
            'color:#0f766e;opacity:.8}' +
            '.elem-tidy{position:fixed;right:18px;bottom:64px;z-index:97;display:none;' +
            'align-items:center;gap:.4rem;padding:.5rem .85rem;border:0;border-radius:999px;' +
            'background:#0f172a;color:#fff;font-size:12px;font-weight:700;cursor:pointer;' +
            'box-shadow:0 10px 26px rgba(15,23,42,.3)}' +
            'body.layout-edit-mode .elem-tidy{display:inline-flex}' +
            '.elem-tidy:hover{background:#0f766e}' +
            '@media (prefers-reduced-motion:reduce){.elem-gap{transition:none}}';
        var tag = document.createElement('style');
        tag.id = 'elemCtlStyles';
        tag.textContent = css;
        document.head.appendChild(tag);
    }

    // ---------------------------------------------------------------
    // Geometry
    //
    // Position is not a saved pixel offset - it is the card's place in its
    // container, saved as an order list. WIDTH inside a grid is a column
    // SPAN, not pixels, so a card always fills whole cells and can never
    // leave a sliver of unusable track beside it. Height stays free pixels.
    // A legacy record carrying dx/dy is read and ignored; one carrying a
    // pixel width is converted to the nearest span.
    // ---------------------------------------------------------------

    // Measured description of a grid container, or null if it is not one.
    function gridOf(container) {
        if (!container || container.nodeType !== 1) return null;
        var cs = getComputedStyle(container);
        if (cs.display.indexOf('grid') < 0) return null;

        var tpl = cs.gridTemplateColumns || '';
        if (!tpl || tpl === 'none') return null;

        // auto-fit collapses the tracks it has no items for, and they come
        // back from getComputedStyle as 0px. Counting those as columns would
        // invent holes that are not there, so they are dropped here and the
        // column count is whatever actually has width.
        var widths = tpl.split(' ')
            .map(function(t) { return parseFloat(t); })
            .filter(function(n) { return !isNaN(n) && n > 0.5; });
        if (!widths.length) return null;

        var total = widths.reduce(function(a, b) { return a + b; }, 0);
        return {
            cols: widths.length,
            widths: widths,
            colW: total / widths.length,
            gapX: parseFloat(cs.columnGap) || 0,
            gapY: parseFloat(cs.rowGap) || 0,
            padLeft: parseFloat(cs.paddingLeft) || 0,
            padTop: parseFloat(cs.paddingTop) || 0
        };
    }

    function clampSpan(n, g) {
        n = Math.round(n);
        if (!n || isNaN(n)) n = 1;
        return Math.max(1, Math.min(g.cols, n));
    }

    function spanFromWidth(w, g) {
        return clampSpan((w + g.gapX) / (g.colW + g.gapX), g);
    }

    // How many columns the element occupies right now: its own inline span
    // first, then a saved one, then a saved pixel width converted, else one.
    function spanOf(el, g) {
        var inline = el.style.gridColumn || '';
        var m = /span\s+(\d+)/.exec(inline);
        if (m) return clampSpan(parseInt(m[1], 10), g);

        var saved = el.classList && el.classList.contains('elem-drop-slot')
            ? (slotSpan || 1)
            : null;
        if (saved) return clampSpan(saved, g);

        var geom = geomOf(el);
        if (geom && geom.span) return clampSpan(geom.span, g);
        if (geom && geom.w) return spanFromWidth(geom.w, g);
        return 1;
    }

    function setSpan(el, n, g) {
        var s = clampSpan(n, g);
        el.style.gridColumn = s > 1 ? 'span ' + s + ' / span ' + s : '';
        // A pixel width would fight the span and put the sliver back.
        el.style.width = '';
        return s;
    }

    function apply(el, geom) {
        if (!geom) return;

        // Cleared first: a window narrow enough to collapse the grid to one
        // column has to drop the span, or the card keeps a width the layout
        // no longer has room for.
        el.style.gridColumn = '';

        var g = gridOf(el.parentElement);
        if (g && g.cols > 1) {
            var span = geom.span || (geom.w ? spanFromWidth(geom.w, g) : 0);
            if (span) setSpan(el, span, g);
            else if (geom.w) el.style.width = geom.w + 'px';
        } else if (geom.w) {
            el.style.width = geom.w + 'px';
        }

        if (geom.h) el.style.height = geom.h + 'px';
        el.style.transform = '';
        el.setAttribute('data-elem-adjusted', '1');
        resizeCharts(el);
    }

    // Chart.js sizes itself from its container and keeps its aspect ratio by
    // default, so a taller panel left the chart the same size with blank
    // space under it. maintainAspectRatio has to go off for a height the user
    // chose to mean anything, and resize() has to be called explicitly -
    // Chart.js watches its own canvas box, not an ancestor panel.
    function resizeCharts(el) {
        if (typeof Chart === 'undefined' || !Chart.getChart) return;
        el.querySelectorAll('canvas').forEach(function(cv) {
            var ch = Chart.getChart(cv);
            if (!ch) return;
            try {
                ch.options.maintainAspectRatio = false;
                ch.resize();
            } catch (e) { /* a chart mid-rebuild - the next resize catches it */ }
        });
    }

    function geomOf(el) {
        var p = cache[idOf(el)];
        return (p && p.geom) || null;
    }

    function applyAll() {
        document.querySelectorAll(TARGETS).forEach(function(el) {
            apply(el, geomOf(el));
        });
    }

    // Applies every saved order. Ids no longer on the page are skipped, and
    // a card the list does not mention keeps its markup position - a widget
    // deleted in the builder, or one added since, must not strand the rest.
    function applyOrders() {
        var placed = {};
        zones().forEach(function(c) {
            var rec = cache[containerKey(c)];
            var order = rec && Array.isArray(rec.order) ? rec.order : null;
            if (!order || !order.length) return;

            order.forEach(function(k) {
                if (placed[k]) return;
                var el = findByKey(k);
                if (!el) return;
                c.appendChild(el);
                placed[k] = true;
            });
        });
    }

    function reset(el) {
        gesture(function() {
            el.style.width = '';
            el.style.height = '';
            el.style.gridColumn = '';
            el.style.transform = '';
            el.removeAttribute('data-elem-adjusted');
            saveGeom(el, null);
        });
        refreshGaps();
    }

    // ---------------------------------------------------------------
    // Undo support: putting a saved record back on the page
    //
    // Undo hands back the payload an element had BEFORE the change. Finding
    // the element again from its id is the mirror of idOf()/containerKey(),
    // and has to cope with both path styles the two modules write.
    // ---------------------------------------------------------------

    // The arrangement each container had in the markup, taken before any
    // saved order is applied. Undoing the very first reorder in a container
    // has no earlier order list to go back to - this is what it goes back to.
    var origOrder = {};

    function captureOriginalOrder() {
        zones().forEach(function(c) {
            var k = containerKey(c);
            if (!(k in origOrder)) {
                origOrder[k] = itemsIn(c).map(keyOf).filter(function(x) { return !!x; });
            }
        });
    }

    // tag:index steps. Tolerant of both schemes: this file indexes among
    // same-tag siblings, report-editor.js indexes among all children.
    function walkPath(root, path) {
        if (!path) return null;
        var parts = path.split('>');
        var node = root;

        for (var i = 0; i < parts.length && node; i++) {
            var cut = parts[i].lastIndexOf(':');
            if (cut < 0) return null;
            var tag = parts[i].slice(0, cut).toUpperCase();
            var idx = +parts[i].slice(cut + 1);

            var sameTag = [];
            for (var j = 0; j < node.children.length; j++) {
                if (node.children[j].tagName === tag) sameTag.push(node.children[j]);
            }

            var hit = sameTag[idx];
            if (!hit) {
                var any = node.children[idx];
                hit = (any && any.tagName === tag) ? any : null;
            }
            node = hit;
        }
        return node || null;
    }

    function elementById(id) {
        if (!id) return null;

        var stamped = document.querySelector('[data-ed-id="' + cssEsc(id) + '"]');
        if (stamped) return stamped;

        if (id.charAt(0) === '#') return document.getElementById(id.slice(1));

        if (id.indexOf('w:') === 0) {
            var bar = id.indexOf('|');
            if (bar < 0) return document.querySelector('[data-widget-id="' + cssEsc(id.slice(2)) + '"]');
            var w = document.querySelector('[data-widget-id="' + cssEsc(id.slice(2, bar)) + '"]');
            return w ? walkPath(w, id.slice(bar + 1)) : null;
        }

        if (id.indexOf('grid:') === 0 || id.indexOf('zone:') === 0) return containerFor(id);
        return walkPath(document.body, id);
    }

    function containerFor(id) {
        if (!id) return null;
        if (id.indexOf('grid:') === 0) {
            return document.querySelectorAll('.dash-widget-grid')[+id.slice(5)] || null;
        }
        if (id.indexOf('zone:') === 0) return walkPath(document.body, id.slice(5));
        if (id.charAt(0) === '#') return document.getElementById(id.slice(1));
        return null;
    }

    function applyOrderTo(container, order) {
        if (!container || !order || !order.length) return;
        var placed = {};
        var shot = snapshot();
        order.forEach(function(k) {
            if (placed[k]) return;
            // No parent check: undoing a move between containers has to be
            // able to pull the card back out of the one it was dropped in.
            var el = findByKey(k);
            if (!el) return;
            container.appendChild(el);
            placed[k] = true;
        });
        flip(shot);
    }

    // Called by report-editor.js when an undo or redo lands on a record this
    // file owns. payload is the whole record, so it may also carry font and
    // colour keys - those are report-editor's and are left alone here.
    function restoreFromHistory(id, payload) {
        var p = payload || {};
        var prev = cache[id] || {};
        cache[id] = payload || {};

        // A record also carries report-editor's font and colour keys. Only act
        // on the parts this file owns, and only when this step actually
        // changes them - undoing a font change on a panel must not quietly
        // throw away the arrangement saved inside it.
        var touchesOrder = Array.isArray(p.order) || Array.isArray(prev.order);
        var touchesGeom = !!p.geom || !!prev.geom;

        if (touchesOrder) {
            var container = containerFor(id);
            if (container && isZone(container)) {
                applyOrderTo(container, Array.isArray(p.order) ? p.order : origOrder[id]);
            }
        }

        if (!touchesGeom) return;

        var card = elementById(id);
        if (!card || !card.matches || !card.matches(TARGETS)) return;

        if (p.geom) {
            apply(card, p.geom);
        } else {
            card.style.width = '';
            card.style.height = '';
            card.style.gridColumn = '';
            card.style.transform = '';
            card.removeAttribute('data-elem-adjusted');
            resizeCharts(card);
        }
    }

    // Run once after a whole undo/redo step, not once per record in it.
    function settle() {
        refreshGaps();
        refreshHandles();
    }

    // ---------------------------------------------------------------
    // Containers and items
    // ---------------------------------------------------------------

    function editing() { return document.body.classList.contains(EDIT_MODE); }

    // Every card in a container, hidden ones included - an order list that
    // silently dropped the widgets someone had hidden would delete their
    // place the moment anything else was dragged.
    function itemsIn(container) {
        return Array.prototype.filter.call(container.children, function(ch) {
            return ch.nodeType === 1 && ch.matches && ch.matches(TARGETS);
        });
    }

    // Visible cards only, and never the one currently lifted out - a card
    // following the cursor must not be measured as if it were still sitting
    // in the row it came from.
    function liveItemsIn(container) {
        return itemsIn(container).filter(function(el) {
            return el !== dragEl && el.offsetParent !== null;
        });
    }

    // What the grid actually lays out: the visible cards PLUS the landing
    // slot, which during a drag is a real cell and has to be counted or the
    // measured holes are one cell out.
    function flowItemsIn(container) {
        return Array.prototype.filter.call(container.children, function(ch) {
            if (ch.nodeType !== 1 || !ch.matches) return false;
            if (ch === dragEl) return false;
            if (ch.classList.contains('elem-drop-slot')) return true;
            if (!ch.matches(TARGETS)) return false;
            return ch.offsetParent !== null && flows(ch);
        });
    }

    // The model view is an absolutely-positioned canvas with its own drag,
    // and it repaints itself from its own state - reordering its nodes here
    // would be undone on its next render.
    function inFreeCanvas(el) {
        return !!el.closest('.mv-canvas');
    }

    function flows(el) {
        var pos = getComputedStyle(el).position;
        return pos !== 'absolute' && pos !== 'fixed';
    }

    function isZone(c) {
        if (!c || c === document.body || c.nodeType !== 1) return false;
        if (inFreeCanvas(c)) return false;
        var items = itemsIn(c);
        if (!items.length) return false;
        return items.some(flows);
    }

    function zones() {
        var out = [];
        document.querySelectorAll(TARGETS).forEach(function(el) {
            var p = el.parentElement;
            if (!p || out.indexOf(p) >= 0) return;
            if (isZone(p)) out.push(p);
        });
        return out;
    }

    function reorderable(el) {
        return !!el.parentElement
            && !inFreeCanvas(el)
            && flows(el)
            && isZone(el.parentElement);
    }

    // Does this card share a row with a neighbour? Decides whether the
    // cursor's X or its Y says "before or after" - the same grid is a row of
    // three charts on a wide screen and a single stacked column on a narrow
    // one, so this is measured, never hardcoded per page.
    function sharesRow(item) {
        var r = item.getBoundingClientRect();
        var sibs = liveItemsIn(item.parentElement);
        for (var i = 0; i < sibs.length; i++) {
            if (sibs[i] === item) continue;
            var o = sibs[i].getBoundingClientRect();
            if (!o.width && !o.height) continue;
            if (Math.abs(o.top - r.top) < ROW_TOL) return true;
        }
        return false;
    }

    // ---------------------------------------------------------------
    // Where the empty cells are
    //
    // Replays the browser's own row-by-row auto-placement over the cards in
    // DOM order, each taking its span. Anything the row cannot finish is a
    // HOLE: the cell range left blank either because the next card was too
    // wide to fit beside it, or because the last row simply ran out of
    // cards. "ref" is the card the hole sits in front of, so dropping into
    // the hole is an ordinary insertBefore.
    // ---------------------------------------------------------------

    function simulate(container) {
        var g = gridOf(container);
        if (!g || g.cols < 2) return null;

        var items = flowItemsIn(container);
        if (!items.length) return null;

        var placed = [], holes = [];
        var row = 0, col = 0;

        items.forEach(function(el) {
            var span = spanOf(el, g);
            if (col + span > g.cols) {
                holes.push({ row: row, col: col, span: g.cols - col, ref: el });
                row++; col = 0;
            }
            placed.push({ el: el, row: row, col: col, span: span });
            col += span;
            if (col >= g.cols) { row++; col = 0; }
        });

        if (col > 0 && col < g.cols) {
            holes.push({ row: row, col: col, span: g.cols - col, ref: null });
        }

        return { grid: g, items: placed, holes: holes, container: container };
    }

    function colLeft(g, col) {
        var x = g.padLeft;
        for (var i = 0; i < col && i < g.widths.length; i++) x += g.widths[i] + g.gapX;
        return x;
    }

    function colsWidth(g, col, span) {
        var w = 0;
        for (var i = col; i < col + span; i++) w += (g.widths[i] === undefined ? g.colW : g.widths[i]);
        return w + (span - 1) * g.gapX;
    }

    // Pixel box of a hole, relative to its container's border box.
    function holeBox(sim, hole) {
        var cRect = sim.container.getBoundingClientRect();
        var top = null, bottom = null;

        sim.items.forEach(function(p) {
            if (p.row !== hole.row) return;
            var r = p.el.getBoundingClientRect();
            if (top === null || r.top - cRect.top < top) top = r.top - cRect.top;
            if (bottom === null || r.bottom - cRect.top > bottom) bottom = r.bottom - cRect.top;
        });

        if (top === null) return null;

        return {
            left: colLeft(sim.grid, hole.col),
            top: top,
            width: colsWidth(sim.grid, hole.col, hole.span),
            height: Math.max(MIN_H, bottom - top)
        };
    }

    // ---------------------------------------------------------------
    // Empty-cell ghosts
    // ---------------------------------------------------------------

    var ghosts = [];
    var gapsQueued = false;
    var flipping = false;

    function clearGaps() {
        ghosts.forEach(function(gh) { if (gh.parentElement) gh.remove(); });
        ghosts = [];
        document.querySelectorAll('[data-elem-gaprel="1"]').forEach(function(c) {
            c.style.position = '';
            c.removeAttribute('data-elem-gaprel');
        });
    }

    // Throttled to one paint: a drag fires pointermove far more often than
    // the layout can change, and measuring every card on every event is the
    // one thing guaranteed to make dragging feel heavy.
    function refreshGaps() {
        // Frozen while a card is in the air: the ghosts are measured from
        // settled boxes, and recomputing them under the cursor would make the
        // cell the user is aiming at vanish the moment the slot fills it.
        if (drag || gapsQueued) return;
        gapsQueued = true;
        requestAnimationFrame(function() {
            gapsQueued = false;
            drawGaps(false);
        });
    }

    function drawGaps(force) {
        clearGaps();
        if (!editing()) return;
        if (!force && flipping) return;

        zones().forEach(function(c) {
            var sim = simulate(c);
            if (!sim || !sim.holes.length) return;

            if (getComputedStyle(c).position === 'static') {
                c.style.position = 'relative';
                c.setAttribute('data-elem-gaprel', '1');
            }

            sim.holes.forEach(function(hole) {
                var box = holeBox(sim, hole);
                if (!box || box.width < 24) return;

                var gh = document.createElement('div');
                gh.className = 'elem-gap';
                gh.innerHTML = '<b>Drop here</b>';
                gh.style.left = box.left + 'px';
                gh.style.top = box.top + 'px';
                gh.style.width = box.width + 'px';
                gh.style.height = box.height + 'px';
                gh._hole = { container: c, ref: hole.ref, span: hole.span, height: box.height };
                c.appendChild(gh);
                ghosts.push(gh);
            });
        });
    }

    function gapAt(x, y) {
        for (var i = 0; i < ghosts.length; i++) {
            var r = ghosts[i].getBoundingClientRect();
            if (x >= r.left && x <= r.right && y >= r.top && y <= r.bottom) return ghosts[i];
        }
        return null;
    }

    function setHotGap(gh) {
        if (hotGap === gh) return;
        if (hotGap) hotGap.classList.remove('is-hot');
        hotGap = gh;
        if (hotGap) hotGap.classList.add('is-hot');
    }

    // ---------------------------------------------------------------
    // Tidy - close the holes, then even out the last row
    //
    // Runs after every drop and from the "Tidy layout" button. Two rules,
    // in order, because they are what "neat" actually means here:
    //
    //   1. a hole in the middle is filled by the first later card narrow
    //      enough to sit in it - moving a card beats stretching one;
    //   2. whatever is left over at the end of the last row is shared out
    //      between the cards already on that row, so the grid finishes
    //      flush instead of ragged.
    // ---------------------------------------------------------------

    function tidy(container, quiet) {
        var g = gridOf(container);
        if (!g || g.cols < 2) return false;

        var movedDom = false;
        var resized = [];
        var pass = 0;

        // 1. pull later cards back into the holes they can fit.
        while (pass++ < TIDY_PASSES) {
            var sim = simulate(container);
            if (!sim) break;

            var hole = sim.holes.filter(function(h) { return h.ref; })[0];
            if (!hole) break;

            var after = [], seen = false;
            sim.items.forEach(function(p) {
                if (p.el === hole.ref) seen = true;
                if (seen && p.el !== hole.ref) after.push(p);
            });
            // hole.ref itself is a candidate only if it fits - it is the card
            // that wrapped, so by definition it does not.
            var fit = after.filter(function(p) {
                return p.span <= hole.span && !p.el.classList.contains('elem-drop-slot');
            })[0];
            if (!fit) break;

            var shot = snapshot();
            container.insertBefore(fit.el, hole.ref);
            flip(shot);
            movedDom = true;
        }

        // 2. share out what is left at the end of the last row.
        var last = simulate(container);
        if (last) {
            var tail = last.holes.filter(function(h) { return !h.ref; })[0];
            if (tail && tail.span > 0) {
                var row = last.items.filter(function(p) {
                    return p.row === tail.row && !p.el.classList.contains('elem-drop-slot');
                });
                if (row.length) {
                    var spare = tail.span, i = 0;
                    while (spare > 0 && i < TIDY_PASSES * row.length) {
                        var p = row[i % row.length];
                        p.span += 1;
                        spare--;
                        i++;
                    }
                    row.forEach(function(p) {
                        var shot2 = snapshot();
                        setSpan(p.el, p.span, g);
                        flip(shot2);
                        resized.push(p.el);
                    });
                }
            }
        }

        // 3. a short card in a tall row leaves a hole under itself. Only
        //    cards that were given an explicit height are touched - the rest
        //    already stretch to the row on their own.
        evenRowHeights(container, resized);

        if (!movedDom && !resized.length) return false;

        resized.forEach(function(el) {
            var geom = Object.assign({}, geomOf(el) || {});
            var gg = gridOf(el.parentElement);
            if (gg) geom.span = spanOf(el, gg);
            delete geom.w;
            var h = parseFloat(el.style.height);
            if (h) geom.h = Math.round(h);
            el.setAttribute('data-elem-adjusted', '1');
            resizeCharts(el);
            saveGeom(el, geom, true);
        });

        if (movedDom) saveOrder(container, true);
        if (!quiet) note('Layout tidied');
        refreshGaps();
        return true;
    }

    function evenRowHeights(container, resized) {
        var sim = simulate(container);
        if (!sim) return;

        var rows = {};
        sim.items.forEach(function(p) {
            (rows[p.row] = rows[p.row] || []).push(p.el);
        });

        Object.keys(rows).forEach(function(k) {
            var els = rows[k].filter(function(el) { return !el.classList.contains('elem-drop-slot'); });
            var sized = els.filter(function(el) { return parseFloat(el.style.height) > 0; });
            if (!sized.length || els.length < 2) return;

            var tallest = 0;
            els.forEach(function(el) {
                var h = el.getBoundingClientRect().height;
                if (h > tallest) tallest = h;
            });
            tallest = Math.round(tallest);
            if (tallest < MIN_H) return;

            sized.forEach(function(el) {
                if (Math.abs(parseFloat(el.style.height) - tallest) < 2) return;
                el.style.height = tallest + 'px';
                if (resized.indexOf(el) < 0) resized.push(el);
            });
        });
    }

    function tidyAll() {
        var any = gesture(function() {
            var hit = false;
            zones().forEach(function(c) { if (tidy(c, true)) hit = true; });
            return hit;
        });
        note(any ? 'Layout tidied' : 'Nothing to tidy - no empty cells.');
        refreshGaps();
    }

    // ---------------------------------------------------------------
    // FLIP - the cards that are NOT being dragged slide to their new place
    // instead of teleporting. Without this a reorder is a flicker and it is
    // genuinely hard to see what moved where.
    // ---------------------------------------------------------------

    function movers() {
        var out = [];
        zones().forEach(function(c) {
            liveItemsIn(c).forEach(function(el) {
                if (el !== dragEl) out.push(el);
            });
        });
        return out;
    }

    function snapshot() {
        var map = [];
        movers().forEach(function(el) {
            map.push({ el: el, rect: el.getBoundingClientRect() });
        });
        return map;
    }

    var flipTimer = null;

    function flip(shot) {
        if (reducedMotion()) { refreshGaps(); return; }

        // Ghosts are measured from settled boxes; while cards are sliding the
        // measurement is meaningless, so hold them back until the slide ends.
        flipping = true;
        clearTimeout(flipTimer);
        flipTimer = setTimeout(function() { flipping = false; refreshGaps(); }, FLIP_MS + 60);

        shot.forEach(function(entry) {
            var el = entry.el;
            if (!el.isConnected) return;

            var now = el.getBoundingClientRect();
            var dx = entry.rect.left - now.left;
            var dy = entry.rect.top - now.top;
            if (Math.abs(dx) < 1 && Math.abs(dy) < 1) return;

            el.style.transition = 'none';
            el.style.transform = 'translate(' + dx + 'px,' + dy + 'px)';

            requestAnimationFrame(function() {
                el.style.transition = 'transform ' + FLIP_MS + 'ms ease';
                el.style.transform = '';
                clearTimeout(el._flipT);
                el._flipT = setTimeout(function() {
                    el.style.transition = '';
                    el.style.transform = '';
                }, FLIP_MS + 40);
            });
        });
    }

    function reducedMotion() {
        return window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    }

    // ---------------------------------------------------------------
    // Grips
    // ---------------------------------------------------------------

    function decorate(el) {
        if (!el.querySelector(':scope > .elem-resize')) {
            var grip = document.createElement('span');
            grip.className = 'elem-resize';
            grip.title = 'Drag to resize - sideways snaps to whole columns';
            grip.setAttribute('aria-hidden', 'true');
            el.appendChild(grip);
        }

        // A move grip on every card, not only the ones that happen to sit in
        // a .dash-widget-grid. Dragging works from anywhere on the card, but
        // a card full of table rows is mostly selectable text, and a drag
        // that starts on text looks like "dragging doesn't work" - the grip
        // is a small, empty target that never has that problem.
        if (reorderable(el) && !el.querySelector(':scope > .elem-move')) {
            var mv = document.createElement('span');
            mv.className = 'elem-move';
            mv.title = 'Drag to move - drop on an empty cell to fill it, hold Shift to swap';
            mv.setAttribute('aria-hidden', 'true');
            mv.textContent = '⠿';
            el.appendChild(mv);
        }

        // Keyboard access. A drag-only control is unusable for anyone who
        // cannot use a mouse, and this is the only way to arrange a page.
        if (!el.hasAttribute('tabindex')) el.setAttribute('tabindex', '0');
    }

    function undecorate(el) {
        var grip = el.querySelector(':scope > .elem-resize');
        if (grip) grip.remove();
        var mv = el.querySelector(':scope > .elem-move');
        if (mv) mv.remove();
    }

    function tidyButton() {
        var btn = document.getElementById('elemTidyBtn');
        if (btn) return btn;
        btn = document.createElement('button');
        btn.id = 'elemTidyBtn';
        btn.type = 'button';
        btn.className = 'elem-tidy';
        btn.title = 'Close every empty cell and even out the last row';
        btn.textContent = 'Tidy layout';
        btn.addEventListener('click', function(e) {
            e.preventDefault();
            tidyAll();
        });
        document.body.appendChild(btn);
        return btn;
    }

    function refreshHandles() {
        var on = editing();
        document.querySelectorAll(TARGETS).forEach(function(el) {
            if (on) decorate(el); else undecorate(el);
        });
        tidyButton();
        if (on) refreshGaps(); else clearGaps();
    }

    // ---------------------------------------------------------------
    // Drag
    // ---------------------------------------------------------------

    var pending = null;     // a pointer is down but has not moved far enough yet
    var drag = null;        // an active move
    var sizing = null;      // an active resize
    var dragEl = null;      // the card currently lifted out, if any
    var slot = null;        // the dashed landing slot
    var slotSpan = 1;       // how many columns the slot is holding open
    var swapTarget = null;  // the card Shift-drop would trade places with
    var hotGap = null;      // the empty cell the cursor is over, if any

    function snapToGrid(v) { return Math.round(v / GRID) * GRID; }

    function onDown(e) {
        if (!editing() || e.button !== 0) return;
        if (!e.target || !e.target.closest) return;

        var el = e.target.closest(TARGETS);
        if (!el) return;

        // Resize grip wins over move - it sits inside the card.
        if (e.target.closest('.elem-resize')) {
            var r = el.getBoundingClientRect();
            sizing = {
                el: el, x0: e.clientX, y0: e.clientY, w0: r.width, h0: r.height,
                grid: gridOf(el.parentElement), span0: 0
            };
            if (sizing.grid && sizing.grid.cols > 1) sizing.span0 = spanOf(el, sizing.grid);
            document.body.classList.add('elem-dragging');
            e.preventDefault();
            return;
        }

        // Leave the page's own controls and text editing alone: report-editor
        // owns contenteditable, and a drag that starts on the expand button
        // would steal the click that opens the modal.
        if (e.target.isContentEditable) return;
        if (e.target.closest('input, select, textarea, button, a, label, .mv-card-menu-dd')) return;

        // The browser's own resize corner (site.css puts resize:both on
        // widgets in edit mode) lives in the bottom-right - do not hijack it.
        var rect = el.getBoundingClientRect();
        if (rect.right - e.clientX < 20 && rect.bottom - e.clientY < 20) return;

        if (!reorderable(el)) return;

        pending = { el: el, x: e.clientX, y: e.clientY };
    }

    function begin(e) {
        var el = pending.el;
        pending = null;

        var rect = el.getBoundingClientRect();
        var g = gridOf(el.parentElement);
        slotSpan = (g && g.cols > 1) ? spanOf(el, g) : 1;

        var shot = snapshot();

        slot = document.createElement('div');
        slot.className = 'elem-drop-slot';
        slot.style.height = rect.height + 'px';
        slot.style.minHeight = rect.height + 'px';
        // The slot stands in for the card, so it has to hold open the same
        // number of columns or every other card shuffles the moment the card
        // leaves and shuffles back when it lands.
        if (slotSpan > 1) slot.style.gridColumn = 'span ' + slotSpan + ' / span ' + slotSpan;
        el.parentElement.insertBefore(slot, el);

        dragEl = el;
        drag = {
            el: el,
            from: el.parentElement,
            span: slotSpan,
            gap: null,
            offX: e.clientX - rect.left,
            offY: e.clientY - rect.top,
            inline: {
                position: el.style.position, left: el.style.left, top: el.style.top,
                width: el.style.width, height: el.style.height, margin: el.style.margin,
                zIndex: el.style.zIndex, pointerEvents: el.style.pointerEvents,
                transform: el.style.transform, transition: el.style.transition,
                gridColumn: el.style.gridColumn
            }
        };

        // Lifted out of flow so the slot - not the card - is what the other
        // cards close around. Width and height are pinned first so a card
        // that was sized by its grid column does not collapse mid-drag.
        el.style.width = rect.width + 'px';
        el.style.height = rect.height + 'px';
        el.style.position = 'fixed';
        el.style.left = rect.left + 'px';
        el.style.top = rect.top + 'px';
        el.style.margin = '0';
        el.style.zIndex = '9998';
        el.style.pointerEvents = 'none';
        el.style.transform = '';
        el.style.transition = '';
        el.classList.add('elem-floating');

        document.body.classList.add('elem-dragging');

        // One measurement of the empty cells, taken with the slot standing
        // in for the card, and kept for the whole drag.
        drawGaps(true);

        flip(shot);
    }

    function onMove(e) {
        if (sizing) {
            resizeMove(e);
            e.preventDefault();
            return;
        }

        if (pending) {
            if (Math.abs(e.clientX - pending.x) < THRESHOLD &&
                Math.abs(e.clientY - pending.y) < THRESHOLD) return;
            begin(e);
        }

        if (!drag) return;
        e.preventDefault();

        drag.el.style.left = (e.clientX - drag.offX) + 'px';
        drag.el.style.top = (e.clientY - drag.offY) + 'px';

        autoScroll(e.clientY);

        // An empty cell wins over everything else: it is the thing the
        // cursor is deliberately pointing at, and dropping there is the
        // whole point of the ghost being drawn.
        var gh = gapAt(e.clientX, e.clientY);
        if (gh && gh._hole && gh._hole.ref !== drag.el && gh._hole.ref !== slot) {
            setSwap(null);
            setHotGap(gh);
            drag.gap = gh._hole;
            slotSpan = gh._hole.span;
            slot.style.gridColumn = slotSpan > 1
                ? 'span ' + slotSpan + ' / span ' + slotSpan : '';
            slot.style.height = gh._hole.height + 'px';
            slot.style.minHeight = gh._hole.height + 'px';
            placeSlot(gh._hole.container, gh._hole.ref);
            return;
        }

        setHotGap(null);
        drag.gap = null;
        if (slotSpan !== drag.span) {
            slotSpan = drag.span;
            slot.style.gridColumn = slotSpan > 1
                ? 'span ' + slotSpan + ' / span ' + slotSpan : '';
        }

        var under = document.elementFromPoint(e.clientX, e.clientY);
        var over = under && under.closest ? under.closest(TARGETS) : null;

        if (over === drag.el) over = null;
        if (over && (drag.el.contains(over) || over.contains(drag.el))) over = null;
        if (over && slot && over.contains(slot)) over = null;
        if (over && (!over.parentElement || !isZone(over.parentElement) || !flows(over))) over = null;

        if (!over) {
            // Not over a card: if the cursor is inside a container at all,
            // park the slot at its end so a drop into empty space below the
            // last card still lands somewhere sensible.
            var zone = under && under.closest ? under.closest(zoneSelector()) : null;
            if (zone && isZone(zone)) placeSlot(zone, null);
            setSwap(null);
            return;
        }

        if (e.shiftKey) { setSwap(over); return; }
        setSwap(null);

        var r = over.getBoundingClientRect();
        var before = sharesRow(over)
            ? e.clientX < r.left + r.width / 2
            : e.clientY < r.top + r.height / 2;

        placeSlot(over.parentElement, before ? over : nextEl(over));
    }

    // Sideways resize moves in whole columns inside a grid - a pixel width
    // is what left the slivers of blank track in the first place. Height is
    // still free, because rows have no track to snap to.
    function resizeMove(e) {
        var el = sizing.el;
        var h = Math.max(MIN_H, snapToGrid(sizing.h0 + (e.clientY - sizing.y0)));
        el.style.height = h + 'px';

        var g = sizing.grid;
        if (g && g.cols > 1) {
            var want = spanFromWidth(sizing.w0 + (e.clientX - sizing.x0), g);
            if (want !== spanOf(el, g)) {
                var shot = snapshot();
                setSpan(el, want, g);
                flip(shot);
            }
        } else {
            el.style.width = Math.max(MIN_W, snapToGrid(sizing.w0 + (e.clientX - sizing.x0))) + 'px';
        }

        resizeCharts(el);
    }

    function zoneSelector() {
        // Containers are not marked in the markup, so match on the ones the
        // pages actually use plus anything already carrying cards.
        return '.pb-TILEs, .pb-chart-row, .pb-table-row, .kd-chart-row, .kd-main, ' +
            '.kd-rail, .pb-main, .dash-widget-grid, [data-elem-zone]';
    }

    function nextEl(n) { return n ? n.nextElementSibling : null; }

    function placeSlot(container, ref) {
        if (!container || ref === slot) return;
        if (slot.parentElement === container && nextEl(slot) === ref) return;

        var shot = snapshot();
        container.insertBefore(slot, ref);
        flip(shot);
    }

    function setSwap(el) {
        if (swapTarget === el) return;
        if (swapTarget) swapTarget.classList.remove('elem-swap-target');
        swapTarget = el;
        if (swapTarget) swapTarget.classList.add('elem-swap-target');
    }

    function autoScroll(y) {
        if (y < EDGE) window.scrollBy(0, -EDGE_STEP);
        else if (y > window.innerHeight - EDGE) window.scrollBy(0, EDGE_STEP);
    }

    function onUp() {
        pending = null;

        if (sizing) {
            var sel = sizing.el;
            var sgrid = sizing.grid;
            var span0 = sizing.span0;
            sizing = null;
            document.body.classList.remove('elem-dragging');

            var g0 = geomOf(sel) || {};
            var next = { h: Math.round(parseFloat(sel.style.height) || sel.getBoundingClientRect().height) };

            if (sgrid && sgrid.cols > 1) {
                next.span = spanOf(sel, sgrid);
                if (next.span === span0 && next.h === g0.h) return;
            } else {
                next.w = Math.round(parseFloat(sel.style.width) || sel.getBoundingClientRect().width);
                if (next.w === g0.w && next.h === g0.h) return;
            }

            sel.setAttribute('data-elem-adjusted', '1');
            resizeCharts(sel);
            // One resize = one undo step, even though tidying afterwards can
            // write a geometry for every other card in the row.
            gesture(function() {
                saveGeom(sel, next);
                if (sel.parentElement) tidy(sel.parentElement, true);
            });
            refreshGaps();
            return;
        }

        if (!drag) return;

        var card = drag.el;
        var from = drag.from;
        var inline = drag.inline;
        var target = swapTarget;
        var gap = drag.gap;

        drag = null;
        dragEl = null;
        setSwap(null);
        setHotGap(null);

        var lifted = card.getBoundingClientRect();

        // Put it back in the flow.
        card.style.position = inline.position;
        card.style.left = inline.left;
        card.style.top = inline.top;
        card.style.width = inline.width;
        card.style.height = inline.height;
        card.style.margin = inline.margin;
        card.style.zIndex = inline.zIndex;
        card.style.pointerEvents = inline.pointerEvents;
        card.style.transform = '';
        card.style.transition = '';
        card.classList.remove('elem-floating');

        var to;

        if (target && target.isConnected && target !== card) {
            // SWAP: the two trade places outright.
            var mark = document.createComment('elem-swap');
            target.parentElement.insertBefore(mark, target);
            slot.parentElement.insertBefore(target, slot);
            mark.parentElement.insertBefore(card, mark);
            mark.remove();
            to = card.parentElement;
        } else {
            // INSERT: the card takes the slot, everything else has already
            // closed up behind it.
            slot.parentElement.insertBefore(card, slot);
            to = card.parentElement;
        }

        slot.remove();
        slot = null;
        slotSpan = 1;

        document.body.classList.remove('elem-dragging');

        // Everything this drop writes - the fill, both order lists and the
        // tidy that follows - is one undo step.
        openGesture();

        // Dropped on an empty cell: widen it to fill that cell exactly, so
        // the space the user pointed at is actually used up.
        var filled = false;
        if (gap && to) {
            var gnew = gridOf(to);
            if (gnew && gnew.cols > 1) {
                setSpan(card, gap.span, gnew);
                var geom = Object.assign({}, geomOf(card) || {});
                geom.span = clampSpan(gap.span, gnew);
                delete geom.w;
                card.setAttribute('data-elem-adjusted', '1');
                saveGeom(card, geom, true);
                filled = true;
            }
        }

        // Slide the dropped card from where the cursor left it into its slot.
        flip([{ el: card, rect: lifted }]);
        resizeCharts(card);

        saveOrder(to);
        if (from && from !== to) saveOrder(from);

        // ...and close whatever the move left behind, on both sides.
        if (to) tidy(to, true);
        if (from && from !== to) tidy(from, true);

        closeGesture();

        if (filled) note('Filled the empty cell');
        refreshGaps();
    }

    function cancel() {
        pending = null;
        sizing = null;
        if (!drag) return;

        var card = drag.el;
        var inline = drag.inline;
        drag = null;
        dragEl = null;
        setSwap(null);
        setHotGap(null);

        card.style.position = inline.position;
        card.style.left = inline.left;
        card.style.top = inline.top;
        card.style.width = inline.width;
        card.style.height = inline.height;
        card.style.margin = inline.margin;
        card.style.zIndex = inline.zIndex;
        card.style.pointerEvents = inline.pointerEvents;
        card.style.gridColumn = inline.gridColumn;
        card.style.transform = '';
        card.classList.remove('elem-floating');

        if (slot) { slot.parentElement.insertBefore(card, slot); slot.remove(); slot = null; }
        slotSpan = 1;
        document.body.classList.remove('elem-dragging');
        refreshGaps();
    }

    // A drag that ends on a card must not also count as a click on it -
    // cross-filter.js already ignores edit mode, but the expand buttons and
    // links inside a card do not.
    function onClickCapture(e) {
        if (!document.body.classList.contains('elem-just-dragged')) return;
        document.body.classList.remove('elem-just-dragged');
        e.preventDefault();
        e.stopPropagation();
    }

    // ---------------------------------------------------------------
    // Keyboard - same arrangement, without a mouse
    //
    // Arrows move the focused card one place earlier or later in its
    // container; Alt+arrows resize it (left/right by a whole column inside a
    // grid); Escape clears a saved size.
    // ---------------------------------------------------------------

    function onKey(e) {
        if (!editing()) return;

        var el = e.target.closest ? e.target.closest(TARGETS) : null;
        if (!el || e.target.isContentEditable) return;

        if (e.key === 'Escape') { reset(el); e.preventDefault(); return; }

        var isArrow = e.key === 'ArrowLeft' || e.key === 'ArrowRight'
            || e.key === 'ArrowUp' || e.key === 'ArrowDown';
        if (!isArrow) return;

        e.preventDefault();

        if (e.altKey) {
            var step = e.shiftKey ? NUDGE_BIG : NUDGE;
            var g = geomOf(el) || {};
            var grid = gridOf(el.parentElement);
            var h = g.h || Math.round(el.getBoundingClientRect().height);

            if (e.key === 'ArrowUp') h = Math.max(MIN_H, h - step);
            if (e.key === 'ArrowDown') h += step;

            var next;
            if (grid && grid.cols > 1) {
                var span = spanOf(el, grid);
                if (e.key === 'ArrowLeft') span -= 1;
                if (e.key === 'ArrowRight') span += 1;
                var shot = snapshot();
                next = { span: setSpan(el, span, grid), h: snapToGrid(h) };
                el.style.height = next.h + 'px';
                flip(shot);
                el.setAttribute('data-elem-adjusted', '1');
                resizeCharts(el);
            } else {
                var w = g.w || Math.round(el.getBoundingClientRect().width);
                if (e.key === 'ArrowLeft') w = Math.max(MIN_W, w - step);
                if (e.key === 'ArrowRight') w += step;
                next = { w: snapToGrid(w), h: snapToGrid(h) };
                apply(el, next);
            }

            gesture(function() { saveGeom(el, next); });
            refreshGaps();
            return;
        }

        if (!reorderable(el)) return;

        var back = e.key === 'ArrowLeft' || e.key === 'ArrowUp';
        move(el, back);
    }

    // Moves a card one place within its container, closing the gap behind it.
    function move(el, back) {
        var container = el.parentElement;
        var sibs = liveItemsIn(container);
        var i = sibs.indexOf(el);
        if (i < 0) return;

        var j = back ? i - 1 : i + 1;
        if (j < 0 || j >= sibs.length) { note('Already at the end of this row.'); return; }

        var shot = snapshot();
        if (back) container.insertBefore(el, sibs[j]);
        else container.insertBefore(el, nextEl(sibs[j]));
        flip(shot);

        el.focus({ preventScroll: true });
        gesture(function() { saveOrder(container); });
        refreshGaps();
    }

    // ---------------------------------------------------------------
    // Boot
    // ---------------------------------------------------------------

    function init() {
        injectStyles();

        var root = document.querySelector('[data-can-save]');
        canSave = !!root && root.getAttribute('data-can-save') === '1';

        load()
            .then(function() {
                // Before anything saved is applied: this is what "undo the
                // first reorder" has to be able to go back to.
                captureOriginalOrder();
                applyOrders();
                applyAll();
            })
            .then(refreshHandles);

        document.addEventListener('pointerdown', onDown, true);
        document.addEventListener('pointermove', onMove, true);
        document.addEventListener('pointerup', function(e) {
            var wasDragging = !!drag;
            onUp(e);
            if (!wasDragging) return;
            document.body.classList.add('elem-just-dragged');
            // Cleared by the click this drag would otherwise fire; the timer
            // is only there for the case where no click follows at all.
            setTimeout(function() {
                document.body.classList.remove('elem-just-dragged');
            }, 350);
        }, true);
        document.addEventListener('pointercancel', cancel, true);
        document.addEventListener('click', onClickCapture, true);
        document.addEventListener('keydown', function(e) {
            if (e.key === 'Escape' && drag) { cancel(); return; }
            onKey(e);
        });

        // Column count comes from the window width, so the holes move when
        // the window does.
        var rsT = null;
        window.addEventListener('resize', function() {
            clearTimeout(rsT);
            rsT = setTimeout(function() { applyAll(); refreshGaps(); }, 160);
        });

        // Edit mode is toggled by dashboard-widgets.js adding/removing the
        // class on <body>; watching for it keeps the two in step without
        // either module having to call the other.
        new MutationObserver(refreshHandles).observe(document.body, {
            attributes: true, attributeFilter: ['class']
        });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }

    window.ElementControls = {
        apply: apply,
        applyAll: applyAll,
        applyOrders: applyOrders,
        reset: reset,
        refresh: refreshHandles,
        move: move,
        tidy: tidy,
        tidyAll: tidyAll,
        gaps: refreshGaps,
        targets: TARGETS,
        restore: restoreFromHistory,   // called by report-editor.js on undo/redo
        settle: settle
    };
})();
