"use strict";
globalThis.browser ??= globalThis.chrome; // Chrome and Edge
const statusEl = document.getElementById("status");
const pairBtn = document.getElementById("pair");
const fillBtn = document.getElementById("fill");
const offerBox = document.getElementById("offer");
const clearNever = document.getElementById("clearNever");

function show(html) { statusEl.innerHTML = html; }
function esc(s) { const d = document.createElement("div"); d.textContent = s || ""; return d.innerHTML; }

async function refresh() {
  const st = await browser.runtime.sendMessage({ type: "popup-status" });
  pairBtn.hidden = true;
  fillBtn.hidden = true;
  if (!st.ok) { show(esc(st.message)); return; }
  if (!st.paired) {
    show(`Not connected yet. Click <b>Connect</b>, then approve it in VaultKeeper.<br>Code: <span class="code">${esc(st.code)}</span>`);
    pairBtn.hidden = false;
    return;
  }
  if (!st.unlocked) { show("Connected. VaultKeeper is <b>locked</b>. Unlock it to sign in automatically."); return; }
  show("Connected and unlocked. Saved sites sign in automatically after your fingerprint.");
  fillBtn.hidden = false;
}

function showSettings(st) {
  if (!st) return;
  offerBox.checked = st.offerToSave;
  clearNever.hidden = st.neverSave.length === 0;
  clearNever.textContent = `Allow saving again on ${st.neverSave.length} blocked site${st.neverSave.length === 1 ? "" : "s"}`;
}

pairBtn.addEventListener("click", async () => {
  const st = await browser.runtime.sendMessage({ type: "popup-status" });
  show(`Approve the connection in the VaultKeeper window.<br>Code: <span class="code">${esc(st.code)}</span>`);
  pairBtn.hidden = true;
  const res = await browser.runtime.sendMessage({ type: "popup-pair" });
  if (!res.ok) { show(esc(res.message)); pairBtn.hidden = false; return; }
  refresh();
});

fillBtn.addEventListener("click", async () => {
  const res = await browser.runtime.sendMessage({ type: "popup-fill" });
  if (res && res.ok === false && res.message) show(esc(res.message));
  else window.close();
});

offerBox.addEventListener("change", async () =>
  showSettings(await browser.runtime.sendMessage({ type: "popup-set-offer", value: offerBox.checked })));
clearNever.addEventListener("click", async () =>
  showSettings(await browser.runtime.sendMessage({ type: "popup-clear-never" })));

browser.runtime.sendMessage({ type: "popup-settings" }).then(showSettings);
refresh();
