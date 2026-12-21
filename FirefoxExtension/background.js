// VaultKeeper Auto-Login: background script.
// Talks to the VaultKeeper desktop app through Firefox native messaging. The page itself never
// decides which login is used: the site address always comes from the tab, as Firefox reports it.
"use strict";
globalThis.browser ??= globalThis.chrome; // Chrome and Edge
const action = browser.browserAction || browser.action;

// Chrome stops the background worker when idle, losing in-memory state. Small, non-secret state
// (quiet periods, the pending 2FA step) is mirrored to session storage, which lasts until the browser closes.
const session = browser.storage.session || null;
function persistedMap(name) {
  const map = new Map();
  const ready = session
    ? session.get(name).then(v => { for (const [k, val] of Object.entries((v && v[name]) || {})) if (!map.has(k)) map.set(k, val); }, () => {})
    : Promise.resolve();
  const save = () => { if (session) session.set({ [name]: Object.fromEntries(map) }).catch(() => {}); };
  return {
    ready,
    get: k => map.get(String(k)),
    set: (k, v) => { map.set(String(k), v); save(); },
    delete: k => { map.delete(String(k)); save(); },
  };
}

const HOST = "com.vaultkeeper.bridge";
const CACHE_MS = 90 * 1000; // lets a two-step login (email page, then password page) reuse one fingerprint
const filled = new Map();   // tabId -> { host, creds, until }

// After signing in, sites often land on another page or subdomain that has an email box (newsletter,
// search) or a hidden login popup. Stay quiet on that site for a while instead of prompting again.
const QUIET_AFTER_LOGIN_MS = 10 * 60 * 1000;
const QUIET_AFTER_CANCEL_MS = 2 * 60 * 1000;
const quiet = persistedMap("quiet"); // site key (e.g. "bambulab.com") -> until

function siteKey(url) {
  const host = hostOf(url).replace(/:\d+$/, "").toLowerCase();
  const parts = host.split(".");
  if (parts.length <= 2) return host;
  // "co.uk"-style endings keep three labels.
  const shortSecondLevel = parts[parts.length - 2].length <= 3 && parts[parts.length - 1].length === 2;
  return parts.slice(shortSecondLevel ? -3 : -2).join(".");
}

function isQuiet(url) {
  const until = quiet.get(siteKey(url));
  return until !== undefined && until > Date.now();
}

async function getClientKey() {
  let { clientKey } = await browser.storage.local.get("clientKey");
  if (!clientKey) {
    const bytes = crypto.getRandomValues(new Uint8Array(32));
    clientKey = Array.from(bytes, b => b.toString(16).padStart(2, "0")).join("");
    await browser.storage.local.set({ clientKey });
  }
  return clientKey;
}

async function pairingCode() {
  const key = await getClientKey();
  const digest = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(key));
  return Array.from(new Uint8Array(digest), b => b.toString(16).padStart(2, "0")).join("").slice(0, 6).toUpperCase();
}

async function native(message) {
  try {
    const reply = await browser.runtime.sendNativeMessage(HOST, { ...message, clientKey: await getClientKey() });
    return reply || { ok: false, error: "no_reply", message: "VaultKeeper didn't answer." };
  } catch (e) {
    return {
      ok: false,
      error: "host_missing",
      message: "Firefox can't reach VaultKeeper. In VaultKeeper, open ⋯ → Firefox auto-login and click Connect Firefox.",
    };
  }
}

function hostOf(url) {
  try { return new URL(url).host; } catch { return ""; }
}

function setBadge(tabId, text, title) {
  action.setBadgeText({ tabId, text });
  action.setBadgeBackgroundColor({ tabId, color: text === "!" ? "#C42B1C" : "#0067C0" });
  if (title) action.setTitle({ tabId, title });
}

async function handleLoginPage(tab, stage) {
  const cached = filled.get(tab.id);
  if (cached && cached.until > Date.now() && cached.host === hostOf(tab.url)) {
    return { fill: cached.creds };
  }

  if (stage !== "manual" && isQuiet(tab.url)) return { none: true };

  const found = await native({ action: "find", url: tab.url });
  if (!found.ok) {
    setBadge(tab.id, "!", "VaultKeeper: " + found.message);
    return { error: found, show: stage === "manual" };
  }
  setBadge(tab.id, "", "VaultKeeper");
  const matches = found.matches || [];
  if (matches.length === 0) {
    return stage === "manual" ? { error: { message: "No saved login in VaultKeeper matches this site." }, show: true } : { none: true };
  }
  if (matches.length === 1) return fillEntry(tab, matches[0].id);
  return { choose: matches };
}

async function fillEntry(tab, entryId) {
  const got = await native({ action: "get", url: tab.url, entryId });
  if (!got.ok) {
    if (got.error === "verify_failed" || got.error === "hello_unavailable") {
      quiet.set(siteKey(tab.url), Date.now() + QUIET_AFTER_CANCEL_MS);
    }
    return { error: got, show: true };
  }
  const creds = { username: got.username || "", password: got.password || "" };
  filled.set(tab.id, { host: hostOf(tab.url), creds, until: Date.now() + CACHE_MS });
  if (got.hasTotp) totpNext.set(tab.id, { site: siteKey(tab.url), entryId, until: Date.now() + TOTP_WINDOW_MS });
  return { fill: creds };
}

// ---- passkeys ----

async function handlePasskey(tab, kind, payload) {
  const allowed = ["rpId", "challenge", "userId", "userName", "exclude", "allow"];
  const request = { action: kind === "create" ? "passkey-create" : "passkey-get", url: tab.url };
  for (const k of allowed) if (k in payload) request[k] = payload[k];
  const res = await native(request);
  if (!res.ok) return { fallback: true }; // not connected, locked, not running: use the browser's own passkeys
  if (res.fallback) return { fallback: true };
  if (res.error) return { error: res.error, message: res.message };
  const { ok, ...result } = res;
  if (kind === "create") quiet.set(siteKey(tab.url), Date.now() + QUIET_AFTER_LOGIN_MS);
  if (kind === "get") quiet.set(siteKey(tab.url), Date.now() + QUIET_AFTER_LOGIN_MS);
  return result;
}

// ---- 2FA codes after signing in ----

const TOTP_WINDOW_MS = 5 * 60 * 1000;
const totpNext = persistedMap("totpNext"); // tabId -> { site, entryId, until }: login just filled, its 2FA page may follow

async function handleOtpPage(tab, stage) {
  const next = totpNext.get(tab.id);
  let entryId = next && next.until > Date.now() && next.site === siteKey(tab.url) ? next.entryId : null;
  if (!entryId) {
    if (stage !== "manual") return { none: true }; // never prompt on a code box out of the blue
    const found = await native({ action: "find", url: tab.url });
    if (!found.ok) return { error: found, show: true };
    const withCode = (found.matches || []).filter(m => m.hasTotp);
    if (withCode.length === 0) return { error: { message: "No saved login for this site has a 2FA code in VaultKeeper." }, show: true };
    entryId = withCode[0].id;
  }
  const res = await native({ action: "totp", url: tab.url, entryId });
  totpNext.delete(tab.id);
  if (!res.ok) return { error: res, show: stage === "manual" || res.error !== "no_totp" };
  return { code: res.code };
}

// ---- offering to save new / changed logins ----

const OFFER_MS = 2 * 60 * 1000;      // the offer survives the page change after submitting
const USERNAME_MEMORY_MS = 5 * 60 * 1000;
const pendingOffer = new Map();       // tabId -> { url, site, username, password, status, entryId, title, until }
const rememberedUser = new Map();     // tabId -> { site, username, until } (two-step logins)

async function settings() {
  const { offerToSave = true, neverSave = [] } = await browser.storage.local.get(["offerToSave", "neverSave"]);
  return { offerToSave, neverSave };
}

function publicOffer(o) {
  return { status: o.status, site: o.site, username: o.username, title: o.title || "" };
}

async function onCaptured(tab, captured) {
  const { offerToSave, neverSave } = await settings();
  const site = siteKey(tab.url);
  if (!offerToSave || neverSave.includes(site)) return undefined;

  let username = (captured.username || "").trim();
  const remembered = rememberedUser.get(tab.id);
  if (!username && remembered && remembered.site === site && remembered.until > Date.now()) username = remembered.username;

  const res = await native({ action: "check", url: tab.url, username, password: captured.password });
  let offer;
  if (res.ok) {
    if (res.status === "saved") return undefined;
    offer = { url: tab.url, site, username, password: captured.password, status: res.status, entryId: res.entryId, title: res.title };
  } else if (res.error === "locked") {
    offer = { url: tab.url, site, username, password: captured.password, status: "locked" };
  } else {
    return undefined; // not connected: stay silent
  }
  offer.until = Date.now() + OFFER_MS;
  pendingOffer.set(tab.id, offer);
  try { await browser.tabs.sendMessage(tab.id, { type: "offer-save", offer: publicOffer(offer) }); } catch { /* page is changing */ }
  return undefined;
}

function currentOffer(tab) {
  const o = pendingOffer.get(tab.id);
  if (!o || o.until < Date.now() || o.site !== siteKey(tab.url)) return null;
  return o;
}

async function answerOffer(tab, choice) {
  const o = pendingOffer.get(tab.id);
  if (!o) return { ok: false, message: "That login is no longer waiting to be saved." };

  if (choice === "dismiss") { pendingOffer.delete(tab.id); return { ok: true }; }
  if (choice === "never") {
    const { neverSave } = await settings();
    if (!neverSave.includes(o.site)) neverSave.push(o.site);
    await browser.storage.local.set({ neverSave });
    pendingOffer.delete(tab.id);
    return { ok: true, message: `VaultKeeper won't offer to save logins for ${o.site}.` };
  }

  // "save" / "update". If the vault was locked, check again now.
  if (o.status === "locked") {
    const res = await native({ action: "check", url: o.url, username: o.username, password: o.password });
    if (!res.ok) return { ok: false, message: res.message };
    if (res.status === "saved") { pendingOffer.delete(tab.id); return { ok: true, message: "This login is already saved." }; }
    o.status = res.status; o.entryId = res.entryId; o.title = res.title;
    if (o.status === "update") return { ok: false, retry: true, offer: publicOffer(o), message: "" };
  }

  const res = o.status === "update"
    ? await native({ action: "update", url: o.url, entryId: o.entryId, username: o.username, password: o.password })
    : await native({ action: "save", url: o.url, username: o.username, password: o.password });
  if (!res.ok) return { ok: false, message: res.message };
  pendingOffer.delete(tab.id);
  return { ok: true, message: res.message };
}

browser.tabs.onRemoved.addListener(tabId => {
  filled.delete(tabId);
  totpNext.delete(tabId);
  pendingOffer.delete(tabId);
  rememberedUser.delete(tabId);
});

// sendResponse + "return true" works in Firefox, Chrome and Edge (Chrome ignores returned promises).
browser.runtime.onMessage.addListener((msg, sender, sendResponse) => {
  Promise.all([quiet.ready, totpNext.ready])
    .then(() => handleMessage(msg, sender))
    .then(sendResponse, e => sendResponse({ ok: false, message: String(e && e.message || e) }));
  return true;
});

async function handleMessage(msg, sender) {
  switch (msg && msg.type) {
    case "login-page":
      return sender.tab ? handleLoginPage(sender.tab, msg.stage) : undefined;
    case "choose":
      return sender.tab ? fillEntry(sender.tab, msg.entryId) : undefined;
    case "passkey":
      return sender.tab && sender.frameId === 0 ? handlePasskey(sender.tab, msg.kind, msg.payload || {}) : { fallback: true };
    case "otp-page":
      return sender.tab ? handleOtpPage(sender.tab, msg.stage) : undefined;
    case "forget": // the password was filled: login done
      if (sender.tab) {
        filled.delete(sender.tab.id);
        quiet.set(siteKey(sender.tab.url), Date.now() + QUIET_AFTER_LOGIN_MS);
      }
      return undefined;
    case "captured":
      return sender.tab && msg.password ? onCaptured(sender.tab, msg) : undefined;
    case "remember-username":
      if (sender.tab && msg.username) {
        rememberedUser.set(sender.tab.id, { site: siteKey(sender.tab.url), username: msg.username, until: Date.now() + USERNAME_MEMORY_MS });
      }
      return undefined;
    case "get-offer": {
      const o = sender.tab ? currentOffer(sender.tab) : null;
      return o ? publicOffer(o) : null;
    }
    case "answer-offer":
      return sender.tab ? answerOffer(sender.tab, msg.choice) : undefined;
    case "popup-settings":
      return settings();
    case "popup-set-offer":
      await browser.storage.local.set({ offerToSave: !!msg.value });
      return settings();
    case "popup-clear-never":
      await browser.storage.local.set({ neverSave: [] });
      return settings();
    case "popup-status":
      return { ...(await native({ action: "status" })), code: await pairingCode() };
    case "popup-pair":
      return native({ action: "pair" });
    case "popup-fill": {
      const [tab] = await browser.tabs.query({ active: true, currentWindow: true });
      if (!tab) return { ok: false, message: "No page is open." };
      try {
        return await browser.tabs.sendMessage(tab.id, { type: "fill-now" });
      } catch {
        return { ok: false, message: "This page can't be filled (try reloading it)." };
      }
    }
  }
  return undefined;
}
