// The consent page of the AI connection (/pripojeni-ai, D-108, D-118) is opened by the API with the id of the request in the
// fragment: /pripojeni-ai#request={id}. The id is a secret (it is the only tie between the application that asked and the user who
// decides), so it must never get into a query, a log, a history entry or a Referer. This file runs before Blazor starts and:
//  - takes the id out of the address bar at once (history.replaceState), before the router sees it: a sign-in guard that builds
//    its returnUrl from the current address would otherwise carry the id into /auth/login?returnUrl=... (a query, sent to the server);
//  - keeps it only for the page itself: in sessionStorage (this tab, gone when it closes), so the id survives the sign-in of a user
//    who is not signed in yet and a reload of the page, and in memory where sessionStorage is not available;
//  - hands it over through TabormatConsent, which the page reads and clears once the user has decided;
//  - tells the page, through TabormatConsentAttention, when it has been visible and focused long enough for a decision to be taken (below).
// A separate file, not an inline script: the Content-Security-Policy has no 'unsafe-inline' for scripts (D-041).
(function () {
    var KEY = 'tabormat.oauthRequest';
    // The shape of an id: 43 characters of base64url (256 bits). Anything else cannot exist and is never stored or sent.
    var SHAPE = /^[A-Za-z0-9_-]{43}$/;
    var held = null;

    function read() {
        try {
            return window.sessionStorage.getItem(KEY);
        } catch (e) {
            return null;
        }
    }

    function write(id) {
        held = id;
        try {
            if (id) window.sessionStorage.setItem(KEY, id);
            else window.sessionStorage.removeItem(KEY);
        } catch (e) {
            // No sessionStorage (blocked by the browser): the id lives in this script's memory for the life of the page.
        }
    }

    window.TabormatConsent = {
        // The id of the open request of this tab, or null.
        get: function () {
            var id = held || read();
            return id && SHAPE.test(id) ? id : null;
        },
        // After the decision (or when the request is gone): the id is of no use any more.
        clear: function () {
            write(null);
        }
    };

    // DoubleClickjacking (D-119): an application that opened the consent page in a window of its own can steer the second click of a double click onto the button
    // that has just appeared under the pointer. So the page does not take a decision until it has been visible AND focused for `delayMs`, and takes it back the
    // moment it is not (another window or tab in front, the browser out of focus): every regain starts the wait again. `ref` is the .NET object the page gives
    // (OnAttention(bool) is called when the state changes); the state is "not ready" until the first call says otherwise.
    var watching = null;

    window.TabormatConsentAttention = {
        watch: function (ref, delayMs) {
            window.TabormatConsentAttention.stop();
            var ready = false;
            var timer = null;

            function attentive() {
                return document.visibilityState === 'visible' && document.hasFocus();
            }

            function set(value) {
                if (value === ready) return;
                ready = value;
                ref.invokeMethodAsync('OnAttention', value).catch(function () {
                    // The page is gone (the component was disposed): nobody is waiting for the answer.
                });
            }

            function evaluate() {
                if (!attentive()) {
                    if (timer !== null) {
                        window.clearTimeout(timer);
                        timer = null;
                    }
                    set(false);
                    return;
                }
                if (ready || timer !== null) return;
                timer = window.setTimeout(function () {
                    timer = null;
                    if (attentive()) set(true);
                }, delayMs);
            }

            document.addEventListener('visibilitychange', evaluate);
            window.addEventListener('focus', evaluate);
            window.addEventListener('blur', evaluate);
            watching = function () {
                document.removeEventListener('visibilitychange', evaluate);
                window.removeEventListener('focus', evaluate);
                window.removeEventListener('blur', evaluate);
                if (timer !== null) window.clearTimeout(timer);
                timer = null;
            };
            evaluate();
        },
        stop: function () {
            if (watching) {
                watching();
                watching = null;
            }
        }
    };

    // The router of the page matches its routes without regard to case and with or without a trailing slash, so this does too: otherwise
    // /Pripojeni-AI#request={id} would open the page with the id left in the address bar.
    var path = window.location.pathname.replace(/\/+$/, '').toLowerCase();
    if (path !== '/pripojeni-ai' || !window.location.hash) return;

    // The only fragment this page knows is request={id}; whatever else it holds is dropped too.
    var match = /^#request=([^&]*)$/.exec(window.location.hash);
    var id = null;
    if (match) {
        try {
            id = decodeURIComponent(match[1]);
        } catch (e) {
            id = null;
        }
    }
    write(id && SHAPE.test(id) ? id : null);
    window.history.replaceState(window.history.state, '', window.location.pathname + window.location.search);
})();
