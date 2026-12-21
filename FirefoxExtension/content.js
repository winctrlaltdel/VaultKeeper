// VaultKeeper Auto-Login: content script. Finds login fields, asks the background script for the
// login (which triggers the fingerprint prompt in VaultKeeper), fills it in and submits.
"use strict";
globalThis.browser ??= globalThis.chrome; // Chrome and Edge
(() => {
  let busy = false;
  let stopped = false;       // no matching login / error: don't keep asking on this page
  let userFilled = false;    // step one of a two-step login is done
  let passwordFilled = false;
  let otpFilled = false;
  let timer = null;

  const TEXT_TYPES = new Set(["text", "email", "tel", ""]);
  const USERNAME_HINT = /user|email|e-mail|login|account|identifier|phone/i;
  const SUBMIT_HINT = /log ?in|sign ?in|next|continue|submit|weiter|connexion/i;
  const LOGIN_HINT = /log ?in|sign ?in|signin|sign-in|login|auth|sso|account|session|identifier|password/i;
  const NOT_LOGIN_HINT = /subscribe|newsletter|sign ?up|register|join|create (an )?account|search|coupon|promo/i;

  function visible(el) {
    if (!el || el.disabled || el.readOnly) return false;
    const r = el.getBoundingClientRect();
    if (r.width < 2 || r.height < 2) return false;
    const s = getComputedStyle(el);
    return s.visibility !== "hidden" && s.display !== "none" && s.opacity !== "0";
  }

  function describe(el) {
    return [el.autocomplete, el.name, el.id, el.placeholder, el.getAttribute("aria-label"), el.type].join(" ");
  }

  function findFields() {
    // Ignore "new password" boxes (sign-up / change-password forms).
    const password = Array.from(document.querySelectorAll('input[type="password"]'))
      .find(i => visible(i) && !/new-password/i.test(i.autocomplete || "")) || null;
    const scope = (password && password.form) || document;
    const texts = Array.from(scope.querySelectorAll("input"))
      .filter(i => TEXT_TYPES.has((i.getAttribute("type") || "text").toLowerCase()) && visible(i));
    let username = texts.find(i => /username|email/i.test(i.autocomplete || "")) ||
                   texts.find(i => USERNAME_HINT.test(describe(i))) || null;
    if (!username && password) {
      const before = texts.filter(i => i.compareDocumentPosition(password) & Node.DOCUMENT_POSITION_FOLLOWING);
      username = before[before.length - 1] || null;
    }
    return { password, username };
  }

  // An email/username box on its own is only a login step on a sign-in page or in a sign-in form,
  // not a newsletter, search or sign-up box.
  function looksLikeLoginStep(field) {
    if (/\busername\b/i.test(field.autocomplete || "")) return true;
    const form = field.form;
    const formText = form ? (form.innerText || "").slice(0, 3000) + " " + (form.action || "") : "";
    const fieldText = describe(field);
    if (NOT_LOGIN_HINT.test(fieldText) || (form && NOT_LOGIN_HINT.test(formText) && !LOGIN_HINT.test(formText))) {
      return false;
    }
    return LOGIN_HINT.test(location.pathname + " " + location.hash) || (form !== null && LOGIN_HINT.test(formText));
  }

  function setValue(el, value) {
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value").set;
    el.focus();
    setter.call(el, value);
    el.dispatchEvent(new Event("input", { bubbles: true }));
    el.dispatchEvent(new Event("change", { bubbles: true }));
  }

  function submit(field) {
    const scope = field.form || document;
    const buttons = Array.from(scope.querySelectorAll('button, input[type="submit"], [role="button"]')).filter(visible);
    const button = buttons.find(b => b.type === "submit" && SUBMIT_HINT.test(b.textContent || b.value || "")) ||
                   buttons.find(b => SUBMIT_HINT.test(b.textContent || b.value || b.getAttribute("aria-label") || "")) ||
                   buttons.find(b => b.type === "submit");
    if (button) button.click();
    else if (field.form) field.form.requestSubmit ? field.form.requestSubmit() : field.form.submit();
  }

  // ---- 2FA code boxes ----

  const OTP_HINT = /one-?time|otp|totp|2fa|mfa|two.?factor|verification.?code|security.?code|auth(entication|enticator)?.?code|passcode|token/i;

  // One box for the whole code, or a row of single-digit boxes.
  function findOtpFields() {
    const inputs = Array.from(document.querySelectorAll("input")).filter(i =>
      visible(i) && TEXT_TYPES.has((i.getAttribute("type") || "text").toLowerCase()) || (visible(i) && i.type === "number"));
    const single = inputs.find(i => /one-time-code/i.test(i.autocomplete || "")) ||
      inputs.find(i => OTP_HINT.test(describe(i)) && !(i.maxLength > 0 && i.maxLength < 6));
    if (single) return [single];
    const digits = inputs.filter(i => i.maxLength === 1);
    if (digits.length >= 6 && digits.length <= 8) return digits;
    return null;
  }

  let otpQuietUntil = 0;

  async function attemptOtp(stage) {
    if (otpFilled || (stage !== "manual" && Date.now() < otpQuietUntil)) return null;
    if (document.querySelector('input[type="password"]') && Array.from(document.querySelectorAll('input[type="password"]')).some(visible)) return null;
    const boxes = findOtpFields();
    if (!boxes) return null;
    busy = true;
    try {
      const res = await browser.runtime.sendMessage({ type: "otp-page", stage });
      if (res && res.code) {
        otpFilled = true;
        if (boxes.length === 1) setValue(boxes[0], res.code);
        else res.code.split("").forEach((c, i) => { if (boxes[i]) setValue(boxes[i], c); });
        setTimeout(() => submit(boxes[boxes.length - 1]), 250);
        return { ok: true };
      }
      if (res && res.error && res.show) toast(res.error.message || "VaultKeeper couldn't fill the 2FA code.");
      if (res && !res.none) otpFilled = true; // don't ask again on this page after an error
      if (res && res.none) { otpQuietUntil = Date.now() + 3000; return null; }
      return { ok: false, message: res && res.error && res.error.message };
    } finally {
      busy = false;
    }
  }

  async function attempt(stage) {
    if (busy) return { ok: true };
    const otp = await attemptOtp(stage);
    if (otp) return otp;
    if ((stopped && stage !== "manual") || passwordFilled) return { ok: true };
    const { password, username } = findFields();
    const usernameOnlyStep = !password && username && !userFilled &&
      USERNAME_HINT.test(describe(username)) && looksLikeLoginStep(username);
    if (!password && !usernameOnlyStep) {
      return stage === "manual" ? { ok: false, message: "No login form found on this page." } : { ok: true };
    }

    busy = true;
    try {
      const res = await browser.runtime.sendMessage({ type: "login-page", stage });
      return handle(res, password, username);
    } finally {
      busy = false;
    }
  }

  function handle(res, password, username) {
    if (!res) return { ok: false };
    if (res.fill) {
      if (username && res.fill.username && !userFilled) {
        setValue(username, res.fill.username);
        userFilled = true;
      }
      if (password) {
        setValue(password, res.fill.password);
        passwordFilled = true;
        browser.runtime.sendMessage({ type: "forget" });
      }
      setTimeout(() => submit(password || username), 200);
      return { ok: true };
    }
    if (res.choose) {
      showChooser(res.choose, password, username);
      return { ok: true };
    }
    stopped = true;
    if (res.error && res.show) toast(res.error.message || "VaultKeeper couldn't fill this page.");
    return { ok: false, message: res.error && res.error.message };
  }

  // ---- small UI in a shadow root, so the page's styles can't interfere ----

  function overlay() {
    const host = document.createElement("div");
    host.style.cssText = "position:fixed;top:16px;right:16px;z-index:2147483647;";
    const root = host.attachShadow({ mode: "closed" });
    document.documentElement.appendChild(host);
    return { host, root };
  }

  const STYLE = `
    .box{font:14px system-ui,sans-serif;background:#fff;color:#1b1b1b;border-radius:10px;box-shadow:0 6px 24px rgba(0,0,0,.25);padding:12px;min-width:260px;max-width:340px}
    .title{font-weight:600;margin-bottom:8px;display:flex;align-items:center;gap:8px}
    .dot{width:10px;height:10px;border-radius:3px;background:#0067C0}
    button.item{display:block;width:100%;text-align:left;border:0;background:#f3f3f3;border-radius:6px;padding:8px;margin-top:6px;cursor:pointer;font:inherit;color:inherit}
    button.item:hover{background:#e5f1fb}
    .sub{opacity:.7;font-size:12px}
    .close{margin-top:8px;border:0;background:none;color:#0067C0;cursor:pointer;font:inherit;padding:0}`;

  function showChooser(matches, password, username) {
    const { host, root } = overlay();
    const box = document.createElement("div");
    box.className = "box";
    box.innerHTML = `<style>${STYLE}</style><div class="title"><span class="dot"></span>Sign in with VaultKeeper</div>`;
    for (const m of matches) {
      const b = document.createElement("button");
      b.className = "item";
      const t = document.createElement("div"); t.textContent = m.title;
      const s = document.createElement("div"); s.className = "sub"; s.textContent = m.username || "";
      b.append(t, s);
      b.addEventListener("click", async () => {
        host.remove();
        const res = await browser.runtime.sendMessage({ type: "choose", entryId: m.id });
        handle(res, password, username);
      });
      box.appendChild(b);
    }
    const close = document.createElement("button");
    close.className = "close"; close.textContent = "Not now";
    close.addEventListener("click", () => { host.remove(); stopped = true; });
    box.appendChild(close);
    root.appendChild(box);
  }

  function toast(text) {
    const { host, root } = overlay();
    const box = document.createElement("div");
    box.className = "box";
    box.innerHTML = `<style>${STYLE}</style><div class="title"><span class="dot"></span>VaultKeeper</div>`;
    const p = document.createElement("div"); p.textContent = text;
    box.appendChild(p);
    root.appendChild(box);
    setTimeout(() => host.remove(), 6000);
  }

  // ---- offer to save logins the user types ----

  const SUBMIT_ANY = /log ?in|sign ?in|next|continue|submit|sign ?up|register|create|join|save|change|update|reset|confirm|weiter|connexion/i;
  let lastCapture = 0;
  let offerHost = null;

  function filledPasswordFields() {
    return Array.from(document.querySelectorAll('input[type="password"]')).filter(i => i.value);
  }

  function capture() {
    if (Date.now() - lastCapture < 1500) return;
    const fields = filledPasswordFields();
    if (fields.length === 0) {
      // First step of a two-step login: remember the username for the password step.
      const { username } = findFields();
      if (username && username.value && looksLikeLoginStep(username)) {
        browser.runtime.sendMessage({ type: "remember-username", username: username.value });
      }
      return;
    }
    // Sign-up: new password + confirmation. Change password: current, new, confirmation.
    const fresh = fields.find(i => /new-password/i.test(i.autocomplete || ""));
    const chosen = fresh || (fields.length >= 3 ? fields[1] : fields[0]);
    const scope = chosen.form || document;
    const texts = Array.from(scope.querySelectorAll("input"))
      .filter(i => TEXT_TYPES.has((i.getAttribute("type") || "text").toLowerCase()) && i.value);
    const user = texts.find(i => /username|email/i.test(i.autocomplete || "")) ||
                 texts.find(i => USERNAME_HINT.test(describe(i))) ||
                 scope.querySelector('input[autocomplete~="username"]');
    lastCapture = Date.now();
    browser.runtime.sendMessage({ type: "captured", username: user ? user.value : "", password: chosen.value });
  }

  document.addEventListener("submit", () => capture(), true);
  document.addEventListener("click", e => {
    const target = e.target instanceof Element ? e.target.closest('button, input[type="submit"], [role="button"]') : null;
    if (target &&
        (target.type === "submit" || SUBMIT_ANY.test(target.textContent || target.value || target.getAttribute("aria-label") || ""))) {
      capture();
    }
  }, true);
  document.addEventListener("keydown", e => {
    if (e.key === "Enter" && e.target instanceof HTMLInputElement) capture();
  }, true);

  function showOffer(offer) {
    if (offerHost) offerHost.remove();
    const { host, root } = overlay();
    offerHost = host;
    const box = document.createElement("div");
    box.className = "box";
    const update = offer.status === "update";
    box.innerHTML = `<style>${STYLE}
      .row{display:flex;gap:6px;margin-top:10px;flex-wrap:wrap}
      .btn{border:1px solid #c8c8c8;background:#f6f6f6;border-radius:6px;padding:6px 10px;cursor:pointer;font:inherit;color:inherit}
      .btn.primary{background:#0067C0;border-color:#0067C0;color:#fff}
      .msg{margin-top:8px;font-size:12px}</style>
      <div class="title"><span class="dot"></span></div><div class="body"></div><div class="row"></div><div class="msg"></div>`;
    box.querySelector(".title").append(update ? "Update saved password?" : "Save this login to VaultKeeper?");
    const body = box.querySelector(".body");
    const site = document.createElement("div"); site.textContent = update && offer.title ? offer.title : offer.site;
    const who = document.createElement("div"); who.className = "sub"; who.textContent = offer.username || "(no username)";
    body.append(site, who);
    if (offer.status === "locked") {
      const note = document.createElement("div"); note.className = "sub";
      note.textContent = "VaultKeeper is locked. Unlock it, then click Save.";
      body.appendChild(note);
    }
    const msg = box.querySelector(".msg");
    const row = box.querySelector(".row");
    const button = (label, choice, primary) => {
      const b = document.createElement("button");
      b.className = "btn" + (primary ? " primary" : "");
      b.textContent = label;
      b.addEventListener("click", async e => {
        if (!e.isTrusted) return; // only real clicks, never the page's scripts
        msg.textContent = choice === "save" && update ? "Confirm with your fingerprint…" : "";
        const res = await browser.runtime.sendMessage({ type: "answer-offer", choice });
        if (res && res.retry && res.offer) { showOffer(res.offer); return; }
        if (res && res.ok) {
          if (res.message) { host.remove(); offerHost = null; toast(res.message); }
          else { host.remove(); offerHost = null; }
        } else {
          msg.textContent = (res && res.message) || "Couldn't save the login.";
        }
      });
      row.appendChild(b);
    };
    button(update ? "Update" : "Save", "save", true);
    if (!update) button("Never for this site", "never", false);
    button("Not now", "dismiss", false);
    root.appendChild(box);
  }

  // sendResponse + "return true" works in Firefox, Chrome and Edge (Chrome ignores returned promises).
  browser.runtime.onMessage.addListener((msg, sender, sendResponse) => {
    if (msg && msg.type === "offer-save" && msg.offer) {
      showOffer(msg.offer);
      return false;
    }
    if (msg && msg.type === "fill-now") {
      stopped = false;
      passwordFilled = false;
      otpFilled = false;
      attempt("manual").then(sendResponse, () => sendResponse({ ok: false }));
      return true;
    }
    return false;
  });

  // ---- passkeys: relay requests from page.js (which runs in the page) to VaultKeeper ----

  window.addEventListener("message", e => {
    const d = e.data;
    if (e.source !== window || !d || d.channel !== "vaultkeeper-passkey" || d.dir !== "to-ext") return;
    if (d.kind !== "create" && d.kind !== "get") return;
    browser.runtime.sendMessage({ type: "passkey", kind: d.kind, payload: d.payload })
      .then(result => result, () => ({ fallback: true }))
      .then(result => window.postMessage({ channel: "vaultkeeper-passkey", dir: "to-page", id: d.id, result: result || { fallback: true } }, location.origin));
  });

  // A login submitted on the previous page may be waiting for an answer.
  browser.runtime.sendMessage({ type: "get-offer" }).then(o => { if (o) showOffer(o); }, () => {});

  attempt("auto");
  // Single-page apps add the login form (or the password step) later.
  new MutationObserver(() => {
    if ((passwordFilled || stopped) && otpFilled) return;
    clearTimeout(timer);
    timer = setTimeout(() => attempt("auto"), 400);
  }).observe(document.documentElement, { childList: true, subtree: true });
})();
