let draft;
const modes = ["game-data", "player-data", "game-native"];
function build() {
    const def = el('select'), game = el('select'), path = field(), browse = button('SaveLocBrowse', async () => { const selected = await request('browse'); if (selected) { path.value = selected; render(); } });
    const active = document.createElement('small'), cli = document.createElement('small'), warning = document.createElement('small');
    const apply = button('SaveLocOk', submit), cancel = button('SaveLocCancel', () => request('hide'));
    def.onchange = render; game.onchange = render;
    main.append(row(labeled('SaveLocDefaultLabel', def)), row(labeled('SaveLocGameLabel', game)), row(labeled('SaveLocPathLabel', path), browse), active, cli, warning, row(span('SaveLocBadPath'), apply, cancel));
    function render() {
        path.disabled = Number(game.value) !== 4; browse.disabled = path.disabled;
        warning.textContent = Number(def.value) === 2 || Number(game.value) === 3 ? labels.SaveLocNativeWarn : labels.SaveLocNextNote;
        active.textContent = labels.SaveLocCurrent.replace('{0}', draft.activeDirectory);
        cli.textContent = draft.commandLineOverride ? labels.SaveLocCliOverride : '';
    }
    async function opened() {
        draft = await request('open');
        options(def, modes.map((m, i) => [i, labels['SaveLocMode' + (i === 0 ? 'GameData' : i === 1 ? 'PlayerData' : 'GameNative')]]));
        options(game, [[0, labels.SaveLocFollowDefault], [1, labels.SaveLocModeGameData], [2, labels.SaveLocModePlayerData], [3, labels.SaveLocModeGameNative], [4, labels.SaveLocCustomPath]]);
        def.value = draft.defaultMode; game.value = draft.gameMode == null ? 0 : draft.gameMode; path.value = draft.customPath || ''; render();
    }
    async function submit() {
        const invalid = Number(game.value) === 4 && !path.value.trim();
        document.getElementById('error').textContent = invalid ? labels.SaveLocBadPath : '';
        if (!invalid) await request('apply', { defaultMode:Number(def.value), gameMode:Number(game.value) === 0 ? null : Number(game.value) === 4 ? 3 : Number(game.value), customPath:Number(game.value) === 4 ? path.value : null });
    }
    opened();
}
