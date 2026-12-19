import { formatPrice, loadJson, sendJson } from '../store-api.js';

const byId = id => document.getElementById(id);
const root = byId('admin-vouchers');
const baseUrl = root.dataset.url;
const filters = byId('voucher-filters');
const table = byId('voucher-rows');
const rowTemplate = byId('voucher-admin-row').content.firstElementChild;
const drawer = byId('voucher-drawer');
const form = byId('voucher-editor');
const fields = form.elements;
const dialogError = byId('voucher-editor-error');
const listMessage = byId('voucher-list-message');
const pages = byId('voucher-pages');
const toast = byId('voucher-notice');
const audienceLabel = {
    all: 'Tất cả khách', new_customer: 'Khách mới', loyal: 'Khách thân thiết'
};
const stateLabel = {
    active: 'Đang chạy', scheduled: 'Sắp diễn ra', expired: 'Hết hạn', exhausted: 'Hết lượt', disabled: 'Đã tắt'
};
const vietnamDate = new Intl.DateTimeFormat('vi-VN', {
    timeZone: 'Asia/Ho_Chi_Minh', dateStyle: 'short', timeStyle: 'short'
});
const vietnamInput = new Intl.DateTimeFormat('en-GB', {
    timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit',
    hour: '2-digit', minute: '2-digit', hourCycle: 'h23'
});
const integerFormat = new Intl.NumberFormat('vi-VN');

let activeStatus = 'all';
let page = 1;
let pagesCount = 1;
let readVersion = 0;
let inputTimer;
let noticeTimer;
let editing;
let saving = false;

function notice(message) {
    clearTimeout(noticeTimer);
    toast.textContent = message;
    toast.hidden = false;
    noticeTimer = setTimeout(() => { toast.hidden = true; }, 5500);
}

function vietnamLocal(value) {
    const parts = Object.fromEntries(vietnamInput.formatToParts(new Date(value)).map(part => [part.type, part.value]));
    return parts.year + '-' + parts.month + '-' + parts.day + 'T' + parts.hour + ':' + parts.minute;
}

function readDate(value) {
    return value ? new Date(value + '+07:00').toISOString() : null;
}

function text(row, selector, value) {
    row.querySelector(selector).textContent = value ?? '';
}

function rowFor(voucher) {
    const row = rowTemplate.cloneNode(true);
    text(row, '[data-code]', voucher.code);
    text(row, '[data-name]', voucher.name);
    text(row, '[data-discount]', voucher.discountType === 'percent'
        ? 'Giảm ' + voucher.discountValue + '%'
        : voucher.discountType === 'free_shipping' ? 'Giảm phí giao' : 'Giảm ' + formatPrice(voucher.discountValue));
    text(row, '[data-cap]', voucher.discountType === 'free_shipping' ? formatPrice(voucher.discountValue)
        : voucher.maxDiscountAmount != null ? 'Tối đa ' + formatPrice(voucher.maxDiscountAmount) : null);
    text(row, '[data-minimum]', BigInt(voucher.minOrderSubtotal) ? formatPrice(voucher.minOrderSubtotal) : '—');
    text(row, '[data-start]', vietnamDate.format(new Date(voucher.startsAt)));
    text(row, '[data-end]', vietnamDate.format(new Date(voucher.endsAt)));
    text(row, '[data-audience]', audienceLabel[voucher.audience]);
    text(row, '[data-access]', voucher.requiresLogin ? 'Cần đăng nhập' : 'Cả khách vãng lai');
    text(row, '[data-uses]', integerFormat.format(voucher.usedCount)
        + (voucher.usageLimit ? ' / ' + integerFormat.format(voucher.usageLimit) : ' / Không giới hạn'));
    const progress = row.querySelector('progress');
    progress.hidden = voucher.usageLimit == null;
    progress.value = voucher.usageLimit ? Math.min(100, voucher.usedCount * 100 / voucher.usageLimit) : 0;
    const badge = row.querySelector('[data-state]');
    badge.textContent = stateLabel[voucher.status];
    badge.dataset.kind = voucher.status;
    const edit = row.querySelector('[data-action="edit"]');
    const duplicate = row.querySelector('[data-action="duplicate"]');
    const toggle = row.querySelector('[data-action="toggle"]');
    edit.setAttribute('aria-label', 'Sửa mã ' + voucher.code);
    duplicate.setAttribute('aria-label', 'Nhân bản mã ' + voucher.code);
    const verb = voucher.isActive ? 'Tắt' : 'Bật';
    toggle.title = verb;
    toggle.setAttribute('aria-label', verb + ' mã ' + voucher.code);
    edit.addEventListener('click', () => void editVoucher(edit, voucher.id));
    duplicate.addEventListener('click', () => void mutate(duplicate, voucher.id + '/Duplicate', {},
        'Đã nhân bản mã ở trạng thái tắt.'));
    toggle.addEventListener('click', () => void mutate(toggle, voucher.id + '/Toggle',
        { isActive: !voucher.isActive, rowVersion: voucher.rowVersion }, 'Đã cập nhật trạng thái mã ' + voucher.code + '.'));
    return row;
}

async function reload() {
    const version = ++readVersion;
    const url = new URL(baseUrl, location.origin);
    url.search = new URLSearchParams({ ...Object.fromEntries(new FormData(filters)), status: activeStatus, page });
    table.setAttribute('aria-busy', 'true');
    try {
        const data = await loadJson(url);
        if (version !== readVersion) return;
        page = data.page;
        pagesCount = data.pageCount;
        root.querySelector('[data-stat="active"]').textContent = integerFormat.format(data.stats.active);
        root.querySelector('[data-stat="recent"]').textContent = integerFormat.format(data.stats.recent);
        root.querySelector('[data-stat="discount"]').textContent = formatPrice(data.stats.discount);
        root.querySelector('[data-stat="revenue"]').textContent = formatPrice(data.stats.revenue);
        for (const tab of root.querySelectorAll('[data-status]')) {
            tab.querySelector('span').textContent = integerFormat.format(data.counts[tab.dataset.status] ?? 0);
        }
        table.replaceChildren(...data.items.map(rowFor));
        listMessage.textContent = data.total ? 'Hiển thị '
            + integerFormat.format((page - 1) * 20 + 1) + '–' + integerFormat.format((page - 1) * 20 + data.items.length)
            + ' trong ' + integerFormat.format(data.total) + ' mã' : 'Không tìm thấy mã giảm giá.';
        pages.hidden = pagesCount <= 1;
        byId('voucher-page-number').textContent = 'Trang ' + page + ' / ' + pagesCount;
        pages.querySelector('[data-page="previous"]').disabled = page === 1;
        pages.querySelector('[data-page="next"]').disabled = page === pagesCount;
    } catch (error) {
        if (version === readVersion) {
            table.replaceChildren();
            listMessage.textContent = error.message;
            pages.hidden = true;
        }
    } finally {
        if (version === readVersion) table.removeAttribute('aria-busy');
    }
}

async function mutate(button, path, payload, message) {
    button.disabled = true;
    try {
        await sendJson(baseUrl + '/' + path, form, payload);
        notice(message);
        await reload();
    } catch (error) {
        notice(error.message);
        if (error.status === 409) await reload();
    } finally {
        button.disabled = false;
    }
}

async function editVoucher(button, id) {
    button.disabled = true;
    try {
        openDrawer(await loadJson(baseUrl + '/' + id));
    } catch (error) {
        notice(error.message);
    } finally {
        button.disabled = false;
    }
}

function clearErrors() {
    dialogError.hidden = true;
    for (const field of form.querySelectorAll('[data-error]')) field.textContent = '';
    for (const field of form.querySelectorAll('[aria-invalid]')) field.removeAttribute('aria-invalid');
}

function openDrawer(voucher = null) {
    editing = voucher;
    form.reset();
    clearErrors();
    byId('voucher-edit-title').textContent = voucher ? 'Sửa mã giảm giá' : 'Tạo mã giảm giá';
    for (const name of ['code', 'name', 'discountValue', 'maxDiscountAmount', 'minOrderSubtotal',
        'usageLimit', 'perCustomerLimit', 'audience', 'discountType']) {
        if (voucher) fields[name].value = voucher[name] ?? '';
    }
    const now = Date.now();
    fields.startsAt.value = vietnamLocal(voucher?.startsAt ?? now);
    fields.endsAt.value = vietnamLocal(voucher?.endsAt ?? (now + 7 * 24 * 60 * 60 * 1000));
    fields.requiresLogin.checked = voucher?.requiresLogin ?? true;
    fields.isActive.checked = voucher?.isActive ?? true;
    for (const name of ['code', 'discountValue', 'maxDiscountAmount', 'minOrderSubtotal']) {
        fields[name].readOnly = Boolean(voucher?.hasRedemptions);
    }
    fields.audience.disabled = Boolean(voucher?.hasRedemptions);
    for (const radio of fields.discountType) radio.disabled = Boolean(voucher?.hasRedemptions);
    updatePreview();
    drawer.showModal();
    (fields.code.readOnly ? fields.name : fields.code).focus();
}

function amount(field) {
    return /^\d{1,18}$/.test(field.value) ? BigInt(field.value) : 0n;
}

function updatePreview() {
    const type = fields.discountType.value;
    const guestsAllowed = fields.audience.value === 'all';
    byId('voucher-cap-field').hidden = type !== 'percent';
    byId('voucher-value-label').textContent = type === 'percent' ? 'Phần trăm giảm' :
        type === 'fixed' ? 'Số tiền giảm (đ)' : 'Mức giảm phí giao (đ)';
    fields.requiresLogin.disabled = !guestsAllowed;
    if (!guestsAllowed) fields.requiresLogin.checked = true;
    byId('voucher-access-help').textContent = guestsAllowed
        ? 'Tắt để khách vãng lai dùng mã. Lượt dùng được đếm theo số điện thoại nhận hàng.'
        : 'Đối tượng này cần đăng nhập để kiểm tra lịch sử đơn.';
    byId('voucher-guest-warning').hidden = fields.requiresLogin.checked || fields.usageLimit.value !== '';

    const sample = 500000n;
    const shipping = 30000n;
    const value = amount(fields.discountValue);
    const cap = fields.maxDiscountAmount.value ? amount(fields.maxDiscountAmount) : sample;
    const minimum = amount(fields.minOrderSubtotal);
    const discount = type === 'percent' ? [sample * value / 100n, cap, sample].reduce((a, b) => a < b ? a : b)
        : type === 'fixed' ? (value < sample ? value : sample) : (value < shipping ? value : shipping);
    byId('voucher-preview').textContent = 'Xem trước · Đơn ' + formatPrice(sample) +
        (type === 'free_shipping' ? ', phí giao ' + formatPrice(shipping) : '') +
        (minimum > sample ? ' cần mua thêm ' + formatPrice(minimum - sample) : ' được giảm ' + formatPrice(discount)) +
        '. Khách vãng lai ' + (fields.requiresLogin.checked ? 'cần đăng nhập để dùng mã.' : 'dùng được mã.');
}

function showError(error) {
    dialogError.textContent = error.message;
    dialogError.hidden = false;
    for (const [name, messages] of Object.entries(error.details ?? {})) {
        const field = form.querySelector('[data-error="' + CSS.escape(name) + '"]');
        if (field && Array.isArray(messages)) {
            field.textContent = messages.join(' ');
            fields.namedItem(name)?.setAttribute?.('aria-invalid', 'true');
        }
    }
}

byId('voucher-create').addEventListener('click', () => openDrawer());
drawer.addEventListener('click', event => {
    if (!saving && (event.target === drawer || event.target.closest('[data-close]'))) drawer.close();
});
drawer.addEventListener('cancel', event => { if (saving) event.preventDefault(); });
form.addEventListener('input', updatePreview);
form.addEventListener('change', updatePreview);
form.addEventListener('submit', async event => {
    event.preventDefault();
    if (saving) return;
    clearErrors();
    saving = true;
    const submit = form.querySelector('[type="submit"]');
    submit.disabled = true;
    try {
        const type = fields.discountType.value;
        const payload = {
            code: fields.code.value.trim(), name: fields.name.value.trim(), discountType: type,
            discountValue: fields.discountValue.value, minOrderSubtotal: fields.minOrderSubtotal.value,
            maxDiscountAmount: type === 'percent' ? fields.maxDiscountAmount.value || null : null,
            startsAt: readDate(fields.startsAt.value), endsAt: readDate(fields.endsAt.value),
            usageLimit: fields.usageLimit.value ? Number(fields.usageLimit.value) : null,
            perCustomerLimit: Number(fields.perCustomerLimit.value),
            audience: fields.audience.value, requiresLogin: fields.requiresLogin.checked, isActive: fields.isActive.checked,
            rowVersion: editing?.rowVersion
        };
        const label = payload.code.toUpperCase();
        await sendJson(editing ? baseUrl + '/' + editing.id : baseUrl, form, payload);
        drawer.close();
        notice('Đã lưu mã ' + label + '.');
        await reload();
    } catch (error) {
        showError(error);
    } finally {
        saving = false;
        submit.disabled = false;
    }
});

for (const tab of root.querySelectorAll('[data-status]')) {
    tab.addEventListener('click', () => {
        activeStatus = tab.dataset.status;
        page = 1;
        for (const item of root.querySelectorAll('[data-status]')) item.setAttribute('aria-pressed', String(item === tab));
        void reload();
    });
}

function filter() {
    clearTimeout(inputTimer);
    page = 1;
    void reload();
}
filters.addEventListener('submit', event => { event.preventDefault(); filter(); });
filters.elements.q.addEventListener('input', () => { clearTimeout(inputTimer); inputTimer = setTimeout(filter, 250); });
filters.elements.type.addEventListener('change', filter);
filters.elements.sort.addEventListener('change', filter);
pages.addEventListener('click', event => {
    const change = event.target.closest('[data-page]')?.dataset.page;
    if (change) {
        page = Math.min(pagesCount, Math.max(1, page + (change === 'next' ? 1 : -1)));
        void reload();
    }
});
void reload();
