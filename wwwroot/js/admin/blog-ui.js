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

export function glyph(classes) {
    const icon = el('i', classes);
    icon.setAttribute('aria-hidden', 'true');
    return icon;
}

export function iconButton(icon, label, handler, family = 'fa-solid') {
    const action = button('', handler, 'blog-icon');
    action.title = label;
    action.setAttribute('aria-label', label);
    action.append(glyph(family + ' ' + icon));
    return action;
}

export function iconLink(icon, label, href, newTab = false) {
    const action = el('a', 'blog-icon');
    action.href = href;
    action.title = label;
    action.setAttribute('aria-label', label);
    action.append(glyph(icon));
    if (newTab) {
        action.target = '_blank';
        action.rel = 'noopener';
    }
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

export function pagination(container, data, onPage, noun = 'kết quả') {
    const pages = Math.max(1, Math.ceil(data.count / data.pageSize));
    const previous = iconButton('fa-chevron-left', 'Trang trước', () => onPage(data.page - 1));
    const next = iconButton('fa-chevron-right', 'Trang sau', () => onPage(data.page + 1));
    previous.disabled = data.page <= 1;
    next.disabled = data.page >= pages;

    const numbers = [...new Set([1, data.page - 1, data.page, data.page + 1, pages])]
        .filter(page => page > 0 && page <= pages).sort((a, b) => a - b);
    const controls = el('div', 'blog-page-controls');
    controls.append(previous);
    let last = 0;
    for (const page of numbers) {
        if (page > last + 1) controls.append(el('span', 'blog-page-gap', '…'));
        const number = button(String(page), () => onPage(page), 'blog-icon');
        number.setAttribute('aria-label', 'Trang ' + page);
        if (page === data.page) {
            number.setAttribute('aria-current', 'page');
            number.disabled = true;
        }
        controls.append(number);
        last = page;
    }
    controls.append(next);

    const first = (data.page - 1) * data.pageSize + 1;
    const end = Math.min(first + data.pageSize - 1, data.count);
    const summary = data.count === 0 ? '0 ' + noun :
        'Hiển thị ' + first + '–' + end + ' trong ' + wholeNumber.format(data.count) + ' ' + noun;
    container.replaceChildren(el('span', '', summary), controls);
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
