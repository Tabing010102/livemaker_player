const search = field('search'), list = el('select','fontlist'), scale = field('number');
const cover = field('checkbox'), filterName = el('span'), live = check('FontLive'), sample = el('p','fontsample'), count = el('small');
let model, current, generation = 0;
async function filter() {
    const ticket = ++generation;
    const result = await request('filter',{search:search.value,coverage:cover.checked});
    if (!result || ticket !== generation) return;
    list.replaceChildren(); let group = list, matches = 0;
    for (const i of result.indices) {
        const r = model.rows[i];
        if (r.header) { group = el('optgroup'); group.label = r.primary; list.append(group); continue; }
        const o = new Option((i === model.current ? '✓ ' : '') + r.primary + (r.secondary ? ' · '+r.secondary : ''),i);
        if (!r.symbol && !r.missing && r.face) o.style.fontFamily = JSON.stringify(r.face.family);
        if (r.missing || r.symbol) o.title = labels[r.symbol ? 'FontSymbol' : 'FontMissingGlyphs'];
        group.append(o); matches++;
    }
    list.value = String(current);
    count.textContent = result.empty ? labels.FontEmpty : labels.FontCount.replace('{0}',matches).replace('{1}',model.rows.filter(r=>!r.header).length);
}
function event(kind) {
    if (!model) return;
    return request('event',{session:model.session, kind,index:current,scale:scale.valueAsNumber});
}
function preview() {
    const face = model.rows[current]?.face?.family || model.defaultFace;
    sample.style.fontFamily = face ? JSON.stringify(face) : '';
    if (live.box.checked && scale.validity.valid && scale.value) event('Preview');
}
function build() {
    search.className = 'grow'; search.oninput = debounce(filter,80);
    list.size = 12; list.setAttribute('aria-label',labels.ChooseFont);
    list.onchange = () => { if (list.value) { current = Number(list.value); preview(); } };
    list.ondblclick = () => commit();
    cover.checked = true; cover.onchange = filter; const label = el('label');label.append(cover,filterName);
    scale.min = 50; scale.max = 200; scale.step = 1; scale.oninput = preview;
    function step(delta) { scale.value = Math.max(50,Math.min(200,(Number(scale.value)||100)+delta)); preview(); }
    scale.onkeydown = e => {
        if (e.key === 'ArrowUp' || e.key === 'ArrowDown') { handled(e); step(e.key === 'ArrowUp' ? 5 : -5); }
    };
    scale.onwheel = e => { if (document.activeElement === scale) { e.preventDefault(); step(e.deltaY < 0 ? 5 : -5); } };
    live.box.onchange = () => live.box.checked ? preview() : event('RevertPreview');
    function restore() { current = model.rows.findIndex(r => !r.header && r.value == null); scale.value = 100; filter(); preview(); }
    function commit() { if (scale.reportValidity() && scale.value) event('Commit'); }
    document.addEventListener('keydown', e => {
        if (e.isComposing) return;
        if (['F8','Escape','F7','F9'].includes(e.key)) {
            handled(e); if (!e.repeat) event(({F7:'NextLanguage',F9:'Reload'})[e.key] || 'Cancel');
        } else if (shortcut(e) && e.key.toLowerCase() === 'f') { handled(e); search.focus(); search.select(); }
        else if (e.key === 'Enter') { handled(e); commit(); }
        else if (e.key === 'ArrowDown' && document.activeElement === search) { handled(e); list.focus(); }
    });
    main.append(row(search,label),list,row(labeled('SizeLabel',scale),'%',count),span('FontPreview'),sample,live.label,
        row(button('FontRestore',restore),button('FontCancel',()=>event('Cancel')),button('FontOk',commit)));
}
async function opened() {
    const next = await request('model'); if (!next) return;
    await translate(next.chinese ? 'zh':'en');
    if (model?.session !== next.session) {
        current = next.current; search.value = ''; cover.checked = true; live.box.checked = true; scale.value = next.scale;
    }
    model = next; filterName.textContent = next.filter; sample.textContent = next.previewText;
    search.placeholder = labels.FontSearch; search.setAttribute('aria-label',labels.FontSearch);
    await filter(); preview();
}
