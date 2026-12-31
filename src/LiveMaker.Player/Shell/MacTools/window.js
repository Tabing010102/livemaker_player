'use strict';
const main = document.querySelector('main');
const globalError = document.querySelector('#global-error');
let serial = 0, active = false, built = false, labels = {}, locale, sessionGeneration = 0;
const pending = new Map();
function request(action, args) {
    const id = ++serial;
    return new Promise((resolve, reject) => {
        pending.set(id, {resolve, reject, generation:action === 'labels' ? null : sessionGeneration});
        webkit.messageHandlers.player.postMessage(JSON.stringify({id, action, args, generation:sessionGeneration}));
    });
}
function reply({id, result, error: message}) {
    const job = pending.get(id);
    if (!job) { if (message) showError(message); return; }
    pending.delete(id);
    if (job.generation != null && job.generation !== sessionGeneration) { job.resolve(null); return; }
    if (message) job.reject(new Error(message)); else job.resolve(result);
}
function showError(message) { globalError.textContent = message; globalError.hidden = !message; }
window.addEventListener('unhandledrejection', e => { showError(e.reason.message || String(e.reason)); e.preventDefault(); });
globalError.onclick = () => showError('');
function el(tag, cls, text) {
    const n = document.createElement(tag);
    if (cls) n.className = cls;
    if (text != null) n.textContent = text;
    return n;
}
function tr(n, key) { n.dataset.label = key; n.textContent = labels[key]; return n; }
function span(key) { return tr(el('span'), key); }
function row(...items) { const r = el('div','row'); r.append(...items); return r; }
function button(key, action) { const n = tr(el('button'), key); n.onclick = action; return n; }
function field(type = 'text') { const n = el('input'); n.type = type; return n; }
function labeled(key, n) { const l = el('label'); l.append(span(key), n); return l; }
function check(key, checked = false) {
    const box = field('checkbox'); box.checked = checked;
    const label = el('label'); label.append(box, span(key)); return {box, label};
}
function options(n, entries) { n.replaceChildren(...entries.map(([v, t]) => new Option(t, v))); }
function picker(keys, change) {
    const n = el('select'); keys.forEach((k,i) => n.append(tr(new Option('',i), k)));
    n.onchange = change; return n;
}
function debounce(fn, delay) {
    let timer; return (...args) => { clearTimeout(timer); timer = setTimeout(() => fn(...args), delay); };
}
async function translate(code) {
    if (code && locale === code) return;
    labels = await request('labels'); locale = code;
    applyLabels();
}
function applyLabels() {
    for (const n of document.querySelectorAll('[data-label]')) n.textContent = labels[n.dataset.label];
}
let starting;
async function activate(value) {
    active = value;
    if (!value) return;
    if (!starting) starting = (async () => {
        await translate();
        if (!built) { build(); applyLabels(); built = true; }
    })();
    await starting;
    if (active) await opened();
}
async function reloadTool() { if (active && starting) { await starting; await opened(); } }
function periodic(ms, fn) {
    let busy = false;
    setInterval(async () => {
        if (!active || !built || busy) return;
        busy = true;
        try { await fn(); } finally { busy = false; }
    }, ms);
}
function shortcut(e) { return (e.metaKey || e.ctrlKey) && !e.altKey; }
function handled(e) { e.preventDefault(); e.stopPropagation(); }
document.addEventListener('keydown', e => {
    if (e.isComposing) return;
    if (e.key === 'F3') { handled(e); if (!e.repeat) request('toggleConsole'); }
});
