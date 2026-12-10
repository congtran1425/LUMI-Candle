import {
    cartTotals, clearCartAfterSuccessfulCheckout, formatPrice, getCheckoutRequestId,
    readCart, saveOrder, watchCart
} from './storage.js';

const checkoutForm = document.getElementById('checkout-form');
const fields = document.getElementById('checkout-fields');
const items = document.getElementById('checkout-items');
const itemTemplate = document.getElementById('checkout-item-template').content.firstElementChild;
const empty = document.getElementById('checkout-empty');
const total = document.getElementById('checkout-total');
const notice = document.getElementById('checkout-notice');
const useDatabaseCheckout = checkoutForm.dataset.databaseCheckout === 'true';

let submitting = false;

function renderOrder(cart) {
    const rows = cart.map(line => {
        const row = itemTemplate.cloneNode(true);
        row.querySelector('[data-line-name]').textContent = line.name;
        row.querySelector('[data-line-details]').textContent = [line.variant, `Số lượng ${line.quantity}`].filter(Boolean).join(' · ');
        row.querySelector('[data-line-total]').textContent = formatPrice(line.price * line.quantity);
        return row;
    });
    items.replaceChildren(...rows);
    total.textContent = formatPrice(cartTotals(cart).subtotal);
    empty.hidden = cart.length > 0;
    fields.disabled = submitting || cart.length === 0;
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
        let order;
        if (useDatabaseCheckout) {
            const cart = readCart();
            if (cart.some(line => !line.variantId)) {
                notice.textContent = 'Giỏ hàng có sản phẩm từ phiên cũ. Vui lòng xóa và thêm lại sản phẩm trước khi đặt hàng.';
                return;
            }

            const token = checkoutForm.querySelector('input[name="__RequestVerificationToken"]').value;
            const response = await fetch(checkoutForm.action || window.location.pathname, {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json',
                    'RequestVerificationToken': token
                },
                body: JSON.stringify({
                    checkoutRequestId: await getCheckoutRequestId(),
                    recipientName: fullname,
                    phone,
                    shippingAddress: address,
                    items: cart.map(line => ({ variantId: line.variantId, quantity: line.quantity }))
                })
            });
            const result = await response.json().catch(() => null);
            if (!response.ok) {
                notice.textContent = result?.message ?? result?.title ?? 'Không thể tạo đơn hàng. Vui lòng kiểm tra lại giỏ hàng.';
                return;
            }

            order = result;
            await clearCartAfterSuccessfulCheckout();
            total.textContent = formatPrice(order.subtotal);
        } else {
            order = await saveOrder({ fullname, phone, address });
        }
        if (order) {
            checkoutForm.reset();
            if (useDatabaseCheckout) {
                notice.textContent = `Đơn hàng ${order.orderCode} đã được ghi nhận. Phí giao hàng sẽ được xác nhận sau.`;
                return;
            }
            notice.textContent = `Đã lưu đơn đặt thử ${order.id} trên trình duyệt.`;
        } else {
            notice.textContent = 'Giỏ hàng đang trống.';
        }
    } catch {
        notice.textContent = 'Không thể lưu đơn đặt thử. Bạn có thể thử lại.';
    } finally {
        submitting = false;
        renderOrder(readCart());
    }
});

watchCart(renderOrder);
