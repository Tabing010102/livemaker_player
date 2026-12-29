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
    const status = s.paused ? labels.AgentPaused : !s.cliEnabled && !s.mcpEnabled ? labels.AgentStopped : s.cliEnabled && s.mcpEnabled ? labels.AgentRunningBoth : s.cliEnabled ? labels.AgentRunningCli : labels.AgentRunningMcp;
    document.querySelector('#status').textContent = `${s.paused || !s.cliEnabled && !s.mcpEnabled ? '○' : '●'} ${status.replace('{0}', s.pid)}`;
    document.querySelector('#pause').textContent = labels[s.paused ? 'AgentResumeBtn' : 'AgentPauseBtn'];
    const cli = document.querySelector('#cli'), mcp = document.querySelector('#mcp'), http = document.querySelector('#http'), readonly = document.querySelector('#readonly');
    const port = document.querySelector('#port'), address = document.querySelector('#address'), apply = document.querySelector('#http-apply');
    const copyStdio = document.querySelector('#copy-stdio'), copyHttp = document.querySelector('#copy-http');
    cli.checked = s.cliEnabled; mcp.checked = s.mcpEnabled; http.checked = s.httpEnabled; readonly.checked = s.readOnly;
    if (document.activeElement !== port) port.value = String(s.httpPort || 0);
    const mcpOff = !s.mcpEnabled; http.disabled = mcpOff; port.disabled = mcpOff; apply.disabled = mcpOff; copyStdio.disabled = mcpOff; copyHttp.disabled = mcpOff || !s.httpEnabled;
    address.value = mcpOff ? labels.AgentHttpOff : s.httpUrl || `lmplayer mcp --pid ${s.pid}`;
    document.querySelector('#log-title').textContent = labels.AgentLogTitle.replace('{0}', String(rows.length));
    const entries = rows.slice().reverse().map(r => el('div', 'agent-log', `${new Date(r.time).toLocaleTimeString()}  ${r.source}  ${r.action}  ${Number(r.durationMs).toFixed(1)} ms  ${agentResult(r.result)}`));
    document.querySelector('#log').replaceChildren(...(entries.length ? entries : [el('div', 'agent-empty', labels.AgentEmptyLog)]));
}
async function opened() { Object.assign(state, await request('open')); await translate(state.language); render(state); }
function build() {
    const status = el('strong'); status.id = 'status'; const pause = button('AgentPauseBtn', () => request('pause', !state.value.paused)); pause.id = 'pause';
    const ro = check('AgentReadOnly'); ro.box.id = 'readonly'; ro.box.onchange = () => request('readonly', ro.box.checked);
    const cli = check('AgentCliEnable'); cli.box.id = 'cli'; cli.box.onchange = () => request('cli', cli.box.checked);
    const copyCmd = button('AgentCopyCmd', () => request('copy', `lmplayer ctl status --pid ${state.value.pid}`));
    const mcp = check('AgentMcpEnable'); mcp.box.id = 'mcp'; mcp.box.onchange = () => request('mcp', mcp.box.checked);
    const http = check('AgentHttpEnable'); http.box.id = 'http'; const port = field(); port.id = 'port'; const apply = button('AgentHttpApply', () => request('http', {enabled:http.box.checked, port:Number(port.value)||0})); apply.id = 'http-apply'; http.box.onchange = () => request('http', {enabled:http.box.checked, port:Number(port.value)||0}); const address = field(); address.id = 'address'; address.readOnly = true;
    const copyStdio = button('AgentCopyStdio', () => request('copy', state.stdioConfiguration || '')); copyStdio.id = 'copy-stdio';
    const copyHttp = button('AgentCopyHttp', () => request('copy', state.httpConfiguration || '')); copyHttp.id = 'copy-http';
    const title = tr(el('h3'), 'AgentLogTitle'); title.id = 'log-title'; const clear = button('AgentLogClear', () => request('clear')); const log = el('div'); log.id = 'log';
    const mcpTitle = tr(el('h3'), 'AgentMcpGroup');
    main.append(row(status, pause), ro.label, tr(el('h3'), 'AgentCliGroup'), row(cli.label, copyCmd), mcpTitle, row(mcp.label), row(http.label, labeled('AgentHttpPort', port), apply), address, row(copyStdio, copyHttp), row(title, clear), log);
    document.addEventListener('keydown', e => { if (e.isComposing) return; if (e.key === 'Escape') request('hide'); });
}
periodic(500, async () => render((await request('state'))));
