import {
    formatDate, formatPrice, orderStatuses, orderTotal, readDemoData, replaceTableRows,
    saveDemoData, setStatus, setText, storageError
} from './demo.js';

const searchInput = document.getElementById('order-search');
const statusFilter = document.getElementById('order-filter');
const tableBody = document.getElementById('order-table-body');
const rowTemplate = document.getElementById('order-row-template').content.firstElementChild;
const itemTemplate = document.getElementById('order-item-template').content.firstElementChild;
const modalElement = document.getElementById('order-modal');
const orderForm = document.getElementById('order-form');
const statusField = orderForm.elements.status;

let data = readDemoData();
let selectedOrderId;

for (const [value, label] of Object.entries(orderStatuses)) {
    statusFilter.add(new Option(label, value));
    statusField.add(new Option(label, value));
}

function renderOrders() {
    const keyword = searchInput.value.trim().toLowerCase();
    const selectedStatus = statusFilter.value;
    const filtered = data.orders.filter(order => {
        const matchesSearch = order.id.toLowerCase().includes(keyword) || order.customer.toLowerCase().includes(keyword);
        return matchesSearch && (!selectedStatus || order.status === selectedStatus);
    });

    const rows = filtered.map(order => {
        const row = rowTemplate.cloneNode(true);
        const [code, customer, date, quantity, total, , status, action] = row.cells;
        row.dataset.orderId = order.id;
        code.textContent = order.id;
        customer.textContent = order.customer;
        date.textContent = formatDate(order.date);
        quantity.textContent = order.items.reduce((sum, item) => sum + item.quantity, 0);
        total.textContent = formatPrice(orderTotal(order));
        setStatus(status.firstElementChild, order.status);
        action.firstElementChild.setAttribute('aria-label', `Chi tiết ${order.id}`);
        return row;
    });

    replaceTableRows(tableBody, rows, 'Không tìm thấy đơn hàng phù hợp.');
    setText('order-count', `Hiển thị ${filtered.length} / ${data.orders.length} đơn hàng`);
    setText('orders-total', data.orders.length);
    setText('orders-pending', data.orders.filter(order => order.status === 'pending').length);
    setText('orders-completed', data.orders.filter(order => order.status === 'completed').length);
}

searchInput.addEventListener('input', renderOrders);
statusFilter.addEventListener('change', renderOrders);

modalElement.addEventListener('show.bs.modal', event => {
    const orderId = event.relatedTarget?.closest('[data-order-id]')?.dataset.orderId;
    const order = data.orders.find(item => item.id === orderId);
    if (!order) {
        event.preventDefault();
        return;
    }

    selectedOrderId = order.id;
    setText('order-detail-id', order.id);
    setText('order-detail-name', order.customer);
    setText('order-detail-phone', order.phone);
    setText('order-detail-address', order.address);
    setText('order-detail-date', formatDate(order.date));
    setText('order-detail-total', formatPrice(orderTotal(order)));
    setText('order-form-feedback', '');
    statusField.value = order.status;

    const itemRows = order.items.map(item => {
        const row = itemTemplate.cloneNode(true);
        const [name, price, quantity, total] = row.cells;
        name.textContent = item.name;
        price.textContent = formatPrice(item.price);
        quantity.textContent = item.quantity;
        total.textContent = formatPrice(item.price * item.quantity);
        return row;
    });
    document.getElementById('order-detail-items').replaceChildren(...itemRows);
});

orderForm.addEventListener('submit', event => {
    event.preventDefault();

    const status = statusField.value;
    if (!modalElement.classList.contains('show') || !selectedOrderId || !Object.hasOwn(orderStatuses, status)) {
        return;
    }

    const orders = data.orders.map(order => order.id === selectedOrderId ? { ...order, status } : order);
    const nextData = { ...data, orders };
    if (!saveDemoData(nextData)) {
        setText('order-form-feedback', storageError);
        return;
    }

    data = nextData;
    setText('order-feedback', 'Đã cập nhật trạng thái đơn hàng mẫu.');
    modalElement.addEventListener('hidden.bs.modal', () => searchInput.focus(), { once: true });
    bootstrap.Modal.getInstance(modalElement).hide();
    renderOrders();
});

renderOrders();
