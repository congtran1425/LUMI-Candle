import { formatDate, formatPrice, orderStatuses, replaceTableRows, setStatus, setText } from './demo.js';

const searchInput = document.getElementById('order-search');
const statusFilter = document.getElementById('order-filter');
const tableBody = document.getElementById('order-table-body');
const rowTemplate = document.getElementById('order-row-template').content.firstElementChild;
const itemTemplate = document.getElementById('order-item-template').content.firstElementChild;
const modalElement = document.getElementById('order-modal');
const orderForm = document.getElementById('order-form');
const statusField = orderForm.elements.status;
const shippingFeeField = document.getElementById('order-shipping-fee');
const shippingFeeContainer = document.getElementById('order-shipping-fee-field');
const feedback = document.getElementById('order-feedback');
const formFeedback = document.getElementById('order-form-feedback');
const token = orderForm.querySelector('input[name="__RequestVerificationToken"]').value;

let orders = [];
let selectedOrder;

for (const [value, label] of Object.entries(orderStatuses)) {
    statusFilter.add(new Option(label, value));
}

function renderOrders() {
    const keyword = searchInput.value.trim().toLocaleLowerCase('vi-VN');
    const selectedStatus = statusFilter.value;
    const filtered = orders.filter(order => {
        const matchesSearch = order.orderCode.toLocaleLowerCase('vi-VN').includes(keyword) ||
            order.recipientName.toLocaleLowerCase('vi-VN').includes(keyword);
        return matchesSearch && (!selectedStatus || order.status === selectedStatus);
    });

    const rows = filtered.map(order => {
        const row = rowTemplate.cloneNode(true);
        row.children[0].textContent = order.orderCode;
        row.children[1].textContent = order.recipientName;
        row.children[2].textContent = formatDate(order.orderDate);
        row.children[3].textContent = String(order.itemCount);
        row.children[4].textContent = order.totalAmount === null
            ? `${formatPrice(order.subtotal)} (tạm tính)`
            : formatPrice(order.totalAmount);
        setStatus(row.querySelector('.admin-status'), order.status);
        row.querySelector('[data-bs-toggle="modal"]').dataset.orderId = String(order.orderId);
        return row;
    });

    replaceTableRows(tableBody, rows, 'Chưa có đơn hàng trong cơ sở dữ liệu.');
    document.getElementById('order-count').textContent = `Hiển thị ${filtered.length} / ${orders.length} đơn hàng`;
    setText('orders-total', String(orders.length));
    setText('orders-pending', String(orders.filter(x => x.status === 'pending').length));
    setText('orders-completed', String(orders.filter(x => x.status === 'completed').length));
}

async function loadOrders() {
    feedback.textContent = '';
    const response = await fetch('/Admin/Orders/Data', { headers: { Accept: 'application/json' } });
    const result = await response.json().catch(() => []);
    if (!response.ok) {
        throw new Error(result?.message ?? 'Không thể tải danh sách đơn hàng từ cơ sở dữ liệu.');
    }
    orders = result;
    renderOrders();
}

function updateShippingFeeVisibility() {
    shippingFeeContainer.hidden = !(selectedOrder?.status === 'pending' && statusField.value === 'processing');
}

function renderOrderDetail(order) {
    selectedOrder = order;
    setText('order-detail-id', order.orderCode);
    setText('order-detail-name', order.recipientName);
    setText('order-detail-phone', order.phone);
    setText('order-detail-address', order.shippingAddress);
    setText('order-detail-date', formatDate(order.orderDate));
    setText('order-detail-total', order.totalAmount === null
        ? `${formatPrice(order.subtotal)} (chưa chốt phí giao hàng)`
        : formatPrice(order.totalAmount));

    const itemRows = order.items.map(item => {
        const row = itemTemplate.cloneNode(true);
        row.children[0].textContent = `${item.productName} (${item.productSKU}) · ${item.variantName}`;
        row.children[1].textContent = formatPrice(item.unitPrice);
        row.children[2].textContent = String(item.quantity);
        row.children[3].textContent = formatPrice(item.lineTotal);
        return row;
    });
    document.getElementById('order-detail-items').replaceChildren(...itemRows);

    statusField.replaceChildren(...order.allowedTransitions.map(status => new Option(orderStatuses[status], status)));
    statusField.disabled = order.allowedTransitions.length === 0;
    orderForm.querySelector('[type="submit"]').disabled = order.allowedTransitions.length === 0;
    shippingFeeField.value = '0';
    formFeedback.textContent = '';
    updateShippingFeeVisibility();
}

modalElement.addEventListener('show.bs.modal', async event => {
    const orderId = event.relatedTarget?.dataset.orderId;
    selectedOrder = undefined;
    statusField.replaceChildren();
    formFeedback.textContent = 'Đang tải chi tiết đơn hàng…';
    try {
        const response = await fetch(`/Admin/Orders/${encodeURIComponent(orderId)}`, { headers: { Accept: 'application/json' } });
        const result = await response.json().catch(() => null);
        if (!response.ok) {
            throw new Error(result?.message ?? 'Không thể tải chi tiết đơn hàng.');
        }
        renderOrderDetail(result);
    } catch (error) {
        formFeedback.textContent = error instanceof Error ? error.message : 'Không thể tải chi tiết đơn hàng.';
    }
});

statusField.addEventListener('change', updateShippingFeeVisibility);
searchInput.addEventListener('input', renderOrders);
statusFilter.addEventListener('change', renderOrders);

orderForm.addEventListener('submit', async event => {
    event.preventDefault();
    if (!selectedOrder || !statusField.value) {
        return;
    }

    const targetStatus = statusField.value;
    let url;
    let body;
    if (selectedOrder.status === 'pending' && targetStatus === 'processing') {
        url = `/Admin/Orders/${selectedOrder.orderId}/confirm`;
        body = JSON.stringify({ shippingFee: Number(shippingFeeField.value) });
    } else if (targetStatus === 'cancelled') {
        url = `/Admin/Orders/${selectedOrder.orderId}/cancel`;
    } else {
        url = `/Admin/Orders/${selectedOrder.orderId}/transition`;
        body = JSON.stringify({ newStatus: targetStatus });
    }

    formFeedback.textContent = '';
    orderForm.querySelector('[type="submit"]').disabled = true;
    try {
        const response = await fetch(url, {
            method: 'POST',
            headers: {
                'RequestVerificationToken': token,
                ...(body ? { 'Content-Type': 'application/json' } : {})
            },
            ...(body ? { body } : {})
        });
        const result = await response.json().catch(() => null);
        if (!response.ok) {
            throw new Error(result?.message ?? 'Không thể cập nhật đơn hàng. Vui lòng tải lại và thử lại.');
        }
        bootstrap.Modal.getOrCreateInstance(modalElement).hide();
        await loadOrders();
    } catch (error) {
        formFeedback.textContent = error instanceof Error ? error.message : 'Không thể cập nhật đơn hàng.';
        orderForm.querySelector('[type="submit"]').disabled = false;
    }
});

loadOrders().catch(error => {
    feedback.textContent = error instanceof Error ? error.message : 'Không thể tải danh sách đơn hàng.';
});
