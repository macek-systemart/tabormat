// Starts Blazor with a second and a third try for the downloads of the app (D-136). A phone that changes between Wi-Fi and mobile
// data, or a host whose Docker creates and removes network interfaces, makes the browser abort a running download
// (net::ERR_NETWORK_CHANGED, "Failed to fetch"), and the app then stays on "Načítání..." for good. A download of an assembly, the
// .NET runtime (.wasm) or the ICU data that fails or answers 5xx is tried again, twice, after a short pause. Every other answer
// (a 4xx, the third failure, a wrong digest) is the answer it is, as before. A separate file, not an inline script, so the
// Content-Security-Policy needs no 'unsafe-inline' for scripts (D-041). Loaded right after _framework/blazor.webassembly.js,
// which does not start by itself (autostart="false" in index.html).
(function () {
    var attempts = 3;
    var pauseMs = 300;
    // The kinds of resources whose download is repeated; the loader script (dotnetjs) is imported from an address and the manifest
    // is parsed by the runtime, so those stay with the default loading.
    var repeated = { assembly: true, pdb: true, globalization: true, dotnetwasm: true };

    function pause(ms) {
        return new Promise(function (resolve) { setTimeout(resolve, ms); });
    }

    // The same request the runtime makes by default (no-cache, with the digest of the resource), repeated.
    async function fetchWithRetry(uri, integrity) {
        var options = integrity ? { cache: 'no-cache', integrity: integrity } : { cache: 'no-cache' };
        for (var attempt = 1; ; attempt++) {
            try {
                var response = await fetch(uri, options);
                if (response.status < 500 || attempt >= attempts) {
                    return response;
                }
            } catch (error) {
                if (attempt >= attempts) {
                    throw error;
                }
            }
            await pause(pauseMs * attempt);
        }
    }

    Blazor.start({
        loadBootResource: function (type, name, defaultUri, integrity) {
            return repeated[type] ? fetchWithRetry(defaultUri, integrity) : undefined;
        }
    });
})();
