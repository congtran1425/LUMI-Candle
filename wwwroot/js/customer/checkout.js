import { loadJson, sendJson } from '../store-api.js';
import { resolveCart, showLineStatus } from './cart-catalog.js';
import { canRetryCheckout, cartTotals, formatPrice, lineTotal, placeCartOrder, readCart, saveOrder, updateCart, watchCart } from './storage.js';

const checkoutForm = document.getElementById('checkout-form');
const fields = document.getElementById('checkout-fields');
const items = document.getElementById('checkout-items');
const itemTemplate = document.getElementById('checkout-item-template').content.firstElementChild;
const empty = document.getElementById('checkout-empty');
const total = document.getElementById('checkout-total');
const notice = document.getElementById('checkout-notice');
const availability = document.getElementById('checkout-availability');
const reviewCart = document.getElementById('checkout-review-cart');
const submit = document.getElementById('checkout-submit');
const useDatabaseCheckout = checkoutForm.dataset.databaseCheckout === 'true';

let catalog;
let catalogMessage = useDatabaseCheckout ? 'Đang kiểm tra giá và tồn kho.' : '';
let submitting = false;

function renderOrder(cart) {
    const quote = resolveCart(cart, catalog);
    const rows = quote.rows.map(entry => {
        const { line } = entry;
        const row = itemTemplate.cloneNode(true);
        row.querySelector('[data-line-name]').textContent = line.name;
        row.querySelector('[data-line-details]').textContent = [line.variant, `Số lượng ${line.quantity}`].filter(Boolean).join(' · ');
        row.querySelector('[data-line-total]').textContent = formatPrice(lineTotal(line));
        showLineStatus(row.querySelector('[data-line-status]'), entry);
        return row;
    });
    items.replaceChildren(...rows);
    total.textContent = formatPrice(cartTotals(quote.cart).subtotal);
    empty.hidden = cart.length > 0;
    const retry = useDatabaseCheckout && canRetryCheckout(cart);
    const blocked = useDatabaseCheckout && !quote.items && !retry;
    fields.disabled = submitting || cart.length === 0 || blocked;
    submit.textContent = retry ? 'Thử lại lượt đặt hàng' : 'Xác nhận đặt hàng';
    reviewCart.hidden = !blocked || cart.length === 0;
    availability.textContent = !cart.length ? '' : catalogMessage ||
        (blocked ? 'Có sản phẩm cần điều chỉnh trước khi đặt hàng.' : '');
}

async function refreshCatalog() {
    try {
        catalog = await loadJson(checkoutForm.dataset.catalogUrl);
        catalogMessage = '';
        renderOrder(await updateCart(current => resolveCart(current, catalog).cart));
    } catch {
        catalogMessage = 'Chưa cập nhật được giá và tồn kho. Vui lòng tải lại trang.';
        renderOrder(readCart());
    }
}

checkoutForm.addEventListener('input', () => { notice.textContent = ''; });
checkoutForm.addEventListener('submit', async event => {
    event.preventDefault();
    if (submitting || fields.disabled) {
        return;
    }

    const fullname = checkoutForm.elements.fullname.value.trim();
    const phone = checkoutForm.elements.phone.value.trim();
    const address = checkoutForm.elements.address.value.trim();

    if (fullname.length < 2) {
        notice.textContent = 'Vui lòng nhập họ và tên hợp lệ.';
        checkoutForm.elements.fullname.focus();
        return;
    }
    if (!/^0\d{9}$/.test(phone)) {
        notice.textContent = 'Số điện thoại phải có 10 chữ số và bắt đầu bằng 0.';
        checkoutForm.elements.phone.focus();
        return;
    }
    if (address.length < 10) {
        notice.textContent = 'Vui lòng nhập địa chỉ nhận hàng đầy đủ.';
        checkoutForm.elements.address.focus();
        return;
    }

    submitting = true;
    fields.disabled = true;
    try {
        if (useDatabaseCheckout) {
            const cart = await updateCart(current => resolveCart(current, catalog).cart);
            const { items: requestItems } = resolveCart(cart, catalog);
            const { receipt, cartUpdated } = await placeCartOrder(cart,
                { recipientName: fullname, phone, shippingAddress: address }, requestItems,
                payload => sendJson(checkoutForm.action, checkoutForm, payload));
            checkoutForm.reset();
            notice.textContent = 'Đơn hàng ' + receipt.orderCode + ' đã được ghi nhận. Tiền hàng ' +
                formatPrice(receipt.subtotalText ?? receipt.subtotal) + '. Phí giao hàng sẽ được xác nhận sau.' +
                (cartUpdated ? '' : ' Giỏ hàng chưa cập nhật được trên trình duyệt.');
            return;
        }

        const order = await saveOrder({ fullname, phone, address });
        if (order) {
            checkoutForm.reset();
            notice.textContent = `Đã lưu đơn đặt thử ${order.id} trên trình duyệt.`;
        } else {
            notice.textContent = 'Giỏ hàng đang trống.';
        }
    } catch (error) {
        notice.textContent = !useDatabaseCheckout ? 'Không thể lưu đơn đặt thử. Bạn có thể thử lại.'
            : error.status || error.constructor === Error ? error.message
                : 'Chưa nhận được phản hồi. Bạn có thể thử lại với cùng thông tin nhận hàng.';
        if (useDatabaseCheckout && error.status === 409) {
            await refreshCatalog();
        }
    } finally {
        submitting = false;
        renderOrder(readCart());
    }
});

watchCart(renderOrder);

if (useDatabaseCheckout) {
    refreshCatalog();
    window.addEventListener('pageshow', event => {
        if (event.persisted) {
            refreshCatalog();
        }
    });
}
