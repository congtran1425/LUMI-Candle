import { bindProductGallery } from '../product-gallery.js';
import { cartItemKey, cartTotals, updateCart, watchCart } from './storage.js';

const detail = document.getElementById('catalog-detail');
const options = document.getElementById('catalog-options');
const quantityDisplay = document.getElementById('detail-quantity');
const minus = document.getElementById('detail-minus');
const plus = document.getElementById('detail-plus');
const add = document.getElementById('detail-add');
const notice = document.getElementById('detail-notice');
const cartCount = document.querySelector('[data-cart-count]');

const maxQuantity = 50;
let quantity = 1;
let adding = false;
let noticeTimeout;

function showQuantity() {
    quantityDisplay.value = quantity;
    minus.disabled = quantity <= 1;
    const stock = selected ? Number(selected.dataset.stock) : 0;
    plus.disabled = quantity >= maxQuantity || quantity >= stock;
    add.disabled = adding || !selected || stock <= 0;
    add.textContent = stock <= 0 ? 'Hết hàng' : detail.dataset.signedIn === 'true' ? 'Thêm vào giỏ hàng' : 'Đăng nhập để mua';
}

function showCartCount(cart) {
    cartCount.textContent = `(${cartTotals(cart).quantity})`;
}

function showMessage(message) {
    clearTimeout(noticeTimeout);
    notice.textContent = message;
    noticeTimeout = setTimeout(() => { notice.textContent = ''; }, 3500);
}

let selected = bindProductGallery(variant => {
    selected = variant;
    quantity = 1;
    showQuantity();
});

minus.addEventListener('click', () => {
    quantity = Math.max(1, quantity - 1);
    showQuantity();
});
plus.addEventListener('click', () => {
    quantity = Math.min(maxQuantity, quantity + 1);
    showQuantity();
});

add.addEventListener('click', async () => {
    if (detail.dataset.signedIn !== 'true') {
        window.location.href = detail.dataset.signInUrl;
        return;
    }
    if (!selected || adding || Number(selected.dataset.stock) <= 0) {
        return;
    }

    const line = {
        id: Number(detail.dataset.productId),
        variantId: Number(selected.dataset.variantId) || null,
        sku: detail.dataset.productSku,
        image: document.getElementById('catalog-main-image').getAttribute('src'),
        name: detail.dataset.productName,
        variant: selected.dataset.variant,
        price: selected.dataset.price,
        quantity
    };

    adding = true;
    showQuantity();
    try {
        const cart = await updateCart(current => {
            const existing = current.find(item => cartItemKey(item) === cartItemKey(line));
            if (existing) {
                const nextQuantity = existing.quantity + line.quantity;
                Object.assign(existing, line, { quantity: nextQuantity });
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
        adding = false;
        showQuantity();
    }
});

showQuantity();
watchCart(showCartCount);
options.disabled = selected === null;
