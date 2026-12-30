import { tvInfo } from '../device.js';
import { button, createFocus, el } from '../dom.js';
import { errorDetail, errorText, t } from '../strings.js';
import { credentialsIn, normalizeServer } from '../xtream.js';

const DONE = 65376;
export const CANCEL = 65385;

/** Com o teclado da TV aberto, as teclas são dele, menos as que o fecham. */
export const isEditing = () => document.activeElement.tagName === 'INPUT';
export const endsEditing = (event) => [DONE, CANCEL, 13, 10009, 27].indexOf(event.keyCode) >= 0;

/** `changing` é a conta atual, quando se está a trocar de conta: Voltar regressa às Definições. */
export function loginScreen(app, changing) {
    const fields = {};
    const field = (name, type) => {
        const input = el('input');
        input.type = type;
        input.setAttribute('autocomplete', 'off');
        input.tabIndex = -1;
        const box = el('div', 'field', input);
        box.setAttribute('data-focus', '');
        box.onOk = () => {
            box.classList.add('editing');
            input.focus();
        };
        input.addEventListener('blur', () => box.classList.remove('editing'));
        fields[name] = input;
        return [el('div', 'label', t('field_' + name).toUpperCase()), box];
    };
    const submit = button(t('sign_in'), signIn);
    const message = el('div', 'message');
    const node = el('div', 'screen login', [
        el('div', 'intro', [
            el('div', 'logo', 'OFFSIDE'),
            el('h1', '', t('tagline')),
            el('p', 'muted', t('login_help')),
        ]),
        el('div', 'form', [].concat(
            field('server', 'text'), field('username', 'text'), field('password', 'password'), submit, message,
        )),
    ]);
    if (changing) {
        fields.server.value = changing.server;
        fields.username.value = changing.username;
    }
    const focus = createFocus(node);
    let busy = false;
    let alive = true;

    function show(text, detail, isError, isBusy) {
        message.className = 'message' + (isError ? ' error' : ' muted');
        message.textContent = '';
        message.appendChild(el('div', isBusy ? 'busy' : '', text));
        if (detail) message.appendChild(el('div', 'detail', detail));
    }

    function signIn() {
        if (busy) return;
        const link = credentialsIn(fields.server.value);
        if (link) {
            fields.username.value = link.username;
            fields.password.value = link.password;
        }
        const username = fields.username.value.trim();
        const password = fields.password.value;
        if (!fields.server.value.trim() || !username || !password) return show(t('err_fill'), '', true);
        const server = normalizeServer(fields.server.value);
        if (!server) return show(t('err_address'), '', true);
        // Um link M3U tem a palavra-passe à vista, e este ecrã pode ser fotografado.
        if (link) fields.server.value = server;

        busy = true;
        show(t('checking'), '', false, true);
        const account = { server, username, password };
        app.client.login(account).then((info) => {
            if (!alive) return; // Voltar cancela.
            account.formats = info.formats;
            // Antes da pergunta que ele pode fazer: a resposta pode ser não, ou a pergunta fechar-se sozinha.
            busy = false;
            message.textContent = '';
            app.signedIn(account);
        }).catch((error) => {
            busy = false;
            // Se o servidor recusar a TV, uma fotografia deste ecrã chega para perceber porquê.
            const identity = t('test_id') + ': ' + t(app.identified ? 'test_id_ok' : 'test_id_default');
            const detail = error.kind === 'credentials' ? error.detail : [errorDetail(error), tvInfo(), identity].filter(Boolean).join(' · ');
            show(errorText(error), detail, true);
        });
    }

    function endEditing(next) {
        document.activeElement.blur();
        if (next) focus.move('down');
    }

    return {
        node,
        shown() { focus.first(); },
        closed() { alive = false; },
        onRawKey(event) {
            if (!isEditing()) return false;
            if (!event.repeat && endsEditing(event)) endEditing(event.keyCode === DONE || event.keyCode === 13);
            return true;
        },
        onKey(key) {
            if (key !== 'back') return focus.onKey(key);
            if (changing) app.openTab('settings');
            else app.confirmExit();
            return true;
        },
    };
}
