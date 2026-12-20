// Passkeys of parents (WebAuthn): the browser's navigator.credentials between the options of the server and its verification. An ES module the
// components import, a script of our own origin (Content-Security-Policy script-src 'self', D-041). The server makes the options (JSON with base64url
// buffers) and checks every answer; this file only turns the JSON into what the browser takes and its answer back into JSON.
//
// Every function answers { status, json }: 'ok' with the JSON of the credential, 'cancelled' when the person closed the dialog of the browser or no
// passkey was there (NotAllowedError, which the browser gives for both on purpose), 'exists' when a registration found a passkey of this account
// already on the authenticator (InvalidStateError for the excluded credentials), 'error' for anything else.

const KNOWN_TRANSPORTS = ['usb', 'nfc', 'ble', 'smart-card', 'hybrid', 'internal'];

/** Whether the browser can make and use passkeys at all. */
export function isSupported() {
    return typeof window.PublicKeyCredential === 'function'
        && typeof navigator.credentials !== 'undefined'
        && typeof navigator.credentials.create === 'function'
        && typeof navigator.credentials.get === 'function';
}

/** Makes a passkey for the options of a registration (PublicKeyCredentialCreationOptions in JSON). */
export async function create(optionsJson) {
    try {
        const options = JSON.parse(optionsJson);
        const publicKey = typeof PublicKeyCredential.parseCreationOptionsFromJSON === 'function'
            ? PublicKeyCredential.parseCreationOptionsFromJSON(options)
            : creationOptions(options);
        const credential = await navigator.credentials.create({ publicKey: publicKey });
        return ok(credential, true);
    } catch (error) {
        return failure(error);
    }
}

/** Signs in with a passkey for the options of a sign-in (PublicKeyCredentialRequestOptions in JSON). */
export async function get(optionsJson) {
    try {
        const options = JSON.parse(optionsJson);
        const publicKey = typeof PublicKeyCredential.parseRequestOptionsFromJSON === 'function'
            ? PublicKeyCredential.parseRequestOptionsFromJSON(options)
            : requestOptions(options);
        const credential = await navigator.credentials.get({ publicKey: publicKey });
        return ok(credential, false);
    } catch (error) {
        return failure(error);
    }
}

function ok(credential, registration) {
    if (!credential) {
        return { status: 'cancelled', json: null };
    }

    const json = typeof credential.toJSON === 'function' ? credential.toJSON() : manualJson(credential, registration);
    if (registration && json.response) {
        // Only the transports the server knows: a newer browser may name one it would not read.
        json.response.transports = (json.response.transports || []).filter(function (t) { return KNOWN_TRANSPORTS.indexOf(t) >= 0; });
    }
    json.clientExtensionResults = json.clientExtensionResults || {};
    return { status: 'ok', json: JSON.stringify(json) };
}

function failure(error) {
    if (error && error.name === 'NotAllowedError') {
        return { status: 'cancelled', json: null };
    }

    if (error && error.name === 'InvalidStateError') {
        return { status: 'exists', json: null };
    }

    return { status: 'error', json: null };
}

// --- browsers without the JSON helpers of WebAuthn Level 3 ---------------------------------------------------------------------

function creationOptions(options) {
    const publicKey = Object.assign({}, options);
    publicKey.challenge = fromBase64Url(options.challenge);
    publicKey.user = Object.assign({}, options.user, { id: fromBase64Url(options.user.id) });
    publicKey.excludeCredentials = (options.excludeCredentials || []).map(descriptor);
    return publicKey;
}

function requestOptions(options) {
    const publicKey = Object.assign({}, options);
    publicKey.challenge = fromBase64Url(options.challenge);
    publicKey.allowCredentials = (options.allowCredentials || []).map(descriptor);
    return publicKey;
}

function descriptor(credential) {
    return Object.assign({}, credential, { id: fromBase64Url(credential.id) });
}

function manualJson(credential, registration) {
    const response = credential.response;
    const json = {
        id: credential.id,
        rawId: toBase64Url(credential.rawId),
        type: credential.type,
        authenticatorAttachment: credential.authenticatorAttachment || undefined,
        clientExtensionResults: credential.getClientExtensionResults ? credential.getClientExtensionResults() : {},
        response: { clientDataJSON: toBase64Url(response.clientDataJSON) }
    };
    if (registration) {
        json.response.attestationObject = toBase64Url(response.attestationObject);
        json.response.transports = typeof response.getTransports === 'function' ? response.getTransports() : [];
    } else {
        json.response.authenticatorData = toBase64Url(response.authenticatorData);
        json.response.signature = toBase64Url(response.signature);
        json.response.userHandle = response.userHandle ? toBase64Url(response.userHandle) : undefined;
    }
    return json;
}

function fromBase64Url(text) {
    const base64 = text.replace(/-/g, '+').replace(/_/g, '/') + '==='.slice((text.length + 3) % 4);
    const binary = atob(base64);
    const bytes = new Uint8Array(binary.length);
    for (let i = 0; i < binary.length; i++) {
        bytes[i] = binary.charCodeAt(i);
    }
    return bytes.buffer;
}

function toBase64Url(buffer) {
    const bytes = new Uint8Array(buffer);
    let binary = '';
    for (let i = 0; i < bytes.length; i++) {
        binary += String.fromCharCode(bytes[i]);
    }
    return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}
