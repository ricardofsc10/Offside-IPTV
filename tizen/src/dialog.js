import { button, createFocus, createList, el } from './dom.js';

const host = () => document.getElementById('dialogs');
let open = null;

/** Mostra uma pergunta por cima de tudo. O foco começa no último botão e Voltar faz o mesmo que ele. */
export function showDialog(message, choices) {
    closeDialog();
    // Com o teclado aberto, as teclas iam para o campo e não para o diálogo.
    if (document.activeElement) document.activeElement.blur();
    const buttons = choices.map((choice) => button(choice.label, () => {
        closeDialog();
        if (choice.onOk) choice.onOk();
    }));
    const node = el('div', 'shade', el('div', 'dialog', [el('p', '', message)].concat(buttons)));
    host().appendChild(node);
    const focus = createFocus(node);
    const last = buttons[buttons.length - 1];
    focus.set(last);
    open = { node, onKey: (key) => (key === 'back' ? last.onOk() : focus.onKey(key)) };
}

const MENU_ROWS = 7;

/** Um menu por cima de tudo. OK escolhe e fecha, Voltar só fecha. Devolve quem o fecha, se ainda estiver aberto. */
export function showMenu(title, entries, selected) {
    closeDialog();
    const list = createList({
        rowHeight: 90,
        visible: Math.min(MENU_ROWS, entries.length),
        render(row, entry) {
            row.appendChild(el('div', 'name ellipsis', entry.name));
            if (entry.aside) row.appendChild(el('div', 'aside', entry.aside));
        },
        onOk(entry) {
            closeDialog();
            entry.onOk();
        },
    });
    const node = el('div', 'shade', el('div', 'dialog menu', [el('p', '', title), list.node]));
    host().appendChild(node);
    list.setItems(entries, selected);
    list.setFocused(true);
    const mine = { node, onKey: (key) => (key === 'back' ? closeDialog() : list.onKey(key)) };
    open = mine;
    return () => { if (open === mine) closeDialog(); };
}

export function closeDialog() {
    if (open) host().removeChild(open.node);
    open = null;
}

export const currentDialog = () => open;
