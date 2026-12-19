import { formatPrice } from '../store-api.js';

function describePayment(order) {
    if (order.paymentMethod !== 'ZALOPAY') return 'COD';
    const state = { pending: 'Chờ thanh toán', paid: 'Đã ghi nhận', expired: 'Hết hạn', review: 'Cần đối soát' };
    return 'ZaloPay · ' + (state[order.paymentState] ?? 'Chờ thanh toán') + ' · Không giao hàng';
}
import { orderStatuses } from './ui.js';

const locale = 'vi-VN';
const timeZone = 'Asia/Ho_Chi_Minh';
const dateFormat = new Intl.DateTimeFormat(locale, { timeZone, day: '2-digit', month: '2-digit', year: 'numeric' });
const dateTimeFormat = new Intl.DateTimeFormat(locale, { timeZone, day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' });
const timeFormat = new Intl.DateTimeFormat(locale, { timeZone, timeStyle: 'short' });
const quantityFormat = new Intl.NumberFormat(locale);
const actionLabels = { processing: 'Xác nhận đơn', shipping: 'Bắt đầu giao', completed: 'Hoàn tất đơn' };
const openStatuses = ['pending', 'processing', 'shipping'];

const byId = id => document.getElementById(id);
const number = value => quantityFormat.format(value);
const statusLabel = value => orderStatuses[value] ?? 'Chưa rõ trạng thái';

function setTime(element, value) {
    const timestamp = String(value);
    const withTime = timestamp.includes('T');
    // SQL datetime2 has no offset, and all order timestamps are stored in UTC.
    const utc = withTime && !/(?:Z|[+-]\d{2}:\d{2})$/i.test(timestamp) ? timestamp + 'Z' : timestamp;
    const date = new Date(utc);
    if (Number.isNaN(date.getTime())) {
        element.textContent = '—';
        element.removeAttribute('datetime');
        return;
    }
    element.dateTime = date.toISOString();
    element.textContent = (withTime ? dateTimeFormat : dateFormat).format(date);
}

function initials(name) {
    return name.trim().split(/\s+/).slice(-2).map(word => Array.from(word)[0] ?? '').join('').toLocaleUpperCase(locale);
}

function setStatus(element, value) {
    element.dataset.status = value;
    element.textContent = statusLabel(value);
}

function setNotice(element, message = '', isError = false) {
    element.textContent = message;
    element.hidden = !message;
    element.toggleAttribute('data-error', isError);
}

export function mountOrders(source) {
    const workspace = document.querySelector('.orders-page');
    const backLink = byId('order-analytics-back');
    const filterBar = byId('order-filter-bar');
    const statusChip = byId('order-filter-status');
    const variantChip = byId('order-filter-variant');
    const keywordChip = byId('order-filter-keyword');
    const periodChip = byId('order-filter-period');
    const summary = byId('order-filter-summary');
    const search = byId('order-search');
    const period = byId('order-period');
    const sort = byId('order-sort');
    const statusButtons = [...document.querySelectorAll('[data-order-filter]')];
    const countFields = [...document.querySelectorAll('[data-order-status-count]')];
    const refresh = byId('order-refresh');
    const listState = byId('order-list-state');
    const listMessage = byId('order-list-message');
    const listAction = byId('order-list-action');
    const rows = byId('order-table-body');
    const rowTemplate = byId('order-row-template');
    const resultsRegion = byId('order-results');
    const table = byId('order-table');
    const previous = byId('order-previous');
    const next = byId('order-next');
    const feedback = byId('order-feedback');
    let status = '';
    let variantId = null;
    let fromAnalytics = false;
    let page = 1;
    let searchTimer;
    let listRequest;
    let listActionHandler;

    const drawer = mountDrawer(source, {
        changed(order, targetStatus) {
            setNotice(feedback, 'Đã cập nhật ' + order.orderCode + ' · ' + statusLabel(targetStatus) + '.');
            loadOrders();
        },
        stale: () => loadOrders(),
        restoreFocus(orderId) {
            const button = [...rows.querySelectorAll('[data-order-open]')]
                .find(candidate => candidate.dataset.orderId === orderId);
            const tab = document.querySelector('.orders-tabs [aria-pressed="true"]');
            (button ?? tab ?? search).focus({ preventScroll: true });
        }
    });

    function readUrl() {
        const params = new URLSearchParams(location.search);
        search.value = (params.get('q') ?? '').slice(0, search.maxLength);
        period.value = ['1', '7', '30'].includes(params.get('days')) ? params.get('days') : '0';
        fromAnalytics = params.get('from') === 'analytics';
        const requestedSort = params.get('sort');
        sort.value = requestedSort === 'oldest' || (requestedSort === null && fromAnalytics) ? 'oldest' : 'newest';
        const requestedStatus = params.get('status');
        status = requestedStatus === 'open' || Object.hasOwn(orderStatuses, requestedStatus) ? requestedStatus : '';

        const requestedVariant = params.get('variantId');
        const parsedVariant = Number(requestedVariant);
        variantId = requestedVariant !== null && /^-?\d{1,10}$/.test(requestedVariant) &&
            Number.isSafeInteger(parsedVariant) && parsedVariant >= -2147483648 && parsedVariant <= 2147483647
            ? parsedVariant : null;

        const analyticsDays = ['7', '30', '90'].includes(params.get('analyticsDays')) ? params.get('analyticsDays') : '30';
        const analyticsUrl = new URL(backLink.href);
        analyticsUrl.searchParams.set('days', analyticsDays);
        backLink.href = analyticsUrl.href;
        backLink.hidden = !fromAnalytics;
        const requested = Number(params.get('page'));
        page = Number.isSafeInteger(requested) && requested > 0 && requested <= 2147483647 ? requested : 1;
    }

    function queryParams() {
        const params = new URLSearchParams();
        if (search.value.trim()) params.set('q', search.value.trim());
        if (status) params.set('status', status);
        if (variantId !== null) params.set('variantId', String(variantId));
        if (period.value !== '0') params.set('days', period.value);
        if (sort.value !== 'newest' || fromAnalytics) params.set('sort', sort.value);
        if (page !== 1) params.set('page', String(page));
        if (fromAnalytics) params.set('from', 'analytics');
        return params;
    }

    function writeUrl(params) {
        const url = new URL(location.href);
        for (const key of ['q', 'status', 'days', 'sort', 'page', 'variantId']) {
            if (params.has(key)) url.searchParams.set(key, params.get(key));
            else url.searchParams.delete(key);
        }
        if (url.href !== location.href) history.replaceState(history.state, '', url);
    }

    function showVariant(metadata, pending = false) {
        variantChip.dataset.variantId = variantId === null ? '' : String(variantId);
        byId('order-filter-product-name').textContent = metadata?.productName ??
            (pending ? 'Đang tải sản phẩm…' : 'Sản phẩm không tồn tại');
        const variantName = byId('order-filter-variant-name');
        variantName.textContent = metadata?.variantName ?? '';
        variantName.hidden = !metadata;
        const image = byId('order-filter-image');
        if (metadata?.image) image.src = metadata.image;
        else image.removeAttribute('src');
        image.hidden = !metadata?.image;
        byId('order-filter-image-fallback').hidden = !image.hidden;
    }

    function updateFiltersUi() {
        const isOpen = status === 'open';
        const keyword = search.value.trim();
        workspace.toggleAttribute('data-open-filter', isOpen);
        for (const button of statusButtons) {
            const selected = button.dataset.orderFilter === status ||
                (isOpen && button.classList.contains('orders-workflow-card') && openStatuses.includes(button.dataset.orderFilter));
            button.setAttribute('aria-pressed', String(selected));
        }

        statusChip.hidden = !status;
        byId('order-filter-status-name').textContent = isOpen
            ? variantId !== null ? 'Chưa giao xong' : 'Chưa giao xong (Chờ xác nhận + Đang xử lý + Đang giao)'
            : statusLabel(status);
        variantChip.hidden = variantId === null;
        if (variantId !== null && variantChip.dataset.variantId !== String(variantId)) showVariant(null, true);
        keywordChip.hidden = !keyword;
        byId('order-filter-keyword-name').textContent = 'Từ khóa ' + keyword;
        periodChip.hidden = period.value === '0';
        byId('order-filter-period-name').textContent = period.selectedOptions[0].textContent;
        filterBar.hidden = !status && variantId === null && !keyword && period.value === '0';
        summary.textContent = 'Đang tải thống kê…';
        if (isOpen) {
            const completedCount = countFields.find(field => field.dataset.orderStatusCount === 'completed');
            completedCount.textContent = '—';
        }
    }

    function updateFilterSummary(result) {
        if (variantId !== null) showVariant(result.variant);
        if (filterBar.hidden) return;

        const bold = value => {
            const element = document.createElement('strong');
            element.textContent = number(value);
            return element;
        };
        summary.replaceChildren();
        if (variantId !== null) {
            if (!result.variant) {
                summary.textContent = 'Không tìm thấy sản phẩm. Bỏ lọc sản phẩm để xem các đơn khác.';
                return;
            }
            const quantities = result.summary?.variantStatusQuantities ?? {};
            summary.append(bold(result.totalCount), ' đơn có sản phẩm này, tổng ',
                bold(result.summary?.variantQuantity ?? 0), ' hũ');
            if (status === 'open') {
                summary.append(' đang chờ giao (',
                    number(quantities.pending ?? 0), ' chờ xác nhận · ',
                    number(quantities.processing ?? 0), ' đang xử lý · ',
                    number(quantities.shipping ?? 0), ' đang giao)');
            } else if (openStatuses.includes(status)) {
                summary.append(' đang chờ giao');
            } else {
                summary.append(' trong các đơn đã lọc');
            }
            summary.append(' · Kho còn ', number(result.variant.stock));
        } else if (status === 'open') {
            summary.append(bold(result.totalCount), ' đơn chưa giao xong, gồm ',
                bold(result.summary?.totalQuantity ?? 0), ' sản phẩm. Bấm vào một ô trạng thái ở trên để xem riêng từng bước.');
        } else {
            summary.append(bold(result.totalCount), ' đơn khớp bộ lọc.');
        }
    }

    function showListState(message, action = '', handler) {
        listState.hidden = !message;
        listMessage.textContent = message;
        listAction.textContent = action;
        listAction.hidden = !action;
        listActionHandler = handler;
    }

    function renderRow(order) {
        const row = rowTemplate.content.firstElementChild.cloneNode(true);
        const button = row.querySelector('[data-order-open]');
        button.dataset.orderId = String(order.orderId);
        button.dataset.orderCode = order.orderCode;
        button.setAttribute('aria-label', 'Xem chi tiết ' + order.orderCode);
        row.querySelector('[data-order-code]').textContent = order.orderCode;
        row.querySelector('[data-order-avatar]').textContent = initials(order.recipientName);
        row.querySelector('[data-order-customer]').textContent = order.recipientName;
        row.querySelector('[data-order-quantity]').textContent = number(order.itemCount);
        const quantity = row.querySelector('[data-order-variant-quantity]');
        quantity.hidden = variantId === null || order.variantQuantity == null;
        quantity.textContent = quantity.hidden ? '' : number(order.variantQuantity) + ' hũ này';
        const awaitingFee = order.totalAmount == null;
        row.querySelector('[data-order-total]').textContent = formatPrice(order.totalAmount ?? order.subtotal);
        row.querySelector('[data-order-amount-label]').textContent = awaitingFee ? 'Tạm tính' : describePayment(order);
        setTime(row.querySelector('[data-order-date]'), order.orderDate);
        setStatus(row.querySelector('[data-order-state]'), order.status);
        return row;
    }

    function renderList(result) {
        const { orders, pageSize, pageCount, totalCount, statusCounts } = result;
        page = result.page;
        rows.replaceChildren(...orders.map(renderRow));
        table.hidden = orders.length === 0;
        byId('order-pagination').hidden = orders.length === 0;
        byId('order-page-controls').hidden = pageCount <= 1;
        previous.disabled = page <= 1;
        next.disabled = page >= pageCount;
        byId('order-page-number').textContent = 'Trang ' + number(page) + ' / ' + number(pageCount);
        if (orders.length) {
            const start = (page - 1) * pageSize + 1;
            byId('order-count').textContent = number(start) + '–' + number(start + orders.length - 1) +
                ' trong ' + number(totalCount) + ' đơn';
            showListState('');
        } else if (status || variantId !== null || search.value.trim() || period.value !== '0') {
            showListState('Không có đơn nào khớp bộ lọc.', 'Xóa bộ lọc', resetFilters);
        } else {
            showListState('Chưa có đơn hàng.');
        }

        for (const field of countFields) {
            const state = field.dataset.orderStatusCount;
            field.textContent = status === 'open' && state === 'completed'
                ? '—' : number(statusCounts[state] ?? 0);
        }
        updateFilterSummary(result);
        const time = byId('order-updated');
        const now = new Date();
        time.dateTime = now.toISOString();
        time.textContent = 'Cập nhật lúc ' + timeFormat.format(now);
        time.hidden = false;
    }

    async function loadOrders() {
        clearTimeout(searchTimer);
        listRequest?.abort();
        const request = new AbortController();
        listRequest = request;
        const params = queryParams();
        writeUrl(params);
        updateFiltersUi();
        resultsRegion.setAttribute('aria-busy', 'true');
        if (table.hidden) showListState('Đang tải đơn hàng…');
        refresh.disabled = true;

        try {
            const result = await source.list(params, request.signal);
            if (request.signal.aborted) return;
            renderList(result);
            writeUrl(queryParams());
        } catch {
            if (request.signal.aborted) return;
            table.hidden = true;
            byId('order-pagination').hidden = true;
            byId('order-updated').hidden = true;
            for (const field of countFields) field.textContent = '—';
            summary.textContent = 'Chưa tải được thống kê bộ lọc.';
            showListState('Không thể tải đơn hàng. Vui lòng thử lại.', 'Tải lại', loadOrders);
        } finally {
            if (!request.signal.aborted) {
                resultsRegion.setAttribute('aria-busy', 'false');
                refresh.disabled = false;
            }
        }
    }

    function applyFilters() {
        page = 1;
        loadOrders();
    }

    function resetFilters() {
        search.value = '';
        period.value = '0';
        sort.value = 'newest';
        status = '';
        variantId = null;
        applyFilters();
        search.focus();
    }

    for (const button of statusButtons) {
        button.addEventListener('click', () => {
            status = button.dataset.orderFilter;
            applyFilters();
        });
    }
    byId('order-filter-clear').addEventListener('click', resetFilters);
    filterBar.addEventListener('click', event => {
        const button = event.target.closest('[data-remove-order-filter]');
        if (!button) return;

        switch (button.dataset.removeOrderFilter) {
            case 'variant':
                variantId = null;
                search.focus();
                break;
            case 'status':
                status = '';
                document.querySelector('.orders-tabs [data-order-filter=""]').focus();
                break;
            case 'keyword':
                search.value = '';
                search.focus();
                break;
            case 'period':
                period.value = '0';
                period.focus();
                break;
        }
        applyFilters();
    });
    search.addEventListener('input', () => {
        clearTimeout(searchTimer);
        searchTimer = setTimeout(applyFilters, 220);
    });
    search.addEventListener('keydown', event => {
        if (event.key === 'Enter' && !event.isComposing) applyFilters();
    });
    period.addEventListener('change', applyFilters);
    sort.addEventListener('change', applyFilters);
    refresh.addEventListener('click', () => loadOrders());
    listAction.addEventListener('click', () => listActionHandler?.());
    previous.addEventListener('click', () => { page -= 1; loadOrders(); });
    next.addEventListener('click', () => { page += 1; loadOrders(); });
    rows.addEventListener('click', event => {
        const button = event.target.closest('.orders-row')?.querySelector('[data-order-open]');
        if (button) drawer.open(button);
    });
    window.addEventListener('popstate', () => {
        readUrl();
        loadOrders();
    });

    readUrl();
    loadOrders();

    const linkedOrderId = new URLSearchParams(location.search).get('orderId');
    if (!source.demo && linkedOrderId && /^[1-9][0-9]{0,9}$/.test(linkedOrderId) && Number(linkedOrderId) <= 2147483647) {
        const trigger = document.createElement('button');
        trigger.dataset.orderId = linkedOrderId;
        trigger.dataset.orderCode = 'Chi tiết đơn hàng';
        drawer.open(trigger);
    }
}

function mountDrawer(source, { changed, stale, restoreFocus }) {
    const drawerElement = byId('order-drawer');
    const drawer = bootstrap.Offcanvas.getOrCreateInstance(drawerElement);
    const form = byId('order-form');
    const detailContent = byId('order-detail');
    const detailState = byId('order-detail-state');
    const detailMessage = byId('order-detail-message');
    const detailRetry = byId('order-detail-retry');
    const title = byId('order-detail-title');
    const detailStatus = byId('order-detail-status');
    const detailDate = byId('order-detail-date');
    const footer = byId('order-detail-footer');
    const feeField = byId('order-shipping-fee-field');
    const fee = byId('order-shipping-fee');
    const normalActions = byId('order-actions');
    const primary = byId('order-action');
    const finish = byId('order-finish');
    const cancel = byId('order-cancel');
    const cancelSection = byId('order-cancel-approval');
    const keep = byId('order-keep');
    const confirmCancel = byId('order-cancel-confirm');
    const demoStatus = byId('order-status');
    const formFeedback = byId('order-form-feedback');
    let orderId;
    let detailRequest;
    let selected;
    let cancelMode = false;
    let saving = false;

    if (source.demo) {
        demoStatus.replaceChildren(...Object.entries(orderStatuses).map(([value, label]) => new Option(label, value)));
        byId('order-demo-field').hidden = false;
    }

    function nextStatus() {
        return selected?.allowedTransitions.find(status => Object.hasOwn(actionLabels, status));
    }

    function renderTotals() {
        if (!selected) return;
        const estimatedFee = !feeField.hidden && /^\d{1,18}$/.test(fee.value) ? BigInt(fee.value) : null;
        const discount = BigInt(selected.discountAmountText ?? selected.discountAmount ?? 0);
        const estimate = estimatedFee == null ? null : BigInt(selected.subtotalText ?? selected.subtotal) + estimatedFee - discount;
        byId('order-detail-discount').hidden = discount === 0n;
        byId('order-detail-voucher').textContent = 'Giảm giá (' + (selected.voucherCode ?? '') + ')';
        byId('order-detail-discount-value').textContent = '−' + formatPrice(discount);
        byId('order-detail-subtotal').textContent = formatPrice(selected.subtotalText ?? selected.subtotal);
        byId('order-detail-shipping').textContent = selected.shippingFee != null
            ? formatPrice(selected.shippingFeeText ?? selected.shippingFee)
            : estimatedFee != null ? formatPrice(estimatedFee) + ' · dự kiến' : 'Chưa chốt';
        byId('order-detail-total-label').textContent = selected.paymentMethod === 'ZALOPAY'
            ? 'Tổng thanh toán'
            : estimate != null ? 'Tổng COD dự kiến' : 'Tổng COD';
        const total = selected.totalAmountText ?? selected.totalAmount ?? estimate;
        byId('order-detail-total').textContent = total == null ? 'Chưa chốt' : formatPrice(total);
    }

    function renderActions() {
        const targetStatus = nextStatus();
        const canCancel = !source.demo && selected?.allowedTransitions.includes('cancelled');
        const canAct = source.demo || Boolean(targetStatus);
        normalActions.hidden = cancelMode;
        cancelSection.hidden = !cancelMode;
        feeField.hidden = cancelMode || targetStatus !== 'processing' || source.demo || selected?.shippingMethodName != null;
        fee.disabled = feeField.hidden || saving;
        demoStatus.disabled = !source.demo || saving;
        primary.textContent = source.demo ? 'Lưu trạng thái' : actionLabels[targetStatus] ?? '';
        primary.hidden = !canAct;
        primary.disabled = saving || (source.demo && demoStatus.value === selected?.status);
        cancel.hidden = !canCancel;
        cancel.disabled = saving;
        keep.disabled = saving;
        confirmCancel.disabled = saving;
        finish.hidden = canAct || canCancel;
        renderTotals();
    }

    function renderDetail(order) {
        selected = order;
        title.textContent = order.orderCode;
        setStatus(detailStatus, order.status);
        setTime(detailDate, order.orderDate);
        detailStatus.hidden = false;
        detailDate.hidden = false;
        byId('order-detail-avatar').textContent = initials(order.recipientName);
        byId('order-detail-name').textContent = order.recipientName;
        byId('order-detail-phone').textContent = order.phone;
        byId('order-detail-address').textContent = order.shippingAddress;
        byId('order-detail-payment').textContent = describePayment(order);
        byId('order-detail-email').textContent = order.recipientEmail ?? '';
        byId('order-detail-email').hidden = !order.recipientEmail;
        byId('order-detail-delivery').textContent = order.shippingMethodName ?? '';
        byId('order-detail-delivery').hidden = !order.shippingMethodName;
        byId('order-detail-note').textContent = order.note ?? '';
        byId('order-detail-note-field').hidden = !order.note;
        const itemTemplate = byId('order-item-template').content.firstElementChild;
        byId('order-detail-items').replaceChildren(...order.items.map(item => {
            const row = itemTemplate.cloneNode(true);
            row.querySelector('[data-item-name]').textContent = item.productName;
            const variant = row.querySelector('[data-item-variant]');
            variant.textContent = [item.variantName, item.productSKU].filter(Boolean).join(' · ');
            variant.hidden = !variant.textContent;
            const price = row.querySelector('[data-item-price]');
            price.textContent = number(item.quantity) + ' × ' + formatPrice(item.unitPrice);
            if (item.promotionName && item.originalUnitPrice != null) {
                const original = document.createElement('del');
                original.textContent = formatPrice(item.originalUnitPrice);
                price.append(' · ', original, ' · ' + item.promotionName);
            }
            row.querySelector('[data-item-total]').textContent = formatPrice(item.lineTotal);
            return row;
        }));

        const historyTemplate = byId('order-history-template').content.firstElementChild;
        byId('order-detail-history').replaceChildren(...[...order.statusHistory].reverse().map(entry => {
            const row = historyTemplate.cloneNode(true);
            row.dataset.status = entry.newStatus;
            row.querySelector('[data-history-title]').textContent = statusLabel(entry.newStatus);
            setTime(row.querySelector('[data-history-time]'), entry.changedAt);
            const note = row.querySelector('[data-history-note]');
            note.textContent = entry.note ?? '';
            note.hidden = !entry.note;
            return row;
        }));
        byId('order-history-empty').hidden = order.statusHistory.length !== 0;
        fee.value = selected.shippingFeeText ?? selected.shippingFee ?? '0';
        demoStatus.value = order.status;
        detailState.hidden = true;
        detailContent.hidden = false;
        footer.hidden = false;
        renderActions();
    }

    async function loadDetail() {
        detailRequest?.abort();
        const request = new AbortController();
        detailRequest = request;
        selected = undefined;
        cancelMode = false;
        detailState.hidden = false;
        detailContent.hidden = true;
        footer.hidden = true;
        detailStatus.hidden = true;
        detailDate.hidden = true;
        detailRetry.hidden = true;
        detailMessage.textContent = 'Đang tải chi tiết…';
        setNotice(formFeedback);
        try {
            const order = await source.detail(orderId, request.signal);
            if (!request.signal.aborted) renderDetail(order);
        } catch (error) {
            if (!request.signal.aborted) {
                detailMessage.textContent = error.status === 404 ? 'Đơn hàng này không còn khả dụng.' :
                    'Không thể tải chi tiết đơn hàng.';
                detailRetry.hidden = false;
            }
        }
    }

    drawerElement.addEventListener('show.bs.offcanvas', event => {
        const trigger = event.relatedTarget;
        // Bootstrap also attempts to show open drawers when the window finishes loading.
        if (!trigger?.dataset.orderId || drawerElement.classList.contains('hiding')) {
            event.preventDefault();
            return;
        }
        orderId = trigger.dataset.orderId;
        title.textContent = trigger.dataset.orderCode;
        loadDetail();
    });

    detailRetry.addEventListener('click', () => loadDetail());
    fee.addEventListener('input', renderTotals);
    demoStatus.addEventListener('change', renderActions);
    cancel.addEventListener('click', () => {
        cancelMode = true;
        renderActions();
        keep.focus();
    });
    keep.addEventListener('click', () => {
        cancelMode = false;
        renderActions();
        cancel.focus();
    });

    drawerElement.addEventListener('hide.bs.offcanvas', event => {
        if (saving) event.preventDefault();
    });
    drawerElement.addEventListener('hidden.bs.offcanvas', () => {
        detailRequest?.abort();
        restoreFocus(orderId);
    });

    form.addEventListener('submit', async event => {
        event.preventDefault();
        if (!selected || saving) return;
        const targetStatus = cancelMode ? 'cancelled' : source.demo ? demoStatus.value : nextStatus();
        if (!targetStatus || targetStatus === selected.status) return;

        saving = true;
        setNotice(formFeedback, 'Đang lưu thay đổi…');
        renderActions();
        try {
            const order = selected;
            await source.update(order, targetStatus, fee.value, form);
            changed(order, targetStatus);
            await loadDetail();
            if (selected) setNotice(formFeedback, 'Đã cập nhật trạng thái.');
        } catch (error) {
            if (error.status === 409 || error.status === 404) {
                stale();
                await loadDetail();
                if (selected) setNotice(formFeedback, 'Đơn vừa thay đổi. Hãy xem lại trạng thái hiện tại.', true);
            } else {
                setNotice(formFeedback, error.message || 'Không thể lưu thay đổi. Vui lòng thử lại.', true);
            }
        } finally {
            saving = false;
            renderActions();
            if (!detailContent.hidden) {
                const nextControl = cancelMode ? keep : primary.hidden || primary.disabled ? finish : primary;
                (nextControl.hidden ? byId('order-detail-close') : nextControl).focus({ preventScroll: true });
            }
        }
    });

    return { open: button => drawer.show(button) };
}
