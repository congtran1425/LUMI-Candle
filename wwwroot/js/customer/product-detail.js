import { cartItemKey, cartTotals, formatPrice, updateCart, watchCart } from './storage.js';

const detail = document.getElementById('catalog-detail');
const options = document.getElementById('catalog-options');
const variants = Array.from(document.querySelectorAll('#catalog-variants [data-variant]'));
const price = document.getElementById('detail-price');
const quantityDisplay = document.getElementById('detail-quantity');
const minus = document.getElementById('detail-minus');
const plus = document.getElementById('detail-plus');
const add = document.getElementById('detail-add');
const notice = document.getElementById('detail-notice');
const cartCount = document.querySelector('[data-cart-count]');

const maxQuantity = 50;
let selected = variants[0];
let quantity = 1;
let noticeTimeout;

function showQuantity() {
    quantityDisplay.value = quantity;
    minus.disabled = quantity <= 1;
    plus.disabled = quantity >= maxQuantity;
}

function showCartCount(cart) {
    cartCount.textContent = `(${cartTotals(cart).quantity})`;
}

function showMessage(message) {
    clearTimeout(noticeTimeout);
    notice.textContent = message;
    noticeTimeout = setTimeout(() => { notice.textContent = ''; }, 3500);
}

for (const variant of variants) {
    variant.addEventListener('click', () => {
        selected.setAttribute('aria-pressed', 'false');
        selected = variant;
        selected.setAttribute('aria-pressed', 'true');
        price.textContent = formatPrice(Number(selected.dataset.price));
    });
}

minus.addEventListener('click', () => {
    quantity = Math.max(1, quantity - 1);
    showQuantity();
});
plus.addEventListener('click', () => {
    quantity = Math.min(maxQuantity, quantity + 1);
    showQuantity();
});

add.addEventListener('click', async () => {
    const line = {
        id: Number(detail.dataset.productId),
        sku: detail.dataset.productSku,
        name: detail.dataset.productName,
        variant: selected.dataset.variant,
        price: Number(selected.dataset.price),
        quantity
    };

    add.disabled = true;
    try {
        const cart = await updateCart(current => {
            const existing = current.find(item => cartItemKey(item) === cartItemKey(line));
            if (existing) {
                existing.quantity += line.quantity;
            } else {
                current.push(line);
            }
            return current;
        });
        showCartCount(cart);
        showMessage(`Đã thêm ${line.quantity} sản phẩm vào giỏ hàng.`);
    } catch {
        showMessage('Không thể lưu vào giỏ hàng trên trình duyệt này.');
    } finally {
        add.disabled = false;
    }
});

showQuantity();
watchCart(showCartCount);
options.disabled = false;
