// The writing surface behind TmRichTextEditor (D-107): a contenteditable element driven by document.execCommand, so the editor
// needs no library and no CDN, and the file is a script of our own origin (Content-Security-Policy script-src 'self', D-041).
// An ES module the component imports; every function takes the surface element the component rendered.
//
// What this produces is a draft. The server sanitizes whatever is saved and sent (EmailHtml.Sanitize, D-029); the cleaning here
// only keeps what is pasted or loaded from running anything in the page of the organizer.

const states = new WeakMap();

// Removed with what is inside them: nothing here can run or load anything, and a mail signature has no use for any of it.
const DROPPED = 'script,style,link,meta,base,title,head,iframe,frame,frameset,object,embed,applet,svg,math,form,input,button,select,textarea,noscript,template,audio,video,source,xmp,noembed,noframes,plaintext';
const URL_ATTRIBUTES = ['href', 'src', 'xlink:href', 'action', 'formaction', 'background'];
const UNSAFE_URL = /^(javascript|vbscript|data):/i;

// Declarations that take an element out of the flow: a pasted signature must not cover the page around the editor (the server drops them too).
const POSITIONING = [
    'position', 'z-index', 'top', 'left', 'right', 'bottom', 'inset', 'inset-block', 'inset-inline',
    'inset-block-start', 'inset-block-end', 'inset-inline-start', 'inset-inline-end'
];

const HANDLER_ATTRIBUTE = /[\s/]on[a-z]+\s*=\s*("[^"]*"|'[^']*'|[^\s>]+)/gi;

/** The html without scripts, styles, forms, comments, event attributes, ids, classes and javascript: or data: addresses. */
function cleanHtml(html) {
    // The browser reports a CSP violation for every inline handler it parses, even into an inert document.
    // Dropping them from the tags first keeps the console clean; the DOM pass below is the real filter.
    const withoutHandlers = html.replace(/<[a-z][^>]*>/gi, function (tag) { return tag.replace(HANDLER_ATTRIBUTE, ' '); });
    const doc = new DOMParser().parseFromString('<!DOCTYPE html><html><body>' + withoutHandlers + '</body></html>', 'text/html');
    const body = doc.body;

    body.querySelectorAll(DROPPED).forEach(function (element) { element.remove(); });

    const comments = [];
    const walker = doc.createNodeIterator(body, NodeFilter.SHOW_COMMENT);
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
        comments.push(node);
    }
    comments.forEach(function (comment) { comment.remove(); });

    body.querySelectorAll('*').forEach(function (element) {
        Array.from(element.attributes).forEach(function (attribute) {
            const name = attribute.name.toLowerCase();
            if (name.startsWith('on') || name === 'class' || name === 'id' || name === 'name') {
                element.removeAttribute(attribute.name);
            } else if (URL_ATTRIBUTES.indexOf(name) >= 0 && UNSAFE_URL.test(attribute.value.replace(/[\u0000- ]/g, ''))) {
                element.removeAttribute(attribute.name);
            }
        });

        if (element.hasAttribute('style')) {
            POSITIONING.forEach(function (property) { element.style.removeProperty(property); });
            if (element.getAttribute('style').trim() === '') {
                element.removeAttribute('style');
            }
        }
    });

    return body.innerHTML;
}

function escapeHtml(text) {
    return text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

/** The html of the surface; an empty one keeps a <br> or an empty <div>, which is no content. */
function currentHtml(editor) {
    const hasContent = editor.textContent.trim() !== '' || editor.querySelector('img,hr') !== null;
    return hasContent ? editor.innerHTML : '';
}

// The toolbar buttons and the link field take the focus (with the keyboard), and with it the selection is no longer
// the one the organizer made. The last selection inside the surface is kept and put back before a command runs. It is kept on every
// selectionchange and also at once when the focus leaves the surface: selectionchange is a task of its own that a busy browser runs after
// the keys and clicks of the command, and a focused field (the address of a link) takes the selection out of the surface.
function remember(editor) {
    const selection = document.getSelection();
    if (selection && selection.rangeCount > 0 && editor.contains(selection.anchorNode) && editor.contains(selection.focusNode)) {
        states.get(editor).range = selection.getRangeAt(0).cloneRange();
    }
}

function restore(editor) {
    // A selection still in the surface is the newest one (a click on a tool or the focus on it leaves it there), newer than a selectionchange
    // that has not come yet.
    remember(editor);
    const state = states.get(editor);
    editor.focus({ preventScroll: true });
    const selection = document.getSelection();
    if (!selection) {
        return;
    }

    let range = state.range;
    if (!range || !editor.contains(range.commonAncestorContainer)) {
        range = document.createRange();
        range.selectNodeContents(editor);
        range.collapse(false);
    }

    selection.removeAllRanges();
    selection.addRange(range);
}

/** The caret position under a point of the viewport (a drop), as a collapsed range; null when the browser cannot tell. */
function caretRangeAt(x, y) {
    if (document.caretPositionFromPoint) {
        const position = document.caretPositionFromPoint(x, y);
        if (!position) {
            return null;
        }

        const range = document.createRange();
        range.setStart(position.offsetNode, position.offset);
        range.collapse(true);
        return range;
    }

    return document.caretRangeFromPoint ? document.caretRangeFromPoint(x, y) : null;
}

// Bold, italic and underline are buttons that show whether they are on at the caret (aria-pressed).
function reportFormat(editor) {
    const state = states.get(editor);
    const selection = document.getSelection();
    if (!selection || !editor.contains(selection.anchorNode)) {
        return;
    }

    const bold = document.queryCommandState('bold');
    const italic = document.queryCommandState('italic');
    const underline = document.queryCommandState('underline');
    const key = [bold, italic, underline].join();
    if (key !== state.format) {
        state.format = key;
        state.ref.invokeMethodAsync('OnFormatChanged', bold, italic, underline);
    }
}

export function init(editor, ref) {
    dispose(editor);

    const state = { ref: ref, range: null, format: '', ownDrag: false };

    state.onInput = function () {
        remember(editor);
        state.ref.invokeMethodAsync('OnEditorInput', currentHtml(editor));
    };

    // A paste from Gmail, Outlook or a web page keeps its formatting (bold, links, colours); only the unsafe and the noisy parts go.
    // Plain text is left to the browser.
    state.onPaste = function (event) {
        const html = event.clipboardData ? event.clipboardData.getData('text/html') : '';
        if (!html) {
            return;
        }

        event.preventDefault();
        document.execCommand('insertHTML', false, cleanHtml(html));
    };

    // A drop of HTML from another page, window or application is a paste by another way and gets the same cleaning (the browser would
    // insert it as it is, with classes, positioning and forms). Text that is dragged inside the surface is a move: the browser takes it
    // from the old place and puts it into the new one, so it is left alone (its own text is clean already). Dropped plain text is the
    // browser's too.
    state.onDocumentDragStart = function (event) {
        state.ownDrag = event.target instanceof Node && editor.contains(event.target);
    };

    state.onDocumentDragEnd = function () {
        state.ownDrag = false;
    };

    state.onDrop = function (event) {
        const own = state.ownDrag;
        state.ownDrag = false;
        const html = event.dataTransfer ? event.dataTransfer.getData('text/html') : '';
        if (own || !html) {
            return;
        }

        event.preventDefault();
        editor.focus({ preventScroll: true });
        const selection = document.getSelection();
        const range = caretRangeAt(event.clientX, event.clientY);
        if (selection && range && editor.contains(range.startContainer)) {
            selection.removeAllRanges();
            selection.addRange(range);
        } else {
            restore(editor);
        }

        document.execCommand('insertHTML', false, cleanHtml(html));
        remember(editor);
    };

    state.onSelectionChange = function () {
        // The page changed under the editor without the component getting to dispose it: stop listening instead of calling a gone component.
        if (!editor.isConnected) {
            dispose(editor);
            return;
        }

        remember(editor);
        reportFormat(editor);
    };

    state.onFocusOut = function () {
        remember(editor);
    };

    editor.addEventListener('input', state.onInput);
    editor.addEventListener('focusout', state.onFocusOut);
    editor.addEventListener('paste', state.onPaste);
    editor.addEventListener('drop', state.onDrop);
    document.addEventListener('dragstart', state.onDocumentDragStart, true);
    document.addEventListener('dragend', state.onDocumentDragEnd, true);
    document.addEventListener('selectionchange', state.onSelectionChange);
    states.set(editor, state);
}

export function dispose(editor) {
    const state = states.get(editor);
    if (!state) {
        return;
    }

    editor.removeEventListener('input', state.onInput);
    editor.removeEventListener('focusout', state.onFocusOut);
    editor.removeEventListener('paste', state.onPaste);
    editor.removeEventListener('drop', state.onDrop);
    document.removeEventListener('dragstart', state.onDocumentDragStart, true);
    document.removeEventListener('dragend', state.onDocumentDragEnd, true);
    document.removeEventListener('selectionchange', state.onSelectionChange);
    states.delete(editor);
}

/** Puts the html into the surface (the component does it when the value changed outside of it); the caret starts at the beginning. */
export function setHtml(editor, html) {
    const state = states.get(editor);
    editor.innerHTML = cleanHtml(html || '');
    if (state) {
        state.range = null;
        state.format = '';
    }
}

/** A command of the toolbar: bold, italic, underline, insertHorizontalRule, foreColor (with a colour) or clear (formatting and links). */
export function exec(editor, command, value) {
    if (!states.has(editor)) {
        return;
    }

    restore(editor);
    if (command === 'clear') {
        document.execCommand('removeFormat', false, null);
        document.execCommand('unlink', false, null);
    } else if (command === 'foreColor') {
        // A colour as style="color: …" (a span), not the old <font color>; the other commands keep their own tags (b, i, u).
        document.execCommand('styleWithCSS', false, true);
        document.execCommand('foreColor', false, value);
        document.execCommand('styleWithCSS', false, false);
    } else {
        // An empty value, not null: insertHorizontalRule makes the value the id of the line, and null became id="null".
        document.execCommand(command, false, value || '');
    }

    remember(editor);
    reportFormat(editor);
}

/** A link on the selected text; without a selection the address itself becomes the text of the link. */
export function link(editor, url) {
    if (!states.has(editor)) {
        return;
    }

    restore(editor);
    const selection = document.getSelection();
    if (selection && selection.isCollapsed) {
        document.execCommand('insertHTML', false, '<a href="' + escapeHtml(url) + '">' + escapeHtml(url) + '</a>');
    } else {
        document.execCommand('createLink', false, url);
    }

    remember(editor);
}

/** Html of our own making (the logo) at the caret. */
export function insertHtml(editor, html) {
    if (!states.has(editor)) {
        return;
    }

    restore(editor);
    document.execCommand('insertHTML', false, html);
    remember(editor);
}
