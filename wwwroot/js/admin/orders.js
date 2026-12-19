import { orderTotal, readDemoData, saveDemoData, storageError } from './demo.js';
import { mountOrders } from './orders-workspace.js';

const pageSize = 10;
const vietnamOffset = 7 * 60 * 60 * 1000;
const dayLength = 24 * 60 * 60 * 1000;
let data = readDemoData();

function normalize(text) {
    return text.normalize('NFD').replace(/\p{Diacritic}/gu, '').toLocaleLowerCase('vi-VN').replaceAll('đ', 'd');
}

function toDetail(order) {
    const subtotal = orderTotal(order);
    return {
        orderId: order.id,
        orderCode: order.id,
        orderDate: order.date,
        recipientName: order.customer,
        phone: order.phone,
        shippingAddress: order.address,
        itemCount: order.items.reduce((sum, item) => sum + item.quantity, 0),
        paymentMethod: 'COD',
        status: order.status,
        subtotal,
        shippingFee: 0,
        totalAmount: subtotal,
        allowedTransitions: [],
        items: order.items.map(item => ({
            productName: item.name,
            unitPrice: item.price,
            quantity: item.quantity,
            lineTotal: item.price * item.quantity
        })),
        statusHistory: order.statusHistory ?? []
    };
}

mountOrders({
    demo: true,
    list(params) {
        const query = normalize(params.get('q') ?? '');
        const status = params.get('status');
        const variantId = params.get('variantId');
        const openStatuses = ['pending', 'processing', 'shipping'];
        const days = Number(params.get('days'));
        const direction = params.get('sort') === 'oldest' ? 1 : -1;
        const today = new Date(Date.now() + vietnamOffset).toISOString().slice(0, 10);
        const start = new Date(Date.parse(today) - (days - 1) * dayLength).toISOString().slice(0, 10);
        const counts = {};
        const orders = [];
        for (const order of data.orders) {
            const matches = !query || [order.id, order.customer, order.phone].some(value => normalize(value).includes(query));
            // Demo orders predate the database variant IDs and cannot be matched to one safely.
            if (variantId !== null || !matches || (days && (order.date < start || order.date > today))) continue;
            counts[order.status] = (counts[order.status] ?? 0) + 1;
            if (!status || status === order.status || (status === 'open' && openStatuses.includes(order.status))) orders.push(order);
        }

        orders.sort((a, b) => direction * (a.date.localeCompare(b.date) || a.id.localeCompare(b.id)));
        const pageCount = Math.max(1, Math.ceil(orders.length / pageSize));
        const page = Math.max(1, Math.min(pageCount, Number(params.get('page'))));
        const offset = (page - 1) * pageSize;
        return {
            page, pageSize, pageCount, totalCount: orders.length,
            statusCounts: counts,
            summary: {
                totalQuantity: orders.reduce((total, order) => total + order.items.reduce((sum, item) => sum + item.quantity, 0), 0),
                variantQuantity: variantId === null ? null : 0,
                variantStatusQuantities: {}
            },
            variant: null,
            orders: orders.slice(offset, offset + pageSize).map(toDetail)
        };
    },
    detail(id) {
        const order = data.orders.find(order => order.id === id);
        if (!order) {
            const error = new Error('Không tìm thấy đơn mẫu.');
            error.status = 404;
            throw error;
        }
        return toDetail(order);
    },
    update(order, status) {
        const history = [...order.statusHistory, { newStatus: status, changedAt: new Date().toISOString() }];
        const orders = data.orders.map(item => item.id === order.orderId ? { ...item, status, statusHistory: history } : item);
        const next = { ...data, orders };
        if (!saveDemoData(next)) throw new Error(storageError);
        data = next;
    }
});
