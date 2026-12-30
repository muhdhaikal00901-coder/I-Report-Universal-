// Cross-filtering: clicking an element in any chart filters the whole page.
//
// Clicking a doughnut slice, bar or point applies that label as a page-level
// filter. Every table whose columns contain the value is filtered to matching
// rows, other charts dim their non-matching elements, and an active-filter
// chip appears so the selection is never invisible. Clicking the same element
// again, or the chip, clears it.
//
// Works off the Chart.js instances already on the page (via Chart.getChart)
// and the table registry published by report-analytics.js, so pages need no
// extra wiring - any chart added later is picked up automatically.

(function () {
    'use strict';

    var active = null;                  // { label, chartId }
    var originalColors = new WeakMap(); // chart -> per-dataset colour snapshot

    function textOf(c) { return (c.textContent || '').trim(); }

    function charts() {
        if (typeof Chart === 'undefined' || !Chart.getChart) return [];
        return Array.prototype.slice.call(document.querySelectorAll('canvas'))
            .map(function (cv) { return Chart.getChart(cv); })
            .filter(Boolean);
    }

    // ------------------------------------------------------------- tables
    function applyToTables(label) {
        (window.__rptRegistry || []).forEach(function (entry) {
            var shown = 0;
            entry.rows.forEach(function (row) {
                var match = true;
                if (label) {
                    // Match on any cell - the label could sit in any column,
                    // and tables that never contain it are left untouched
                    // rather than emptied.
                    var hasCol = Array.prototype.some.call(row.cells, function (c) {
                        return textOf(c).toLowerCase() === label.toLowerCase();
                    });
                    var tableHasValue = entry.rows.some(function (r) {
                        return Array.prototype.some.call(r.cells, function (c) {
                            return textOf(c).toLowerCase() === label.toLowerCase();
                        });
                    });
                    match = tableHasValue ? hasCol : true;
                }
                row.style.display = match ? '' : 'none';
                if (match) shown++;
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

    // ------------------------------------------------------------- charts
    function snapshot(ch) {
        if (originalColors.has(ch)) return originalColors.get(ch);
        var snap = ch.data.datasets.map(function (ds) {
            return {
                bg: Array.isArray(ds.backgroundColor) ? ds.backgroundColor.slice() : ds.backgroundColor,
                bd: Array.isArray(ds.borderColor) ? ds.borderColor.slice() : ds.borderColor
            };
        });
        originalColors.set(ch, snap);
        return snap;
    }

    function dim(colour) {
        if (typeof colour !== 'string') return colour;
        if (colour.indexOf('rgba') === 0) return colour.replace(/[\d.]+\)$/, '0.16)');
        if (colour.indexOf('#') === 0) {
            var h = colour.slice(1);
            if (h.length === 3) h = h.split('').map(function (x) { return x + x; }).join('');
            var n = parseInt(h, 16);
            return 'rgba(' + ((n >> 16) & 255) + ',' + ((n >> 8) & 255) + ',' + (n & 255) + ',0.16)';
        }
        return colour;
    }

    function highlight(label) {
        charts().forEach(function (ch) {
            var snap = snapshot(ch);
            ch.data.datasets.forEach(function (ds, di) {
                var base = snap[di];
                if (!label) {
                    ds.backgroundColor = base.bg;
                    ds.borderColor = base.bd;
                    return;
                }
                var labels = ch.data.labels || [];
                var hit = labels.some(function (l) { return String(l).toLowerCase() === label.toLowerCase(); });
                if (!hit) {
                    // Chart has nothing to do with this selection - leave it alone.
                    ds.backgroundColor = base.bg;
                    ds.borderColor = base.bd;
                    return;
                }
                if (Array.isArray(base.bg)) {
                    ds.backgroundColor = base.bg.map(function (c, i) {
                        return String(labels[i]).toLowerCase() === label.toLowerCase() ? c : dim(c);
                    });
                } else {
                    ds.backgroundColor = base.bg;
                }
            });
            ch.update('none');
        });
    }

    // --------------------------------------------------------------- cards
    // Cards were previously invisible to cross-filtering: they could not
    // start a filter and did not react to one, so clicking a tile did
    // nothing and an active filter left the whole card strip unchanged.
    var CARDS = '.pb-TILE, .kd-stat, [data-xf-value]';

    function cardValue(el) {
        // Declared value first; caption text as a fallback for cards that
        // never got one. The fallback only matches where a caption happens
        // to equal a cell value, which is why the attribute exists.
        var v = el.getAttribute('data-xf-value');
        if (v && v.trim()) return v.trim();
        var cap = el.querySelector('.pb-TILE-cap, .kd-stat-label');
        return cap ? textOf(cap) : '';
    }

    function applyToCards(label) {
        document.querySelectorAll(CARDS).forEach(function (el) {
            el.classList.remove('xf-on', 'xf-off');
            if (!label) return;
            var v = cardValue(el);
            if (!v) return;
            // Selected card lifts; everything else recedes. Emphasising the
            // selection is the half Power BI does that dimming alone misses -
            // without it the user can see what was excluded but not what they
            // actually picked.
            el.classList.add(v.toLowerCase() === label.toLowerCase() ? 'xf-on' : 'xf-off');
        });
    }

    // ---------------------------------------------------------------- chip
    function renderChip() {
        var bar = document.getElementById('xfBar');
        if (!bar) {
            bar = document.createElement('div');
            bar.id = 'xfBar';
            bar.className = 'xf-bar';
            // Above the cards. The first <main> on the page is the layout's own one
            // (the sidebar's sibling), so it can't be used as the anchor.
            var anchor = document.querySelector('.pb-TILEs') || document.querySelector('.kd-grid') ||
                         document.querySelector('.page-wrap > *');
            if (anchor && anchor.parentNode) anchor.parentNode.insertBefore(bar, anchor);
        }
        if (!active) { bar.innerHTML = ''; bar.classList.remove('xf-bar-on'); return; }
        bar.classList.add('xf-bar-on');
        bar.innerHTML = '<span class="xf-cap">Filtered by</span>' +
                        '<button type="button" class="xf-chip">' + active.label +
                        '<span class="xf-x">&times;</span></button>';
        bar.querySelector('.xf-chip').onclick = function () { select(null); };
    }

    function select(label, chartId) {
        active = label ? { label: label, chartId: chartId } : null;
        applyToTables(label);
        highlight(label);
        applyToCards(label);
        renderChip();
    }

    // ---------------------------------------------------------------- wire
    function wire() {
        charts().forEach(function (ch) {
            // Marked on the canvas, not the instance: a rebuilt chart is a new
            // instance on the same canvas, and wiring it again would attach a
            // second listener - two toggles per click cancel each other out.
            if (ch.canvas.__xfWired) return;
            ch.canvas.__xfWired = true;

            ch.canvas.style.cursor = 'pointer';
            var canvas = ch.canvas;
            canvas.addEventListener('click', function (evt) {
                // Resolve the live instance: the editor can rebuild a chart on
                // this canvas (to change its type), and the old instance the
                // closure captured is destroyed by then.
                var live = Chart.getChart(canvas);
                if (!live) return;
                var hits = live.getElementsAtEventForMode(evt, 'nearest', { intersect: true }, true);
                if (!hits.length) return;
                var label = String((live.data.labels || [])[hits[0].index] || '');
                if (!label) return;
                // Clicking the current selection clears it.
                select(active && active.label === label ? null : label, live.id);
            });
        });
    }

    function wireCards() {
        // Delegated, not per-card: cards are re-rendered by the report editor
        // and the widget builder, and per-element listeners would be lost on
        // every rebuild.
        if (document.body.__xfCardsWired) return;
        document.body.__xfCardsWired = true;

        document.addEventListener('click', function (e) {
            // Edit mode owns the mouse - a click there is a drag or a text
            // edit, not a filter.
            if (document.body.classList.contains('layout-edit-mode')) return;

            var el = e.target.closest(CARDS);
            if (!el) return;
            // A card that contains a link or button: let that win.
            if (e.target.closest('a, button')) return;

            var v = cardValue(el);
            if (!v) return;
            select(active && active.label.toLowerCase() === v.toLowerCase() ? null : v, null);
        });

        document.addEventListener('keydown', function (e) {
            if (e.key === 'Escape' && active) select(null);
        });
    }

    function init() {
        // Charts and tables are built on DOMContentLoaded; wait a tick.
        setTimeout(wire, 60);
        setTimeout(wire, 400);   // catches charts created late
        wireCards();
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
    else init();
})();
