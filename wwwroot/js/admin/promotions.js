import { formatPrice } from '../store-api.js';

const byId = id => document.getElementById(id);
const root = byId('promotion-admin');
const endpoint = root.dataset.base.replace(/\/$/, '') + '/';
const token = byId('promotion-token').querySelector('[name="__RequestVerificationToken"]').value;
const form = byId('promotion-editor-form');
const editor = byId('promotion-editor');
const picker = byId('promotion-picker');
const formErrors = byId('promotion-editor-errors');
const selected = new Map();
let pickerSelected;
let currentPickerRows = [];
let currentId;
let currentDetails;
let currentStatus = '';
let scent = '';
let catalogProducts = 0;
let listRequest = 0;
let pickerRequest = 0;

const kindLabel = { normal: 'Bình thường', seasonal: 'Theo mùa', flash: 'Flash Sale' };
const statusLabel = { running: 'Đang chạy', upcoming: 'Sắp diễn ra', ended: 'Đã kết thúc', disabled: 'Đã tắt' };
const kindHelp = {
    normal: 'Hiển thị giá giảm trên sản phẩm. Có thể bỏ trống ngày kết thúc.',
    seasonal: 'Có khu ưu đãi theo mùa trên trang chủ trong thời gian chạy.',
    flash: 'Hiện theo khung giờ trên trang chủ. Số suất áp dụng theo từng biến thể.'
};

const dateTime = new Intl.DateTimeFormat('vi-VN', {
    timeZone: 'Asia/Ho_Chi_Minh', dateStyle: 'short', timeStyle: 'short'
});
const inputTime = new Intl.DateTimeFormat('sv-SE', {
    timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit',
    hour: '2-digit', minute: '2-digit', hourCycle: 'h23'
});
const withUtcOffset = raw => /(?:Z|[+-]\d\d:\d\d)$/i.test(raw) ? raw : raw + 'Z';
const formatDate = raw => raw ? dateTime.format(new Date(withUtcOffset(raw))) : '';
const vietnamMinute = date => inputTime.format(date).replace(' ', 'T');
const dateInput = raw => raw ? vietnamMinute(new Date(withUtcOffset(raw))) : '';
const control = name => form.elements.namedItem(name);
const isFlash = () => control('kind').value === 'flash';
const isAll = () => control('scope').value === 'all_products';
const number = value => value === '' ? null : Number(value);
const debounce = callback => {
    let timer;
    return () => {
        clearTimeout(timer);
        timer = setTimeout(callback, 200);
    };
};

function element(tag, text, css) {
    const node = document.createElement(tag);
    if (text !== undefined) node.textContent = text;
    if (css) node.className = css;
    return node;
}

function button(text, action, css = 'promotion-text-button') {
    const node = element('button', text, css);
    node.type = 'button';
    node.addEventListener('click', action);
    return node;
}

function img(path, css) {
    const node = element('img', undefined, css);
    node.src = path;
    node.alt = '';
    node.loading = 'lazy';
    return node;
}

async function request(path, body) {
    const options = body === undefined ? {} : {
        method: 'POST', headers: { 'Content-Type': 'application/json', RequestVerificationToken: token },
        body: JSON.stringify(body)
    };
    const response = await fetch(endpoint + path, { credentials: 'same-origin', ...options });
    const json = await response.json().catch(() => ({}));
    if (!response.ok) {
        const error = new Error(json.message || json.title || 'Chưa thực hiện được thao tác. Tải lại trang rồi thử lại.');
        error.details = json.errors;
        throw error;
    }
    return json;
}

function pill(text, value) {
    const node = element('span', text, 'promotion-pill');
    node.dataset.pill = value;
    return node;
}

function renderList(data) {
    catalogProducts = data.stats.catalogProducts;
    byId('promotion-stat-active').textContent = data.stats.active;
    byId('promotion-stat-products').textContent = data.stats.products;
    byId('promotion-stat-units').textContent = data.stats.units30Days;
    byId('promotion-stat-revenue').textContent = formatPrice(data.stats.revenue);
    root.querySelectorAll('[data-status]').forEach(tab => {
        tab.querySelector('span').textContent = tab.dataset.status ? data.counts[tab.dataset.status] ?? 0 : data.total;
    });

    byId('promotion-rows').replaceChildren(...data.rows.map(row => {
        const tr = element('tr');
        const name = element('td');
        name.append(element('strong', row.name), element('small'));
        name.lastElementChild.append(pill(kindLabel[row.kind], row.kind));

        const products = element('td');
        const thumbnails = element('div', undefined, 'promotion-thumbs');
        row.productImages.forEach(path => thumbnails.append(img(path)));
        products.append(thumbnails, element('small', row.scope === 'all_products' ? 'Tất cả SP' : row.productCount + ' SP'));

        const discount = row.minimumDiscount === row.maximumDiscount ?
            row.maximumDiscount + '%' : row.minimumDiscount + '–' + row.maximumDiscount + '%';
        const time = element('td', formatDate(row.startsAt));
        time.append(element('small', row.endsAt ? 'Đến ' + formatDate(row.endsAt) : 'Không kết thúc'));
        const sold = element('td', row.kind !== 'flash' ? row.soldQuantity :
            row.quantityLimit == null ? row.soldQuantity + ' đã bán · Không giới hạn suất' :
                row.soldQuantity + ' / ' + row.quantityLimit + ' suất');
        const status = element('td');
        status.append(pill(statusLabel[row.status], row.status));
        const actions = element('td');
        const menu = element('div', undefined, 'promotion-admin-actions');
        menu.append(button(row.status === 'ended' ? 'Xem' : 'Sửa', () => edit(row.promotionId)),
            button('Nhân bản', () => mutate('Data/' + row.promotionId + '/Duplicate', {}, true)));
        if (row.status !== 'ended') menu.append(button(row.isActive ? 'Tắt' : 'Bật', () =>
            mutate('Data/' + row.promotionId + '/Toggle', { isActive: !row.isActive, rowVersion: row.rowVersion })));
        actions.append(menu);
        tr.append(name, products, element('td', discount), time, sold, status, actions);
        return tr;
    }));
    byId('promotion-list-message').textContent = data.rows.length ? '' : 'Chưa có chương trình phù hợp.';
}

async function loadList() {
    const generation = ++listRequest;
    const params = new URLSearchParams({
        status: currentStatus, kind: byId('promotion-filter-kind').value, q: byId('promotion-query').value.trim()
    });
    try {
        const data = await request('Data?' + params);
        if (generation === listRequest) renderList(data);
    } catch (error) {
        if (generation === listRequest) byId('promotion-list-message').textContent = error.message;
    }
}

async function mutate(path, payload, openCopy = false) {
    try {
        const data = await request(path, payload);
        await loadList();
        if (openCopy) await edit(data.id);
    } catch (error) {
        byId('promotion-list-message').textContent = error.details ?
            Object.values(error.details).flat().join(' ') : error.message;
    }
}

function toggleEditor() {
    const flash = isFlash(), all = isAll();
    byId('promotion-kind-note').textContent = kindHelp[control('kind').value];
    byId('promotion-end-note').textContent = control('kind').value === 'normal' ? '(có thể bỏ trống)' : '(bắt buộc)';
    control('endsAt').required = control('kind').value !== 'normal';
    updateTimeBounds();
    byId('promotion-scope-all').hidden = !all;
    byId('promotion-scope-selected').hidden = all;
    byId('promotion-all-quota-field').hidden = !flash;
    byId('promotion-catalog-note').textContent = 'Áp dụng cho ' + catalogProducts +
        ' sản phẩm đang bán và các biến thể được thêm sau khi tạo chương trình.';
    form.querySelectorAll('[data-quota-column]').forEach(cell => { cell.hidden = !flash; });
}

function updateTimeBounds() {
    const start = control('startsAt'), end = control('endsAt');
    const now = vietnamMinute(Date.now());
    start.min = start.readOnly ? '' : now;
    start.max = end.value;
    end.min = start.value > now ? start.value : now;
}

function readTime(name) {
    const value = control(name).value;
    if (!value) return null;
    // The editor shows minutes. Preserve the exact stored instant on an unchanged field.
    const original = currentDetails?.[name];
    if (original && value === dateInput(original)) return withUtcOffset(original);
    return value + (value.length === 16 ? ':00' : '') + '+07:00';
}

function numericField(name, value, min, step, onChange) {
    const field = element('input', undefined, 'form-control');
    field.type = 'number';
    field.min = min;
    field.step = step;
    field.value = value ?? '';
    field.dataset[name] = '';
    field.setAttribute('aria-label', {
        price: 'Giá sau giảm', percent: 'Phần trăm giảm', quota: 'Số suất', limit: 'Mỗi khách mua tối đa'
    }[name]);
    field.addEventListener('input', () => onChange(field.value));
    return field;
}

function toPercent(original, price) {
    if (!price || BigInt(original) === 0n) return '';
    const originalValue = BigInt(original);
    const units = BigInt(price);
    return String(Number(((originalValue - units) * 1000n + originalValue / 2n) / originalValue) / 10);
}

function toSale(original, percent) {
    const points = Math.round(Number(percent) * 100);
    if (!Number.isFinite(points) || points <= 0 || points >= 10000) return '';
    return (BigInt(original) * BigInt(10000 - points) / 10000n).toString();
}

function updateBulkToggle() {
    const all = byId('promotion-bulk-select');
    const count = [...selected.values()].filter(entry => entry.checked).length;
    all.checked = selected.size > 0 && count === selected.size;
    all.indeterminate = count > 0 && count < selected.size;
}

function renderEditorItems() {
    byId('promotion-items').replaceChildren(...[...selected.values()].map(entry => {
        const row = element('tr');
        const variant = entry.variant;
        const checkCell = element('td');
        const check = element('input');
        check.type = 'checkbox';
        check.setAttribute('aria-label', 'Chọn ' + variant.name);
        check.checked = entry.checked;
        check.addEventListener('change', () => { entry.checked = check.checked; updateBulkToggle(); });
        checkCell.append(check);

        const product = element('td');
        if (variant.image) product.append(img(variant.image, 'promotion-variant-image'));
        product.append(element('strong', variant.productName), element('div', variant.name));
        function fieldError(field, input) {
            const note = element('small');
            note.dataset.errorFor = 'variant.' + variant.id + (field ? '.' + field : '');
            note.id = 'promotion-error-' + variant.id + '-' + field;
            if (input) {
                input.dataset.errorKey = note.dataset.errorFor;
                input.setAttribute('aria-describedby', note.id);
            }
            return note;
        }
        product.append(fieldError(''));
        const percentCell = element('td'), priceCell = element('td');
        const percent = numericField('percent', toPercent(variant.price, entry.salePrice), '0.01', '0.01', value => {
            entry.salePrice = toSale(variant.price, value);
            price.value = entry.salePrice;
        });
        const price = numericField('price', entry.salePrice, 1, 1, value => {
            entry.salePrice = /^\d+$/.test(value) ? value : '';
            percent.value = toPercent(variant.price, entry.salePrice);
        });
        percentCell.append(percent);
        priceCell.append(price, fieldError('salePrice', price));
        const quota = element('td');
        quota.dataset.quotaColumn = '';
        const quotaInput = numericField('quota', entry.quantityLimit, 1, 1, value => { entry.quantityLimit = number(value); });
        quotaInput.placeholder = 'Không giới hạn';
        quota.append(quotaInput, fieldError('quantityLimit', quotaInput));
        if (entry.soldQuantity) quota.append(element('small', 'Đã bán ' + entry.soldQuantity));
        const limit = element('td');
        const mode = element('select', undefined, 'form-select form-select-sm');
        mode.setAttribute('aria-label', 'Giới hạn theo khách');
        mode.append(new Option('Không giới hạn', ''), new Option('Tối đa', 'max'));
        mode.value = entry.perCustomerLimit ? 'max' : '';
        const limitNumber = numericField('limit', entry.perCustomerLimit, 1, 1, value => {
            entry.perCustomerLimit = number(value);
        });
        limitNumber.hidden = !mode.value;
        mode.addEventListener('change', () => {
            limitNumber.hidden = !mode.value;
            entry.perCustomerLimit = mode.value ? 1 : null;
            limitNumber.value = entry.perCustomerLimit ?? '';
            if (mode.value) limitNumber.focus();
        });
        limit.append(mode, limitNumber, fieldError('perCustomerLimit', limitNumber));
        const remove = element('td');
        const removeButton = button('×', () => { selected.delete(variant.id); renderEditorItems(); });
        removeButton.setAttribute('aria-label', 'Gỡ ' + variant.name);
        remove.append(removeButton);
        row.append(checkCell, product, element('td', formatPrice(variant.price)), percentCell, priceCell, quota, limit, remove);
        return row;
    }));
    toggleEditor();
    updateBulkToggle();
}

function clearErrors() {
    formErrors.replaceChildren();
    form.querySelectorAll('[data-error-for]').forEach(node => { node.textContent = ''; });
    form.querySelectorAll('[aria-invalid]').forEach(node => node.removeAttribute('aria-invalid'));
}

function showErrors(error) {
    clearErrors();
    const fields = new Map([...form.querySelectorAll('[data-error-for]')].map(node => [node.dataset.errorFor, node]));
    const details = error.details ?? { general: error.message };
    let first;
    for (const [key, value] of Object.entries(details)) {
        const message = Array.isArray(value) ? value.join(' ') : value;
        const field = fields.get(key);
        if (!field) {
            formErrors.append(element('li', message));
            continue;
        }
        field.textContent = message;
        const input = field.id && form.querySelector('[aria-describedby~="' + field.id + '"]');
        if (input) input.setAttribute('aria-invalid', 'true');
        first ??= input || field;
    }
    first?.scrollIntoView({ block: 'center' });
    first?.focus({ preventScroll: true });
}

async function edit(id) {
    try {
        const data = id ? await request('Data/' + id) : null;
        form.reset();
        clearErrors();
        selected.clear();
        byId('promotion-bulk-percent').value = '';
        currentId = id;
        currentDetails = data;
        const ended = data?.status === 'ended';
        byId('promotion-drawer-title').textContent = ended ? 'Chi tiết chương trình' : id ? 'Chỉnh sửa chương trình' : 'Tạo chương trình';
        byId('promotion-editor-fields').disabled = ended;
        byId('promotion-ended-note').hidden = !ended;
        byId('promotion-save').hidden = ended;
        byId('promotion-cancel').textContent = ended ? 'Đóng' : 'Hủy';
        control('startsAt').readOnly = data?.status === 'running';
        byId('promotion-start-note').hidden = !control('startsAt').readOnly;
        byId('promotion-order-note').hidden = !data?.hasOrders;
        form.querySelectorAll('[name=kind], [name=scope]').forEach(radio => { radio.disabled = !!data?.hasOrders; });
        const defaults = {
            name: data?.name ?? '', kind: data?.kind ?? 'normal', scope: data?.scope ?? 'selected',
            startsAt: dateInput(data?.startsAt) || vietnamMinute(Date.now()),
            endsAt: dateInput(data?.endsAt), allProductsPercent: data?.allProductsPercent ?? '',
            allProductsQuantityLimit: data?.allProductsQuantityLimit ?? '',
            allProductsPerCustomerLimit: data?.allProductsPerCustomerLimit ?? ''
        };
        for (const [field, value] of Object.entries(defaults)) control(field).value = value;
        control('isActive').checked = data?.isActive ?? true;
        for (const item of data?.items ?? []) selected.set(item.variantId, { ...item, salePrice: String(item.salePrice), checked: true });
        renderEditorItems();
        editor.showModal();
        (ended ? byId('promotion-cancel') : control('name')).focus();
    } catch (error) {
        byId('promotion-list-message').textContent = error.message;
    }
}

function editorPayload() {
    return {
        name: control('name').value, kind: control('kind').value, scope: control('scope').value,
        startsAt: readTime('startsAt'), endsAt: readTime('endsAt'),
        allProductsPercent: isAll() ? number(control('allProductsPercent').value) : null,
        allProductsQuantityLimit: isAll() && isFlash() ? number(control('allProductsQuantityLimit').value) : null,
        allProductsPerCustomerLimit: isAll() ? number(control('allProductsPerCustomerLimit').value) : null,
        isActive: control('isActive').checked, rowVersion: currentDetails?.rowVersion,
        items: isAll() ? [] : [...selected.values()].map(entry => ({
            variantId: entry.variant.id, salePrice: entry.salePrice || '0', quantityLimit: isFlash() ? entry.quantityLimit : null,
            perCustomerLimit: entry.perCustomerLimit
        }))
    };
}

const pickable = row => row.variant.isActive && row.variant.stock > 0 &&
    !row.overlap.some(campaign => campaign.conflict) && !selected.has(row.variant.id);

function pickerCount() {
    const count = [...pickerSelected.values()];
    byId('promotion-picker-count').textContent = 'Đã chọn ' + count.length + ' biến thể từ ' +
        new Set(count.map(variant => variant.productId)).size + ' sản phẩm';
    byId('promotion-picker-add').disabled = count.length === 0;
}

function renderPicker(data) {
    currentPickerRows = data.rows;
    const categories = byId('promotion-picker-category');
    const category = categories.value;
    categories.replaceChildren(new Option('Tất cả danh mục', ''),
        ...data.categories.map(row => new Option(row.name, row.id)));
    categories.value = category;
    const groups = [{ id: '', name: 'Mọi nhóm hương' }, ...data.scentGroups];
    byId('promotion-picker-scents').replaceChildren(...groups.map(group => {
        const control = button(group.name, () => { scent = String(group.id); void loadPicker(); }, '');
        control.setAttribute('aria-pressed', String(scent === String(group.id)));
        return control;
    }));
    const products = new Map();
    for (const row of data.rows) {
        if (!products.has(row.variant.productId)) products.set(row.variant.productId, []);
        products.get(row.variant.productId).push(row);
    }
    byId('promotion-picker-results').replaceChildren(...[...products.values()].map((entries, index) => {
        const detail = element('details', undefined, 'promotion-picker-item');
        detail.open = index < 2;
        const summary = element('summary');
        const selectProduct = element('input');
        selectProduct.type = 'checkbox';
        selectProduct.setAttribute('aria-label', 'Chọn tất cả biến thể của ' + entries[0].variant.productName);
        const product = entries[0].variant;
        summary.append(selectProduct);
        if (product.image) summary.append(img(product.image, 'promotion-picker-thumb'));
        summary.append(element('strong', product.productName), element('small', ' · ' + product.sku));
        detail.append(summary);
        const toggles = [];
        const updateProduct = () => {
            const checked = toggles.filter(toggle => toggle.checked).length;
            selectProduct.disabled = toggles.length === 0;
            selectProduct.checked = toggles.length > 0 && checked === toggles.length;
            selectProduct.indeterminate = checked > 0 && checked < toggles.length;
            pickerCount();
        };
        for (const row of entries) {
            const { variant } = row;
            const label = element('label', undefined, 'promotion-picker-variant');
            const toggle = element('input');
            toggle.type = 'checkbox';
            toggle.checked = pickerSelected.has(variant.id) || selected.has(variant.id);
            toggle.disabled = !pickable(row);
            toggle.addEventListener('change', () => {
                if (toggle.checked) pickerSelected.set(variant.id, variant);
                else pickerSelected.delete(variant.id);
                updateProduct();
            });
            if (!toggle.disabled) toggles.push(toggle);
            label.append(toggle, element('span', variant.name),
                element('small', formatPrice(variant.price) + ' · Tồn ' + variant.stock));
            if (row.overlap.length) label.append(element('strong', row.overlap.map(campaign => campaign.name).join(', ')));
            detail.append(label);
        }
        selectProduct.addEventListener('click', event => event.stopPropagation());
        selectProduct.addEventListener('change', () => {
            const checked = selectProduct.checked;
            for (const toggle of toggles) {
                toggle.checked = checked;
                toggle.dispatchEvent(new Event('change'));
            }
        });
        updateProduct();
        return detail;
    }));
    pickerCount();
    byId('promotion-picker-message').textContent = products.size ? '' : 'Không có sản phẩm phù hợp.';
}

async function loadPicker() {
    const generation = ++pickerRequest;
    const params = new URLSearchParams({
        q: byId('promotion-picker-query').value.trim(), categoryId: byId('promotion-picker-category').value,
        scentGroupId: scent, excludePromotionId: currentId ?? '', kind: control('kind').value
    });
    const start = readTime('startsAt');
    const end = readTime('endsAt');
    if (start) params.set('startsAt', start);
    if (end) params.set('endsAt', end);
    try {
        const data = await request('Variants?' + params);
        if (generation === pickerRequest && picker.open) renderPicker(data);
    } catch (error) {
        if (generation === pickerRequest && picker.open) byId('promotion-picker-message').textContent = error.message;
    }
}

byId('promotion-open-picker').addEventListener('click', () => {
    pickerSelected = new Map();
    currentPickerRows = [];
    scent = '';
    byId('promotion-picker-query').value = '';
    byId('promotion-picker-category').value = '';
    byId('promotion-picker-results').replaceChildren();
    byId('promotion-picker-message').textContent = 'Đang tải sản phẩm…';
    pickerCount();
    picker.showModal();
    void loadPicker();
});
byId('promotion-picker-query').addEventListener('input', debounce(loadPicker));
byId('promotion-picker-category').addEventListener('change', loadPicker);
byId('promotion-picker-all').addEventListener('click', () => {
    const visible = currentPickerRows.filter(pickable);
    const all = visible.every(row => pickerSelected.has(row.variant.id));
    for (const { variant } of visible) {
        if (all) pickerSelected.delete(variant.id);
        else pickerSelected.set(variant.id, variant);
    }
    void loadPicker();
});
byId('promotion-picker-add').addEventListener('click', () => {
    for (const variant of pickerSelected.values()) {
        const salePrice = toSale(variant.price, byId('promotion-bulk-percent').value);
        selected.set(variant.id, { variant, salePrice, checked: true, quantityLimit: null, perCustomerLimit: null });
    }
    picker.close();
    renderEditorItems();
});

root.querySelectorAll('[data-close]').forEach(control => {
    control.addEventListener('click', () => (control.dataset.close === 'picker' ? picker : editor).close());
});
for (const dialog of [editor, picker]) dialog.addEventListener('click', event => {
    if (event.target === dialog) {
        const rect = dialog.getBoundingClientRect();
        if (event.clientX < rect.left || event.clientX > rect.right ||
            event.clientY < rect.top || event.clientY > rect.bottom) dialog.close();
    }
});

byId('promotion-create').addEventListener('click', () => edit(null));
byId('promotion-query').addEventListener('input', debounce(loadList));
byId('promotion-filter-kind').addEventListener('change', loadList);
root.querySelectorAll('[data-status]').forEach(tab => tab.addEventListener('click', () => {
    currentStatus = tab.dataset.status;
    root.querySelectorAll('[data-status]').forEach(item => item.setAttribute('aria-pressed', String(item === tab)));
    void loadList();
}));
form.querySelectorAll('[name=scope], [name=kind]').forEach(input => input.addEventListener('change', toggleEditor));
for (const field of [control('startsAt'), control('endsAt')]) {
    field.addEventListener('input', updateTimeBounds);
    field.addEventListener('focus', updateTimeBounds);
}
byId('promotion-bulk-select').addEventListener('change', event => {
    for (const entry of selected.values()) entry.checked = event.target.checked;
    renderEditorItems();
});
byId('promotion-bulk-apply').addEventListener('click', () => {
    const percent = byId('promotion-bulk-percent').value;
    for (const entry of selected.values()) if (entry.checked) entry.salePrice = toSale(entry.variant.price, percent);
    renderEditorItems();
});
form.addEventListener('submit', async event => {
    event.preventDefault();
    const save = byId('promotion-save');
    if (save.disabled || byId('promotion-editor-fields').disabled) return;
    // Number inputs may report an empty value while the user is typing an invalid number.
    const invalid = {};
    for (const field of form.querySelectorAll('input[type=number]')) {
        const key = field.dataset.errorKey || field.name;
        if (key && field.validity.badInput && !field.closest('[hidden]')) invalid[key] = 'Vui lòng nhập số hợp lệ.';
    }
    if (Object.keys(invalid).length) return showErrors({ details: invalid });
    save.disabled = true;
    clearErrors();
    try {
        const input = editorPayload();
        await request('Validate' + (currentId ? '?id=' + currentId : ''), input);
        await request(currentId ? 'Data/' + currentId : 'Data', input);
        editor.close();
        await loadList();
    } catch (error) {
        showErrors(error);
    } finally {
        save.disabled = false;
    }
});

void loadList();
