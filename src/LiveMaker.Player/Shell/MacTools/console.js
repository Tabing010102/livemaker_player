const nav = el('nav'), logText = el('textarea','scroll'), cmd = field(), find = field('search');
const hint = el('small'), statusLine = el('footer');
let follow = true, wrap = true, menuKey = '', entries = new Map();
function caption(text) {
    return text.split('\t')[0].replace(/\(&[a-z]\)/gi,'').replace(/&&|&/g, s => s === '&&' ? '&' : '');
}
function menuBar(menus) {
    const key = JSON.stringify(menus);
    if (key === menuKey) return;
    menuKey = key; entries.clear(); nav.replaceChildren();
    for (const group of menus) {
        const select = el('select');
        select.setAttribute('aria-label',caption(group.text));
        select.append(new Option(caption(group.text),''));
        function add(items, parents) {
            for (const item of items) {
                if (item.id === '-') continue;
                if (item.items) { add(item.items, [...parents,caption(item.text)]); continue; }
                const text = [...parents,caption(item.text)].join(' › ') + (item.id === 'restart' ? '  Ctrl+Shift+R' : '');
                const opt = new Option((item.checked ? '✓ ' : '') + text, item.id);
                opt.disabled = !item.enabled;
                select.append(opt); entries.set(item.id,item);
            }
        }
        add(group.items, []); select.onchange = () => { const id = select.value; select.selectedIndex = 0; invoke(id); };
        nav.append(select);
    }
}
async function refresh() {
    const state = await request('state',{scroll:follow, wrap});
    await translate(state.language);
    menuBar(state.menus);
    if (state.reset || state.lines.length) {
        const pos = logText.scrollTop, a = logText.selectionStart, b = logText.selectionEnd;
        const tail = follow && a === b && logText.scrollTop + logText.clientHeight + 2 >= logText.scrollHeight;
        let text = (state.reset ? '' : logText.value) + state.lines.map(x => x + '\n').join('');
        let trim = 0;
        if (text.length > 180000) { trim = text.indexOf('\n',text.length-120000)+1; text = text.slice(trim); }
        logText.value = text; logText.setSelectionRange(Math.max(0,a-trim),Math.max(0,b-trim));
        logText.scrollTop = tail ? logText.scrollHeight : pos;
    }
    statusLine.textContent = state.status;
}
function findLog(back) {
    if (!find.value) { find.focus(); return; }
    const log = logText.value.toLowerCase(), term = find.value.toLowerCase();
    let index = back ? log.lastIndexOf(term,logText.selectionStart-1) : log.indexOf(term,logText.selectionEnd);
    if (index < 0) index = back ? log.lastIndexOf(term) : log.indexOf(term);
    if (index < 0) { hint.textContent = labels.CNoMatch; return; }
    logText.focus(); logText.setSelectionRange(index,index+term.length);
}
async function invoke(id) {
    switch (id) {
        case 'CHide': return request('hide');
        case 'CFind': find.focus(); find.select(); return;
        case 'CFindNext': return findLog(false);
        case 'CFindPrevious': return findLog(true);
        case 'CCopy': return request('copy',logText.value.slice(logText.selectionStart,logText.selectionEnd));
        case 'CCopyAll': return request('copy',logText.value);
        case 'CClear': await request('clear'); break;
        case 'CScroll': follow = !follow; break;
        case 'CWrap': wrap = !wrap; logText.wrap = wrap ? 'soft' : 'off'; break;
        default: if (entries.get(id)?.enabled) await request('menu', id);
    }
    await refresh();
}
async function run() {
    const text = cmd.value.trim();
    if (!text) return;
    cmd.value = ''; const result = await request('run',text);
    hint.textContent = result.success ? labels.CReady : result.text;
    await refresh();
}
async function commandHint() {
    const text = cmd.value, msg = await request('hint',{text, caret:cmd.selectionStart});
    if (cmd.value === text) hint.textContent = msg;
}
function build() {
    logText.id = 'log'; logText.readOnly = true; logText.spellcheck = false;
    logText.style.fontFamily = 'ui-monospace, monospace'; logText.setAttribute('aria-label',labels.CLog);
    cmd.className = 'grow'; cmd.setAttribute('aria-label',labels.EnterCommand); cmd.autocomplete = 'off'; cmd.spellcheck = false;
    find.placeholder = labels.CFindCue; find.setAttribute('aria-label',labels.CFind);
    find.onkeydown = e => { if (e.key === 'Enter' && !e.isComposing) findLog(e.shiftKey); };
    cmd.oninput = commandHint;
    cmd.onkeydown = async e => {
        if (e.isComposing) return;
        if (e.key === 'Enter') { handled(e); await run(); }
        if (['ArrowUp','ArrowDown','Tab'].includes(e.key)) {
            handled(e);
            const args = {text:cmd.value, caret:cmd.selectionStart, direction:e.key === 'ArrowUp' || e.shiftKey ? -1 : 1};
            if (e.key === 'Tab') {
                const result = await request('complete',args);
                if (result) { cmd.value = result.text; cmd.setSelectionRange(result.caret,result.caret); hint.textContent = result.hint; }
            } else { cmd.value = await request('history',args); await commandHint(); }
        }
    };
    document.addEventListener('keydown', e => {
        if (e.isComposing) return;
        if (e.ctrlKey && e.shiftKey && !e.altKey && !e.metaKey && e.key.toLowerCase() === 'r' && e.target !== cmd && e.target !== find) {
            handled(e); if (!e.repeat) invoke('restart'); return;
        }
        const id = shortcut(e) ? ({o:'PathOpen', e:'vars', f:'CFind', g:e.shiftKey?'CFindPrevious':'CFindNext', l:'CClear', m:'mute','=':'scale +','-':'scale -'})[e.key.toLowerCase()]
            : ({F4:'perf next',F6:'overlay',F7:'language next',F8:e.shiftKey?'font next':'font pick',F9:'reload',F10:'layout',F11:'full',F12:'shot'})[e.key];
        if (id) { handled(e); if (!e.repeat) invoke(id); }
    });
    main.append(nav,row(find,button('CFindPrevious',()=>findLog(true)),button('CFindNext',()=>findLog(false)),
        button('CClearButton',()=>invoke('CClear'))),logText,row(cmd,button('CRunButton',run)),hint,statusLine);
    periodic(500, refresh);
}
async function opened() { await refresh(); await commandHint(); cmd.focus(); }
