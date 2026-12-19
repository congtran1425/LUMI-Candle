import { formatPrice, sendJson } from '../store-api.js';

const storageKey = 'lumi-voucher-code';
const validCode = /^[A-Z0-9-]{3,32}$/;

function storedCode() {
    try {
        const code = localStorage.getItem(storageKey);
        return validCode.test(code ?? '') ? code : null;
    } catch {
        return null;
    }
}

export function renderVoucherTotals({ subtotal, shippingFee, discount, code }, subtotalOutput, totalOutput, waitForShipping = false) {
    const row = document.querySelector('[data-voucher-discount]');
    const saved = document.querySelector('[data-voucher-saved]');
    row.hidden = discount === 0n;
    saved.hidden = discount === 0n;
    if (discount !== 0n) {
        row.querySelector('[data-discount-label]').textContent = 'Giảm giá (' + code + ')';
        row.querySelector('[data-discount-value]').textContent = '−' + formatPrice(discount);
        saved.textContent = 'Bạn tiết kiệm ' + formatPrice(discount);
    }
    subtotalOutput.textContent = formatPrice(subtotal);
    const total = subtotal + (shippingFee ?? 0n) - discount;
    totalOutput.textContent = waitForShipping && shippingFee == null ? '—' : formatPrice(total);
    return total;
}

export function createVoucherPicker(root, updateTotals) {
    if (!root) return null;

    const trigger = root.querySelector('[data-voucher-open]');
    const summary = root.querySelector('[data-voucher-label]');
    const feedback = root.querySelector('[data-voucher-feedback]');
    const dialog = root.querySelector('dialog');
    const form = dialog.querySelector('form');
    const input = form.elements.code;
    const formError = dialog.querySelector('[data-voucher-error]');
    const results = dialog.querySelector('[data-voucher-results]');
    const confirmation = dialog.querySelector('[data-voucher-confirm]');
    const ticket = document.getElementById('lumi-voucher-ticket').content.firstElementChild;

    let context;
    let contextKey;
    let selected = storedCode();
    let verified = null;
    let draft = null;
    let delayed;
    let recheck;
    let listRevision = 0;
    let draftRevision = 0;
    let modalBusy = false;

    function setFeedback(message) {
        feedback.textContent = message;
        feedback.hidden = !message;
    }

    function setError(message, login = false) {
        const link = document.createElement('a');
        link.href = root.dataset.signInUrl;
        link.textContent = 'Đăng nhập';
        formError.replaceChildren(message, ...(login ? [' ', link] : []));
        if (message) input.setAttribute('aria-invalid', 'true');
        else input.removeAttribute('aria-invalid');
    }

    function render() {
        const current = selected && verified?.code === selected ? verified : null;
        const discount = current?.discount != null ? BigInt(current.discount) : 0n;
        trigger.disabled = !context?.request;
        trigger.dataset.applied = String(Boolean(current));
        summary.textContent = current
            ? current.code + (current.discount == null ? ' · Tính khi chọn phí giao' : ' · −' + formatPrice(discount))
            : 'Chọn hoặc nhập mã';
        if (context) {
            updateTotals({
                subtotal: current ? BigInt(current.subtotal) : context.subtotal,
                shippingFee: context.shippingFee,
                discount,
                code: current?.code ?? null
            });
        }
    }

    function setSelected(code) {
        selected = code;
        try {
            if (code) localStorage.setItem(storageKey, code);
            else localStorage.removeItem(storageKey);
        } catch {
            // The selection stays available during the current page visit.
        }
    }

    function applyError(error) {
        if (error.code !== 'voucher_login_required' && error.code !== 'voucher_discount_changed' &&
            error.code !== 'voucher_cart_unavailable' && error.status === 409) {
            setSelected(null);
        }
        verified = null;
        setFeedback(error.message);
        render();
    }

    function refreshSelected() {
        clearTimeout(delayed);
        if (!selected || !context?.request) return Promise.resolve(null);
        const key = contextKey;
        const code = selected;
        if (recheck?.key === key && recheck.code === code) return recheck.promise;

        const promise = sendJson(root.dataset.previewUrl, form, { ...context.request, code })
            .then(data => {
                if (contextKey === key && selected === code) {
                    verified = data;
                    setFeedback('');
                    render();
                }
                return data;
            })
            .catch(error => {
                if (contextKey === key && selected === code) applyError(error);
                throw error;
            })
            .finally(() => {
                if (recheck?.promise === promise) recheck = null;
            });
        recheck = { key, code, promise };
        return promise;
    }

    function update(options) {
        const request = options.items?.length ? {
            items: options.items.map(({ variantId, quantity }) => ({ variantId, quantity })),
            shippingMethodCode: options.shippingMethodCode ?? null,
            paymentMethod: options.paymentMethod ?? null,
            phone: options.phone || null
        } : null;
        const subtotal = BigInt(options.subtotal);
        const nextKey = JSON.stringify([request, subtotal.toString()]);
        context = { request, subtotal, shippingFee: options.shippingFee };
        if (nextKey !== contextKey) {
            contextKey = nextKey;
            verified = null;
            clearTimeout(delayed);
            if (selected && request) delayed = setTimeout(() => { void refreshSelected().catch(() => {}); }, 180);
            if (dialog.open) {
                draft = null;
                draftRevision++;
                renderDraft();
                void loadAvailable();
            }
        }
        render();
    }

    function updateSubtotal(subtotal) {
        if (context) update({ ...context.request, subtotal, shippingFee: context.shippingFee });
    }

    function renderDraft() {
        dialog.querySelector('[data-voucher-choice]').textContent = draft ? 'Đã chọn ' + draft.code : 'Chưa chọn mã';
        dialog.querySelector('[data-voucher-saving]').textContent = draft
            ? draft.discount == null ? 'Tính ở bước giao hàng' : 'Giảm ' + formatPrice(draft.discount)
            : '';
        confirmation.disabled = modalBusy || !context?.request;
        for (const button of results.querySelectorAll('[data-ticket-select]')) {
            const active = draft?.code === button.dataset.code;
            button.setAttribute('aria-pressed', String(active));
            button.closest('article').dataset.selected = String(active);
        }
    }

    function ticketFor(offer, group) {
        const item = ticket.cloneNode(true);
        item.dataset.state = group;
        item.querySelector('[data-ticket-badge]').textContent = offer.badge;
        item.querySelector('[data-ticket-name]').textContent = offer.code + ' · ' + offer.name;
        item.querySelector('[data-ticket-summary]').textContent = offer.summary;
        item.querySelector('[data-ticket-meta]').textContent = 'HSD ' + new Intl.DateTimeFormat('vi-VN', {
            timeZone: 'Asia/Ho_Chi_Minh', dateStyle: 'short'
        }).format(new Date(offer.expiresAt)) + ' · ' + (offer.requiresLogin ? 'Thành viên' : 'Mọi khách');
        const missing = item.querySelector('[data-ticket-missing]');
        const progress = item.querySelector('progress');
        const button = item.querySelector('[data-ticket-select]');
        const login = item.querySelector('[data-ticket-login]');
        button.dataset.code = offer.code;
        button.setAttribute('aria-label', 'Chọn mã ' + offer.code);
        if (group === 'eligible') {
            button.addEventListener('click', () => {
                draft = draft?.code === offer.code ? null : offer;
                setError('');
                renderDraft();
            });
        } else if (group === 'ineligible') {
            button.disabled = true;
            missing.textContent = 'Mua thêm ' + formatPrice(offer.missingAmount) + ' để dùng mã này';
            missing.hidden = false;
            progress.value = offer.progressPercent;
            progress.hidden = false;
        } else {
            button.hidden = true;
            login.href = root.dataset.signInUrl;
            login.hidden = false;
        }
        return item;
    }

    async function loadAvailable() {
        const revision = ++listRevision;
        const loading = document.createElement('p');
        loading.textContent = 'Đang tải mã giảm giá…';
        results.replaceChildren(loading);
        if (!context?.request) {
            loading.textContent = 'Thêm sản phẩm vào giỏ để xem mã.';
            return;
        }
        try {
            const data = await sendJson(root.dataset.availableUrl, form, context.request);
            if (!dialog.open || revision !== listRevision) return;
            const groups = Object.entries({
                eligible: 'CÓ THỂ DÙNG CHO ĐƠN NÀY',
                ineligible: 'CHƯA ĐỦ ĐIỀU KIỆN',
                loginRequired: 'ĐĂNG NHẬP ĐỂ DÙNG'
            }).flatMap(([key, label]) => {
                if (!data[key]?.length) return [];
                const section = document.createElement('section');
                const heading = document.createElement('h3');
                heading.textContent = label;
                section.append(heading, ...data[key].map(offer => ticketFor(offer, key)));
                return [section];
            });
            loading.textContent = 'Chưa có mã phù hợp. Bạn vẫn có thể nhập mã ở trên.';
            results.replaceChildren(...(groups.length ? groups : [loading]));
            renderDraft();
        } catch (error) {
            if (revision === listRevision) loading.textContent = error.status === 429
                ? 'Bạn thao tác hơi nhanh. Hãy mở lại bộ chọn sau ít phút.' : error.message;
        }
    }

    async function previewDraft(code) {
        setError('');
        if (!validCode.test(code)) {
            setError('Nhập mã giảm giá gồm 3–32 ký tự.');
            return false;
        }
        if (!context?.request) return false;
        const revision = ++draftRevision;
        modalBusy = true;
        form.querySelector('[type="submit"]').disabled = true;
        renderDraft();
        try {
            const data = await sendJson(root.dataset.previewUrl, form, { ...context.request, code });
            if (!dialog.open || revision !== draftRevision) return false;
            draft = data;
            return true;
        } catch (error) {
            if (revision === draftRevision) setError(error.status === 429
                ? 'Bạn thao tác hơi nhanh. Vui lòng thử lại sau ít phút.' : error.message, error.code === 'voucher_login_required');
            return false;
        } finally {
            modalBusy = false;
            form.querySelector('[type="submit"]').disabled = false;
            renderDraft();
        }
    }

    trigger.addEventListener('click', () => {
        draft = verified;
        input.value = '';
        setError('');
        dialog.showModal();
        input.focus();
        renderDraft();
        void loadAvailable();
    });
    dialog.addEventListener('click', event => {
        if (event.target === dialog || event.target.closest('[data-voucher-close]')) dialog.close();
    });
    dialog.addEventListener('close', () => {
        draftRevision++;
        listRevision++;
        trigger.focus();
    });
    form.addEventListener('submit', event => {
        event.preventDefault();
        if (!modalBusy) void previewDraft(input.value.trim().toUpperCase());
    });
    input.addEventListener('input', () => setError(''));
    confirmation.addEventListener('click', async () => {
        if (modalBusy) return;
        if (draft && draft.subtotal == null && !(await previewDraft(draft.code))) return;
        if (!dialog.open) return;
        clearTimeout(delayed);
        verified = draft;
        setSelected(draft?.code ?? null);
        setFeedback('');
        render();
        dialog.close();
    });
    window.addEventListener('storage', event => {
        if (event.key !== storageKey || selected === storedCode()) return;
        selected = storedCode();
        verified = null;
        render();
        void refreshSelected().catch(() => {});
    });

    return {
        update,
        updateSubtotal,
        async checkoutFields() {
            if (!selected) return {};
            const data = verified ?? await refreshSelected();
            if (!data || data.discount == null)
                throw new Error('Chọn phương thức giao hàng để xác nhận mức giảm.');
            return { voucherCode: data.code, expectedVoucherDiscount: data.discount };
        },
        clear() {
            setSelected(null);
            verified = null;
            setFeedback('');
            render();
        },
        reject(error) {
            applyError(error);
            if (error.code === 'voucher_discount_changed') void refreshSelected().catch(() => {});
        }
    };
}
