const ops = ['BatchSet','BatchAdd','BatchSubtract','BatchMultiply','BatchInvert','VarLock','VarUnlock'];
const input = field(), also = check('BatchAlsoLock'), columns = check('BatchColumns'), table = el('table'), summary = el('small');
let operation, apply, version = 0;
function draft() {
    const op = Number(operation.value);
    return {operation:op,value:op === 5 && !input.value ? null : input.value,alsoLock:op < 5 && also.box.checked,allColumns:columns.box.checked};
}
async function preview() {
    const ticket = ++version;
    apply.disabled = true;
    const op=Number(operation.value);
    input.disabled = [4,6,7].includes(op); also.box.disabled = op>=5;
    const result = await request('preview',draft());
    if(ticket!==version)return;
    summary.textContent=result.targets+' · '+result.summary;
    const body=table.tBodies[0] || table.createTBody(); body.replaceChildren();
    for(const line of result.lines){
        const r=body.insertRow(); for(const cell of [line.address,line.current,line.new])r.insertCell().textContent=cell;
    }
    apply.disabled=result.limited || (!result.changed && !draft().alsoLock);
}
function build() {
    operation=picker(ops,preview); input.oninput=()=>{apply.disabled=true;preview();};
    also.box.onchange=columns.box.onchange=preview;
    const head=table.createTHead().insertRow();
    for(const key of ['BatchAddress','BatchCurrent','BatchNew'])head.append(tr(el('th'),key));
    const scroll=el('div','scroll');scroll.append(table);
    apply=button('VarApply',async()=>{apply.disabled=true;const r=await request('apply',draft());if(!r.success){showError(r.text);await preview();}});
    main.append(row(labeled('BatchOperation',operation),labeled('VarEditValue',input)),row(also.label,columns.label),scroll,summary,
        row(button('FontCancel',()=>request('hide')),apply));
    document.onkeydown=e=>{if(e.key==='Escape')request('hide');};
}
async function opened() {
    operation.value='0';input.value='';also.box.checked=columns.box.checked=false;
    showError('');await preview();input.focus();
}
