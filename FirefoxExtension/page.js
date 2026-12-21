// VaultKeeper passkeys: runs in the page itself (not the add-on's sandbox) so it can answer
// navigator.credentials.create/get. It only relays requests: VaultKeeper checks the site address
// (taken from the browser tab, not from this page) and asks for your fingerprint.
// If VaultKeeper has no passkey for the site, or you cancel, the browser's own passkey dialog opens instead.
(() => {
  "use strict";
  if (window.__vaultKeeperPasskeys || !window.PublicKeyCredential || !navigator.credentials) return;
  window.__vaultKeeperPasskeys = true;

  const CHANNEL = "vaultkeeper-passkey";
  const creds = navigator.credentials;
  const nativeCreate = creds.create.bind(creds);
  const nativeGet = creds.get.bind(creds);
  const pending = new Map();
  let counter = 0;

  window.addEventListener("message", e => {
    const d = e.data;
    if (e.source !== window || !d || d.channel !== CHANNEL || d.dir !== "to-page") return;
    const resolve = pending.get(d.id);
    if (resolve) { pending.delete(d.id); resolve(d.result); }
  });

  function ask(kind, payload) {
    return new Promise(resolve => {
      const id = `${++counter}-${Math.random().toString(36).slice(2)}`;
      pending.set(id, resolve);
      window.postMessage({ channel: CHANNEL, dir: "to-ext", id, kind, payload }, window.location.origin);
      setTimeout(() => { if (pending.has(id)) { pending.delete(id); resolve({ fallback: true }); } }, 120000);
    });
  }

  function bytes(source) {
    if (source instanceof ArrayBuffer) return new Uint8Array(source);
    if (ArrayBuffer.isView(source)) return new Uint8Array(source.buffer, source.byteOffset, source.byteLength);
    return new Uint8Array(0);
  }
  function b64url(source) {
    let s = "";
    for (const b of bytes(source)) s += String.fromCharCode(b);
    return btoa(s).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
  }
  function buf(text) {
    const s = atob(text.replace(/-/g, "+").replace(/_/g, "/").padEnd(Math.ceil(text.length / 4) * 4, "="));
    const out = new Uint8Array(s.length);
    for (let i = 0; i < s.length; i++) out[i] = s.charCodeAt(i);
    return out.buffer;
  }
  function fail(res) {
    throw new DOMException(res.message || "The operation failed.", res.error || "NotAllowedError");
  }

  creds.create = async function (options) {
    const pk = options && options.publicKey;
    if (!pk || !(pk.pubKeyCredParams || []).some(p => p.alg === -7)) return nativeCreate(options);
    const res = await ask("create", {
      rpId: (pk.rp && pk.rp.id) || location.hostname,
      userId: b64url(pk.user && pk.user.id),
      userName: (pk.user && (pk.user.name || pk.user.displayName)) || "",
      challenge: b64url(pk.challenge),
      exclude: (pk.excludeCredentials || []).map(c => b64url(c.id)),
    });
    if (!res || res.fallback) return nativeCreate(options);
    if (res.error) fail(res);

    const response = {
      clientDataJSON: buf(res.clientDataJSON),
      attestationObject: buf(res.attestationObject),
      getTransports: () => ["internal", "hybrid"],
      getAuthenticatorData: () => buf(res.authenticatorData),
      getPublicKey: () => buf(res.publicKey),
      getPublicKeyAlgorithm: () => -7,
    };
    Object.setPrototypeOf(response, AuthenticatorAttestationResponse.prototype);
    const credential = {
      id: res.credentialId,
      rawId: buf(res.credentialId),
      type: "public-key",
      authenticatorAttachment: "platform",
      response,
      getClientExtensionResults: () => ({ credProps: { rk: true } }),
      toJSON: () => ({
        id: res.credentialId, rawId: res.credentialId, type: "public-key", authenticatorAttachment: "platform",
        response: {
          clientDataJSON: res.clientDataJSON, attestationObject: res.attestationObject, authenticatorData: res.authenticatorData,
          transports: ["internal", "hybrid"], publicKey: res.publicKey, publicKeyAlgorithm: -7,
        },
        clientExtensionResults: { credProps: { rk: true } },
      }),
    };
    Object.setPrototypeOf(credential, PublicKeyCredential.prototype);
    return credential;
  };

  creds.get = async function (options) {
    const pk = options && options.publicKey;
    // Conditional requests feed the browser's autofill list; leave those to the browser.
    if (!pk || options.mediation === "conditional") return nativeGet(options);
    const res = await ask("get", {
      rpId: pk.rpId || location.hostname,
      challenge: b64url(pk.challenge),
      allow: (pk.allowCredentials || []).map(c => b64url(c.id)),
    });
    if (!res || res.fallback) return nativeGet(options);
    if (res.error) fail(res);

    const response = {
      clientDataJSON: buf(res.clientDataJSON),
      authenticatorData: buf(res.authenticatorData),
      signature: buf(res.signature),
      userHandle: res.userHandle ? buf(res.userHandle) : null,
    };
    Object.setPrototypeOf(response, AuthenticatorAssertionResponse.prototype);
    const credential = {
      id: res.credentialId,
      rawId: buf(res.credentialId),
      type: "public-key",
      authenticatorAttachment: "platform",
      response,
      getClientExtensionResults: () => ({}),
      toJSON: () => ({
        id: res.credentialId, rawId: res.credentialId, type: "public-key", authenticatorAttachment: "platform",
        response: { clientDataJSON: res.clientDataJSON, authenticatorData: res.authenticatorData, signature: res.signature, userHandle: res.userHandle || null },
        clientExtensionResults: {},
      }),
    };
    Object.setPrototypeOf(credential, PublicKeyCredential.prototype);
    return credential;
  };
})();
