const list = el('table','snaps'), shelf = el('div','scroll'), pane = el('div','preview'), image = el('img'), statusLine = el('footer');
let rows = [], selected = null, busy = false, reading = null, stale = false, save, restore, remove;
function current() { return rows.find(r => r.id === selected) || null; }
function update() {
    const r = current();
    save.disabled = busy; restore.disabled = busy || !r?.canRestore; remove.disabled = busy || !r;
    for (const line of list.tBodies[0].rows) line.classList.toggle('selected', line.dataset.id === selected);
    if (r?.preview) { if (image.getAttribute('src') !== r.preview) image.src = r.preview; image.hidden = false; }
    else { image.hidden = true; image.removeAttribute('src'); }
}
function choose(id) { selected = id; update(); }
function render() {
    const body = list.tBodies[0]; body.replaceChildren();
    if (!current()) selected = null;
    for (const r of rows) {
        const line = body.insertRow(); line.dataset.id = r.id;
        for (const text of [r.time, r.text, r.status]) { const cell = line.insertCell(); cell.textContent = text; cell.title = text; }
        line.onclick = () => choose(r.id);
        line.ondblclick = () => { choose(r.id); run('restore'); };
    }
    update();
}
function refresh() {
    if (reading) { stale = true; return reading; }
    return reading = (async () => {
        try {
            do {
                stale = false;
                const result = await request('rows');
                await translate(result.language);
                rows = result.rows; render();
            } while (stale);
        } finally { reading = null; }
    })();
}
async function run(action) {
    const r = current();
    if (busy || action === 'restore' && !r?.canRestore || action === 'delete' && !r) return;
    busy = true; update();
    try {
        const reply = await request(action, action === 'save' ? null : r.id);
        if (reply) statusLine.textContent = reply.text;
    } catch (e) { statusLine.textContent = e.message; }
    finally { busy = false; update(); }
    await refresh();
}
function move(step) {
    if (!rows.length) return;
    const index = rows.findIndex(r => r.id === selected);
    const next = index < 0 ? (step > 0 ? 0 : rows.length - 1) : Math.max(0, Math.min(rows.length - 1, index + step));
    choose(rows[next].id);
    list.tBodies[0].rows[next].scrollIntoView({block:'nearest'});
}
function build() {
    const head = list.createTHead().insertRow(); list.createTBody();
    for (const key of ['SnapColTime','SnapColText','SnapColStatus']) head.append(tr(el('th'),key));
    shelf.append(list); shelf.tabIndex = 0; pane.append(image); image.alt = ''; image.hidden = true;
    save = button('SnapSave',()=>run('save')); restore = button('SnapRestore',()=>run('restore')); remove = button('SnapDelete',()=>run('delete'));
    const split = el('div','split'); split.append(shelf,pane);
    const actions = row(row(save,restore,remove),button('SnapClose',()=>request('hide'))); actions.classList.add('spread');
    main.append(split,actions,statusLine);
    document.addEventListener('keydown', e => {
        if (e.isComposing || e.metaKey || e.ctrlKey || e.altKey) return;
        if (e.key === 'Escape') { handled(e); request('hide'); }
        else if (e.key === 'Enter') { handled(e); run('restore'); }
        else if (e.key === 'Delete' || e.key === 'Backspace') { handled(e); run('delete'); }
        else if (e.key === 'ArrowUp' || e.key === 'ArrowDown') { handled(e); move(e.key === 'ArrowUp' ? -1 : 1); }
    });
    // Also list snapshots published by another window or process, and relabel rows after `lang`.
    periodic(1000, async () => {
        if (busy) return;
        const state = await request('changed'), before = locale;
        await translate(state.language);
        if (state.changed || locale !== before) await refresh();
    });
}
async function opened() {
    const state = await request('open');
    if (state.status != null) statusLine.textContent = state.status;
    await refresh(); shelf.focus();
}
