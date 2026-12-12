export { formatPrice } from '../store-api.js';

export const orderStatuses = {
    pending: 'Chờ xác nhận',
    processing: 'Đang xử lý',
    shipping: 'Đang giao',
    completed: 'Đã hoàn thành',
    cancelled: 'Đã hủy'
};

const statusLabels = { ...orderStatuses, active: 'Đang bán', inactive: 'Ngừng bán' };

export function setText(id, value) {
    document.getElementById(id).textContent = value;
}

export function setStatus(badge, status) {
    badge.dataset.status = status;
    badge.textContent = statusLabels[status];
}

export function replaceTableRows(body, rows, emptyMessage) {
    body.replaceChildren(...rows);
    if (rows.length === 0) {
        const cell = body.insertRow().insertCell();
        cell.colSpan = body.closest('table').tHead.rows[0].cells.length;
        cell.className = 'text-center text-body-secondary py-4';
        cell.textContent = emptyMessage;
    }
}
