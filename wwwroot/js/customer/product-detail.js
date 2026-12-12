import { cartItemKey, cartTotals, formatPrice, updateCart, watchCart } from './storage.js';

const detail = document.getElementById('catalog-detail');
const options = document.getElementById('catalog-options');
const variants = Array.from(document.querySelectorAll('#catalog-variants [data-variant]'));
const price = document.getElementById('detail-price');
const stockLabel = document.getElementById('detail-stock');
const quantityDisplay = document.getElementById('detail-quantity');
const minus = document.getElementById('detail-minus');
const plus = document.getElementById('detail-plus');
const add = document.getElementById('detail-add');
const notice = document.getElementById('detail-notice');
const cartCount = document.querySelector('[data-cart-count]');

const maxQuantity = 50;
let selected = variants.find(variant => !variant.disabled) ?? null;
let quantity = 1;
let noticeTimeout;

function showQuantity() {
    quantityDisplay.value = quantity;
    minus.disabled = quantity <= 1;
    const stock = selected ? Number(selected.dataset.stock) : 0;
    plus.disabled = quantity >= maxQuantity || quantity >= stock;
    add.disabled = !selected || stock <= 0;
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
        if (variant.disabled) {
            return;
        }
        selected.setAttribute('aria-pressed', 'false');
        selected = variant;
        quantity = 1;
        selected.setAttribute('aria-pressed', 'true');
        price.textContent = formatPrice(selected.dataset.price);
        if (stockLabel) {
            stockLabel.textContent = `Tồn kho: ${selected.dataset.stock}`;
        }
        showQuantity();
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
    if (!selected) {
        return;
    }

    const line = {
        id: Number(detail.dataset.productId),
        variantId: Number(selected.dataset.variantId) || null,
        sku: detail.dataset.productSku,
        image: detail.querySelector('.catalog-detail-image img').getAttribute('src'),
        name: detail.dataset.productName,
        variant: selected.dataset.variant,
        price: selected.dataset.price,
        quantity
    };

    add.disabled = true;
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
        add.disabled = false;
    }
});

showQuantity();
for (const variant of variants) {
    variant.setAttribute('aria-pressed', String(variant === selected));
}
if (selected) {
    price.textContent = formatPrice(selected.dataset.price);
}
if (selected && stockLabel) {
    stockLabel.textContent = `Tồn kho: ${selected.dataset.stock}`;
}
watchCart(showCartCount);
options.disabled = selected === null;
