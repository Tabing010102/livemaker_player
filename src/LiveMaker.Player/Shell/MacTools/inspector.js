const categoryKeys = ['VarAll','VarGlobal','VarPersistent','VarLocal','VarAuto','VarSystem','VarFrame','VarTables','VarLocked','VarRecent'];
const search = field('search'), table = el('table','vars'), viewport = el('div','scroll'), value = el('textarea','editor');
const auto = check('VarAutoRefresh',true), within = check('VarWithinResults'), historyList = el('select'), info = el('small'), detail = el('small');
const filters = row(), toolbar = row(), footer = row(), editbar = row(), editActions = [];
let query = {}, offset = 0, page, editing, dirty = false, revision = 0, stack = [];
let category, match, texts, type, compare, goBack, expand, grid, prev, next, undo, redo, batch, apply, lock, unlock;
function sessionChanged(generation) {
    sessionGeneration = generation; ++revision;
    query = {}; stack = []; offset = 0; page = editing = lastRows = undefined; dirty = false;
    if (!built) return;
    value.value = info.textContent = detail.textContent = ''; within.box.checked = false;
    viewport.scrollTop = viewport.scrollLeft = 0; table.replaceChildren(); historyList.replaceChildren(); delete historyList.dataset.values;
    for (const n of [value,historyList,apply,lock,unlock,undo,redo,batch,goBack,expand,grid,prev,next,compare,...editActions]) n.disabled = true;
    syncFilters(); showError(''); if (active) browse(true);
}
function renew() { offset = 0; viewport.scrollTop = 0; return browse(true); }
async function browse(rebuild = false) {
    const ticket = ++revision;
    const result = await request('browse',{query,offset,rebuild});
    if (ticket !== revision || !result) return;
    await translate(result.language);
    if (ticket !== revision) return;
    const scrollY = viewport.scrollTop, scrollX = viewport.scrollLeft;
    page = result; offset = page.offset;
    const content = JSON.stringify([locale, query, page.lines, page.column, page.gridHeaders]);
    if (content !== lastRows) { lastRows = content; renderTable(); }
    viewport.scrollTop = scrollY; viewport.scrollLeft = scrollX;
    const item = page.item;
    if (!dirty || item?.row.address !== editing?.address || page.count !== 1) {
        editing = item?.row; value.value = page.count === 1 ? editing?.value || '' : ''; dirty = false;
    }
    categoryKeys.forEach((k,i)=>{category.options[i].textContent = labels[k]+' ('+page.counts[i].matches+')';});
    const values = [['',labels.VarHistory], ...page.options.map(v => [v,v])];
    if (item?.original != null) values.push([item.original,labels.VarFillOriginal]);
    if (item?.translation != null) values.push([item.translation,labels.VarFillTranslation]);
    const listKey = JSON.stringify(values);
    if (historyList.dataset.values !== listKey) { options(historyList,values); historyList.dataset.values = listKey; }
    historyList.disabled = historyList.options.length < 2;
    const editable = page.count === 1 && item?.row.writable && !item?.row.expandable;
    value.disabled = apply.disabled = lock.disabled = !editable; unlock.disabled = !item?.locks || page.count !== 1;
    expand.disabled = !item?.row.expandable; goBack.disabled = !stack.length; grid.disabled = !page.canGrid;
    grid.textContent = labels[page.grid ? 'VarList':'VarGrid'];
    batch.disabled = !page.count; prev.disabled = !offset; next.disabled = offset+page.lines.length>=page.total;
    undo.disabled = !page.canUndo; redo.disabled = !page.canRedo; editActions.forEach(n=>n.disabled=!page.count);
    compare.disabled = !page.snapshot;
    info.textContent = (page.total ? (offset+1)+'–'+(offset+page.lines.length) : '0')+' / '+page.total+
        (page.snapshot?' · '+labels.VarSnapshot+' '+page.snapshot:'')+(page.limited?' · '+labels.VarScanLimit:'')+
        (page.indexError?' · '+page.indexError:'');
    detail.textContent = page.count > 1 ? labels.VarNewValues.replace('{0:N0}',page.count) : item?.row.address || query.parent || '';
}
let lastRows;
function renderTable() {
    const header = table.tHead || table.createTHead(); header.replaceChildren();
    const hr = header.insertRow();
    function heading(name,sort,column = 0) {
        const th = el('th',null,name + (query.sort === sort && (query.sortCell || 0) === column ? (query.descending?' ▾':' ▴') : ''));
        th.onclick = () => { const same = query.sort === sort && (query.sortCell || 0) === column;
            query = {...query,sort:same && query.descending ? 0 : sort,descending:same && !query.descending,sortCell:column}; renew(); };
        hr.append(th);
    }
    if (page.grid) {
        heading(labels.VarIndex,8);
        page.gridHeaders.forEach((name,i)=>heading(name,10,i));
    } else {
        for (const [key,sort] of [['VarName',1],['VarTranslatedName',11],['VarCategory',2],['VarType',3],['VarValue',4],['VarParallel',5],['VarSnapshotValue',12],['VarLockColumn',6],['VarLocation',7]]) {
            heading(labels[key],sort);
        }
    }
    const body = table.tBodies[0] || table.createTBody(); body.replaceChildren();
    for (const [index,line] of page.lines.entries()) {
        const r = body.insertRow(); if (line.selected) r.className = 'selected';
        const absolute = page.offset + index;
        if (page.grid) r.insertCell().textContent = line.index;
        for (const [col,item] of line.cells.entries()) {
            const values = page.grid ? [item?.display || ''] : item ? [
                (item.row.expandable ? '▸ ' : '')+(item.index || item.name),item.translatedName,labels[categoryKeys[item.category]],item.type,item.display,
                [item.original,item.translation].filter(Boolean).join(' → '),item.snapshot || '',item.locks || '',item.position] : [''];
            for (const text of values) {
                const td = r.insertCell(); td.textContent = text; td.title = String(text);
                if (!item) continue;
                if (page.grid && line.selected && col === page.column) td.className = 'cell';
                td.onclick = e => {
                    if (e.detail === 2 && item.row.expandable) { enter(item); return; }
                    selectRow(absolute,col,e.shiftKey?'range':(e.metaKey || e.ctrlKey)?'toggle':'one');
                };
            }
        }
    }
}
async function selectRow(i,column,mode) {
    const generation = sessionGeneration;
    await request('select',{row:i,column,mode,version:page.version}); if (generation === sessionGeneration) await browse();
}
function enter(item) {
    if (!item?.row.expandable) return;
    stack.push({query:{...query},offset}); query = {parent:item.row.address,category:query.category || 0}; syncFilters(); renew();
}
function syncFilters() {
    for (const [n,k] of [[category,'category'],[match,'match'],[texts,'text'],[type,'type'],[compare,'compare']]) n.value = query[k] ?? (k==='text'?3:0);
    search.value = query.search || '';
}
function build() {
    function filterPicker(keys,key) {
        const n = picker(keys,()=>{ query = {...query,[key]:Number(n.value)};
            if(key==='category') { delete query.parent; stack=[]; } renew(); }); return n;
    }
    category = filterPicker(categoryKeys,'category'); match = filterPicker(['VarBoth','VarNameOnly','VarValueOnly'],'match');
    texts = filterPicker(['VarCurrent','VarOriginal','VarTranslation','VarTexts'],'text');
    type = filterPicker(['VarAll','VarInteger','VarFloat','VarBoolean','VarString','VarArray','VarTable'],'type');
    compare = filterPicker(['VarAll','VarChanged','VarUnchanged','VarIncreased','VarDecreased'],'compare');
    syncFilters(); search.className = 'grow'; search.placeholder = labels.VarCue; search.setAttribute('aria-label', labels.VarFind);
    search.oninput = debounce(()=>{query = {...query,search:search.value}; renew();},120);
    goBack = button('VarBack',()=>{const previous=stack.pop(); if(previous){query=previous.query; offset=previous.offset;syncFilters();browse(true);}});
    expand = button('VarExpand',()=>enter(page.item));
    grid = button('VarGrid',()=>{query={...query,grid:!page.grid};renew();});
    const refresh = button('VarRefresh',()=>browse(true));
    const snapshot = button('VarRecordSnapshot',async()=>{if (await request('snapshot',within.box.checked)) await browse(true);});
    filters.append(labeled('VarCategory',category),search,labeled('VarMatch',match),labeled('VarText',texts),labeled('VarType',type));
    toolbar.append(goBack,expand,grid,refresh,auto.label,snapshot,within.label,labeled('VarCompare',compare));
    viewport.append(table); viewport.tabIndex = 0;
    prev = el('button',null,'‹'); next = el('button',null,'›');
    prev.onclick=()=>{offset=Math.max(0,offset-80);browse();}; next.onclick=()=>{offset+=page.lines.length;browse();};
    footer.append(prev,next,info);
    value.oninput = ()=>dirty=true; value.setAttribute('aria-label',labels.VarEditValue);
    historyList.onchange=()=>{if(historyList.selectedIndex>0){value.value=historyList.value;dirty=true;}};
    async function edit(action) {
        const result = await request(action,{row:editing,value:value.value});
        if (!result) return;
        showError(result.success?'':result.text); if(result.success)dirty=false; await browse(true);
    }
    apply=button('VarApply',()=>edit('set'));lock=button('VarLock',()=>edit('lock'));unlock=button('VarUnlock',()=>edit('unlock'));
    batch=button('BatchEdit',()=>request('batch'));
    async function replay(action) {const result=await request(action);if(!result)return;showError(result.success?'':result.text);await browse(true);}
    undo=button('VarUndo',()=>replay('undo'));redo=button('VarRedo',()=>replay('redo'));
    const copy=el('select'); options(copy,[['',labels.CCopy],[4,labels.VarCopyName],[5,labels.VarCopyValue],[6,labels.VarCopyAddress],[7,labels.VarCopySet]]);
    copy.onchange=()=>{if(copy.value) request('copySelection',Number(copy.value));copy.selectedIndex=0;};editActions.push(copy);
    editbar.append(apply,lock,unlock,batch,undo,redo,historyList,copy);
    document.addEventListener('keydown',e=>{
        if (e.isComposing) return;
        if (shortcut(e) && e.key.toLowerCase()==='f'){handled(e);search.focus();search.select();}
        else if (e.target===value && shortcut(e) && e.key==='Enter'){handled(e); if(!apply.disabled)edit('set');}
        else if (page && (e.target===viewport || viewport.contains(e.target))){
            if(e.key==='F5'){handled(e);browse(true);}
            if(shortcut(e)&&e.key.toLowerCase()==='a'&&page.total){handled(e);selectRow(page.offset,page.column,'all');}
            if(e.key==='Enter'){handled(e);if(page.item?.row.expandable)enter(page.item);else value.focus();}
            if(['ArrowUp','ArrowDown'].includes(e.key)&&page.total){handled(e);
                const index=page.lines.findIndex(l=>l.selected);
                const target=Math.max(0,Math.min(page.total-1,page.offset+index+(e.key==='ArrowUp'?-1:1)));
                if(target<offset || target>=offset+page.lines.length)offset=target;
                selectRow(target,page.column,e.shiftKey?'range':'one');
            }
        }
    });
    main.append(filters,toolbar,viewport,footer,detail,value,editbar);
    periodic(700,async()=>{if(auto.box.checked)await browse();});
}
async function opened() { await browse(true); }
