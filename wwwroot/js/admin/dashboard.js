import { loadJson } from '../store-api.js';
import { formatPrice, orderStatuses, replaceTableRows, setStatus, setText } from './ui.js';

const chart = document.getElementById('dashboard-revenue-chart');
const dateFormat = new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' });

function renderDashboard({ productCount, orderCount, revenue, year, statusCounts, monthlyRevenue, recentOrders }) {
    setText('dashboard-revenue', formatPrice(revenue));
    setText('dashboard-orders', orderCount);
    setText('dashboard-products', productCount);
    setText('dashboard-pending', statusCounts.pending ?? 0);

    const statusTemplate = document.getElementById('dashboard-status-template').content.firstElementChild;
    const statusRows = Object.keys(orderStatuses).map(status => {
        const entry = statusTemplate.cloneNode(true);
        setStatus(entry.firstElementChild, status);
        entry.lastElementChild.textContent = statusCounts[status] ?? 0;
        return entry;
    });
    document.getElementById('dashboard-order-statuses').replaceChildren(...statusRows);

    const orderTemplate = document.getElementById('dashboard-order-template').content.firstElementChild;
    const orderRows = recentOrders.map(order => {
        const row = orderTemplate.cloneNode(true);
        const [code, customer, date, total, status] = row.cells;
        code.textContent = order.orderCode;
        customer.textContent = order.recipientName;
        date.textContent = dateFormat.format(new Date(order.orderDate));
        total.textContent = order.totalAmount === null
            ? formatPrice(order.subtotal) + ' (tiền hàng)'
            : formatPrice(order.totalAmount);
        setStatus(status.firstElementChild, order.status);
        return row;
    });
    replaceTableRows(document.getElementById('dashboard-recent-orders'), orderRows, 'Chưa có đơn hàng.');

    const maxRevenue = Math.max(1, ...monthlyRevenue.map(Number));
    const monthTemplate = document.getElementById('dashboard-month-template').content.firstElementChild;
    const columns = monthlyRevenue.map((amount, index) => {
        const column = monthTemplate.cloneNode(true);
        const [track, label, accessibleLabel] = column.children;
        const month = index + 1;
        const description = 'Tháng ' + month + ' · ' + formatPrice(amount);
        track.firstElementChild.style.height = (Number(amount) / maxRevenue * 100) + '%';
        label.textContent = 'T' + month;
        column.title = description;
        accessibleLabel.textContent = description;
        return column;
    });
    setText('dashboard-revenue-year', 'Năm ' + year);
    chart.replaceChildren(...columns);
}

loadJson(chart.dataset.url).then(renderDashboard).catch(error => {
    const feedback = document.getElementById('dashboard-feedback');
    feedback.textContent = error.message;
    feedback.hidden = false;
});
