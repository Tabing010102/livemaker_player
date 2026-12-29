const state = {value:null};
function agentLanguage() { return translate(state.language); }
function agentResult(result) {
    if (result === 'ok') return labels.AgentResultOk;
    if (result === 'read_only') return labels.AgentResultDenied;
    if (result === 'paused') return labels.AgentResultPaused;
    if (result === 'timeout') return labels.AgentResultTimeout;
    if (result === 'invalid_params') return labels.AgentResultInvalid;
    if (result === 'not_found') return labels.AgentResultNotFound;
    if (result.startsWith('failed:')) return `${labels.AgentResultFailed}${result.slice(7)}`;
    return result;
}
function render(snapshot) {
    state.value = snapshot.state;
    const s = state.value, rows = s.requests || [];
    document.querySelector('#status').textContent = s.paused ? `○ ${labels.AgentPaused.replace('{0}', s.pid)}` : `● ${labels.AgentRunning.replace('{0}', s.pid)}`;
    document.querySelector('#pause').textContent = labels[s.paused ? 'AgentResumeBtn' : 'AgentPauseBtn'];
    document.querySelector('#cli').checked = s.cliEnabled; document.querySelector('#mcp').checked = s.mcpEnabled; document.querySelector('#http').checked = s.httpEnabled; document.querySelector('#readonly').checked = s.readOnly;
    document.querySelector('#port').value = String(s.httpPort || 0); document.querySelector('#address').value = s.httpUrl || `lmplayer mcp --pid ${s.pid}`;
    document.querySelector('#log').replaceChildren(...rows.slice().reverse().map(r => el('div', 'agent-log', `${new Date(r.time).toLocaleTimeString()}  ${r.source}  ${r.action}  ${Number(r.durationMs).toFixed(1)} ms  ${agentResult(r.result)}`)));
}
async function opened() { Object.assign(state, await request('open')); await translate(state.language); render(state); }
function build() {
    const status = el('strong'); status.id = 'status'; const pause = button('AgentPauseBtn', () => request('pause', !state.value.paused)); pause.id = 'pause';
    const ro = check('AgentReadOnly'); ro.box.id = 'readonly'; ro.box.onchange = () => request('readonly', ro.box.checked);
    const cli = check('AgentCliEnable'); cli.box.id = 'cli'; cli.box.onchange = () => request('cli', cli.box.checked);
    const copyCmd = button('AgentCopyCmd', () => request('copy', `lmplayer ctl status --pid ${state.value.pid}`));
    const mcp = check('AgentMcpEnable'); mcp.box.id = 'mcp'; mcp.box.onchange = () => request('mcp', mcp.box.checked);
    const http = check('AgentHttpEnable'); http.box.id = 'http'; const port = field(); port.id = 'port'; const apply = button('AgentHttpApply', () => request('http', {enabled:http.box.checked, port:Number(port.value)||0})); const address = field(); address.id = 'address'; address.readOnly = true;
    const copyStdio = button('AgentCopyStdio', () => request('copy', state.stdioConfiguration || ''));
    const copyHttp = button('AgentCopyHttp', () => request('copy', state.httpConfiguration || ''));
    const title = tr(el('h3'), 'AgentLogTitle'); const clear = button('AgentLogClear', () => request('clear')); const log = el('div'); log.id = 'log';
    main.append(row(status, pause), ro.label, tr(el('h3'), 'AgentCliGroup'), row(cli.label, copyCmd), labeled('AgentMcpGroup', el('span')), row(mcp.label), row(http.label, labeled('AgentHttpPort', port), apply), address, row(copyStdio, copyHttp), row(title, clear), log);
    document.addEventListener('keydown', e => { if (e.isComposing) return; if (e.key === 'Escape') request('hide'); });
}
periodic(500, async () => render((await request('state'))));
