import { mountOrders } from './orders-workspace.js';

const workspace = document.querySelector('.orders-page');
const listUrl = workspace.dataset.ordersList;
const baseUrl = workspace.dataset.ordersBase;

async function request(url, { method = 'GET', headers, body, signal } = {}) {
    const timeout = AbortSignal.timeout(15000);
    const response = await fetch(url, {
        method, body, cache: 'no-store',
        signal: signal ? AbortSignal.any([signal, timeout]) : timeout,
        headers: { Accept: 'application/json', ...headers }
    });
    if (response.status === 204) return null;
    const data = response.headers.get('Content-Type')?.includes('json')
        ? await response.json().catch(() => null)
        : null;
    if (!response.ok || data === null) {
        const message = response.redirected
            ? 'Phiên đăng nhập đã thay đổi. Hãy tải lại trang.'
            : response.status === 400 ? 'Không thể lưu. Hãy kiểm tra phí giao hàng và thử lại.'
            : 'Không thể xử lý yêu cầu. Vui lòng thử lại.';
        const error = new Error(message);
        error.status = response.status;
        throw error;
    }
    return data;
}

mountOrders({
    list(params, signal) {
        const url = new URL(listUrl, location.origin);
        url.search = params.toString();
        if (workspace.dataset.customerId)
            url.searchParams.set('customerUserId', workspace.dataset.customerId);
        return request(url, { signal });
    },
    detail(orderId, signal) {
        return request(baseUrl + '/' + encodeURIComponent(orderId), { signal });
    },
    update(order, targetStatus, fee, form) {
        let action = 'transition';
        let body = JSON.stringify({ newStatus: targetStatus });
        if (targetStatus === 'processing') {
            action = 'confirm';
            body = '{"shippingFee":' + BigInt(fee).toString() + '}';
        } else if (targetStatus === 'cancelled') {
            action = 'cancel';
            body = undefined;
        }
        return request(baseUrl + '/' + encodeURIComponent(order.orderId) + '/' + action, {
            method: 'POST',
            body,
            headers: {
                RequestVerificationToken: form.elements.__RequestVerificationToken.value,
                ...(body ? { 'Content-Type': 'application/json' } : {})
            }
        });
    }
});
