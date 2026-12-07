const storageKey = 'lumi-admin-demo-v1';

const sampleProducts = [
    { id: 'SP001', name: 'Nến thơm Lavender', category: 'Floral', price: 150000, stock: 25, status: 'active' },
    { id: 'SP002', name: 'Nến thơm Rose', category: 'Floral', price: 160000, stock: 18, status: 'active' },
    { id: 'SP003', name: 'Nến thơm Vanilla', category: 'Sweet/Fruity', price: 145000, stock: 30, status: 'active' },
    { id: 'SP004', name: 'Nến thơm Citrus', category: 'Sweet/Fruity', price: 135000, stock: 20, status: 'active' },
    { id: 'SP005', name: 'Nến thơm Coffee', category: 'Warm/Relaxing', price: 155000, stock: 15, status: 'active' },
    { id: 'SP006', name: 'Nến thơm Sandalwood', category: 'Warm/Relaxing', price: 175000, stock: 12, status: 'inactive' }
];

const sampleOrders = [
    {
        id: 'DH001',
        customer: 'Nguyễn Minh Anh',
        phone: '0901234567',
        address: 'Quận 1, TP. Hồ Chí Minh',
        date: '2026-11-15',
        status: 'pending',
        items: [
            { name: 'Nến thơm Lavender', price: 150000, quantity: 2 },
            { name: 'Nến thơm Rose', price: 160000, quantity: 1 }
        ]
    },
    {
        id: 'DH002',
        customer: 'Trần Hoàng Yến',
        phone: '0912345678',
        address: 'Quận 3, TP. Hồ Chí Minh',
        date: '2026-11-15',
        status: 'processing',
        items: [{ name: 'Nến thơm Vanilla', price: 145000, quantity: 2 }]
    },
    {
        id: 'DH003',
        customer: 'Lê Gia Hân',
        phone: '0923456789',
        address: 'Thành phố Thủ Đức, TP. Hồ Chí Minh',
        date: '2026-11-16',
        status: 'shipping',
        items: [
            { name: 'Nến thơm Coffee', price: 155000, quantity: 1 },
            { name: 'Nến thơm Citrus', price: 135000, quantity: 1 }
        ]
    },
    {
        id: 'DH004',
        customer: 'Phạm Quốc Bảo',
        phone: '0934567890',
        address: 'Quận 7, TP. Hồ Chí Minh',
        date: '2026-11-16',
        status: 'completed',
        items: [{ name: 'Nến thơm Sandalwood', price: 175000, quantity: 2 }]
    },
    {
        id: 'DH005',
        customer: 'Võ Thanh Thảo',
        phone: '0945678901',
        address: 'Quận Bình Thạnh, TP. Hồ Chí Minh',
        date: '2026-11-17',
        status: 'cancelled',
        items: [
            { name: 'Nến thơm Rose', price: 160000, quantity: 1 },
            { name: 'Nến thơm Vanilla', price: 145000, quantity: 1 }
        ]
    },
    {
        id: 'DH006',
        customer: 'Đặng Ngọc Linh',
        phone: '0956789012',
        address: 'Quận 10, TP. Hồ Chí Minh',
        date: '2026-11-18',
        status: 'pending',
        items: [
            { name: 'Nến thơm Lavender', price: 150000, quantity: 1 },
            { name: 'Nến thơm Sandalwood', price: 175000, quantity: 1 }
        ]
    }
];

export const orderStatuses = {
    pending: 'Chờ xác nhận',
    processing: 'Đang xử lý',
    shipping: 'Đang giao',
    completed: 'Đã hoàn thành',
    cancelled: 'Đã hủy'
};

const statusLabels = { ...orderStatuses, active: 'Đang bán', inactive: 'Ngừng bán' };
const priceFormat = new Intl.NumberFormat('vi-VN');
const dateFormat = new Intl.DateTimeFormat('vi-VN', { timeZone: 'UTC' });

export const storageError = 'Không lưu được thay đổi trong tab này.';

export function readDemoData() {
    try {
        const saved = JSON.parse(sessionStorage.getItem(storageKey));
        if (Array.isArray(saved?.products) && Array.isArray(saved?.orders) && Number.isSafeInteger(saved.nextProductNumber)) {
            return saved;
        }
    } catch {
        // Use the sample data if this tab's storage is unavailable.
    }

    return { products: sampleProducts, orders: sampleOrders, nextProductNumber: sampleProducts.length + 1 };
}

export function saveDemoData(data) {
    try {
        sessionStorage.setItem(storageKey, JSON.stringify(data));
        return true;
    } catch {
        return false;
    }
}

export function formatPrice(price) {
    return `${priceFormat.format(price)}đ`;
}

export function formatDate(date) {
    return dateFormat.format(new Date(date));
}

export function orderTotal(order) {
    return order.items.reduce((total, item) => total + item.price * item.quantity, 0);
}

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
