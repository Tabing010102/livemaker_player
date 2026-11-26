const preset = el('select'), inputs = [], used = [], pinned = [];
const idle = field('number'), never = check('CacheDisable');
let tiers;
function build() {
    const table = el('table'), head = table.createTHead().insertRow();
    for (const key of ['PsCache','CacheBudget','PsCurrent','PsPinned']) head.append(tr(el('th'),key));
    const body = table.createTBody();
    for (const [i,key] of ['CacheImage','CacheTexture','CacheAudio','CacheGlyphs'].entries()) {
        const r = body.insertRow(), input = field('number');
        input.min = 0; input.max = 4096; input.setAttribute('aria-label',labels[key]);
        r.insertCell().append(span(key)); r.insertCell().append(input);
        inputs.push(input); used.push(r.insertCell()); pinned.push(r.insertCell());
        input.oninput = () => {
            const tier = tiers.find(t => Object.values(t.budgets).slice(0,4).every((n,j) => inputs[j].valueAsNumber === n/1048576));
            preset.value = tier ? tier.n : '';
        };
    }
    idle.min = 5; idle.max = 3600; never.box.onchange = () => idle.disabled = never.box.checked;
    preset.onchange = async () => {
        if (preset.value) fill(await request('preset',Number(preset.value)),false);
    };
    async function apply() {
        showError(''); await request('apply',{values:[...inputs,idle].map(n=>n.value),never:never.box.checked});
    }
    main.append(labeled('CachePreset',preset),table,row(labeled('CacheEvict',idle),span('CacheUnit'),never.label),
        tr(el('small'),'CacheExplanation'),row(button('CacheRestore',async()=>fill(await request('restore'),true)),
            button('FontCancel',()=>request('hide')),button('FontOk',apply)));
    document.onkeydown = e => { if (e.key === 'Escape') request('hide'); if (e.key === 'Enter') apply(); };
    periodic(1000,usage);
}
function fill(model,resetIdle) {
    tiers = model.tiers; options(preset,[['',labels.PsCustom], ...tiers.map(t=>[t.n,t.label])]);
    preset.value = model.tier ?? '';
    inputs.forEach((n,i)=>n.value = model.values[i]);
    if (resetIdle) { idle.value = model.values[4]; never.box.checked = idle.disabled = model.never; }
}
async function usage() {
    const state = await request('usage'); await translate(state.language);
    const mib = n => (n/1048576).toFixed(1)+' MiB';
    used.forEach((c,i)=>{ c.textContent = state.rows ? mib(state.rows[i].bytes) : '—';
        pinned[i].textContent = state.rows && i<3 ? mib(state.rows[i].pinnedBytes) : '—'; });
}
async function opened() { fill(await request('open'),true); showError(''); await usage(); }
