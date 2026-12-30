// Dashboard layout edit mode.
//
// This file used to own a second drag-to-reorder implementation: HTML5
// dragstart on a small handle, widgets only, order saved per grid. Moving and
// resizing lived in element-controls.js at the same time, on the same cards,
// and the two fought - one reordered the DOM while the other pushed the same
// card around with a transform, and which one you got depended on whether you
// grabbed the handle or the card.
//
// There is now ONE implementation, in element-controls.js, and it covers every
// card on every page: dragging a card reorders the real layout, the cards it
// passes slide over to close the gap, and nothing can be dropped on top of
// anything. It also loads and applies the saved order - including orders this
// file wrote before, which are read in their old format.
//
// What is left here is the thing that was only ever this file's: the Edit
// toggle itself, and the marker classes site.css hangs the edit-mode styling
// on.
//
// Any section opts in with two things, same as before:
//   <div class="dash-widget-grid"> ... </div>          (the reorderable group)
//   <div class="dash-widget" data-widget-id="unique-id"> ... </div>   (each card)
// Other containers (.pb-TILEs, .pb-chart-row, .pb-table-row, .kd-rail,
// .kd-main) are picked up by element-controls.js directly - they do not need
// the dash-widget classes.

(function () {
    'use strict';

    function isEditMode() {
        return document.body.classList.contains('layout-edit-mode');
    }

    // pencil = start editing, tick = finish editing
    var ICON_EDIT = '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M17 3a2.85 2.83 0 1 1 4 4L7.5 20.5 2 22l1.5-5.5Z"/><path d="m15 5 4 4"/></svg>';
    var ICON_DONE = '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M20 6 9 17l-5-5"/></svg>';

    function initEditModeToggle() {
        var btn = document.getElementById('editLayoutBtn');
        if (!btn) return;

        var apply = function (on) {
            document.body.classList.toggle('layout-edit-mode', on);
            btn.innerHTML = on ? ICON_DONE : ICON_EDIT;
            btn.setAttribute('aria-label', on ? 'Done editing' : 'Edit');
            btn.setAttribute('aria-pressed', on ? 'true' : 'false');
            btn.title = on ? 'Finish rearranging - locks cards, charts and tables again'
                           : 'Rearrange and resize cards, charts and tables on this page';
        };

        // Whether the toolbar is in edit mode is a property of this browser
        // tab, not of the report, so it stays in localStorage. Nothing about
        // the page content is kept here.
        var sid = document.body.getAttribute('data-login-id') || 'anon';
        var MODE_KEY = 'MIS-ed-mode:' + sid;
        var on = false;
        try { on = localStorage.getItem(MODE_KEY) === '1'; } catch (e) { }
        apply(on);

        btn.addEventListener('click', function () {
            var next = !isEditMode();
            apply(next);
            try { localStorage.setItem(MODE_KEY, next ? '1' : '0'); } catch (e) { }
        });
    }

    // Marker classes only - site.css uses them for the edit-mode outline and
    // the native resize corner. No behaviour is attached to them here.
    function markGrids() {
        document.querySelectorAll('.dash-widget-grid').forEach(function (grid) {
            grid.classList.add('dash-widget-grid-active');
            Array.prototype.forEach.call(grid.children, function (el) {
                if (el.classList && el.classList.contains('dash-widget')) {
                    el.classList.add('dash-widget-active');
                }
            });
        });
    }

    function init() {
        initEditModeToggle();
        markGrids();
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();
