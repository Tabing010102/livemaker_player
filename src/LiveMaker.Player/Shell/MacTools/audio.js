const slider = field('range'), value = el('output'), mute = check('AudioMute');
const reset = button('AudioDialogReset', () => command('reset'));
let version, revision = 0, pendingVolume = false, stepping = false;

function display() {
    const volume = slider.valueAsNumber;
    value.textContent = mute.box.checked ? labels.AudioDialogValueMuted.replace('{0}', volume) : `${volume}%`;
    value.style.color = mute.box.checked ? 'GrayText' : '';
    reset.disabled = volume === 100 && !mute.box.checked;
}
function volumeInput(commitNow) {
    const volume = slider.valueAsNumber;
    revision++; pendingVolume = !commitNow;
    if (volume > 0) mute.box.checked = false;
    display();
    request('volume', {volume, commitNow});
}
function release() {
    stepping = false;
    if (pendingVolume) volumeInput(true);
}
async function command(action, args) {
    revision++;
    const reply = await request(action, args);
    if (!reply.success) showError(reply.text);
    await syncAudio(true);
}
async function syncAudio(force = false) {
    const before = revision, state = await request('state');
    await translate(state.language);
    if (!active) return;
    if (before === revision && !pendingVolume && (force || version !== state.version)) {
        version = state.version;
        slider.value = state.volume;
        mute.box.checked = state.muted;
    }
    display();
}
function build() {
    slider.id = 'volume'; slider.min = 0; slider.max = 100; slider.step = 1; slider.className = 'grow';
    const label = tr(el('label'), 'AudioDialogVolumeLabel'); label.htmlFor = slider.id;
    function spread(...items) { const line = row(...items); line.classList.add('spread'); return line; }
    main.append(spread(label, value), row(el('small', null, '0'), slider, el('small', null, '100')),
        spread(mute.label, el('small', null, 'Ctrl+M')),
        spread(reset, button('AudioDialogClose', () => request('hide'))));
    slider.oninput = () => volumeInput(false);
    slider.onkeydown = e => {
        if (!e.isComposing && /^(Arrow(Up|Down|Left|Right)|Page(Up|Down)|Home|End)$/.test(e.key)) stepping = true;
    };
    slider.onchange = () => { if (!stepping) release(); };
    slider.onkeyup = slider.onblur = slider.onpointercancel = release;
    mute.box.onchange = () => command('mute', mute.box.checked);
    document.addEventListener('keydown', e => {
        if (e.isComposing) return;
        if (e.key === 'Escape') { handled(e); release(); request('hide'); }
        if (e.ctrlKey && !e.altKey && !e.shiftKey && e.key.toLowerCase() === 'm') {
            handled(e); if (!e.repeat) mute.box.click();
        }
    });
}
async function opened() {
    await syncAudio(true);
    if (active) slider.focus();
}
periodic(100, () => syncAudio());
