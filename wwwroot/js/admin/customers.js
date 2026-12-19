import { formatPrice, sendJson } from '../store-api.js';

const pageRoot = document.querySelector('.customers-page');
const customersUrl = pageRoot.dataset.customersUrl;
const ordersUrl = pageRoot.dataset.ordersUrl;
const byId = id => document.getElementById(id);
const formatter = new Intl.NumberFormat('vi-VN');
const dateFormat = new Intl.DateTimeFormat('vi-VN', {
    timeZone: 'Asia/Ho_Chi_Minh', day: '2-digit', month: '2-digit', year: 'numeric'
});
const dateTimeFormat = new Intl.DateTimeFormat('vi-VN', {
    dateStyle: 'short', timeStyle: 'short', timeZone: 'Asia/Ho_Chi_Minh'
});
const list = byId('customer-list');
const rows = byId('customer-rows');
const search = byId('customer-search');
const sort = byId('customer-sort');
const tabs = [...pageRoot.querySelectorAll('[data-customer-tab]')];
const previous = byId('customer-previous');
const next = byId('customer-next');
const drawer = byId('customer-drawer');
const closeDrawer = byId('customer-drawer-close');
const form = byId('customer-lock-form');
const reason = byId('customer-lock-reason');
const lockButton = byId('customer-lock-button');
const lockConfirm = byId('customer-lock-confirm');
const unlockButton = byId('customer-unlock');
const feedback = byId('customer-lock-feedback');
let tab = 'all';
let page = 1;
let searchTimer;
let listRequest;
let detailRequest;
let openId;
let opener;
let selected;
let saving = false;

const number = value => formatter.format(value);
const time = (value, format = dateFormat) => value ? format.format(new Date(value)) : '—';
const price = value => value == null ? '—' : formatPrice(value);
const setText = (id, text) => { byId(id).textContent = text ?? '—'; };

function readFilters() {
    const query = new URLSearchParams(location.search);
    tab = tabs.some(button => button.dataset.customerTab === query.get('tab')) ? query.get('tab') : 'all';
    search.value = (query.get('q') ?? '').slice(0, search.maxLength);
    sort.value = ['spending', 'orders', 'lastOrder'].includes(query.get('sort')) ? query.get('sort') : 'newest';
    const candidate = Number(query.get('page'));
    page = Number.isSafeInteger(candidate) && candidate > 0 && candidate <= 2147483647 ? candidate : 1;
}

function writeHistory() {
    const url = new URL(location.href);
    for (const [key, value] of [
        ['q', search.value.trim()], ['sort', sort.value === 'newest' ? null : sort.value],
        ['tab', tab === 'all' ? null : tab], ['page', page === 1 ? null : page], ['id', openId]
    ]) {
        if (value) url.searchParams.set(key, value);
        else url.searchParams.delete(key);
    }
    if (url.href !== location.href) history.replaceState(history.state, '', url);
}

async function getJson(url, signal) {
    const response = await fetch(url, {
        cache: 'no-store',
        signal: AbortSignal.any([signal, AbortSignal.timeout(15000)]),
        headers: { Accept: 'application/json' }
    });
    if (!response.ok || !response.headers.get('Content-Type')?.includes('json')) {
        const error = new Error(response.redirected ? 'Phiên đăng nhập đã thay đổi. Hãy tải lại trang.' : 'Không thể tải dữ liệu.');
        error.status = response.status;
        throw error;
    }
    return response.json();
}

function setAvatar(avatar, name, locked) {
    const words = name.trim().split(/\s+/).slice(0, 2);
    avatar.textContent = words.map(word => [...word][0] ?? '').join('').toLocaleUpperCase('vi-VN') || '?';
    const tone = [...name].reduce((sum, char) => (sum + char.codePointAt(0)) % 4, 0);
    avatar.dataset.tone = String(locked ? 4 : tone);
}

function setStatus(badge, locked) {
    badge.dataset.status = locked ? 'cancelled' : 'active';
    badge.textContent = locked ? 'Đã khóa' : 'Hoạt động';
}

function renderList(result) {
    for (const stat of pageRoot.querySelectorAll('[data-customer-stat]'))
        stat.textContent = number(result.stats[stat.dataset.customerStat]);
    for (const button of tabs)
        button.querySelector('[data-customer-tab-count]').textContent = number(result.tabCounts[button.dataset.customerTab]);

    const template = byId('customer-row-template').content.firstElementChild;
    rows.replaceChildren(...result.customers.map(customer => {
        const row = template.cloneNode(true);
        const name = customer.name || 'Khách hàng';
        setAvatar(row.querySelector('[data-customer-avatar]'), name, customer.isLocked);
        row.querySelector('[data-customer-name]').textContent = name;
        row.querySelector('[data-customer-email]').textContent = customer.email ?? '—';
        row.querySelector('[data-customer-phone]').textContent = customer.maskedPhone ?? '—';
        row.querySelector('[data-customer-orders]').textContent = number(customer.orderCount);
        row.querySelector('[data-customer-spent]').textContent = price(customer.totalSpentText);
        row.querySelector('[data-customer-last-order]').textContent = time(customer.lastOrderDate);
        setStatus(row.querySelector('[data-customer-status]'), customer.isLocked);
        const trigger = row.querySelector('[data-customer-open]');
        trigger.dataset.customerOpen = customer.id;
        trigger.setAttribute('aria-label', 'Xem chi tiết ' + name);
        return row;
    }));

    page = result.page;
    byId('customer-table').hidden = result.totalCount === 0;
    byId('customer-list-footer').hidden = result.totalCount === 0;
    byId('customer-pages').hidden = result.pageCount <= 1;
    previous.disabled = page <= 1;
    next.disabled = page >= result.pageCount;
    setText('customer-page-label', number(page) + ' / ' + number(result.pageCount));
    const start = (page - 1) * result.pageSize + 1;
    const end = Math.min(page * result.pageSize, result.totalCount);
    setText('customer-list-summary', 'Hiển thị ' + number(start) + ' đến ' + number(end) + ' trong ' + number(result.totalCount) + ' khách hàng');
    setText('customer-list-message', result.totalCount === 0 ? 'Không có khách hàng phù hợp.' : '');
    byId('customer-list-message').hidden = result.totalCount > 0;
    writeHistory();
}

async function loadList() {
    listRequest?.abort();
    const request = new AbortController();
    listRequest = request;
    writeHistory();
    for (const button of tabs)
        button.setAttribute('aria-pressed', String(button.dataset.customerTab === tab));
    const url = new URL(customersUrl, location.origin);
    url.search = new URLSearchParams({ tab, q: search.value.trim(), sort: sort.value, page: String(page) });
    list.setAttribute('aria-busy', 'true');
    previous.disabled = next.disabled = true;
    byId('customer-list-retry').hidden = true;
    if (!rows.childElementCount) {
        setText('customer-list-message', 'Đang tải danh sách khách hàng…');
        byId('customer-list-message').hidden = false;
    }
    try {
        const result = await getJson(url, request.signal);
        if (!request.signal.aborted) renderList(result);
    } catch (error) {
        if (request.signal.aborted) return;
        rows.replaceChildren();
        byId('customer-table').hidden = true;
        byId('customer-list-footer').hidden = true;
        setText('customer-list-message', error.message || 'Không thể tải khách hàng. Vui lòng thử lại.');
        byId('customer-list-message').hidden = false;
        byId('customer-list-retry').hidden = false;
    } finally {
        if (!request.signal.aborted) list.setAttribute('aria-busy', 'false');
    }
}

function showFeedback(message = '', error = false) {
    feedback.hidden = !message;
    feedback.textContent = message;
    feedback.toggleAttribute('data-error', error);
}

function confirmation(open) {
    reason.readOnly = open;
    lockButton.hidden = open;
    byId('customer-lock-confirmation').hidden = !open;
    return open ? lockConfirm : reason;
}

function orderLink(customerId, orderId) {
    const url = new URL(ordersUrl, location.origin);
    url.searchParams.set('customerUserId', customerId);
    if (orderId) url.searchParams.set('orderId', String(orderId));
    return url.href;
}

function renderDetail(customer) {
    const name = customer.name || 'Khách hàng';
    selected = customer;
    const avatar = byId('customer-detail-avatar');
    setAvatar(avatar, name, customer.isLocked);
    avatar.hidden = false;
    setText('customer-drawer-title', name);
    byId('customer-detail-meta').hidden = false;
    setText('customer-member-since', 'Khách hàng từ ' + time(customer.createdAt));
    setStatus(byId('customer-detail-status'), customer.isLocked);
    setText('customer-detail-orders', number(customer.orderCount));
    setText('customer-detail-spent', price(customer.totalSpentText));
    setText('customer-detail-outcome', number(customer.completedCount) + ' / ' + number(customer.cancelledCount));
    setText('customer-detail-email', customer.email);
    setText('customer-detail-phone', customer.phone);
    setText('customer-detail-address', customer.address);
    setText('customer-detail-sign-in', time(customer.lastSignInAt, dateTimeFormat));
    byId('customer-orders-link').href = orderLink(customer.id);
    const recentTemplate = byId('customer-recent-template').content.firstElementChild;
    byId('customer-recent-orders').replaceChildren(...customer.recentOrders.map(order => {
        const row = recentTemplate.cloneNode(true);
        const link = row.querySelector('.customer-recent-code');
        link.href = orderLink(customer.id, order.orderId);
        link.textContent = order.orderCode;
        row.querySelector('[data-recent-date]').textContent = time(order.date);
        const status = row.querySelector('[data-recent-status]');
        status.dataset.status = order.status;
        status.textContent = order.statusLabel;
        row.querySelector('[data-recent-total]').textContent = price(order.totalAmountText);
        return row;
    }));
    byId('customer-recent-empty').hidden = customer.recentOrders.length > 0;
    byId('customer-lock-controls').hidden = customer.isLocked;
    byId('customer-unlock-controls').hidden = !customer.isLocked;
    const lockedAt = customer.lockedAt ? 'Đã khóa lúc ' + time(customer.lockedAt, dateTimeFormat)
        + (customer.lockedBy ? ' bởi ' + customer.lockedBy : '') : 'Tài khoản đang tạm khóa';
    setText('customer-locked-at', lockedAt);
    setText('customer-locked-reason', customer.lockReason ? 'Lý do khóa · ' + customer.lockReason : '');
    byId('customer-locked-reason').hidden = !customer.lockReason;
    byId('customer-detail-message').hidden = true;
    byId('customer-detail').hidden = false;
}

async function loadDetail() {
    detailRequest?.abort();
    const request = new AbortController();
    detailRequest = request;
    selected = null;
    byId('customer-detail-meta').hidden = true;
    byId('customer-detail-avatar').hidden = true;
    byId('customer-detail-message').hidden = false;
    byId('customer-detail-retry').hidden = true;
    byId('customer-detail').hidden = true;
    setText('customer-detail-message', 'Đang tải chi tiết…');
    const url = customersUrl + '/' + encodeURIComponent(openId);
    try {
        const result = await getJson(url, request.signal);
        if (!request.signal.aborted) renderDetail(result);
    } catch (error) {
        if (request.signal.aborted) return;
        setText('customer-detail-message', error.status === 404 ? 'Không tìm thấy tài khoản khách hàng.' : error.message);
        byId('customer-detail-retry').hidden = error.status === 404;
    }
}

function openDetail(id, trigger) {
    if (!id || id.length > 450) return;
    opener = trigger;
    openId = id;
    setText('customer-drawer-title', 'Chi tiết khách hàng');
    reason.value = '';
    reason.setCustomValidity('');
    confirmation(false);
    showFeedback();
    drawer.showModal();
    document.body.classList.add('customer-drawer-open');
    writeHistory();
    loadDetail();
}

async function updateLock(locked) {
    if (!selected || saving) return;
    if (locked && !form.reportValidity()) return;
    saving = true;
    closeDrawer.disabled = lockConfirm.disabled = unlockButton.disabled = true;
    showFeedback('Đang lưu thay đổi…');
    try {
        const endpoint = customersUrl + '/' + encodeURIComponent(selected.id) + (locked ? '/Lock' : '/Unlock');
        await sendJson(endpoint, form, locked ? { reason: reason.value.trim() } : {});
        reason.value = '';
        confirmation(false);
        await Promise.all([loadList(), loadDetail()]);
        showFeedback(locked ? 'Đã khóa tài khoản.' : 'Đã mở khóa tài khoản.');
    } catch (error) {
        if (error.status === 409) {
            confirmation(false);
            await Promise.all([loadList(), loadDetail()]);
        }
        showFeedback(error.message || 'Không thể cập nhật tài khoản.', true);
    } finally {
        saving = false;
        closeDrawer.disabled = lockConfirm.disabled = unlockButton.disabled = false;
        (byId('customer-detail').hidden ? closeDrawer : feedback).focus({ preventScroll: true });
    }
}

function resetPage() {
    clearTimeout(searchTimer);
    page = 1;
    loadList();
}

for (const button of tabs) {
    button.addEventListener('click', () => {
        tab = button.dataset.customerTab;
        resetPage();
    });
}
search.addEventListener('input', () => {
    clearTimeout(searchTimer);
    searchTimer = setTimeout(resetPage, 300);
});
sort.addEventListener('change', resetPage);
previous.addEventListener('click', () => { page -= 1; loadList(); });
next.addEventListener('click', () => { page += 1; loadList(); });
byId('customer-list-retry').addEventListener('click', loadList);
byId('customer-detail-retry').addEventListener('click', loadDetail);
rows.addEventListener('click', event => {
    const trigger = event.target.closest('.customer-row')?.querySelector('[data-customer-open]');
    if (trigger) openDetail(trigger.dataset.customerOpen, trigger);
});
closeDrawer.addEventListener('click', () => drawer.close());
drawer.addEventListener('cancel', event => { if (saving) event.preventDefault(); });
drawer.addEventListener('click', event => {
    if (event.target !== drawer || saving) return;
    const bounds = drawer.getBoundingClientRect();
    if (event.clientX < bounds.left || event.clientX > bounds.right || event.clientY < bounds.top || event.clientY > bounds.bottom)
        drawer.close();
});
drawer.addEventListener('close', () => {
    detailRequest?.abort();
    const closedId = openId;
    openId = selected = null;
    document.body.classList.remove('customer-drawer-open');
    writeHistory();
    const replacement = [...rows.querySelectorAll('[data-customer-open]')].find(button => button.dataset.customerOpen === closedId);
    (opener?.isConnected ? opener : replacement ?? search).focus({ preventScroll: true });
});
reason.addEventListener('input', () => reason.setCustomValidity(''));
form.addEventListener('submit', event => {
    event.preventDefault();
    reason.setCustomValidity(reason.value.trim().length < 5 ? 'Lý do khóa phải có ít nhất 5 ký tự.' : '');
    if (form.reportValidity()) confirmation(true).focus();
});
lockConfirm.addEventListener('click', () => updateLock(true));
byId('customer-lock-cancel').addEventListener('click', () => confirmation(false).focus());
unlockButton.addEventListener('click', () => updateLock(false));

readFilters();
const linkedId = new URLSearchParams(location.search).get('id');
if (linkedId) openDetail(linkedId);
loadList();
