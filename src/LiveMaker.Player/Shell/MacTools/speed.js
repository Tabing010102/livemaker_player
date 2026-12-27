const multiplier = field(), maximum = check('SpeedUseMax');
let initialized = false;
function speedState(state) {
    multiplier.value = state.isMax ? '1' : String(state.speed);
    maximum.box.checked = state.isMax; multiplier.disabled = state.isMax;
}
async function speedLanguage() { await translate(await request('language')); }
function build() {
    multiplier.type = 'text'; multiplier.inputMode = 'decimal'; multiplier.className = 'grow'; multiplier.style.textAlign = 'right';
    multiplier.setAttribute('aria-label', labels.SpeedInputLabel);
    maximum.box.onchange = () => multiplier.disabled = maximum.box.checked;
    const unit = el('span', null, '×'), hint = tr(el('small'), 'SpeedHint'), message = tr(el('div'), 'SpeedRangeError');
    message.id = 'speedError'; message.hidden = true;
    async function apply() {
        const value = multiplier.value;
        if (!maximum.box.checked && (!Number.isFinite(Number(value)) || Number(value) < .01 || Number(value) > 100)) { message.hidden = false; return; }
        message.hidden = true; await request('apply', {value, max:maximum.box.checked});
    }
    main.append(labeled('SpeedInputLabel', multiplier), unit, maximum.label, hint, message,
        row(button('FontOk', apply), button('FontCancel', () => request('hide'))));
    document.addEventListener('keydown', e => { if (e.isComposing) return; if (e.key === 'Escape') request('hide'); if (e.key === 'Enter') apply(); });
}
async function opened() {
    const state = await request('open'); await translate(state.language); speedState(state); initialized = true;
}
function refreshLanguage() { if (active && initialized) speedLanguage(); }
periodic(500, refreshLanguage);
