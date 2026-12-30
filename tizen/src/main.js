import {
    applyUserAgent, exitApp, isOffline, keyName, onLanguageChange, onNetworkChange, registerKeys, tvLanguage,
} from './device.js';
import { createCategories } from './categories.js';
import { closeDialog, currentDialog, showDialog } from './dialog.js';
import { get } from './http.js';
import { createLibrary } from './library.js';
import { createProgress } from './progress.js';
import { categoriesScreen } from './screens/categories.js';
import { movieScreen, seriesScreen } from './screens/details.js';
import { homeScreen } from './screens/home.js';
import { itemsScreen } from './screens/items.js';
import { CANCEL, loginScreen } from './screens/login.js';
import { playerScreen } from './screens/player.js';
import { settingsScreen } from './screens/settings.js';
import { vodScreen } from './screens/vod.js';
import { createFavorites, store } from './store.js';
import { wasRefused } from './player.js';
import { defaultLanguage, errorDetail, errorText, setLanguage, t } from './strings.js';
import { createClient } from './xtream.js';

const root = document.getElementById('app');
// Os ecrãs abertos, do inicial para o de cima. Voltar tira o de cima.
let stack = [];
const top = () => stack[stack.length - 1];

function call(screen, name, value) {
    if (screen && screen[name]) screen[name](value);
}

function push(screen) {
    const previous = top();
    if (previous) {
        call(previous, 'hidden');
        previous.node.classList.add('hidden');
    }
    stack.push(screen);
    root.appendChild(screen.node);
    call(screen, 'shown');
}

function reset(screen) {
    while (stack.length) pop();
    push(screen);
}

function pop() {
    const screen = stack.pop();
    // Só o ecrã de cima está à vista; os de baixo já foram escondidos.
    if (!screen.node.classList.contains('hidden')) call(screen, 'hidden');
    call(screen, 'closed');
    root.removeChild(screen.node);
    return screen;
}

/** Apaga da TV tudo o que é da conta. */
function forget() {
    app.preferredFormat = null;
    guides = {};
    app.favorites.clear();
    app.progress.clear();
    app.categories.clear();
    return app.library.clear().catch(() => {});
}

const warnOffline = () => showDialog(t('offline'), [{ label: t('ok') }]);

/** Sem rede, qualquer pedido que falhe mostra o aviso, e não só o momento em que ela caiu (regra da Samsung). */
const request = (url, options) => get(url, options).catch((error) => {
    if (isOffline() && !currentDialog()) warnOffline();
    throw error;
});

let guides = {};
let explaining = 0;
const GUIDE_AGE = 5 * 60 * 1000;

const app = {
    version: VERSION, // Posta pelo build, a partir do package.json.
    client: createClient(request),
    account: store.account(),
    language: store.language() || defaultLanguage(tvLanguage()),
    identified: false,
    preferredFormat: null,

    favorites: createFavorites(store.slot('favorites')),
    progress: createProgress(store.slot('progress')),
    categories: createCategories(store.slot('categories')),

    /** Os idiomas do áudio e das legendas, para o vídeo seguinte abrir como o anterior. */
    get tracks() { return store.tracks(); },
    saveTrack(type, language) {
        if (language !== undefined) store.saveTracks(Object.assign(store.tracks(), { [type]: language }));
    },

    openTab: (tab) => reset(tab === 'settings' ? settingsScreen(app) : homeScreen(app, tab)),
    openItems: (kind, title, load, empty) => push(itemsScreen(app, { kind, title, load, empty })),
    openSearch: (kind) => push(itemsScreen(app, {
        kind, title: t('search_' + kind), searching: true, load: (query) => app.library.search(kind, query, app.categories.hidden(kind)),
    })),
    openCategories: (kind, categories, selected) => push(categoriesScreen(app, kind, categories, selected)),
    openMovie: (movie) => push(movieScreen(app, movie)),
    openSeries: (series) => push(seriesScreen(app, series)),
    openVod: (video) => push(vodScreen(app, video)),
    openPlayer: (channels, index) => push(playerScreen(app, channels, index)),
    back() {
        const closed = pop();
        const screen = top();
        screen.node.classList.remove('hidden');
        if (closed.index !== undefined) call(screen, 'select', closed.index);
        call(screen, 'shown');
    },
    /** Guarda a conta. Se isso apagar favoritos e progresso, pergunta antes. */
    signedIn(account) {
        const old = app.account;
        // O mesmo utilizador e palavra-passe noutro endereço é a mesma subscrição: o fornecedor mudou de servidor.
        const same = old && old.username === account.username
            && (old.server === account.server || old.password === account.password);
        const save = () => {
            app.account = account;
            app.preferredFormat = null;
            guides = {};
            store.saveAccount(account);
            (same ? Promise.resolve() : forget()).then(() => app.openTab('live'));
        };
        if (same || (!app.favorites.ids().length && app.progress.isEmpty() && app.categories.isEmpty())) return save();
        return showDialog(t('change_question'), [{ label: t('yes'), onOk: save }, { label: t('no') }]);
    },
    changeAccount: () => reset(loginScreen(app, app.account)),
    signOut() {
        app.account = null;
        store.clearAccount();
        forget().then(() => reset(loginScreen(app)));
    },
    /** Os programas de um canal, guardados uns minutos para não os pedir a cada OK. */
    guide(id) {
        const known = guides[id];
        if (known && Date.now() - known.at < GUIDE_AGE) return known.programmes;
        const programmes = app.client.shortEpg(app.account, id);
        guides[id] = { at: Date.now(), programmes };
        programmes.catch(() => { delete guides[id]; });
        return programmes;
    },
    /**
     * Depois de um erro: se a culpa for da conta ou da rede, e não do canal, chama `show` com a explicação. Só fala
     * do limite de ligações se a TV foi recusada ao abrir. Uma resposta atrasada, de outro erro, não conta.
     */
    explain(errors, show) {
        const mine = ++explaining;
        const answer = (text) => { if (mine === explaining) show(text); };
        app.client.login(app.account).then((info) => {
            if (info.full && errors.some(wasRefused)) answer(t('limit'));
        }, (error) => {
            if (['inactive', 'credentials', 'network'].indexOf(error.kind) < 0) return;
            answer([errorText(error), errorDetail(error)].filter(Boolean).join(' · '));
        });
    },
    /** `null` é seguir o idioma da TV. */
    get chosenLanguage() { return store.language(); },
    changeLanguage(language) {
        store.saveLanguage(language);
        app.language = language || defaultLanguage(tvLanguage());
        setLanguage(app.language);
        app.openTab('settings');
    },
    confirmExit: () => showDialog(t('exit_question'), [{ label: t('yes'), onOk: exitApp }, { label: t('no') }]),
};
app.library = createLibrary({ client: app.client, account: () => app.account });

const start = () => reset(app.account ? homeScreen(app, 'live') : loginScreen(app));

let cancelledAt = 0;

document.addEventListener('keydown', (event) => {
    const dialog = currentDialog();
    const screen = top();
    if (!screen) return;
    if (!dialog && screen.onRawKey && screen.onRawKey(event)) {
        if (event.keyCode === CANCEL) cancelledAt = Date.now();
        return;
    }
    const key = keyName(event);
    if (!key) return;
    event.preventDefault();
    // Manter premido não pode abrir ou fechar vários ecrãs de seguida, nem parar e continuar sem fim.
    if (event.repeat && ['ok', 'back', 'playPause', 'previous', 'next'].indexOf(key) >= 0) return;
    // Voltar com o teclado aberto fecha só o teclado, mesmo que a TV mande também a tecla à página.
    if (key === 'back' && Date.now() - cancelledAt < 500) return;
    (dialog || screen).onKey(key);
});

document.addEventListener('visibilitychange', () => {
    if (document.hidden) call(top(), 'suspended');
});

setLanguage(app.language);
onNetworkChange((online) => {
    if (!online) {
        call(top(), 'suspended');
        return warnOffline();
    }
    closeDialog();
    call(top(), 'reload');
});

onLanguageChange(() => {
    const language = store.language() || defaultLanguage(tvLanguage());
    if (language === app.language) return;
    app.language = language;
    setLanguage(language);
    closeDialog();
    if (top()) start();
});

registerKeys();
applyUserAgent().then((identified) => {
    app.identified = identified;
    start();
});
