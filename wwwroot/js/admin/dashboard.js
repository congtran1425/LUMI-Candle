import { formatDate, formatPrice, orderStatuses, orderTotal, readDemoData, replaceTableRows, setStatus, setText } from './demo.js';

const { products, orders } = readDemoData();
const completed = orders.filter(order => order.status === 'completed');
const statusCounts = Object.fromEntries(Object.keys(orderStatuses).map(status => [status, 0]));

for (const order of orders) {
    statusCounts[order.status]++;
}

setText('dashboard-revenue', formatPrice(completed.reduce((sum, order) => sum + orderTotal(order), 0)));
setText('dashboard-orders', orders.length);
setText('dashboard-products', products.length);
setText('dashboard-pending', statusCounts.pending);

const statusTemplate = document.getElementById('dashboard-status-template').content.firstElementChild;
const statusRows = Object.entries(statusCounts).map(([status, count]) => {
    const entry = statusTemplate.cloneNode(true);
    setStatus(entry.firstElementChild, status);
    entry.lastElementChild.textContent = count;
    return entry;
});
document.getElementById('dashboard-order-statuses').replaceChildren(...statusRows);

const latestOrders = [...orders].sort((first, second) => second.date.localeCompare(first.date) || second.id.localeCompare(first.id));
const orderTemplate = document.getElementById('dashboard-order-template').content.firstElementChild;
const orderRows = latestOrders.slice(0, 5).map(order => {
    const row = orderTemplate.cloneNode(true);
    const [code, customer, date, total, status] = row.cells;
    code.textContent = order.id;
    customer.textContent = order.customer;
    date.textContent = formatDate(order.date);
    total.textContent = formatPrice(orderTotal(order));
    setStatus(status.firstElementChild, order.status);
    return row;
});
replaceTableRows(document.getElementById('dashboard-recent-orders'), orderRows, 'Chưa có đơn hàng.');

const year = latestOrders[0]?.date.slice(0, 4) ?? '2026';
const monthlyRevenue = Array(12).fill(0);
for (const order of completed) {
    if (order.date.startsWith(`${year}-`)) {
        const monthIndex = Number(order.date.slice(5, 7)) - 1;
        monthlyRevenue[monthIndex] += orderTotal(order);
    }
}

const maxRevenue = Math.max(1, ...monthlyRevenue);
const monthTemplate = document.getElementById('dashboard-month-template').content.firstElementChild;
const chartColumns = monthlyRevenue.map((revenue, index) => {
    const column = monthTemplate.cloneNode(true);
    const [track, label, accessibleLabel] = column.children;
    const month = index + 1;
    const description = `Tháng ${month}: ${formatPrice(revenue)}`;
    track.firstElementChild.style.height = `${revenue / maxRevenue * 100}%`;
    label.textContent = `T${month}`;
    column.title = description;
    accessibleLabel.textContent = description;
    return column;
});

setText('dashboard-revenue-year', `Năm ${year}`);
document.getElementById('dashboard-revenue-chart').replaceChildren(...chartColumns);
