// Browser helpers the Blazor app calls through JS interop (window.Tabormat) plus the global keyboard handling of modal
// dialogs and tabs. A separate file, not an inline script, so the Content-Security-Policy needs no 'unsafe-inline'
// for scripts (D-041). Loaded before _framework/blazor.webassembly.js.
window.Tabormat = {
    conversation: {
        visible: function (history) {
            return document.visibilityState === 'visible' && !!history?.isConnected && !history.closest('[inert]') && history.clientHeight > 0;
        },
        atEnd: function (history) {
            return history.scrollHeight - history.clientHeight - history.scrollTop <= 24;
        },
        // Anchor a specific message, not scrollHeight: the browser may already have compensated for the prepend.
        anchor: function (history) {
            const first = history.querySelector('[data-conversation-message]');
            if (first) history.messageAnchor = { first, top: first.getBoundingClientRect().top };
        },
        position: function (history, action) {
            if (!history?.isConnected) return;
            if (action === 'restore') {
                if (document.activeElement === document.body) history.focus({ preventScroll: true });
                const anchor = history.messageAnchor;
                delete history.messageAnchor;
                if (anchor?.first.isConnected) history.scrollTop += anchor.first.getBoundingClientRect().top - anchor.top;
                return;
            }
            const marker = action === 'open' && history.querySelector('[data-conversation-new]');
            if (marker) {
                history.scrollTop += marker.getBoundingClientRect().top - history.getBoundingClientRect().top - 12;
                history.scrollIntoView({ block: 'nearest', behavior: 'instant' });
            } else history.scrollTop = history.scrollHeight;
        },
        seen: function (history) {
            if (!window.Tabormat.conversation.visible(history)) return 0;
            const area = history.getBoundingClientRect();
            const shell = history.closest('[data-app-scroll]')?.getBoundingClientRect();
            const top = Math.max(0, area.top, shell?.top ?? 0);
            const bottom = Math.min(window.innerHeight, area.bottom, shell?.bottom ?? window.innerHeight);
            const messages = history.querySelectorAll('[data-conversation-message]');
            for (let i = messages.length - 1; i >= 0; i--) {
                const end = messages[i].getBoundingClientRect().bottom;
                if (end <= top) break;
                if (end <= bottom + 1) return Number(messages[i].dataset.sequence);
            }
            return 0;
        }
    },
    applyTheme: function (isDark) {
        if (isDark) {
            document.documentElement.classList.add('dark');
        } else {
            document.documentElement.classList.remove('dark');
        }
    },
    reloadStylesheet: function (id) {
        // The stylesheet of the brand after the organization changed its colour: a new <link> of the same address with a fresh query (the same href
        // would not be loaded again), the old one goes once the new one is there, so the page never shows the colours of neither. Resolves when done.
        var old = document.getElementById(id);
        if (!old) return Promise.resolve();
        var url = new URL(old.getAttribute('href'), document.baseURI);
        url.searchParams.set('v', Date.now().toString());
        var fresh = old.cloneNode();
        old.removeAttribute('id');
        fresh.id = id;
        fresh.href = url.pathname + url.search;
        return new Promise(function (resolve) {
            fresh.onload = fresh.onerror = function () {
                old.remove();
                resolve();
            };
            old.after(fresh);
        });
    },
    previewBrand: function (css) {
        // The colours of a brand that is not saved yet (the profile while the colour is being chosen): a <style> after every stylesheet wins over them.
        var style = document.getElementById('brand-preview');
        if (!style) {
            style = document.createElement('style');
            style.id = 'brand-preview';
            document.head.appendChild(style);
        }
        style.textContent = css;
    },
    clearBrandPreview: function () {
        var style = document.getElementById('brand-preview');
        if (style) style.remove();
    },
    showAccountBrand: function (css) {
        // The colours of the organization of the signed-in account on the demo: over the stylesheet of the instance, under a preview.
        var style = document.getElementById('brand-account');
        if (!style) {
            style = document.createElement('style');
            style.id = 'brand-account';
            document.head.insertBefore(style, document.getElementById('brand-preview'));
        }
        style.textContent = css;
    },
    clearAccountBrand: function () {
        var style = document.getElementById('brand-account');
        if (style) style.remove();
    },
    getSystemPrefersDark: function () {
        return window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches;
    },
    isOffline: function () {
        return !navigator.onLine;
    },
    _onlineHandler: null,
    _offlineHandler: null,
    _dotNetRef: null,
    registerOnlineHandler: function (dotNetRef) {
        this._dotNetRef = dotNetRef;
        this._onlineHandler = function () { dotNetRef.invokeMethodAsync('OnOnlineStatusChanged', true); };
        this._offlineHandler = function () { dotNetRef.invokeMethodAsync('OnOnlineStatusChanged', false); };
        window.addEventListener('online', this._onlineHandler);
        window.addEventListener('offline', this._offlineHandler);
    },
    unregisterOnlineHandler: function () {
        if (this._onlineHandler) window.removeEventListener('online', this._onlineHandler);
        if (this._offlineHandler) window.removeEventListener('offline', this._offlineHandler);
        this._onlineHandler = null;
        this._offlineHandler = null;
        this._dotNetRef = null;
    },
    onceRestored: function (dotNetRef) {
        // The page leaves for another site in this tab (Google). Back can bring it from the back-forward cache as it was left, its button off
        // („Přesměrování na Google…“): the page is told (OnRestored) and turns it on again. The listener ends with the next pageshow.
        window.addEventListener('pageshow', function (e) {
            if (e.persisted) dotNetRef.invokeMethodAsync('OnRestored').catch(function () { });
        }, { once: true });
    },
    resetScroll: function (element) {
        // "instant": the AppShell scroller has scroll-behavior: smooth, a new page should not glide up.
        if (element) element.scrollTo({ top: 0, left: 0, behavior: 'instant' });
    },
    wizardAfterNext: function (root, stepChanged) {
        if (!root) return 0;
        // A rejected step (also an earlier one the save opened) puts the focus on its first invalid field.
        var invalids = root.querySelectorAll('[aria-invalid="true"]');
        if (invalids.length > 0) {
            invalids[0].focus();
            invalids[0].scrollIntoView({ block: 'center', behavior: 'instant' });
        } else if (stepChanged) {
            // The new step starts at its top (the stepper/heading), not where the previous one was scrolled.
            root.scrollIntoView({ block: 'start', behavior: 'instant' });
        }
        // Number of fields to fix: the radios of one group are one field.
        var fields = new Set();
        invalids.forEach(function (el) { fields.add(el.type === 'radio' && el.name ? 'radio:' + el.name : el); });
        return fields.size;
    },
    focusFirstInvalid: function (root) {
        // A dialog's refused save puts the focus on its first invalid field (B-094), like a rejected wizard step.
        if (!root) return;
        var field = root.querySelector('[aria-invalid="true"]');
        if (field) field.focus();
    },
    focusIfLost: function (element) {
        // A button that is disabled while it saves drops the focus to the page; when the save ends it gets the focus back,
        // so the next Tab goes on from it, not from the top. Not when the user has moved on to another control meanwhile.
        var active = document.activeElement;
        if (element && (!active || active === document.body)) element.focus();
    },
    revealCenter: function (element) {
        // Brings a message that has just appeared into the middle of the view (the result of a failed test stands above
        // its button, which keeps the focus); "instant", the AppShell scroller would otherwise glide.
        if (element && element.scrollIntoView) element.scrollIntoView({ block: 'center', behavior: 'instant' });
    },
    revealStart: function (element) {
        // A page whose section a link names (#…) but which draws it only after the navigation: the browser found nothing to scroll to, so the
        // page brings the section to the top of the view once it stands; "instant", like the other reveals.
        if (element && element.scrollIntoView) element.scrollIntoView({ block: 'start', behavior: 'instant' });
    },
    revealIfBelow: function (element) {
        // A conversation opens at its newest message (or at the linked one), which stands under the older ones: when it would start in the
        // lower part of the view or under it, it is brought to the top; a short conversation stays with its heading and actions in view.
        if (element && element.scrollIntoView && element.getBoundingClientRect().top > window.innerHeight * 0.6) {
            element.scrollIntoView({ block: 'start', behavior: 'instant' });
        }
    },
    placeMenu: function (trigger, menu) {
        // A floating menu (DropdownMenu Floating, B-103) is position: fixed: under its trigger and right-aligned with it,
        // above the trigger when there is no room below, always inside the viewport.
        if (!trigger || !menu) return;
        var gap = 4;
        var t = trigger.getBoundingClientRect();
        var m = menu.getBoundingClientRect();
        var vw = document.documentElement.clientWidth;
        var vh = document.documentElement.clientHeight;
        var top = t.bottom + gap;
        if (top + m.height > vh - gap && t.top - gap - m.height >= gap) top = t.top - gap - m.height;
        var left = Math.max(gap, Math.min(t.right - m.width, vw - m.width - gap));
        menu.style.top = Math.max(gap, top) + 'px';
        menu.style.left = left + 'px';
    },
    createObjectUrl: function (dataUrl) {
        // A data: URL cannot be opened as a page (top-level data: navigation is blocked), a blob: URL of the same file
        // can (PdfPreview "Otevřít PDF" on phones, B-104). Decoded here, no fetch (CSP connect-src has no data:).
        if (!dataUrl || dataUrl.indexOf('data:') !== 0) return null;
        var comma = dataUrl.indexOf(',');
        var type = dataUrl.substring(5, comma).split(';')[0] || 'application/octet-stream';
        var binary = atob(dataUrl.substring(comma + 1));
        var bytes = new Uint8Array(binary.length);
        for (var i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
        return URL.createObjectURL(new Blob([bytes], { type: type }));
    },
    insertAtCursor: function (field, text) {
        // A merge variable of an e-mail template goes in at the caret (or over the selection) of the field the organizer
        // typed in last, which keeps the focus with the caret after it (B-091). Returns the field's new text for Blazor.
        if (!field || typeof field.setRangeText !== 'function') return null;
        var start = typeof field.selectionStart === 'number' ? field.selectionStart : field.value.length;
        var end = typeof field.selectionEnd === 'number' ? field.selectionEnd : start;
        field.focus();
        field.setRangeText(text, start, end, 'end');
        return field.value;
    },
    revokeObjectUrl: function (url) {
        if (url) URL.revokeObjectURL(url);
    },
    focusStepHeading: function (root) {
        if (!root) return;
        var heading = root.querySelector('h1');
        if (!heading) return;
        // A heading is not focusable by itself: tabindex -1 lets a script focus it without adding it to the Tab order.
        if (!heading.hasAttribute('tabindex')) heading.setAttribute('tabindex', '-1');
        heading.focus({ preventScroll: true });
    },
    copyToClipboard: function (text) {
        return navigator.clipboard.writeText(text);
    },
    startDownload: function (url) {
        // A file the server streams (a backup of the instance): the browser downloads it itself from a one-time link, so nothing passes
        // through the memory of the app. The server names the file (Content-Disposition); the page stays where it is.
        var a = document.createElement('a');
        a.href = url;
        a.download = '';
        a.rel = 'noopener';
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
    },
    downloadFileFromBytes: function (fileName, contentType, byteArray) {
        var blob = new Blob([byteArray], { type: contentType });
        var url = URL.createObjectURL(blob);
        var a = document.createElement('a');
        a.href = url;
        a.download = fileName;
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        URL.revokeObjectURL(url);
    }
};

// On desktop the sidebar stops covering the page, so the main content must no longer be inert.
window.addEventListener('resize', function () {
    var close = document.querySelector('[data-sidebar-close]');
    if (close && !close.getClientRects().length) close.click();
});

// Modal dialogs: every [role=dialog][aria-modal=true] that appears in the DOM (Modal component or a page's own
// dialog markup) gets focus on open, a Tab/Shift+Tab cycle that stays inside, Escape and focus back on the
// control that opened it. Escape clicks the dialog's dismiss control: [data-dialog-dismiss], the "Zavřít"
// icon button or a "Zrušit"/"Zavřít" button. A dialog marked data-dialog-escape="component" handles Escape
// itself while the focus is inside it (Modal); this script covers the focus having been lost to the page.
(function () {
    var focusableSelector = 'a[href], button:not([disabled]), textarea:not([disabled]), input:not([disabled]):not([type="hidden"]), select:not([disabled]), [tabindex]:not([tabindex="-1"])';
    var open = [];

    function focusables(dialog) {
        return Array.prototype.filter.call(dialog.querySelectorAll(focusableSelector), function (el) {
            return el.getClientRects().length > 0;
        });
    }

    function topDialog() {
        open = open.filter(function (entry) { return entry.dialog.isConnected; });
        return open.length ? open[open.length - 1] : null;
    }

    // A dialog that asks for input starts in its first field (the reason, the name…), not on the close button.
    function focusFirst(dialog) {
        var items = focusables(dialog);
        var field = items.filter(function (el) { return el.matches('input, textarea, select'); })[0];
        var target = dialog.querySelector('[autofocus]') || field || items[0];
        if (target) {
            target.focus();
        } else {
            if (!dialog.hasAttribute('tabindex')) dialog.setAttribute('tabindex', '-1');
            dialog.focus();
        }
    }

    function dismissControl(dialog) {
        var explicit = dialog.querySelector('[data-dialog-dismiss]') || dialog.querySelector('button[aria-label="Zavřít"]');
        if (explicit) return explicit;
        var buttons = dialog.querySelectorAll('button');
        for (var i = buttons.length - 1; i >= 0; i--) {
            var text = buttons[i].textContent.trim();
            if (text === 'Zrušit' || text === 'Zavřít') return buttons[i];
        }
        return null;
    }

    function sync() {
        var closed = open.filter(function (entry) { return !entry.dialog.isConnected; });
        open = open.filter(function (entry) { return entry.dialog.isConnected; });
        closed.forEach(function (entry) {
            // Only the dialog that had the focus hands it back (a nested dialog closing returns it to its parent).
            if (entry.opener && entry.opener.isConnected && (open.length === 0 || open[open.length - 1].dialog.contains(entry.opener))) {
                entry.opener.focus();
            } else if (open.length) {
                focusFirst(open[open.length - 1].dialog);
            }
        });
        document.querySelectorAll('[role="dialog"][aria-modal="true"]').forEach(function (dialog) {
            if (open.some(function (entry) { return entry.dialog === dialog; })) return;
            open.push({ dialog: dialog, opener: document.activeElement !== document.body ? document.activeElement : null });
            focusFirst(dialog);
        });
    }

    document.addEventListener('keydown', function (e) {
        if (e.key !== 'Tab' && e.key !== 'Escape') return;
        var top = topDialog();
        var dialog = top ? top.dialog : document.querySelector('[data-sidebar-close]')?.closest('aside');
        if (!dialog) return;
        if (e.key === 'Tab') {
            var items = focusables(dialog);
            if (items.length === 0) { e.preventDefault(); dialog.focus(); return; }
            var first = items[0], last = items[items.length - 1];
            var active = document.activeElement;
            if (!dialog.contains(active)) { e.preventDefault(); (e.shiftKey ? last : first).focus(); }
            else if (e.shiftKey && active === first) { e.preventDefault(); last.focus(); }
            else if (!e.shiftKey && active === last) { e.preventDefault(); first.focus(); }
        } else if (top) {
            if (dialog.getAttribute('data-dialog-escape') === 'component' && dialog.contains(document.activeElement)) return;
            var dismiss = dismissControl(dialog);
            if (dismiss && !dismiss.disabled) { e.preventDefault(); dismiss.click(); }
        }
    }, true);

    // Focus that leaves the dialog (a click on the page behind it is caught by the backdrop) comes back inside.
    document.addEventListener('focusin', function (e) {
        var top = topDialog();
        if (top && !top.dialog.contains(e.target) && !(e.target.closest && e.target.closest('[data-toast-host]'))) {
            focusFirst(top.dialog);
        }
    });

    new MutationObserver(sync).observe(document.body, { childList: true, subtree: true });
})();

// Tabs (Components/Navigation/Tabs.razor): ArrowLeft/Right, Home and End move between the tabs in Blazor; here the
// browser's own action for them is cancelled, which would otherwise scroll the page (Home/End) or the tab row
// (arrows) away from the tab that just took the focus. Blazor's handler still runs (no stopPropagation).
document.addEventListener('keydown', function (e) {
    if (e.altKey || e.ctrlKey || e.metaKey) return;
    if (e.key !== 'ArrowLeft' && e.key !== 'ArrowRight' && e.key !== 'Home' && e.key !== 'End') return;
    var tab = e.target && e.target.closest ? e.target.closest('[role="tab"]') : null;
    if (tab && tab.closest('[role="tablist"][data-roving-tabs]')) e.preventDefault();
}, true);

// Tabs (Components/Navigation/Tabs.razor) whose row scrolls (a phone, or many tabs): the active tab is brought into the
// row's view whenever another tab becomes active, so a link straight to the last tab (?tab=parent-info) does not open
// with the active tab hidden past the edge (UX review W3/W7). Only the row scrolls, never the page; the same tab is not
// revealed twice, so a row the user has scrolled by hand stays where it is.
(function () {
    var revealed = new WeakMap();
    var scheduled = false;
    function reveal() {
        scheduled = false;
        document.querySelectorAll('[role="tablist"][data-roving-tabs]').forEach(function (list) {
            var tab = list.querySelector('[role="tab"][aria-selected="true"]');
            if (!tab || revealed.get(list) === tab) return;
            revealed.set(list, tab);
            if (list.scrollWidth <= list.clientWidth) return;
            var row = list.getBoundingClientRect();
            var rect = tab.getBoundingClientRect();
            var margin = 24; // a piece of the neighbour shows that the row goes on
            if (rect.left < row.left) list.scrollLeft += rect.left - row.left - margin;
            else if (rect.right > row.right) list.scrollLeft += rect.right - row.right + margin;
        });
    }
    function schedule() {
        if (scheduled) return;
        scheduled = true;
        requestAnimationFrame(reveal);
    }
    new MutationObserver(schedule).observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['aria-selected'] });
})();

// A textarea reached by Tab in the content scroller of AppShell ([data-app-scroll]): the browser brings only the line with the caret into view,
// above the sticky action bar thanks to the scroller's scroll-padding-bottom, so the rest of a tall field stayed under the bar. When the whole
// box fits between the top of the view (below the sticky stepper of a wizard) and that reserved bottom, it is brought into view whole; a taller
// one keeps the browser's own scroll, which shows the line with the caret (WCAG 2.4.11). Only focus that the keyboard moved: a click into
// a textarea does not scroll the text away from under the pointer. Not in a dialog: it is fixed over the page, scrolling the page behind
// would not move it. In the next frame, after the browser's own scroll has started, and to an absolute position, so it takes over a
// smooth scroll in progress.
(function () {
    var pointer = false;
    document.addEventListener('pointerdown', function () { pointer = true; }, true);
    document.addEventListener('keydown', function () { pointer = false; }, true);
    document.addEventListener('focusin', function (e) {
        var field = e.target;
        if (pointer || !(field instanceof HTMLTextAreaElement)) return;
        var scroller = field.closest('[data-app-scroll]');
        if (!scroller || field.closest('[role="dialog"]')) return;
        requestAnimationFrame(function () {
            if (document.activeElement !== field) return;
            var view = scroller.getBoundingClientRect();
            var style = getComputedStyle(scroller);
            var top = view.top + (parseFloat(style.scrollPaddingTop) || 0);
            var stepper = scroller.querySelector('[data-wizard-stepper]');
            if (stepper && stepper.getClientRects().length > 0) top = Math.max(top, stepper.getBoundingClientRect().bottom);
            var bottom = view.bottom - (parseFloat(style.scrollPaddingBottom) || 0);
            var box = field.getBoundingClientRect();
            if (box.height > bottom - top) return;
            var delta = box.bottom > bottom ? box.bottom - bottom : (box.top < top ? box.top - top : 0);
            if (delta !== 0) scroller.scrollTo({ top: scroller.scrollTop + delta });
        });
    });
})();
