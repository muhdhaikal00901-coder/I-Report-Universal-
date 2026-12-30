/*
    Neutral "Reference" tone for cards and tiles that have nothing to be
    judged against (CardStatus.Unknown -> kd-stat-ref / st-slate / bg-slate-500).

    Injected here rather than written into wwwroot/css/tailwind/partials/,
    because those partials are a BUILD input (npm run css:build ->
    wwwroot/css/site.css) and this has to be correct on a checkout where
    nobody has run the CSS build. Add the same two rules to the partial when
    convenient; these are harmless duplicates if you do.
*/
(function () {
    'use strict';
    if (document.getElementById('misRefToneStyles')) return;

    var css =
        '.kd-stat-ref{background:linear-gradient(135deg,#475569,#64748b)}' +
        '.st-slate{background:linear-gradient(145deg,#94a3b8,#64748b 55%,#475569);' +
        'border-left-color:#64748b}';

    var tag = document.createElement('style');
    tag.id = 'misRefToneStyles';
    tag.textContent = css;
    (document.head || document.documentElement).appendChild(tag);
})();


/*
    style: header auto-hide, breadcrumb pop-up buttons, embed mode, the (i)
    details button and both pop-ups.

    Injected here for the same reason as the Reference tone above: the
    partials (01-sidebar-responsive.css, 12-expand-button.css) are a BUILD
    input, and this has to look right on a checkout where nobody has run
    the CSS build. The same rules are in those partials, so these are
    harmless duplicates once the build is run.
*/
(function () {
    'use strict';
    if (document.getElementById('misLayoutExtraStyles')) return;

    var css =
        '.topbar{transition:transform .22s ease, box-shadow .22s ease;will-change:transform;}' +
        '.topbar.topbar-hidden{transform:translateY(-105%);box-shadow:none;}' +
        '@media (prefers-reduced-motion:reduce){.topbar{transition:none;}}' +
        '.mis-crumb-row{display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:.5rem 1rem;margin-bottom:1.25rem;}' +
        '.mis-related{display:flex;flex-wrap:wrap;align-items:center;gap:.4rem;}' +
        '.mis-related-label{font-size:.68rem;font-weight:800;letter-spacing:.12em;text-transform:uppercase;color:#94a3b8;}' +
        '.mis-related-btn{display:inline-flex;align-items:center;gap:.35rem;padding:.35rem .7rem;border:1px solid #cbd5e1;border-radius:999px;background:#ffffff;font-size:.78rem;font-weight:700;color:#0f766e;cursor:pointer;}' +
        '.mis-related-btn:hover{background:#f0fdfa;border-color:#5eead4;}body.is-embed{background:#f8fafc;}' +
        'body.is-embed .app-shell > .app-main-area{margin-left:0;}body.is-embed .page-wrap{padding-top:1rem;}' +
        '.mis-vinfo-host{position:relative;}' +
        '.mis-vinfo-btn{flex:none;z-index:4;display:inline-grid;place-items:center;width:1.45rem;height:1.45rem;padding:0;border:1px solid rgba(15,23,42,0.14);border-radius:999px;background:rgba(255,255,255,0.92);color:#0f766e;box-shadow:0 1px 2px rgba(15,23,42,.08);cursor:pointer;transition:transform .12s ease, background .12s ease;}' +
        '.mis-vinfo-btn:hover{background:#ffffff;transform:scale(1.08);}' +
        '.mis-vinfo-btn:focus-visible{outline:2px solid #14b8a6;outline-offset:2px;}' +
        '.mis-vinfo-float{position:absolute;top:.55rem;right:.55rem;}.mis-vinfo-float.mis-vinfo-shift{right:2.6rem;}' +
        '.mis-vinfo-card{position:absolute;bottom:.45rem;right:.45rem;}' +
        '.kd-panel-head .mis-vinfo-btn{margin-left:.35rem;}body.layout-edit-mode .mis-vinfo-btn{display:none;}' +
        '@media print{.mis-vinfo-btn{display:none;}}' +
        '.mis-modal-backdrop{position:fixed;inset:0;z-index:10050;display:flex;align-items:center;justify-content:center;padding:1rem;background:rgba(15,23,42,0.55);backdrop-filter:blur(2px);animation:misFade .15s ease;}' +
        '@keyframes misFade{from{opacity:0;}to{opacity:1;}}' +
        '.mis-modal{display:flex;flex-direction:column;width:min(760px, 100%);max-height:90vh;overflow:hidden;border-radius:1rem;background:#ffffff;box-shadow:0 30px 80px rgba(15,23,42,.35);}' +
        '.mis-modal-wide{width:min(1240px, 100%);height:88vh;max-height:none;}' +
        '.mis-modal-head{display:flex;align-items:flex-start;justify-content:space-between;gap:1rem;padding:1rem 1.25rem;border-bottom:1px solid #e2e8f0;}' +
        '.mis-modal-eyebrow{font-size:.68rem;font-weight:800;letter-spacing:.14em;text-transform:uppercase;color:#0f766e;}' +
        '.mis-modal-title{margin-top:.15rem;font-size:1.15rem;font-weight:800;color:#0f172a;}' +
        '.mis-modal-actions{flex:none;display:flex;align-items:center;gap:.4rem;}' +
        '.mis-modal-close, .mis-modal-link{display:inline-flex;align-items:center;justify-content:center;height:2.1rem;padding:0 .7rem;border:1px solid #e2e8f0;border-radius:.6rem;background:#ffffff;font-size:.78rem;font-weight:700;color:#334155;text-decoration:none;cursor:pointer;}' +
        '.mis-modal-close{width:2.1rem;padding:0;font-size:1.2rem;line-height:1;}' +
        '.mis-modal-close:hover, .mis-modal-link:hover{background:#f1f5f9;}' +
        '.mis-modal-tabs{display:flex;gap:.25rem;padding:0 1.25rem;overflow-x:auto;border-bottom:1px solid #e2e8f0;}' +
        '.mis-modal-tab{padding:.6rem .8rem;border:0;border-bottom:2px solid transparent;background:none;white-space:nowrap;font-size:.82rem;font-weight:700;color:#64748b;cursor:pointer;}' +
        '.mis-modal-tab[aria-selected="true"]{color:#0f766e;border-bottom-color:#14b8a6;}' +
        '.mis-modal-frame-wrap{position:relative;flex:1;background:#f8fafc;}' +
        '.mis-modal-frame{position:absolute;inset:0;width:100%;height:100%;border:0;}' +
        '.mis-modal-loading{position:absolute;inset:0;display:grid;place-items:center;font-size:.85rem;color:#64748b;}' +
        '.mis-vd-body{padding:1rem 1.25rem 1.25rem;overflow-y:auto;}' +
        '.mis-vd-sec + .mis-vd-sec{margin-top:1rem;padding-top:1rem;border-top:1px dashed #e2e8f0;}' +
        '.mis-vd-sec h4{display:flex;align-items:center;gap:.5rem;margin:0 0 .5rem;font-size:.8rem;font-weight:800;letter-spacing:.04em;text-transform:uppercase;color:#334155;}' +
        '.mis-vd-num{display:inline-grid;place-items:center;width:1.35rem;height:1.35rem;border-radius:999px;background:#ccfbf1;font-size:.72rem;color:#0f766e;}' +
        '.mis-vd-text{margin:0;white-space:pre-line;font-size:.86rem;line-height:1.55;color:#334155;}' +
        '.mis-vd-pre{margin:0;padding:.65rem .8rem;border:1px solid #e2e8f0;border-radius:.6rem;background:#f8fafc;white-space:pre-wrap;word-break:break-word;font:500 .8rem/1.55 ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;color:#0f172a;}' +
        '.mis-vd-muted{font-size:.78rem;color:#94a3b8;}' +
        '.mis-vd-tablewrap{max-height:15rem;margin-top:.5rem;overflow:auto;border:1px solid #e2e8f0;border-radius:.6rem;}' +
        '.mis-vd-table{width:100%;border-collapse:collapse;font-size:.78rem;}' +
        '.mis-vd-table th, .mis-vd-table td{padding:.35rem .6rem;border-bottom:1px solid #f1f5f9;text-align:left;white-space:nowrap;}' +
        '.mis-vd-table th{position:sticky;top:0;background:#f1f5f9;font-weight:800;color:#475569;}' +
        '.mis-vd-table td.num{text-align:right;font-variant-numeric:tabular-nums;}' +
        '.mis-vd-answer{display:flex;flex-wrap:wrap;align-items:baseline;gap:.5rem;margin-top:.75rem;padding:.7rem .9rem;border:1px solid #99f6e4;border-radius:.7rem;background:linear-gradient(135deg, #f0fdfa, #ecfeff);}' +
        '.mis-vd-answer span{font-size:.7rem;font-weight:800;letter-spacing:.1em;text-transform:uppercase;color:#0f766e;}' +
        '.mis-vd-answer strong{font-size:1.05rem;color:#0f172a;}';

    var tag = document.createElement('style');
    tag.id = 'misLayoutExtraStyles';
    tag.textContent = css;
    (document.head || document.documentElement).appendChild(tag);
})();

// ==========================================================================
//  MIS KPI - site.js
//
//  The one script every page loads (Pages/Shared/_Layout.cshtml), as in the
//  template's wwwroot/js/site.js. Feature scripts that only some pages need
//  stay in their own folders under wwwroot/js/.
//
//  SECTIONS
//    1. Layout        sidebar, mobile nav, Present/View, expand-to-modal,
//                     table pager, fit-to-table modal
//    2. Font picker   the --font-ui switcher in the top bar
//    3. Language      language dropdown in the top bar (Google Translate)
//    4. Confirm       data-confirm="..." asks before a click acts
//    5. Top bar       hides while scrolling down, returns on scroll up
//    6. Page pop-ups  data-page-modal / data-page-modal-tabs open a page
//                     in a pop-up (?embed=1), and embed-mode link handling
//    7. Visual details  the (i) button on every card and chart, and the
//                     dataset / formula / calculation / answer pop-up
//
//  Each section is self-contained (its own function scope), so a section
//  can be read, changed or removed without touching the others.
// ==========================================================================


// ==========================================================================
//  1. LAYOUT  (was wwwroot/js/site.js)
// ==========================================================================

// ==========================================================================
// MIS KPI - layout behaviour (loaded by Pages/Shared/_Layout.cshtml)
//
// Runs on every page: sidebar burger/collapse, mobile navigation,
// Present/View mode toggle, active sidebar link highlight, table
// expand-to-fullscreen (charts) / fit-to-table modal with paging
// (tables), and in-page table pagination.
// Page-specific scripts live in each view's @section Scripts, and the
// feature modules (report-editor.js, report-analytics.js, ...) are loaded
// right after this file.
// ==========================================================================

(() => {
    function initSidebarBurger() {
        const btn = document.getElementById('sidebarBurger');
        const sidebar = document.getElementById('appSidebar');
        const shell = document.querySelector('.app-shell');
        if (!btn || !sidebar || !shell) return;

        const KEY = 'MIS-sidebar-collapsed';
        const isMobile = () => window.innerWidth < 1024;

        const apply = (collapsed) => {
            sidebar.classList.toggle('sidebar-collapsed', collapsed);
            shell.classList.toggle('sidebar-is-collapsed', collapsed);
            // Also on <body>: the undo/redo bar is appended to body at
            // runtime, so a sibling selector off .app-shell is unreliable.
            document.body.classList.toggle('sidebar-collapsed-body', collapsed);
            btn.setAttribute('aria-expanded', collapsed ? 'false' : 'true');
            btn.title = collapsed ? 'Expand sidebar' : 'Collapse sidebar';
        };

        // Remembered per browser, so the choice survives navigation.
        let saved = false;
        try { saved = localStorage.getItem(KEY) === '1'; } catch (e) { }
        apply(saved);

        btn.addEventListener('click', () => {
            // On mobile there is no "rail" state to collapse to - the
            // sidebar-collapsed CSS only exists at desktop widths, so
            // toggling it here used to be a silent no-op below 1024px.
            // Instead, slide the drawer fully off-screen the same way
            // the topbar "Menu" button does.
            if (isMobile()) {
                sidebar.classList.add('mobile-nav-collapsed');
                return;
            }

            const next = !sidebar.classList.contains('sidebar-collapsed');
            apply(next);
            try { localStorage.setItem(KEY, next ? '1' : '0'); } catch (e) { }
        });
    }

    function initMobileNavigation() {
        const btn = document.getElementById('mobileNavFab');
        const sidebar = document.getElementById('appSidebar');

        if (!btn || !sidebar) return;

        const isMobile = () => window.innerWidth < 1024;

        const apply = (collapsed) => {
            if (!isMobile()) {
                sidebar.classList.remove('mobile-nav-collapsed');
                btn.setAttribute('aria-expanded', 'true');
                btn.setAttribute('aria-label', 'Close menu');
                return;
            }

            sidebar.classList.toggle('mobile-nav-collapsed', collapsed);

            btn.setAttribute(
                'aria-expanded',
                collapsed ? 'false' : 'true'
            );

            btn.setAttribute('aria-label', collapsed ? 'Open menu' : 'Close menu');
        };

        /* Start with the sidebar open on desktop,
           closed on mobile. */
        apply(isMobile());

        btn.addEventListener('click', () => {
            if (!isMobile()) return;

            const isCollapsed =
                sidebar.classList.contains('mobile-nav-collapsed');

            apply(!isCollapsed);
        });

        /* Close the drawer after selecting a page on mobile. */
        sidebar.querySelectorAll('a').forEach(link => {
            link.addEventListener('click', () => {
                if (isMobile()) {
                    apply(true);
                }
            });
        });

        window.addEventListener('resize', () => {
            if (isMobile()) {
                if (!sidebar.classList.contains('mobile-nav-collapsed')) {
                    apply(false);
                }
            } else {
                sidebar.classList.remove('mobile-nav-collapsed');
                btn.setAttribute('aria-expanded', 'true');
                btn.setAttribute('aria-label', 'Close menu');
            }
        });
    }

    // icons for the Present button (screen = start presenting, eye = back to normal view)
    const ICON_PRESENT = '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M2 3h20"/><path d="M21 3v11a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V3"/><path d="m7 21 5-5 5 5"/></svg>';
    const ICON_VIEW = '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M2 12s3-7 10-7 10 7 10 7-3 7-10 7-10-7-10-7Z"/><circle cx="12" cy="12" r="3"/></svg>';

    function initPresentationMode() {
        const btn = document.getElementById('presentationModeBtn');
        if (!btn) return;
        const key = 'MIS-presentation-mode';
        const apply = (on) => {
            document.body.classList.toggle('present-mode', on);
            btn.innerHTML = on ? ICON_VIEW : ICON_PRESENT;
            btn.setAttribute('aria-label', on ? 'View' : 'Present');
            btn.setAttribute('aria-pressed', on ? 'true' : 'false');
            btn.title = on ? 'Exit presenting mode' : 'Enter presenting mode';
        };

        // Presentation mode is intentionally session-only. Older versions
        // persisted this flag in localStorage, which could make the
        // navigation sidebar appear permanently missing on the next visit.
        localStorage.removeItem(key);
        apply(false);
        btn.addEventListener('click', () => apply(!document.body.classList.contains('present-mode')));
    }



    // ------------------------------------------------------- expand icons
    // Four arrows out / four arrows in, drawn as inline SVG so they inherit
    // the button's colour and scale with it.
    //
    // Defined here rather than in each page's markup because fourteen
    // separate buttons already existed with a hard-coded arrow glyph in them.
    // Normalising the icon in one place means every expand button in the
    // product - the six dashboards, the shared partials, KPI Data, Data
    // Explorer, Custom Data, Model View, and anything added later - shows the
    // same thing without touching any of that markup.
    const SVG_OPEN = '<svg viewBox="0 0 24 24" width="14" height="14" fill="none" ' +
        'stroke="currentColor" stroke-width="2" stroke-linecap="round" ' +
        'stroke-linejoin="round" aria-hidden="true">' +
        '<path d="m21 21-6-6m6 6v-4.8m0 4.8h-4.8"/>' +
        '<path d="M3 16.2V21m0 0h4.8M3 21l6-6"/>' +
        '<path d="M21 7.8V3m0 0h-4.8M21 3l-6 6"/>' +
        '<path d="M3 7.8V3m0 0h4.8M3 3l6 6"/></svg>';

    const SVG_CLOSE = '<svg viewBox="0 0 24 24" width="14" height="14" fill="none" ' +
        'stroke="currentColor" stroke-width="2" stroke-linecap="round" ' +
        'stroke-linejoin="round" aria-hidden="true">' +
        '<path d="m15 15 6 6m-6-6v4.8m0-4.8h4.8"/>' +
        '<path d="M9 19.8V15m0 0H4.2M9 15l-6 6"/>' +
        '<path d="M15 4.2V9m0 0h4.8M15 9l6-6"/>' +
        '<path d="M9 4.2V9m0 0H4.2M9 9 3 3"/></svg>';

    /** Puts the expand icon on every expand button, replacing whatever glyph
     *  the markup shipped with. Safe to run repeatedly. */
    function normaliseExpandIcons(scope) {
        (scope || document)
            .querySelectorAll('[data-expand-widget], [data-expand-target]')
            .forEach(btn => {
                if (btn.dataset.iconSet === '1') return;
                btn.dataset.iconSet = '1';
                btn.innerHTML = SVG_OPEN;
                btn.classList.add('kd-expand-icon');
            });
    }

    // ------------------------------------------------------- auto-expand
    // Expand used to be opt-in: every button was written into the markup by
    // hand, so anything the page built at runtime - a widget created in the
    // builder, a chart or table rendered by script - was born without one and
    // silently could not be enlarged.
    //
    // This adds the button instead of requiring it. Anything matching
    // EXPANDABLE gets one automatically, now and whenever new nodes appear,
    // so a visual added later is expandable the moment it exists.
    //
    // Markup that already carries its own expand button keeps it: the toolbar
    // buttons on KPI Data, Data Explorer, Custom Data and Model View are
    // positioned deliberately and are left alone.
    const EXPANDABLE = '.kd-panel, .dash-widget, [data-mv-table]';

    function autoExpandButtons(scope) {
        (scope || document).querySelectorAll(EXPANDABLE).forEach(el => {
            // Opt-out for editors, where a modal would hide the controls the
            // user is editing with.
            if (el.hasAttribute('data-no-expand')) return;
            if (el.closest('[data-no-expand]') && el.closest('[data-no-expand]') !== el) return;

            // Already has one - either hand-written or added by a previous run.
            if (el.querySelector(':scope > .kd-panel-expand')) return;
            if (el.querySelector('[data-expand-widget], [data-expand-target]')) return;

            // Nothing worth enlarging.
            if (!el.querySelector('canvas, table, .pb-chart')) return;

            if (!el.id) {
                const wid = el.getAttribute('data-widget-id');
                el.id = 'panel-' + (wid || Math.random().toString(36).slice(2, 9));
            }

            const btn = document.createElement('button');
            btn.type = 'button';
            btn.className = 'kd-panel-expand';
            btn.setAttribute('data-expand-widget', el.id);
            btn.setAttribute('aria-label', 'Expand');
            btn.title = 'Expand';
            btn.innerHTML = SVG_OPEN;
            btn.dataset.iconSet = '1';
            btn.classList.add('kd-expand-icon');

            // Into the panel header when there is one, so it lines up with the
            // title; otherwise absolutely positioned against the panel itself.
            const head = el.querySelector(':scope > .kd-panel-head');
            if (head) {
                head.appendChild(btn);
            } else {
                btn.classList.add('kd-panel-expand-float');
                el.appendChild(btn);
            }
        });
    }

    function watchForNewVisuals() {
        if (document.body.__autoExpandWatching) return;
        document.body.__autoExpandWatching = true;

        let queued = false;
        new MutationObserver(() => {
            // Batched: the builder can insert a whole grid of widgets in one
            // go, and decorating on every mutation would run dozens of times
            // for a single render.
            if (queued) return;
            queued = true;
            requestAnimationFrame(() => {
                queued = false;
                autoExpandButtons(document);
                normaliseExpandIcons(document);
            });
        }).observe(document.body, { childList: true, subtree: true });
    }


    // ------------------------------------------------- expanded-view details
    //
    // Expanding a visual used to show the same picture, larger. The question
    // anyone actually asks at that point is "where does this number come
    // from", and nothing on screen answered it: the dataset, the fields, the
    // summarisation and the filter were all only visible to whoever built it.
    //
    // Four sources, used together because no single one covers every visual:
    //   data-visual-meta   - the saved row behind a builder-made visual
    //                        (_DashboardWidget.cshtml serialises it)
    //   data-kpi-*         - target, basis, weight and so on, already on the
    //                        built-in dashboard tiles
    //   data-calc-*        - a calculation typed over a tile in the report
    //                        editor, including its worked arithmetic
    //   the DOM itself     - the live Chart.js instance and any table, which
    //                        is all there is to go on for a built-in panel
    //
    // Anything absent is simply left out; a visual with nothing to report gets
    // no panel rather than an empty one.

    const DETAILS_CLASS = 'visual-expand-details';

    function escapeText(value) {
        const node = document.createElement('div');
        node.textContent = String(value);
        return node.innerHTML;
    }

    function line(label, value, mono) {
        if (value === null || value === undefined || value === '') return '';
        return '<div class="ved-line"><span class="ved-key">' + escapeText(label) + '</span>'
            + '<span class="ved-val' + (mono ? ' ved-mono' : '') + '">' + escapeText(value) + '</span></div>';
    }

    // The saved row behind a builder-made visual, already written out as
    // prose by VisualExplanation on the server. Rendering it here rather than
    // assembling the wording in JavaScript keeps one account of a visual, not
    // two that can disagree.
    function metaSection(host) {
        const raw = host && host.getAttribute('data-visual-meta');
        if (!raw) return '';

        let meta;
        try { meta = JSON.parse(raw); } catch { return ''; }

        const variables = (meta.Variables || []).map(v => {
            const how = v.How ? ' <span class="ved-how">' + escapeText(v.How) + '</span>' : '';
            // A calculated column is the relationship a reader is least likely
            // to know - they will go looking for it in the sheet and not find it.
            const from = v.Derivation
                ? '<span class="ved-from">= ' + escapeText(v.Derivation) + '</span>'
                : '';
            return '<li><span class="ved-role">' + escapeText(v.Role) + '</span>'
                + '<span class="ved-name">' + escapeText(v.Name) + '</span>' + how + from + '</li>';
        }).join('');

        // Findings first: what the numbers say. The configuration is reported
        // underneath, because a reader standing in front of the chart can
        // already see how it was built.
        const findings = (meta.Findings || []).map(f => '<li>' + escapeText(f) + '</li>').join('');

        return (findings
            ? '<div class="ved-line"><span class="ved-key">What this shows</span>'
            + '<ul class="ved-findings">' + findings + '</ul></div>'
            : '')
            + line('Formula', meta.Formula, true)
            + line('How it is built', meta.Relationship)
            + (variables ? '<div class="ved-line"><span class="ved-key">Variables</span>'
                + '<ul class="ved-vars">' + variables + '</ul></div>' : '')
            + line('Data', meta.Data)
            + line('Saved', meta.Provenance);
    }

    // A calculation typed over a built-in tile with the report editor.
    function calcSection(host) {
        if (!host) return '';
        const desc = host.getAttribute('data-calc-desc') || '';
        const source = host.getAttribute('data-calc-source') || '';
        const work = host.getAttribute('data-calc-work') || '';

        let html = line('Formula', desc, true) + line('Data', source);

        if (work) {
            html += '<div class="ved-line"><span class="ved-key">Worked through</span>'
                + '<pre class="ved-work">' + escapeText(work) + '</pre></div>';
        }

        return html;
    }

    // The KPI definition already carried on the built-in dashboard tiles.
    function kpiSection(host) {
        if (!host) return '';
        const get = name => host.getAttribute('data-kpi-' + name) || '';

        const facts = [
            get('focus') && 'focus ' + get('focus'),
            get('target') && 'target ' + get('target'),
            get('priority') && 'priority ' + get('priority'),
            get('weight') && 'weighting ' + get('weight')
        ].filter(Boolean).join(' \u00b7 ');

        return line('KPI', get('id'))
            + line('Measured from', get('basis'))
            + line('Definition', facts)
            + line('Live', get('live') ? 'Recalculated from imported data on every load' : '');
    }

    // All there is to go on for a built-in panel, which has no saved row.
    function domSection(target, haveMeta) {
        if (haveMeta) return '';

        let html = '';
        const canvas = target.querySelector('canvas');

        if (canvas && typeof Chart !== 'undefined') {
            const chart = Chart.getChart(canvas);
            if (chart) {
                const sets = chart.data.datasets || [];
                const names = sets.map((d, i) => d.label || ('Series ' + (i + 1))).join(', ');

                html += line('In short',
                    (chart.data.labels || []).length + ' categories drawn as a ' + chart.config.type
                    + ' chart, ' + sets.length + (sets.length === 1 ? ' series' : ' series'));
                html += line('Variables', names);

                const total = sets.reduce((sum, d) =>
                    sum + (d.data || []).reduce((n, v) =>
                        n + (typeof v === 'number' ? v : (v && typeof v.y === 'number' ? v.y : 0)), 0), 0);

                if (Number.isFinite(total) && total !== 0) {
                    html += line('Data', 'totals ' + total.toLocaleString(undefined, { maximumFractionDigits: 2 })
                        + ' across all series');
                }
            }
        }

        const table = target.querySelector('table');
        if (table) {
            html += line('Data', table.querySelectorAll('tbody tr').length.toLocaleString()
                + ' rows \u00d7 ' + table.querySelectorAll('thead th').length + ' columns');
        }

        // Said plainly rather than left blank: this panel is thin because the
        // visual is built into the page, not because the details are missing.
        if (html) {
            html += line('Note', 'Built into the page rather than saved as a visual, so there is no stored definition to show.');
        }

        return html;
    }

    function buildDetails(target) {
        const metaHost = target.closest('[data-visual-meta]') || target.querySelector('[data-visual-meta]');
        const kpiHost = target.closest('[data-kpi-id], [data-kpi-basis]');
        const calcHost = target.closest('[data-calc-desc]') || target.querySelector('[data-calc-desc]');

        const html = metaSection(metaHost)
            + calcSection(calcHost)
            + kpiSection(kpiHost)
            + domSection(target, !!metaHost);

        if (!html) return null;

        const panel = document.createElement('section');
        panel.className = DETAILS_CLASS;
        panel.innerHTML = '<h4>About this visual</h4>' + html;
        return panel;
    }

    function addDetails(target) {
        removeDetails();
        const panel = buildDetails(target);
        if (panel) target.appendChild(panel);
    }

    function removeDetails() {
        document.querySelectorAll('.' + DETAILS_CLASS).forEach(el => el.remove());
    }

    function closeExpanded() {
        closeTableView();
        removeDetails();
        document.querySelectorAll('.visual-expanded, .table-expanded').forEach(el => el.classList.remove('visual-expanded', 'table-expanded'));
        document.querySelector('.visual-expand-overlay')?.remove();
        document.body.classList.remove('overflow-hidden');
        document.querySelectorAll('[data-expand-widget], [data-expand-target]').forEach(btn => {
            btn.innerHTML = SVG_OPEN;
            btn.setAttribute('aria-label', 'Expand');
            btn.title = 'Expand';
        });
        // Shrinking back down: give charts inside the closed widgets a chance
        // to snap back to their normal in-page size.
        resizeChartsIn(document);
    }

    // Finds any Chart.js instances living inside `scope` and asks them to
    // recompute their canvas size. Chart.js only does this automatically via
    // ResizeObserver, which can miss a size change driven purely by toggling
    // a CSS class (no window resize event fires), so we nudge it manually.
    function resizeChartsIn(scope) {
        if (typeof Chart === 'undefined') return;
        scope.querySelectorAll('canvas').forEach(cv => {
            const chart = Chart.getChart(cv);
            if (chart) chart.resize();
        });
    }

    document.addEventListener('DOMContentLoaded', () => {
        // Run each initializer on its own so an error on one page (e.g. a
        // missing element) can never stop the sidebar from being set up.
        [
            initSidebarBurger,
            initMobileNavigation,
            initPresentationMode,
            highlightActiveSidebarPage,
            prepareTableExpansion,
            prepareTablePagination,
            autoExpandButtons,
            normaliseExpandIcons,
            watchForNewVisuals
        ].forEach(fn => {
            try { fn(); } catch (err) { console.error('[layout] ' + fn.name + ' failed:', err); }
        });
    });

    function highlightActiveSidebarPage() {
        const currentPath = normalizePath(window.location.pathname);
        // sidebar highlight: the tab a page is on (?view=). Two links can share
        // one page - Activity Logs and Log Summary are both /Log/Index, on the
        // Sessions and By User tabs - so the path alone cannot pick one.
        const currentView = (new URLSearchParams(window.location.search).get('view') || '').toLowerCase();
        const links = document.querySelectorAll('aside nav a.sidebar-link');
        let activeLink = null;      // same page AND same tab
        let pageMatch = null;       // same page, first link for it

        links.forEach(link => {
            const href = link.getAttribute('href');
            if (!href) return;

            let url;
            try {
                url = new URL(href, window.location.origin);
            } catch {
                return;
            }

            if (normalizePath(url.pathname) !== currentPath) return;

            const linkView = (url.searchParams.get('view') || '').toLowerCase();
            if (!pageMatch) pageMatch = link;
            if (linkView === currentView) activeLink = link;
        });

        // sidebar highlight: a tab no link names (e.g. ?view=sessions typed by
        // hand) falls back to the page's first link.
        activeLink = activeLink || pageMatch;

        if (!activeLink) return;

        activeLink.classList.add('sidebar-link-active');
        activeLink.setAttribute('aria-current', 'page');

        const section = activeLink.closest('details');
        if (section) {
            section.open = true;
            section.classList.add('sidebar-section-active');
        }
    }

    function normalizePath(path) {
        if (!path) return '/';
        const normalized = path.replace(/\\+/g, '/').replace(/\/$/, '');
        return normalized || '/';
    }

    document.addEventListener('click', event => {
        const button = event.target.closest('[data-expand-widget], [data-expand-target]');
        if (button) {
            const id = button.dataset.expandWidget || button.dataset.expandTarget;
            const target = document.getElementById(id);
            if (!target) return;
            if (target.classList.contains('visual-expanded') || target.classList.contains('table-expanded')) {
                closeExpanded();
                return;
            }
            const overlay = document.createElement('div');
            overlay.className = 'visual-expand-overlay';
            overlay.addEventListener('click', closeExpanded);
            document.body.appendChild(overlay);
            target.classList.add(button.dataset.expandWidget ? 'visual-expanded' : 'table-expanded');
            button.innerHTML = SVG_CLOSE;
            button.setAttribute('aria-label', 'Collapse');
            button.title = 'Collapse';
            document.body.classList.add('overflow-hidden');

            // A table is fitted straight away, in the same frame as the
            // expand, so it never flashes at full-screen height first. It
            // gets no details panel - see EXPANDED TABLE VIEW.
            if (isTableView(target)) {
                openTableView(target);
                return;
            }

            // Growing to overlay size: wait a frame for the class/CSS change
            // to actually apply, then resize any chart canvas inside it. The
            // details panel is added in the same frame, after the chart has its
            // final size, so the figures it reads off the chart are the drawn ones.
            requestAnimationFrame(() => {
                resizeChartsIn(target);
                addDetails(target);
            });
            return;
        }


        const image = event.target.closest('img[data-expand-image], img.js-expandable-image');
        if (image) {
            const lightbox = document.createElement('div');
            lightbox.className = 'image-lightbox';
            const copy = image.cloneNode(true);
            copy.className = '';
            lightbox.appendChild(copy);
            lightbox.addEventListener('click', () => lightbox.remove());
            document.body.appendChild(lightbox);
        }
    });

    // ======================================================================
    //  TABLE PAGER
    //
    //  One pager per table, in one of two modes:
    //    'page' - in the page itself: 15 or 20 rows a page, for any table
    //             over 20 rows (unchanged from before).
    //    'fit'  - in an expanded modal: as many rows as fit the screen, so
    //             a long table pages instead of scrolling (see TABLE VIEW).
    //
    //  Rows off the current page are hidden with the .pg-hidden CLASS, never
    //  with style.display. Filters (report-analytics.js, cross-filter.js) and
    //  grouping already hide rows through style.display, and the Total row
    //  averages whatever style.display leaves visible. The old pager also
    //  wrote style.display, so a filter could re-show rows the pager had
    //  hidden and the two fought over the same rows. Keeping them apart: a
    //  filter narrows the rows, the pager pages through what is left, and the
    //  Total still covers every filtered row - not just the page on screen.
    // ======================================================================
    const PG_HIDDEN = 'pg-hidden';
    const PG_BAR_OFF = 'pg-bar-off';
    const PAGE_THRESHOLD = 20;
    const pagers = new WeakMap();

    // Rows the pager may page through: what the filters left visible.
    // A colspan row ("No data" and similar) is never paged away.
    function pageableRows(table) {
        const body = table.tBodies[0];
        if (!body) return [];
        return Array.from(body.rows).filter(row =>
            row.style.display !== 'none' && !row.querySelector('[colspan]'));
    }

    function createPager(table) {
        const bar = document.createElement('div');
        bar.className = 'table-pager flex flex-wrap items-center justify-between gap-3 border-t border-slate-200 bg-white px-4 py-3 text-sm';

        const p = { table, bar, page: 1, pages: 1, size: 15, mode: 'page', observer: null, onChange: null };

        // Bound once on the bar, not re-bound on every render.
        bar.addEventListener('click', event => {
            if (event.target.closest('.table-prev') && p.page > 1) { p.page--; renderPager(p); }
            if (event.target.closest('.table-next') && p.page < p.pages) { p.page++; renderPager(p); }
        });
        bar.addEventListener('change', event => {
            if (!event.target.closest('.table-page-size')) return;
            p.size = Number(event.target.value) || 15;
            p.page = 1;
            renderPager(p);
        });

        // Re-page whenever something else changes which rows are visible: a
        // filter, a group opening, a re-sort. renderPager only touches
        // classes, so it never re-triggers this observer.
        let queued = false;
        p.observer = new MutationObserver(() => {
            if (queued) return;
            queued = true;
            requestAnimationFrame(() => {
                queued = false;
                (p.onChange || renderPager)(p);
            });
        });
        if (table.tBodies[0]) {
            p.observer.observe(table.tBodies[0], {
                childList: true, subtree: true, attributes: true, attributeFilter: ['style']
            });
        }

        pagers.set(table, p);
        return p;
    }

    function renderPager(p) {
        const body = p.table.tBodies[0];
        if (!body) return;

        Array.from(body.rows).forEach(row => row.classList.remove(PG_HIDDEN));

        const rows = pageableRows(p.table);
        const size = Math.max(1, p.size);
        p.pages = Math.max(1, Math.ceil(rows.length / size));
        p.page = Math.min(Math.max(1, p.page), p.pages);

        const start = (p.page - 1) * size;
        rows.forEach((row, i) => {
            if (i < start || i >= start + size) row.classList.add(PG_HIDDEN);
        });

        const needed = rows.length > size;
        p.bar.classList.toggle(PG_BAR_OFF, !needed);
        if (!needed) return;

        const from = start + 1;
        const to = Math.min(start + size, rows.length);

        // In the page the reader picks 15 or 20; in the modal the screen
        // decides, so the picker would only offer a wrong answer.
        const sizePicker = p.mode === 'page' ? `
                                <label class="text-xs font-bold text-slate-500">Rows</label>
                                <select class="table-page-size rounded-lg border border-slate-300 bg-white px-2 py-1.5 text-xs font-bold text-slate-700">
                                    <option value="15" ${p.size === 15 ? 'selected' : ''}>15</option>
                                    <option value="20" ${p.size === 20 ? 'selected' : ''}>20</option>
                                </select>` : '';

        p.bar.innerHTML = `
                            <div class="text-slate-500">Showing <b>${from}–${to}</b> of <b>${rows.length}</b></div>
                            <div class="flex items-center gap-2">${sizePicker}
                                <button type="button" class="table-prev rounded-lg border border-slate-300 px-3 py-1.5 text-xs font-bold hover:bg-slate-50 disabled:opacity-40" ${p.page <= 1 ? 'disabled' : ''}>Previous</button>
                                <span class="table-page-label text-xs font-bold text-slate-600">${p.page} / ${p.pages}</span>
                                <button type="button" class="table-next rounded-lg border border-slate-300 px-3 py-1.5 text-xs font-bold hover:bg-slate-50 disabled:opacity-40" ${p.page >= p.pages ? 'disabled' : ''}>Next</button>
                            </div>`;
    }

    // In-page pagination for long tables - same threshold and page sizes as
    // before. The bar goes under the table's wrapper, as before.
    function prepareTablePagination() {
        document.querySelectorAll('table').forEach(table => {
            if (table.dataset.paginationPrepared === 'true') return;
            table.dataset.paginationPrepared = 'true';

            if (!table.tBodies[0] || pageableRows(table).length <= PAGE_THRESHOLD) return;

            const host = table.parentElement?.parentElement || table.parentElement;
            if (!host) return;

            const p = createPager(table);
            host.appendChild(p.bar);
            renderPager(p);
        });
    }

    // ======================================================================
    //  EXPANDED TABLE VIEW
    //
    //  An expanded table is sized to the TABLE, not to the screen:
    //    - short table  -> short modal, centred, no empty white space
    //    - tall table   -> the modal grows to the screen, and instead of a
    //                      scrollbar the table pages, showing as many rows
    //                      as fit; Previous / Next move through the rest
    //
    //  No "About this visual" panel here. For a table the rows ARE the
    //  detail; the panel only said "N rows x M columns" (already in the
    //  header) and took the space the rows needed. Charts keep it.
    // ======================================================================
    let openView = null;

    function isTableView(target) {
        return !!target.querySelector('table') && !target.querySelector('canvas');
    }

    // Strict: even a 1px overflow draws a scrollbar.
    function overflows(el) {
        return el.scrollHeight > el.clientHeight;
    }

    function openTableView(target) {
        const table = target.querySelector('table');
        if (!table || !table.tBodies[0]) return;

        // The modal's direct child holding the table is the part that may
        // scroll; when the table IS the direct child, the modal scrolls.
        let scroller = table;
        while (scroller.parentElement && scroller.parentElement !== target) scroller = scroller.parentElement;
        const selfScroll = scroller === table;
        if (selfScroll) scroller = target;

        const v = { target, table, scroller, unclamped: [], collapsed: null };

        target.classList.add('xv-table');
        if (selfScroll) target.classList.add('xv-self-scroll');
        else scroller.classList.add('xv-scroll');

        // Wrappers between the scroller and the table drop the fixed heights
        // they carry in the page (max-h-[520px], .kd-table-wrap's 300px).
        for (let n = table.parentElement; n && n !== scroller && n !== target; n = n.parentElement) {
            n.classList.add('xv-unclamp');
            v.unclamped.push(n);
        }

        // A table collapsed to its preview row in the page opens in full.
        const collapsed = target.classList.contains('rpt-fx-collapsed')
            ? target : target.querySelector('.rpt-fx-collapsed');
        if (collapsed) {
            collapsed.classList.remove('rpt-fx-collapsed');
            collapsed.querySelector('.rpt-fx-bar-toggle')?.setAttribute('aria-expanded', 'true');
            v.collapsed = collapsed;
        }

        // Reuse the in-page pager if the table has one, otherwise make one
        // just for the modal and throw it away on close.
        let p = pagers.get(table);
        v.createdPager = !p;
        if (!p) p = createPager(table);

        v.saved = { mode: p.mode, size: p.size, page: p.page };
        v.barHome = p.bar.parentElement;
        v.barNext = p.bar.nextSibling;

        target.appendChild(p.bar);
        p.mode = 'fit';
        p.page = 1;
        // A filter, sort or group changes WHICH rows there are, so the
        // reader goes back to page 1 of the new set. A resize (below) only
        // changes how many fit, so it keeps their place.
        p.onChange = () => fitTable(v, true);
        v.pager = p;

        openView = v;
        fitTable(v);
    }

    // Finds the largest page that fits without a scrollbar.
    function fitTable(v, fromStart) {
        const p = v.pager;
        const scroller = v.scroller;
        const rows = pageableRows(v.table);
        const firstShown = fromStart ? 0 : (p.page - 1) * p.size;   // the reader's place

        scroller.style.minHeight = '';

        // 1. Everything on one page. If that fits, there is nothing to page
        //    and the modal simply wraps the table.
        p.size = Math.max(1, rows.length);
        p.page = 1;
        renderPager(p);
        if (!overflows(scroller)) return;

        // 2. Too tall. Start from the share of rows that is visible, then
        //    step until the last whole row that fits is on screen. Rows can
        //    differ in height (wrapped text), so this is measured, not
        //    calculated from one row.
        p.size = Math.max(1, Math.floor(rows.length * scroller.clientHeight / scroller.scrollHeight));
        renderPager(p);
        while (p.size > 1 && overflows(scroller)) { p.size--; renderPager(p); }
        while (p.size < rows.length) {
            p.size++;
            renderPager(p);
            if (overflows(scroller)) { p.size--; renderPager(p); break; }
        }

        // 3. Hold the height of a FULL page - measured now, while page 1 is
        //    on screen - so a short last page does not shrink the modal out
        //    from under the Next button.
        scroller.style.minHeight = scroller.clientHeight + 'px';

        p.page = Math.floor(firstShown / p.size) + 1;
        renderPager(p);
    }

    function closeTableView() {
        const v = openView;
        if (!v) return;
        openView = null;

        const p = v.pager;
        p.onChange = null;

        v.target.classList.remove('xv-table', 'xv-self-scroll');
        v.scroller.classList.remove('xv-scroll');
        v.scroller.style.minHeight = '';
        v.unclamped.forEach(n => n.classList.remove('xv-unclamp'));

        if (v.collapsed) {
            v.collapsed.classList.add('rpt-fx-collapsed');
            v.collapsed.querySelector('.rpt-fx-bar-toggle')?.setAttribute('aria-expanded', 'false');
        }

        if (v.createdPager) {
            p.observer.disconnect();
            p.bar.remove();
            Array.from(v.table.tBodies[0].rows).forEach(row => row.classList.remove(PG_HIDDEN));
            pagers.delete(v.table);
            return;
        }

        // Back to the in-page pager exactly as it was left.
        Object.assign(p, v.saved);
        if (v.barHome) {
            const next = v.barNext && v.barNext.parentNode === v.barHome ? v.barNext : null;
            v.barHome.insertBefore(p.bar, next);
        }
        renderPager(p);
    }

    // The screen decides the page size, so a new screen size re-decides it.
    let refitTimer = null;
    window.addEventListener('resize', () => {
        if (!openView) return;
        clearTimeout(refitTimer);
        refitTimer = setTimeout(() => { if (openView) fitTable(openView); }, 120);
    });

    function prepareTableExpansion() {
        document.querySelectorAll('table').forEach((table, index) => {
            if (table.closest('.dashboard-visual')) return;
            if (table.dataset.expandPrepared === 'true') return;

            const container = table.parentElement;
            if (!container) return;

            table.dataset.expandPrepared = 'true';
            const id = `expandableTable_${index}_${Date.now()}`;
            container.id = container.id || id;

            const button = document.createElement('button');
            button.type = 'button';
            button.dataset.expandTarget = container.id;
            button.className = 'absolute right-3 top-3 z-10 rounded-lg border border-slate-300 bg-white px-3 py-1.5 text-xs font-bold text-slate-700 shadow-sm hover:bg-slate-50';
            button.textContent = '\u25BC';
            button.setAttribute('aria-label', 'Expand');

            if (getComputedStyle(container).position === 'static') {
                container.classList.add('relative');
            }
            container.appendChild(button);
        });
    }

    document.addEventListener('keydown', event => {
        if (event.key === 'Escape') {
            document.querySelector('.image-lightbox')?.remove();
            closeExpanded();
        }
    });
})();


// ==========================================================================
//  2. FONT PICKER  (was wwwroot/js/site.js (font picker section))
// ==========================================================================

// Font picker: swaps the single --font-ui CSS custom property that every
// typography rule in _Layout.cshtml's <style> block reads from (see the
// "Typography system" section there). Changing the dropdown changes the
// font family everywhere at once - it does NOT touch font sizes or weights,
// those stay fixed to the design spec regardless of which font is chosen.
//
// Unlike "Edit" (deliberately session-only), a font preference is
// something the user wants to stick - so this one DOES persist across
// visits, via localStorage, until they pick something else.
//
// Inter is the base/default font: if nothing is saved yet, or the saved
// value doesn't match a known option, Inter is what applies.

(function () {
    'use strict';

    var STORAGE_KEY = 'MIS-font-family';

    var FONT_STACKS = {
        inter: "'Inter', -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, Helvetica, Arial, sans-serif",
        segoe: "'Segoe UI', Tahoma, Geneva, Verdana, sans-serif",
        ibmplex: "'IBM Plex Sans', -apple-system, BlinkMacSystemFont, 'Segoe UI', sans-serif",
        roboto: "'Roboto', -apple-system, BlinkMacSystemFont, 'Segoe UI', sans-serif",
        sourcesans: "'Source Sans 3', -apple-system, BlinkMacSystemFont, 'Segoe UI', sans-serif",
        arial: "Arial, Helvetica, sans-serif",
        tahoma: "Tahoma, Geneva, Verdana, sans-serif",
        timesnewroman: "'Times New Roman', Times, serif"
    };

    var DEFAULT_FONT = 'inter';

    function applyFont(key) {
        var stack = FONT_STACKS[key] || FONT_STACKS[DEFAULT_FONT];
        document.documentElement.style.setProperty('--font-ui', stack);
    }

    function loadSavedFont() {
        try {
            var saved = localStorage.getItem(STORAGE_KEY);
            return saved && FONT_STACKS[saved] ? saved : DEFAULT_FONT;
        } catch (e) {
            return DEFAULT_FONT;
        }
    }

    function saveFont(key) {
        try {
            localStorage.setItem(STORAGE_KEY, key);
        } catch (e) {
            // Storage unavailable (private browsing, etc.) - the font still
            // applies for this page view, it just won't carry over.
        }
    }

    function init() {
        var current = loadSavedFont();
        applyFont(current);

        var select = document.getElementById('fontPickerSelect');
        if (!select) return;

        select.value = current;
        select.addEventListener('change', function () {
            applyFont(select.value);
            saveFont(select.value);
        });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();


// ==========================================================================
//  3. LANGUAGE PICKER  (Google Translate)
// ==========================================================================

// The page text is translated by the Google Translate script. It can't touch
// text inside the charts (they are drawn on a canvas), so the chart labels
// are translated separately further down. The chosen language is kept in
// the googtrans cookie, so the next page opens in the same language.
// Google only has one English, so both English options show the original text.

(function () {
    'use strict';

    // dropdown value -> Google language code (same values as the <option>s in _Layout.cshtml)
    var LANG_CODES = {
        'en-GB': 'en',
        'en-US': 'en',
        'ms': 'ms',
        'id': 'id',
        'zh-TW': 'zh-TW',
        'zh-CN': 'zh-CN',
        'ja': 'ja',
        'ko': 'ko',
        'hi': 'hi'
    };
    var BASE_LANG = 'en';
    var PICK_KEY = 'MIS-language';

    function saveCookie(value) {
        var c = 'googtrans=' + value + '; path=/';
        document.cookie = c;
        document.cookie = c + '; domain=' + location.hostname;
    }

    function removeCookie() {
        var old = '; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/';
        document.cookie = 'googtrans=' + old;
        document.cookie = 'googtrans=' + old + '; domain=' + location.hostname;
    }

    function getCurrentLang() {
        var m = document.cookie.match(/(?:^|;\s*)googtrans=\/[^/]+\/([^;]+)/);
        return m ? decodeURIComponent(m[1]) : BASE_LANG;
    }

    function getSavedPick() {
        try { return localStorage.getItem(PICK_KEY); } catch (e) { return null; }
    }

    function savePick(value) {
        try { localStorage.setItem(PICK_KEY, value); } catch (e) { }
    }

    // Google's script calls this when it has loaded
    window.googleTranslateElementInit = function () {
        var list = [];
        Object.keys(LANG_CODES).forEach(function (key) {
            var code = LANG_CODES[key];
            if (code !== BASE_LANG && list.indexOf(code) === -1) list.push(code);
        });
        new google.translate.TranslateElement({
            pageLanguage: BASE_LANG,
            includedLanguages: list.join(','),
            autoDisplay: false
        }, 'google_translate_element');
    };

    // ---- chart labels ----
    var WORDS_KEY = 'MIS-chart-words';
    var chartLang = getCurrentLang();
    var chartWords = {};        // { lang: { 'English text': 'translation' } }
    var asked = {};             // texts already sent to Google (so we don't ask twice)
    var waiting = [];
    var running = 0;
    var redrawTimer = null;

    try { chartWords = JSON.parse(localStorage.getItem(WORDS_KEY) || '{}') || {}; } catch (e) { chartWords = {}; }

    function saveWords() {
        try { localStorage.setItem(WORDS_KEY, JSON.stringify(chartWords)); } catch (e) { }
    }

    // numbers and symbols have no letters, nothing to translate
    function hasLetters(text) {
        try { return /\p{L}/u.test(text); } catch (e) { return /[A-Za-z]/.test(text); }
    }

    function translateText(text) {
        if (chartLang === BASE_LANG || typeof text !== 'string' || !text || !hasLetters(text)) return text;

        var words = chartWords[chartLang] || (chartWords[chartLang] = {});
        if (Object.prototype.hasOwnProperty.call(words, text)) return words[text];

        var key = chartLang + '|' + text;
        if (!asked[key]) {
            asked[key] = true;
            waiting.push({ lang: chartLang, text: text });
            runQueue();
        }
        // show the English for now, the chart is redrawn when the translation arrives
        return text;
    }

    function runQueue() {
        while (running < 4 && waiting.length) {
            fetchOne(waiting.shift());
        }
    }

    function fetchOne(item) {
        running++;
        var url = 'https://translate.googleapis.com/translate_a/single?client=gtx&sl=' + BASE_LANG +
            '&tl=' + encodeURIComponent(item.lang) + '&dt=t&q=' + encodeURIComponent(item.text);

        fetch(url)
            .then(function (res) {
                if (!res.ok) throw new Error('HTTP ' + res.status);
                return res.json();
            })
            .then(function (data) {
                var parts = (data && data[0]) ? data[0] : [];
                var result = parts.map(function (p) { return p[0] || ''; }).join('');
                if (result) {
                    var words = chartWords[item.lang] || (chartWords[item.lang] = {});
                    words[item.text] = result;
                    saveWords();
                }
            })
            .catch(function () { /* keep the English text */ })
            .then(function () {
                running--;
                redrawLater();
                runQueue();
            });
    }

    function redrawCharts() {
        if (typeof Chart === 'undefined' || !Chart.getChart) return;
        var canvases = document.querySelectorAll('canvas');
        for (var i = 0; i < canvases.length; i++) {
            var chart = null;
            try { chart = Chart.getChart(canvases[i]); } catch (e) { }
            if (!chart) continue;
            try {
                // clear the cached label widths so the axes are measured again
                Object.keys(chart.scales || {}).forEach(function (id) { chart.scales[id]._longestTextCache = {}; });
                chart.update('none');
            } catch (e) { }
        }
    }

    function redrawLater() {
        clearTimeout(redrawTimer);
        redrawTimer = setTimeout(redrawCharts, 120);
    }

    // Wrap the canvas text functions so every label goes through translateText.
    // Only the drawn text changes, the chart data is left alone.
    (function hookCanvas() {
        var proto = window.CanvasRenderingContext2D && window.CanvasRenderingContext2D.prototype;
        if (!proto || proto.__chartTextHooked) return;
        ['fillText', 'strokeText', 'measureText'].forEach(function (name) {
            var original = proto[name];
            proto[name] = function () {
                var args = Array.prototype.slice.call(arguments);
                args[0] = translateText(args[0]);
                return original.apply(this, args);
            };
        });
        proto.__chartTextHooked = true;
    })();

    window.addEventListener('load', function () {
        if (chartLang !== BASE_LANG) redrawLater();
    });

    // ---- dropdown ----
    function changeLanguage(code) {
        if (code === BASE_LANG) {
            removeCookie();
            location.reload();
            return;
        }
        saveCookie('/' + BASE_LANG + '/' + code);
        chartLang = code;
        redrawLater();

        var combo = document.querySelector('select.goog-te-combo');
        if (combo) {
            combo.value = code;
            combo.dispatchEvent(new Event('change'));
        } else {
            location.reload();   // Google script not ready yet, the cookie is used on reload
        }
    }

    function init() {
        var select = document.getElementById('languageSelect');
        if (!select) return;

        // show the language that is on now (the two English options share a code, so use the saved pick)
        var current = getCurrentLang();
        var pick = getSavedPick();
        if (pick && LANG_CODES[pick] === current) {
            select.value = pick;
        } else {
            var found = Object.keys(LANG_CODES).filter(function (k) { return LANG_CODES[k] === current; })[0];
            if (found) select.value = found;
        }

        select.addEventListener('change', function () {
            savePick(select.value);
            changeLanguage(LANG_CODES[select.value] || BASE_LANG);
        });

        var script = document.createElement('script');
        script.src = 'https://translate.google.com/translate_a/element.js?cb=googleTranslateElementInit';
        script.async = true;
        document.head.appendChild(script);
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();


// ==========================================================================
//  4. CONFIRM  (was wwwroot/js/core/site.js)
//  Previously in a file _Layout never loaded. No markup uses
//  data-confirm yet, so loading it changes nothing until one does.
// ==========================================================================

// Site-wide helper: wires any element with data-confirm to ask before it acts.
document.addEventListener('DOMContentLoaded', () => {
    document.querySelectorAll('[data-confirm]').forEach((element) => {
        element.addEventListener('click', (event) => {
            const message = element.getAttribute('data-confirm');
            if (message && !window.confirm(message)) {
                event.preventDefault();
            }
        });
    });
});


// ==========================================================================
//  5. TOP BAR - hide on scroll down, show on scroll up
// ==========================================================================
//
// The header is sticky, so on a long dashboard it permanently took ~80px
// off the top of the screen. It now slides away as soon as the reader
// scrolls down and is back on the first scroll up. It also comes back when:
//   - the page is near the top,
//   - anything inside it has keyboard focus (a dropdown is open),
//   - the mouse touches the top edge of the window.
// Transform only, so nothing on the page moves when it hides.
// Styles: wwwroot/css/tailwind/partials/01-sidebar-responsive.css

(function () {
    'use strict';

    function init() {
        // header: find the top bar (skipped inside a pop-up)
        var bar = document.querySelector('header.topbar');
        if (!bar || document.body.classList.contains('is-embed')) return;

        // header: settings
        var TOP_ZONE = 80;      // always shown above this scroll position
        var JITTER = 6;         // ignore tiny scroll wobbles
        var last = window.scrollY || 0;
        var queued = false;

        // header: show / hide
        function show() { bar.classList.remove('topbar-hidden'); }
        function hide() {
            if (bar.contains(document.activeElement)) return;   // a dropdown is open
            bar.classList.add('topbar-hidden');
        }

        // header: decide show or hide from scroll direction
        function update() {
            queued = false;
            var y = window.scrollY || 0;
            var dy = y - last;
            if (y <= TOP_ZONE) show();
            else if (dy > JITTER) hide();
            else if (dy < -JITTER) show();
            if (Math.abs(dy) > JITTER || y <= TOP_ZONE) last = y;
        }

        // header: on scroll
        window.addEventListener('scroll', function () {
            if (queued) return;
            queued = true;
            requestAnimationFrame(update);
        }, { passive: true });

        // header: keep visible while a dropdown is used
        bar.addEventListener('focusin', show);
        // header: mouse at the top edge brings it back
        document.addEventListener('mousemove', function (e) {
            if (e.clientY <= 10) show();
        }, { passive: true });
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
    else init();
})();


// ==========================================================================
//  6. PAGE POP-UPS
// ==========================================================================
//
// Several pages no longer have a sidebar entry: they open as a pop-up from
// the page they belong with (see the "related" buttons in _Layout.cshtml)
// or from the Help button at the bottom of the sidebar.
//
//   data-page-modal="/Templates/Index" data-page-modal-title="Templates"
//   data-page-modal-tabs='[{"label":"Get started","url":"/Help/Guide"}, ...]'
//
// The pop-up is an iframe of the real page with ?embed=1, which the layout
// renders without its sidebar, top bar or breadcrumb. An iframe rather
// than fetched HTML because these pages run their own scripts, and pasting
// a page's markup into another page silently leaves those scripts dead.
//
// Inside the pop-up (body.is-embed): a link to the same page stays in the
// pop-up, a link anywhere else opens in the main window, and a form that
// posts submits to the main window so its result is not stuck in a frame.
// Styles: wwwroot/css/tailwind/partials/12-expand-button.css (.mis-modal*)

(function () {
    'use strict';

    // pop-up: add ?embed=1 to a URL
    function withEmbed(url) {
        try {
            var u = new URL(url, window.location.origin);
            u.searchParams.set('embed', '1');
            return u.pathname + u.search + u.hash;
        } catch (e) { return url; }
    }

    // pop-up: remove ?embed=1 (for "Open full page")
    function withoutEmbed(url) {
        try {
            var u = new URL(url, window.location.origin);
            u.searchParams.delete('embed');
            return u.pathname + u.search + u.hash;
        } catch (e) { return url; }
    }

    function esc(v) {
        var d = document.createElement('div');
        d.textContent = v == null ? '' : String(v);
        return d.innerHTML;
    }

    // ------------------------------------------------------------ host side
    // pop-up: the one open pop-up
    var open = null;

    // pop-up: close
    function close() {
        if (!open) return;
        open.backdrop.remove();
        document.body.classList.remove('overflow-hidden');
        document.removeEventListener('keydown', onKey, true);
        if (open.returnFocus && open.returnFocus.focus) open.returnFocus.focus();
        open = null;
    }

    // pop-up: Esc closes
    function onKey(e) {
        if (e.key === 'Escape') { e.preventDefault(); close(); }
    }

    // pop-up: switch tab
    function showTab(i) {
        if (!open) return;
        var tab = open.tabs[i];
        if (!tab) return;
        open.index = i;
        open.loading.style.display = '';
        open.frame.src = withEmbed(tab.url);
        open.full.href = withoutEmbed(tab.url);
        open.titleEl.textContent = open.title || tab.label;
        open.tabButtons.forEach(function (b, n) { b.setAttribute('aria-selected', n === i ? 'true' : 'false'); });
    }

    // pop-up: open (builds the frame, tabs and iframe)
    function openPageModal(tabs, title, trigger) {
        close();
        tabs = (tabs || []).filter(function (t) { return t && t.url; });
        if (!tabs.length) return;

        var backdrop = document.createElement('div');
        backdrop.className = 'mis-modal-backdrop';
        backdrop.innerHTML =
            '<div class="mis-modal mis-modal-wide" role="dialog" aria-modal="true" aria-labelledby="misPageModalTitle">' +
            '  <div class="mis-modal-head">' +
            '    <div><div class="mis-modal-eyebrow">I-Report</div>' +
            '      <div class="mis-modal-title" id="misPageModalTitle"></div></div>' +
            '    <div class="mis-modal-actions">' +
            '      <a class="mis-modal-link" data-full href="#" title="Open as a full page">Open full page</a>' +
            '      <button type="button" class="mis-modal-close" aria-label="Close" title="Close (Esc)">&times;</button>' +
            '    </div>' +
            '  </div>' +
            (tabs.length > 1
                ? '<div class="mis-modal-tabs" role="tablist">' + tabs.map(function (t, i) {
                    return '<button type="button" class="mis-modal-tab" role="tab" data-tab="' + i + '">' + esc(t.label) + '</button>';
                }).join('') + '</div>'
                : '') +
            '  <div class="mis-modal-frame-wrap">' +
            '    <div class="mis-modal-loading">Loading\u2026</div>' +
            '    <iframe class="mis-modal-frame" title="' + esc(title || tabs[0].label) + '"></iframe>' +
            '  </div>' +
            '</div>';

        document.body.appendChild(backdrop);
        document.body.classList.add('overflow-hidden');

        open = {
            backdrop: backdrop,
            tabs: tabs,
            title: tabs.length > 1 ? (title || '') : (title || tabs[0].label),
            index: 0,
            frame: backdrop.querySelector('iframe'),
            loading: backdrop.querySelector('.mis-modal-loading'),
            full: backdrop.querySelector('[data-full]'),
            titleEl: backdrop.querySelector('.mis-modal-title'),
            tabButtons: Array.prototype.slice.call(backdrop.querySelectorAll('.mis-modal-tab')),
            returnFocus: trigger || document.activeElement
        };

        open.frame.addEventListener('load', function () {
            if (open) open.loading.style.display = 'none';
        });
        backdrop.addEventListener('click', function (e) {
            if (e.target === backdrop) close();
        });
        backdrop.querySelector('.mis-modal-close').addEventListener('click', close);
        open.tabButtons.forEach(function (b) {
            b.addEventListener('click', function () { showTab(+b.getAttribute('data-tab')); });
        });
        document.addEventListener('keydown', onKey, true);

        showTab(0);
        backdrop.querySelector('.mis-modal-close').focus();
    }

    // pop-up: public API
    window.MisPageModal = { open: openPageModal, close: close };

    document.addEventListener('click', function (e) {
        // pop-up: click on any data-page-modal button
        var t = e.target.closest && e.target.closest('[data-page-modal], [data-page-modal-tabs]');
        if (!t) return;
        e.preventDefault();

        var tabs = [];
        var raw = t.getAttribute('data-page-modal-tabs');
        if (raw) {
            try { tabs = JSON.parse(raw) || []; } catch (err) { tabs = []; }
        } else {
            tabs = [{ label: t.getAttribute('data-page-modal-title') || t.textContent.trim(), url: t.getAttribute('data-page-modal') }];
        }
        openPageModal(tabs, t.getAttribute('data-page-modal-title') || '', t);
    });

    // Esc pressed inside the pop-up's page closes the pop-up too.
    // pop-up: Esc inside the pop-up page closes it
    window.addEventListener('message', function (e) {
        if (e.origin !== window.location.origin) return;
        if (e.data && e.data.misCloseModal) close();
    });

    // ----------------------------------------------------------- embed side
    // embed: behaviour of a page shown inside a pop-up
    function initEmbed() {
        if (!document.body.classList.contains('is-embed')) return;

        document.addEventListener('keydown', function (e) {
            if (e.key !== 'Escape' || window.parent === window) return;
            try { window.parent.postMessage({ misCloseModal: true }, window.location.origin); } catch (err) { }
        });

        document.addEventListener('click', function (e) {
            // embed: same page stays in the pop-up, other pages open in the main window
            var a = e.target.closest && e.target.closest('a[href]');
            if (!a || e.defaultPrevented) return;
            if (a.target && a.target !== '_self') return;
            if (a.hasAttribute('download')) return;

            var href = a.getAttribute('href') || '';
            if (!href || href.charAt(0) === '#' || /^(javascript|mailto|tel):/i.test(href)) return;

            var url;
            try { url = new URL(a.href, window.location.href); } catch (err) { return; }
            if (url.origin !== window.location.origin) { a.target = '_blank'; return; }

            if (url.pathname.toLowerCase() === window.location.pathname.toLowerCase()) {
                // Same page (a section, a filter): stay inside the pop-up.
                url.searchParams.set('embed', '1');
                a.href = url.pathname + url.search + url.hash;
            } else {
                // Another page: that belongs in the main window.
                a.target = '_top';
            }
        }, true);

        // embed: forms
        Array.prototype.forEach.call(document.forms, function (f) {
            var method = (f.getAttribute('method') || 'get').toLowerCase();
            if (method === 'get') {
                if (!f.querySelector('input[name="embed"]')) {
                    var h = document.createElement('input');
                    h.type = 'hidden'; h.name = 'embed'; h.value = '1';
                    f.appendChild(h);
                }
            } else if (!f.target) {
                f.target = '_top';
            }
        });
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', initEmbed);
    else initEmbed();
})();


// ==========================================================================
//  7. VISUAL DETAILS - "How this is calculated"
// ==========================================================================
//
// Every card and every chart gets a small (i) button. It opens a pop-up in
// four parts:
//   1. Dataset used        the sheet / rows, and for a chart the values drawn
//   2. Formula             how the figure is computed, in words
//   3. Calculation         the arithmetic with this page's actual numbers
//   4. Explanation         what it means, ending in the final answer
//
// Where the facts come from, best first:
//   data-tile-source / -formula / -calc / -rule
//       written by the server from the same variables that produced the
//       number (Main dashboard tiles, _StatCard.cshtml). A wording someone
//       saved in the report editor's "Where this number comes from" panel
//       replaces the automatic text, here as it does there.
//   data-calc-*         a formula typed over a tile in the report editor
//   data-visual-meta    the saved definition of a builder-made visual
//   the Chart.js chart  the numbers actually drawn - every chart has them,
//                       so a chart is always worked through from its data
//   the card's own text the last resort, said plainly as such
//
// A button rather than a click on the card itself: clicking a card or a
// chart slice already filters the page (cross-filter.js), and that must
// keep working.
//
// Styles: wwwroot/css/tailwind/partials/12-expand-button.css (.mis-vinfo*, .mis-vd*)

(function () {
    'use strict';

    // details: which elements are cards and charts
    var CARD_SEL = '.kd-stat, .pb-TILE';
    var CHART_HOST_SEL = '.dash-widget, .kd-panel, .pb-chart';
    var BTN_CLASS = 'mis-vinfo-btn';
    var ICON = '<svg viewBox="0 0 24 24" width="13" height="13" fill="none" stroke="currentColor" ' +
        'stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">' +
        '<path d="M12 16v-5"/><path d="M12 8h.01"/></svg>';

    // ------------------------------------------------------------ helpers
    // details helper: escape text for HTML
    function esc(v) {
        var d = document.createElement('div');
        d.textContent = v == null ? '' : String(v);
        return d.innerHTML;
    }

    function clean(v) { return (v || '').replace(/\s+/g, ' ').trim(); }

    function textOf(root, sel) {
        var el = root && root.querySelector(sel);
        return el ? clean(el.textContent) : '';
    }

    // details helper: format a number
    function fmt(v) {
        if (typeof v !== 'number' || !isFinite(v)) return String(v);
        var abs = Math.abs(v);
        var digits = abs !== 0 && abs < 1 ? 4 : 2;
        return v.toLocaleString('en-GB', { maximumFractionDigits: digits });
    }

    // details helper: format a percentage
    function pct(v) {
        return isFinite(v) ? v.toLocaleString('en-GB', { maximumFractionDigits: 1 }) + '%' : '\u2014';
    }

    // details helper: places that never get a button
    function excluded(el) {
        return !!el.closest('.mis-modal-backdrop, #edPanel, [data-no-details]');
    }

    // --------------------------------------------------------- the buttons
    // details button: create the (i) button
    function makeButton(extra) {
        var b = document.createElement('button');
        b.type = 'button';
        b.className = BTN_CLASS + (extra ? ' ' + extra : '');
        b.setAttribute('aria-label', 'How this is calculated');
        b.title = 'How this is calculated';
        b.innerHTML = ICON;
        return b;
    }

    function ensureHost(el) {
        if (getComputedStyle(el).position === 'static') el.classList.add('mis-vinfo-host');
    }

    // details button: on a card (bottom-right)
    function decorateCard(card) {
        if (card.__misInfo || excluded(card)) return;
        card.__misInfo = true;
        ensureHost(card);
        card.appendChild(makeButton('mis-vinfo-card'));
    }

    // details button: on a chart panel (header or top-right)
    function decorateChartHost(host) {
        if (host.__misInfo || excluded(host)) return;
        host.__misInfo = true;

        var head = host.querySelector(':scope > .kd-panel-head');
        if (head) {
            var expand = head.querySelector('.kd-panel-expand, [data-expand-widget], [data-expand-target]');
            var btn = makeButton();
            if (expand) head.insertBefore(btn, expand); else head.appendChild(btn);
            return;
        }

        ensureHost(host);
        var shift = host.querySelector(':scope > .kd-panel-expand-float') ? ' mis-vinfo-shift' : '';
        host.appendChild(makeButton('mis-vinfo-float' + shift));
    }

    // details button: add to every card and chart on the page
    function decorate(scope) {
        var root = scope || document;
        root.querySelectorAll(CARD_SEL).forEach(decorateCard);

        // A chart is decorated on the innermost panel that holds its canvas,
        // so a chart inside a widget inside a panel gets one button, not three.
        root.querySelectorAll('canvas').forEach(function (cv) {
            var host = cv.closest(CHART_HOST_SEL);
            if (host && !host.matches(CARD_SEL)) decorateChartHost(host);
        });

        // Builder-made cards: a widget with a figure but no canvas.
        root.querySelectorAll('.dash-widget [data-card-value]').forEach(function (v) {
            var w = v.closest('.dash-widget');
            if (w && !w.querySelector('canvas')) decorateCard(w);
        });
    }

    // details button: add to cards/charts created later
    function watch() {
        var queued = false;
        new MutationObserver(function () {
            if (queued) return;
            queued = true;
            requestAnimationFrame(function () { queued = false; decorate(document); });
        }).observe(document.body, { childList: true, subtree: true });
    }

    // ----------------------------------------------- reading what is there
    // details data: wording saved in the report editor
    function savedExplain(host) {
        // Wording saved in the report editor for this element, if any.
        try {
            var h = window.ReportEditorHistory;
            if (!h || !host.id) return {};
            var rec = h.get('#' + host.id);
            return (rec && rec.explain) || {};
        } catch (e) { return {}; }
    }

    // details data: pop-up title
    function titleOf(host, chart) {
        var t = textOf(host, '.kd-stat-label, .pb-TILE-cap, [data-card-label]')
            || textOf(host, '.kd-panel-title, .pb-chart-title, .dash-widget-title, h2, h3, h4');
        if (!t && chart) {
            var pt = chart.options && chart.options.plugins && chart.options.plugins.title;
            if (pt && pt.text) t = Array.isArray(pt.text) ? pt.text.join(' ') : String(pt.text);
        }
        return t || 'This visual';
    }

    // details data: card figure
    function cardValue(host) {
        return textOf(host, '.kd-stat-value, .pb-TILE-val, [data-card-value]');
    }

    // details data: card footnotes
    function cardNotes(host) {
        return Array.prototype.map.call(
            host.querySelectorAll('.kd-stat-foot, .pb-TILE-note, [data-card-foot]'),
            function (n) { return clean(n.textContent).replace(/\s*LIVE$/, ''); }
        ).filter(Boolean);
    }

    // details data: card status word
    function cardStatus(host) {
        return textOf(host, '.kd-stat-flag, .pb-TILE-flag');
    }

    // details data: chart subtitle
    function describeFor(host) {
        return textOf(host, '.kd-panel-sub, .kd-panel-desc, .kd-panel-note, .pb-chart-sub, .dash-widget-sub, :scope > p');
    }

    // ------------------------------------------------ working out a chart
    // chart: read the numbers of one series
    function numbersOf(ds) {
        return (ds.data || []).map(function (v) {
            if (typeof v === 'number') return isFinite(v) ? v : null;
            if (v && typeof v === 'object') {
                if (typeof v.y === 'number') return v.y;
                if (typeof v.r === 'number') return v.r;
                return null;
            }
            if (v === null || v === undefined || v === '') return null;
            var n = Number(v);
            return isFinite(n) ? n : null;
        });
    }

    // chart: work out dataset, formula, calculation, answer
    function analyseChart(chart) {
        var type = (chart.config && chart.config.type) || 'bar';
        var labels = (chart.data.labels || []).map(function (l) { return Array.isArray(l) ? l.join(' ') : String(l); });
        var sets = (chart.data.datasets || [])
            .filter(function (d, i) { return chart.isDatasetVisible ? chart.isDatasetVisible(i) : !d.hidden; })
            .map(function (d, i) {
                return { name: d.label || ('Series ' + (i + 1)), values: numbersOf(d), raw: d.data || [] };
            });
        if (!sets.length) return null;

        var n = Math.max(labels.length, Math.max.apply(null, sets.map(function (s) { return s.values.length; })));
        for (var k = labels.length; k < n; k++) {
            var x = sets[0].raw[k] && typeof sets[0].raw[k] === 'object' ? sets[0].raw[k].x : null;
            labels.push(x != null ? String(x) : 'Point ' + (k + 1));
        }

        var isShare = /^(pie|doughnut|polarArea)$/.test(type);
        var target = sets.filter(function (s) { return /target|goal|plan|budget|threshold/i.test(s.name); })[0] || null;
        var main = sets.filter(function (s) { return s !== target; })[0] || sets[0];
        var others = sets.filter(function (s) { return s !== main && s !== target; });

        var pairs = labels.map(function (l, i) { return { label: l, value: main.values[i] }; })
            .filter(function (p) { return typeof p.value === 'number'; });
        if (!pairs.length) return null;

        var total = pairs.reduce(function (a, p) { return a + p.value; }, 0);
        var avg = total / pairs.length;
        var hi = pairs.reduce(function (a, p) { return p.value > a.value ? p : a; });
        var lo = pairs.reduce(function (a, p) { return p.value < a.value ? p : a; });

        // chart: 1. dataset table
        // ---- 1. dataset: the values as drawn
        var rowsHtml = labels.slice(0, 100).map(function (l, i) {
            return '<tr><td>' + esc(l) + '</td>' + sets.map(function (s) {
                var v = s.values[i];
                return '<td class="num">' + (typeof v === 'number' ? esc(fmt(v)) : '\u2014') + '</td>';
            }).join('') + '</tr>';
        }).join('');
        var more = labels.length > 100 ? '<div class="mis-vd-muted">\u2026 and ' + (labels.length - 100) + ' more categories</div>' : '';
        var table = '<div class="mis-vd-tablewrap"><table class="mis-vd-table"><thead><tr><th>Category</th>' +
            sets.map(function (s) { return '<th>' + esc(s.name) + '</th>'; }).join('') +
            '</tr></thead><tbody>' + rowsHtml + '</tbody></table></div>' + more;

        // chart: 2. formula
        // ---- 2. formula
        var formula;
        if (isShare) {
            formula = 'Each slice is one category\u2019s ' + main.name + ' value.\n' +
                'Share of a slice = value \u00f7 \u03a3 all values \u00d7 100%';
        } else {
            formula = 'Each ' + (type === 'line' ? 'point' : 'bar') + ' is the ' + main.name + ' value for one category.\n' +
                'Total = \u03a3 values\nAverage = Total \u00f7 number of categories' +
                (pairs.length >= 2 ? '\nChange = (last \u2212 first) \u00f7 first \u00d7 100%' : '');
        }
        if (target) {
            formula += '\nMet target when ' + main.name + ' \u2265 ' + target.name +
                '\nAchievement = \u03a3 ' + main.name + ' \u00f7 \u03a3 ' + target.name + ' \u00d7 100%';
        }

        // chart: 3. calculation
        // ---- 3. working
        var shown = pairs.slice(0, 10).map(function (p) { return fmt(p.value); }).join(' + ') +
            (pairs.length > 10 ? ' + \u2026 (' + (pairs.length - 10) + ' more)' : '');
        var w = [];
        w.push(main.name + ' \u2014 ' + pairs.length + ' value(s)');
        w.push('Total = ' + shown + ' = ' + fmt(total));
        w.push('Average = ' + fmt(total) + ' \u00f7 ' + pairs.length + ' = ' + fmt(avg));
        w.push('Highest = ' + fmt(hi.value) + ' (' + hi.label + ')   Lowest = ' + fmt(lo.value) + ' (' + lo.label + ')');

        var first = pairs[0], last = pairs[pairs.length - 1], change = null;
        if (isShare) {
            if (total !== 0) {
                w.push('');
                pairs.slice(0, 12).forEach(function (p) {
                    w.push(p.label + ': ' + fmt(p.value) + ' \u00f7 ' + fmt(total) + ' \u00d7 100 = ' + pct(p.value / total * 100));
                });
                if (pairs.length > 12) w.push('\u2026 ' + (pairs.length - 12) + ' more');
            }
        } else if (pairs.length >= 2 && first.value !== 0) {
            change = (last.value - first.value) / Math.abs(first.value) * 100;
            w.push('Change = (' + fmt(last.value) + ' \u2212 ' + fmt(first.value) + ') \u00f7 ' +
                fmt(Math.abs(first.value)) + ' \u00d7 100 = ' + pct(change));
        }

        var met = 0, compared = 0, below = [], achievement = null;
        if (target) {
            var sumA = 0, sumT = 0;
            labels.forEach(function (l, i) {
                var a = main.values[i], t = target.values[i];
                if (typeof a !== 'number' || typeof t !== 'number') return;
                compared++; sumA += a; sumT += t;
                if (a >= t) met++; else below.push(l + ' (' + fmt(a) + ' vs ' + fmt(t) + ')');
            });
            if (compared) {
                w.push('');
                w.push('Compared with ' + target.name + ': ' + met + ' of ' + compared + ' met it');
                if (below.length) w.push('Below: ' + below.slice(0, 8).join(', ') + (below.length > 8 ? ', \u2026' : ''));
                if (sumT !== 0) {
                    achievement = sumA / sumT * 100;
                    w.push('Achievement = ' + fmt(sumA) + ' \u00f7 ' + fmt(sumT) + ' \u00d7 100 = ' + pct(achievement));
                }
            }
        }

        if (others.length) {
            w.push('');
            others.forEach(function (s) {
                var t = s.values.filter(function (v) { return typeof v === 'number'; })
                    .reduce(function (a, v) { return a + v; }, 0);
                w.push(s.name + ' total = ' + fmt(t));
            });
        }

        // chart: 4. explanation and final answer
        // ---- 4. explanation + answer
        var explain, answer;
        if (isShare && total !== 0) {
            explain = 'The chart splits a total of ' + fmt(total) + ' across ' + pairs.length + ' categories. ' +
                hi.label + ' is the largest part at ' + pct(hi.value / total * 100) + '; ' +
                lo.label + ' is the smallest at ' + pct(lo.value / total * 100) + '.';
            answer = 'Largest: ' + hi.label + ' \u2014 ' + pct(hi.value / total * 100) + ' (' + fmt(hi.value) + ' of ' + fmt(total) + ')';
        } else if (target && compared) {
            explain = main.name + ' met ' + target.name + ' in ' + met + ' of ' + compared + ' categories' +
                (below.length ? ', and fell short in ' + below.length + '.' : '.') +
                ' Its average is ' + fmt(avg) + ', highest in ' + hi.label + ' and lowest in ' + lo.label + '.' +
                ' This assumes higher is better; for a measure where lower is better, read "met" the other way.';
            answer = met + ' of ' + compared + ' met target' + (achievement !== null ? ' \u00b7 achievement ' + pct(achievement) : '');
        } else {
            explain = 'Across ' + pairs.length + ' categories, ' + main.name + ' totals ' + fmt(total) +
                ' and averages ' + fmt(avg) + '. The highest is ' + hi.label + ' (' + fmt(hi.value) + ') and the lowest is ' +
                lo.label + ' (' + fmt(lo.value) + ').' +
                (change !== null ? ' From the first category to the last it moved ' + pct(change) + '.' : '');
            answer = 'Total ' + fmt(total) + ' \u00b7 average ' + fmt(avg) +
                (change !== null ? ' \u00b7 change ' + pct(change) : '');
        }

        return {
            datasetHtml: '<p class="mis-vd-text">Values read from the chart as drawn: ' + labels.length +
                ' categor' + (labels.length === 1 ? 'y' : 'ies') + ' \u00d7 ' + sets.length +
                ' series (' + type + ' chart).</p>' + table,
            formula: formula,
            working: w.join('\n'),
            explanation: explain,
            answer: answer
        };
    }

    // ---------------------------------------------- putting it together
    // details: collect everything for one visual
    function detailsFor(host) {
        var canvas = host.querySelector('canvas');
        var chart = canvas && typeof Chart !== 'undefined' && Chart.getChart ? Chart.getChart(canvas) : null;
        var title = titleOf(host, chart);
        var d = { title: title, dataset: '', datasetHtml: '', formula: '', working: '', explanation: '', answer: '' };

        // details source 1: card kpi / card metric / Main tile
        // 1. Declared by the server (tiles and stat cards).
        var tile = host.matches('[data-tile-formula], [data-tile-source], [data-tile-calc]')
            ? host : host.querySelector('[data-tile-formula], [data-tile-source], [data-tile-calc]');
        if (tile) {
            var ex = savedExplain(tile);
            d.dataset = ex.source || tile.getAttribute('data-tile-source') || '';
            d.formula = ex.formula || tile.getAttribute('data-tile-formula') || '';
            d.working = ex.calc || tile.getAttribute('data-tile-calc') || '';
            d.rule = ex.rule || tile.getAttribute('data-tile-rule') || '';
        }

        // details source 2: report-editor custom formula
        // 2. A formula typed over the element in the report editor.
        var calc = host.closest('[data-calc-desc]') || host.querySelector('[data-calc-desc]');
        if (calc && calc.getAttribute('data-calc-work')) {
            d.formula = 'Custom formula: ' + calc.getAttribute('data-calc-desc');
            d.dataset = calc.getAttribute('data-calc-source') || d.dataset;
            d.working = calc.getAttribute('data-calc-work');
        }

        // details source 3: builder visual
        // 3. A builder-made visual's saved definition.
        var metaHost = host.closest('[data-visual-meta]') || host.querySelector('[data-visual-meta]');
        var meta = null;
        if (metaHost) {
            try { meta = JSON.parse(metaHost.getAttribute('data-visual-meta')); } catch (e) { meta = null; }
        }
        if (meta) {
            var vars = (meta.Variables || []).map(function (v) {
                return '\u2022 ' + (v.Role ? v.Role + ': ' : '') + v.Name + (v.How ? ' (' + v.How + ')' : '') +
                    (v.Derivation ? ' = ' + v.Derivation : '');
            }).join('\n');
            d.dataset = [meta.Data, vars].filter(Boolean).join('\n') || d.dataset;
            d.formula = [meta.Formula, meta.Relationship].filter(Boolean).join('\n') || d.formula;
            if ((meta.Findings || []).length) d.explanation = meta.Findings.join('\n');
        }

        // details source 4: chart data
        // 4. The chart itself.
        var a = chart ? analyseChart(chart) : null;
        if (a) {
            d.datasetHtml = a.datasetHtml;
            if (!d.formula) d.formula = a.formula;
            d.working = d.working ? d.working + '\n\n' + a.working : a.working;
            if (!d.explanation) d.explanation = a.explanation;
            d.answer = a.answer;
            if (!d.dataset) d.dataset = describeFor(host);
        }

        // details source 5: card text
        // 5. A card: its own figure is the answer.
        var isCard = host.matches(CARD_SEL) || !!host.querySelector('[data-card-value]');
        if (isCard && !a) {
            var value = cardValue(host);
            var status = cardStatus(host);
            var notes = cardNotes(host);
            d.answer = value || '\u2014';
            if (!d.explanation) {
                d.explanation = title + ' is ' + (value || 'not available yet') + '.' +
                    (status ? ' Status: ' + status + '.' : '') +
                    (notes.length ? ' ' + notes.join('. ') + '.' : '') +
                    (d.rule ? '\n\nWhat decides the colour:\n' + d.rule : '');
            }
            if (!d.dataset) d.dataset = notes.join('\n');
            if (!d.formula && !d.working) {
                d.formula = 'This card does not declare its formula. The figure is computed on the server from this page\u2019s imported data.';
                d.working = 'Shown as reported: ' + (value || '\u2014');
            }
        }

        if (!d.dataset && !d.datasetHtml) d.dataset = 'Not declared for this visual.';
        if (!d.formula) d.formula = 'Not declared for this visual.';
        if (!d.working) d.working = 'No calculation is available for this visual.';
        if (!d.explanation) d.explanation = 'No further explanation is available.';
        if (!d.answer) d.answer = '\u2014';
        return d;
    }

    // -------------------------------------------------------- the pop-up
    // details pop-up: the one open pop-up
    var current = null;

    // details pop-up: close
    function close() {
        if (!current) return;
        current.backdrop.remove();
        document.removeEventListener('keydown', onKey, true);
        if (current.trigger && current.trigger.focus) current.trigger.focus();
        current = null;
    }

    // details pop-up: Esc closes
    function onKey(e) {
        if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); close(); }
    }

    // details pop-up: one numbered section
    function section(n, title, inner) {
        return '<section class="mis-vd-sec"><h4><span class="mis-vd-num">' + n + '</span>' + esc(title) + '</h4>' + inner + '</section>';
    }

    // details pop-up: open
    function show(host, trigger) {
        close();
        var d = detailsFor(host);

        var datasetInner = (d.dataset ? '<p class="mis-vd-text">' + esc(d.dataset) + '</p>' : '') + (d.datasetHtml || '');

        var backdrop = document.createElement('div');
        backdrop.className = 'mis-modal-backdrop';
        backdrop.innerHTML =
            '<div class="mis-modal" role="dialog" aria-modal="true" aria-labelledby="misVdTitle">' +
            '  <div class="mis-modal-head">' +
            '    <div><div class="mis-modal-eyebrow">How this is calculated</div>' +
            '      <div class="mis-modal-title" id="misVdTitle">' + esc(d.title) + '</div></div>' +
            '    <div class="mis-modal-actions">' +
            '      <button type="button" class="mis-modal-close" aria-label="Close" title="Close (Esc)">&times;</button>' +
            '    </div>' +
            '  </div>' +
            '  <div class="mis-vd-body">' +
            section(1, 'Dataset used', datasetInner) +
            section(2, 'Formula', '<pre class="mis-vd-pre">' + esc(d.formula) + '</pre>') +
            section(3, 'Calculation', '<pre class="mis-vd-pre">' + esc(d.working) + '</pre>') +
            section(4, 'Explanation and final answer',
                '<p class="mis-vd-text">' + esc(d.explanation) + '</p>' +
                '<div class="mis-vd-answer"><span>Final answer</span><strong>' + esc(d.answer) + '</strong></div>') +
            '  </div>' +
            '</div>';

        document.body.appendChild(backdrop);
        backdrop.addEventListener('click', function (e) { if (e.target === backdrop) close(); });
        backdrop.querySelector('.mis-modal-close').addEventListener('click', close);
        document.addEventListener('keydown', onKey, true);
        backdrop.querySelector('.mis-modal-close').focus();

        current = { backdrop: backdrop, trigger: trigger };
    }

    // details pop-up: public API
    window.MisVisualDetails = { open: show, details: detailsFor };

    // Capture phase: the button sits inside a card that filters the page on
    // click and, in some places, inside an element the report editor selects.
    // Neither should also react to this click.
    document.addEventListener('click', function (e) {
        // details pop-up: click on an (i) button
        var btn = e.target.closest && e.target.closest('.' + BTN_CLASS);
        if (!btn) return;
        e.preventDefault();
        e.stopPropagation();
        var host = btn.closest(CARD_SEL) || btn.closest('.dash-widget, .kd-panel, .pb-chart, .mis-vinfo-host');
        if (host) show(host, btn);
    }, true);

    function init() {
        // details: start - add buttons now, again after late charts, then keep watching
        if (!document.body) return;
        decorate(document);
        // Charts that page scripts build a moment after load.
        setTimeout(function () { decorate(document); }, 600);
        watch();
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
    else init();
})();
