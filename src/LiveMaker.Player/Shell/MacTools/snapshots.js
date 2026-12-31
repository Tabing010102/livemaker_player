const list = el('table','snaps'), shelf = el('div','scroll'), pane = el('div','preview'), image = el('img'), statusLine = el('footer');
const count = el('small'), note = field(), emptyPreview = el('span');
let allRows = [], rows = [], selected = null, busy = false, reading = null, stale = false, save, restore, remove;
let filter, saveNote, editingId = null, dirty = false;
function current() { return rows.find(r => r.id === selected) || null; }
function draft() { return note.value.trim().replace(/[\r\n\t]+/g,' ').slice(0,200).replace(/[\uD800-\uDBFF]$/,'').trimEnd(); }
function updateDraft() {
    const r = current();
    dirty = !!r?.canEditNote && draft() !== r.note;
    saveNote.disabled = busy || !dirty;
}
function update() {
    const r = current();
    save.disabled = busy; restore.disabled = busy || !r?.canRestore; remove.disabled = busy || !r;
    note.disabled = !r?.canEditNote;
    if (note.disabled) note.value = '';
    else if (editingId !== r.id || !dirty) note.value = r.note;
    editingId = note.disabled ? null : r.id;
    updateDraft();
    for (const line of list.tBodies[0].rows) line.classList.toggle('selected', line.dataset.id === selected);
    if (r?.preview) { if (image.getAttribute('src') !== r.preview) image.src = r.preview; image.hidden = false; }
    else { image.hidden = true; image.removeAttribute('src'); }
    emptyPreview.hidden = !image.hidden;
}
function choose(id) { selected = id; update(); }
function render() {
    const mode = filter.selectedIndex;
    rows = mode === 0 ? allRows : allRows.filter(r => r.isAuto === (mode === 2));
    count.textContent = (mode === 0 ? labels.SnapCountAll : labels.SnapCountFiltered)
        .replace('{0}', rows.length).replace('{1}', allRows.length);
    note.placeholder = labels.SnapNoteCue;
    const body = list.tBodies[0]; body.replaceChildren();
    if (!current()) selected = null;
    for (const r of rows) {
        const line = body.insertRow(); line.dataset.id = r.id;
        for (const text of [r.time, r.note, r.text, r.status]) { const cell = line.insertCell(); cell.textContent = text; cell.title = text; }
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
                allRows = result.rows; render();
            } while (stale);
        } finally { reading = null; }
    })();
}
async function run(action) {
    const r = current();
    if (busy || action === 'restore' && !r?.canRestore || action === 'delete' && !r || action === 'note' && !dirty) return;
    const args = action === 'save' ? null : action === 'note' ? {id:r.id, note:draft()} : r.id;
    busy = true; update();
    try {
        const reply = await request(action, args);
        if (reply) statusLine.textContent = reply.text;
        if (action === 'note' && reply?.success) {
            if (editingId === args.id && draft() === args.note) dirty = false;
            r.note = args.note;
        }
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
    main.classList.add('snapshots');
    filter = picker(['SnapFilterAll','SnapFilterManual','SnapFilterAuto'], render);
    const top = row(labeled('SnapFilterLabel', filter), count); top.classList.add('spread');
    const head = list.createTHead().insertRow(); list.createTBody();
    for (const key of ['SnapColTime','SnapColNote','SnapColText','SnapColStatus']) head.append(tr(el('th'),key));
    shelf.append(list); shelf.tabIndex = 0; pane.append(image,tr(emptyPreview,'SnapNoPreview')); image.alt = ''; image.hidden = true;
    note.maxLength = 200; note.oninput = updateDraft;
    saveNote = button('SnapNoteSave',()=>run('note'));
    const side = el('div','snapshot-side'); side.append(pane,labeled('SnapNoteLabel',note),saveNote);
    save = button('SnapSave',()=>run('save')); restore = button('SnapRestore',()=>run('restore')); remove = button('SnapDelete',()=>run('delete'));
    const split = el('div','split'); split.append(shelf,side);
    const actions = row(row(save,restore,remove),button('SnapClose',()=>request('hide'))); actions.classList.add('spread');
    main.append(top,split,actions,statusLine); render();
    document.addEventListener('keydown', e => {
        if (e.isComposing || e.metaKey || e.ctrlKey || e.altKey) return;
        if (e.target === note) {
            if (e.key === 'Enter') { handled(e); run('note'); return; }
            if (e.key !== 'Escape') return;
            if (dirty) { handled(e); note.value = current().note; updateDraft(); shelf.focus(); return; }
        }
        if (e.target === filter && e.key !== 'Escape') return;
        if (e.target === saveNote && e.key === 'Enter') return;
        if (e.key === 'Escape') { handled(e); request('hide'); }
        else if (e.key === 'Enter') { handled(e); run('restore'); }
        else if (e.key === 'Delete' || e.key === 'Backspace') { handled(e); run('delete'); }
        else if (e.key === 'ArrowUp' || e.key === 'ArrowDown') { handled(e); move(e.key === 'ArrowUp' ? -1 : 1); }
    });
    // Also list snapshots published by another window or process, and relabel rows after `lang`.
    periodic(1000, async () => {
        if (busy) return;
        const state = await request('changed'), before = locale, openedText = labels.SnapOpened;
        await translate(state.language);
        if (statusLine.textContent === openedText) statusLine.textContent = labels.SnapOpened;
        if (state.changed || locale !== before) await refresh();
    });
}
async function opened() {
    const state = await request('open');
    if (state.status != null) statusLine.textContent = state.status;
    await refresh(); shelf.focus();
}
