import { loadJson, sendJson } from '../store-api.js';

export const wholeNumber = new Intl.NumberFormat('vi-VN');
export const timeText = new Intl.DateTimeFormat('vi-VN', {
    dateStyle: 'short', timeStyle: 'short', timeZone: 'Asia/Ho_Chi_Minh'
});
export const states = { published: 'Đã xuất bản', scheduled: 'Đã lên lịch', draft: 'Bản nháp', trashed: 'Thùng rác' };

export function el(tag, className = '', text = null) {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text !== null) node.textContent = text;
    return node;
}

export function button(label, handler, className = 'btn btn-sm lumi-btn-outline') {
    const action = el('button', className, label);
    action.type = 'button';
    action.addEventListener('click', handler);
    return action;
}

export function iconButton(icon, label, handler) {
    const action = button('', handler, 'blog-icon');
    action.title = label;
    action.setAttribute('aria-label', label);
    const glyph = el('i', 'fa-solid ' + icon);
    glyph.setAttribute('aria-hidden', 'true');
    action.append(glyph);
    return action;
}

export function inputCheck(label, update) {
    const input = el('input', 'form-check-input');
    input.type = 'checkbox';
    input.setAttribute('aria-label', label);
    input.addEventListener('change', () => update(input.checked));
    return input;
}

export function optionList(select, items, placeholder) {
    const current = select.value;
    select.replaceChildren(new Option(placeholder, ''));
    for (const item of items) select.add(new Option(item.name ?? item.title, item.id));
    if ([...select.options].some(option => option.value === current)) select.value = current;
}

export function notice(element, message, error = false) {
    element.textContent = message;
    element.classList.toggle('is-error', error);
}

export function debounce(fn, delay = 300) {
    let timer;
    return (...args) => {
        clearTimeout(timer);
        timer = setTimeout(() => fn(...args), delay);
    };
}

export function slugify(value, limit = 220) {
    return value.toLowerCase().normalize('NFD').replace(/\p{M}/gu, '').replaceAll('đ', 'd')
        .replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '').slice(0, limit).replace(/-+$/, '');
}

export function localImage(url) {
    const value = (url ?? '').replace(/^~/, '');
    return /^\/(?!\/)(?:images|uploads\/blog|media\/products)\//.test(value) ? value : '';
}

export function api(root, form = root.querySelector('[data-blog-token]')) {
    const base = root.dataset.base;
    return {
        base,
        get: relative => loadJson(base + relative),
        send: (relative, payload = {}, method = 'POST') => sendJson(base + relative, form, payload, method),
        token: () => form.elements.__RequestVerificationToken.value
    };
}

export function connectDialogs(root) {
    for (const control of root.querySelectorAll('dialog [data-close]')) {
        control.addEventListener('click', () => control.closest('dialog').close());
    }
}

export function openDialog(dialog, title, ...nodes) {
    dialog.querySelector('[data-dialog-title]').textContent = title;
    dialog.querySelector('[data-dialog-content]').replaceChildren(...nodes);
    if (!dialog.open) dialog.showModal();
}

export function setCounts(root, stats, counts) {
    for (const display of root.querySelectorAll('[data-stat]')) display.textContent = wholeNumber.format(stats[display.dataset.stat] ?? 0);
    for (const tab of root.querySelectorAll('[data-state]')) {
        tab.querySelector('span').textContent = wholeNumber.format(counts[tab.dataset.state] ?? 0);
    }
}

export function pagination(container, data, onPage) {
    const pages = Math.max(1, Math.ceil(data.count / data.pageSize));
    const previous = button('Trước', () => onPage(data.page - 1));
    const next = button('Sau', () => onPage(data.page + 1));
    previous.disabled = data.page <= 1;
    next.disabled = data.page >= pages;
    container.replaceChildren(el('span', '', wholeNumber.format(data.count) + ' kết quả'), previous,
        el('span', '', data.page + ' / ' + pages), next);
}

export function wireDropHandle(handle, list, index, onMove) {
    const marker = 'application/x-lumi-' + list;
    handle.draggable = true;
    handle.addEventListener('dragstart', event => {
        event.dataTransfer.effectAllowed = 'move';
        event.dataTransfer.setData(marker, String(index));
        handle.closest('[data-reorder-item]')?.classList.add('is-dragging');
    });
    handle.addEventListener('dragend', () => handle.closest('[data-reorder-item]')?.classList.remove('is-dragging'));
    const row = handle.closest('[data-reorder-item]');
    row.addEventListener('dragover', event => {
        if (!event.dataTransfer.types.includes(marker)) return;
        event.preventDefault();
        event.dataTransfer.dropEffect = 'move';
        row.classList.add('is-drop-target');
    });
    row.addEventListener('dragleave', event => {
        if (!row.contains(event.relatedTarget)) row.classList.remove('is-drop-target');
    });
    row.addEventListener('drop', event => {
        if (!event.dataTransfer.types.includes(marker)) return;
        event.preventDefault();
        event.stopPropagation();
        row.classList.remove('is-drop-target');
        const from = Number(event.dataTransfer.getData(marker));
        if (Number.isInteger(from) && from !== index) onMove(from, index);
    });
}

export function pill(label, color = 'sand') {
    const category = el('span', 'blog-pill', label);
    category.dataset.color = color;
    return category;
}
