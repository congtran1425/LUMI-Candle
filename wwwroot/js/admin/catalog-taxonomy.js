import { loadJson, sendJson } from '../store-api.js';

const root = document.querySelector('[data-taxonomy]');
const find = selector => root.querySelector(selector);
const form = find('[data-tax-form]');
const search = find('[data-tax-search]');
const feedback = find('[data-tax-feedback]');
const formError = find('[data-tax-form-error]');
const removeDialog = find('[data-tax-delete]');
const itemLabel = root.dataset.item;
const hasColors = root.dataset.kind === 'scent-groups';
const route = root.dataset.url;
let rows = JSON.parse(document.getElementById('taxonomy-initial').textContent);
let editing = null;
let deleting = null;
let dragged = null;
let rowError = null;
let busy = false;
let initialColor = '';

function element(tag, className, content) {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (content !== undefined) node.textContent = content;
    return node;
}

function icon(name) {
    const node = element('i', 'fa-solid ' + name);
    node.setAttribute('aria-hidden', 'true');
    return node;
}

function action(iconName, label, run, className = 'catalog-admin-icon') {
    const button = element('button', className);
    button.type = 'button';
    button.title = label;
    button.setAttribute('aria-label', label);
    button.append(icon(iconName));
    if (run) button.addEventListener('click', run);
    return button;
}

function notice(node, message, error = false) {
    node.textContent = message;
    node.hidden = !message;
    node.classList.toggle('is-error', error);
}

function edit(row, focus = false) {
    if (busy && focus) return;
    editing = row?.id ?? null;
    form.reset();
    form.elements.name.value = row?.name ?? '';
    form.elements.description.value = row?.description ?? '';
    form.elements.isActive.checked = row?.isActive ?? true;
    if (hasColors) {
        form.elements.notes.value = row?.notes ?? '';
        initialColor = row?.colorHex ?? '';
        form.elements.colorHex.value = initialColor;
    }
    find('[data-tax-title]').textContent = (editing ? 'Sửa ' : 'Thêm ') + itemLabel;
    find('[data-tax-submit]').textContent = editing ? 'Lưu thay đổi' : 'Lưu ' + itemLabel;
    notice(formError, '');
    if (focus) form.elements.name.focus();
}

function searchKey(value) {
    return value.normalize('NFD').replace(/\p{M}/gu, '').toLocaleLowerCase('vi').replaceAll('đ', 'd');
}

function render(focusId = null, focusAction = null) {
    const word = searchKey(search?.value.trim() ?? '');
    const visibleRows = rows.filter(row => !word || searchKey(row.name + ' ' + (row.description ?? '')).includes(word));
    const body = find('[data-tax-rows]');
    body.replaceChildren(...visibleRows.map(row => tableRow(row, Boolean(word))));
    if (!body.children.length) {
        const missing = element('tr', 'catalog-admin-empty');
        const cell = element('td', '', word ? 'Không tìm thấy mục phù hợp.' : 'Chưa có dữ liệu.');
        cell.colSpan = 5;
        missing.append(cell);
        body.append(missing);
    }
    find('[data-tax-count="' + root.dataset.kind + '"]').textContent = rows.length;
    if (focusId) {
        const row = body.querySelector('tr[data-id="' + focusId + '"]');
        row?.querySelector(focusAction ? '[data-action="' + focusAction + '"]' : '.catalog-admin-grip')?.focus();
    }
}

function tableRow(item, filtered) {
    const row = element('tr', 'catalog-admin-row');
    row.dataset.id = item.id;
    const order = row.insertCell();
    order.className = 'catalog-admin-order';
    const grip = action('fa-grip-vertical', 'Sắp xếp ' + item.name + ' bằng phím lên hoặc xuống', null, 'catalog-admin-grip');
    grip.draggable = !filtered;
    grip.disabled = filtered;
    grip.addEventListener('keydown', event => {
        if (event.key !== 'ArrowUp' && event.key !== 'ArrowDown') return;
        event.preventDefault();
        changeOrder(item.id, rows.findIndex(row => row.id === item.id) + (event.key === 'ArrowUp' ? -1 : 1));
    });
    grip.addEventListener('dragstart', event => {
        if (busy || filtered) {
            event.preventDefault();
            return;
        }
        dragged = item.id;
        event.dataTransfer.setData('text/plain', String(item.id));
        event.dataTransfer.effectAllowed = 'move';
    });
    grip.addEventListener('dragend', () => { dragged = null; });
    row.addEventListener('dragover', event => {
        if (dragged === null || filtered) return;
        event.preventDefault();
        event.dataTransfer.dropEffect = 'move';
    });
    row.addEventListener('drop', event => {
        event.preventDefault();
        if (dragged === null || filtered) return;
        const moving = dragged;
        dragged = null;
        changeOrder(moving, rows.findIndex(row => row.id === item.id));
    });
    const touchOrder = element('span', 'catalog-admin-touch-order');
    const index = rows.findIndex(row => row.id === item.id);
    const up = action('fa-chevron-up', 'Đưa ' + item.name + ' lên', () => changeOrder(item.id, index - 1, 'up'));
    const down = action('fa-chevron-down', 'Đưa ' + item.name + ' xuống', () => changeOrder(item.id, index + 1, 'down'));
    up.dataset.action = 'up';
    down.dataset.action = 'down';
    up.disabled = filtered || index === 0;
    down.disabled = filtered || index === rows.length - 1;
    touchOrder.append(up, down);
    order.append(grip, touchOrder);

    const label = row.insertCell();
    label.className = 'catalog-admin-label';
    const details = element('div');
    if (hasColors && /^#[0-9a-f]{6}$/i.test(item.colorHex ?? '')) {
        const swatch = element('span', 'catalog-admin-color');
        swatch.style.setProperty('--catalog-swatch', item.colorHex);
        swatch.setAttribute('aria-hidden', 'true');
        label.append(swatch);
    }
    details.append(element('strong', '', item.name));
    const description = hasColors && item.notes ? 'Nốt hương tiêu biểu: ' + item.notes : item.description;
    if (description) details.append(element('small', 'catalog-admin-description', description));
    if (rowError?.id === item.id) {
        row.classList.add('has-error');
        const error = element('small', 'catalog-admin-row-error', rowError.message);
        error.setAttribute('role', 'alert');
        details.append(error);
    }
    label.append(details);

    const products = row.insertCell();
    products.className = 'catalog-admin-products';
    products.append(element('strong', '', item.productCount), document.createTextNode(' sản phẩm'));
    const status = row.insertCell();
    status.className = 'catalog-admin-status';
    status.append(element('span', 'admin-status catalog-admin-state ' + (item.isActive ? 'is-active' : ''), item.isActive ? 'Đang hiện' : 'Đã ẩn'));

    const actions = row.insertCell();
    actions.className = 'catalog-admin-actions';
    const editButton = action('fa-pen', 'Sửa ' + item.name, () => edit(item, true));
    editButton.dataset.action = 'edit';
    const toggleButton = action(item.isActive ? 'fa-eye-slash' : 'fa-eye', (item.isActive ? 'Ẩn ' : 'Hiện ') + item.name,
        () => mutate(String(item.id) + '/Toggle', null, 'Đã cập nhật trạng thái.', {
            id: item.id, focusAction: 'toggle', refreshEdit: true
        }));
    toggleButton.dataset.action = 'toggle';
    const deleteButton = action('fa-trash-can', 'Xóa ' + item.name, () => confirmRemove(item));
    deleteButton.dataset.action = 'delete';
    actions.append(editButton, toggleButton, deleteButton);
    return row;
}

function confirmRemove(item) {
    if (busy) return;
    if (item.productCount > 0) {
        rowError = { id: item.id, message: 'Không xóa được vì còn ' + item.productCount
            + ' sản phẩm. Hãy chuyển sản phẩm sang ' + itemLabel + ' khác, hoặc chọn Ẩn.' };
        render(item.id, 'delete');
        return;
    }
    deleting = item.id;
    find('[data-tax-delete-message]').textContent = 'Xóa ' + itemLabel + ' “' + item.name + '”? Không hoàn tác được.';
    removeDialog.returnValue = 'cancel';
    removeDialog.showModal();
}

function changeOrder(id, to, focusAction = null) {
    const from = rows.findIndex(row => row.id === id);
    if (from < 0 || to < 0 || from === to || to >= rows.length) return;
    const ids = rows.map(row => row.id);
    ids.splice(to, 0, ...ids.splice(from, 1));
    return mutate('Reorder', { ids }, 'Đã lưu thứ tự.', { id, focusAction });
}

async function mutate(path, payload, message, options = {}) {
    if (busy) return;
    busy = true;
    find('[data-tax-submit]').disabled = true;
    rowError = null;
    notice(feedback, '');
    notice(formError, '');
    try {
        await sendJson(path ? route + '/' + path : route, form, payload);
        try {
            rows = await loadJson(route);
        } catch {
            if (options.reset) edit(null);
            notice(feedback, message + " Hãy tải lại trang để xem thay đổi.", true);
            return;
        }
        if (options.reset || !rows.some(row => row.id === editing)) edit(null);
        else if (options.refreshEdit && editing === options.id) edit(rows.find(row => row.id === editing));
        render(options.id, options.focusAction);
        notice(feedback, message);
    } catch (error) {
        if (options.id && options.focusAction) {
            rowError = { id: options.id, message: error.message };
            render(options.id, options.focusAction);
        } else {
            notice(options.reset ? formError : feedback, error.message, true);
        }
    } finally {
        find('[data-tax-submit]').disabled = false;
        busy = false;
    }
}

form.addEventListener('submit', event => {
    event.preventDefault();
    const fields = form.elements;
    mutate(editing === null ? '' : String(editing), {
        name: fields.name.value,
        description: fields.description.value,
        notes: fields.notes?.value ?? null,
        colorHex: hasColors ? form.querySelector('input[name="colorHex"]:checked')?.value ?? initialColor : null,
        isActive: fields.isActive.checked
    }, 'Đã lưu ' + itemLabel + '.', { reset: true });
});
search?.addEventListener('input', () => render());
find('[data-tax-add]')?.addEventListener('click', () => edit(null, true));
find('[data-tax-reset]').addEventListener('click', () => edit(null, true));
removeDialog.addEventListener('close', () => {
    if (removeDialog.returnValue === 'delete' && deleting !== null)
        mutate(String(deleting) + '/Delete', null, 'Đã xóa ' + itemLabel + '.', { id: deleting, focusAction: 'delete' });
    deleting = null;
});
render();
