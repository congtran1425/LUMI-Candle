import { bindProductGallery } from '../product-gallery.js';
import { cartItemKey, cartTotals, formatPrice, updateCart, watchCart } from './storage.js';

const detail = document.getElementById('catalog-detail');
const options = document.getElementById('catalog-options');
const quantityDisplay = document.getElementById('detail-quantity');
const minus = document.getElementById('detail-minus');
const plus = document.getElementById('detail-plus');
const add = document.getElementById('detail-add');
const notice = document.getElementById('detail-notice');
const cartCount = document.querySelector('[data-cart-count]');

const flash = document.getElementById('detail-flash');
const originalPrice = document.getElementById('detail-original-price');
const discount = document.getElementById('detail-discount');
const imageDiscount = document.getElementById('detail-image-discount');
const saving = document.getElementById('detail-saving');
const promotionLimit = document.getElementById('detail-promotion-limit');
let promotionTimer;

function updatePromotion(option) {
    clearInterval(promotionTimer);
    if (!option || !originalPrice) return;
    const information = option.dataset;
    const original = BigInt(information.originalPrice || information.price);
    const price = BigInt(information.price);
    const discounted = price < original;
    const isFlash = discounted && information.promotionKind === 'flash';
    originalPrice.textContent = formatPrice(original);
    discount.textContent = imageDiscount.textContent = '−' + information.discount + '%';
    saving.textContent = 'Tiết kiệm ' + formatPrice(original - price) + ' so với giá gốc.';
    for (const node of [originalPrice, discount, imageDiscount, saving]) node.hidden = !discounted;
    promotionLimit.hidden = !discounted || !information.customerLimit;
    if (!promotionLimit.hidden) {
        promotionLimit.textContent = 'Mỗi khách mua tối đa ' + information.customerLimit +
            ' sản phẩm theo mức giá ưu đãi này. Giá phần còn lại sẽ được tính ở giỏ hàng.';
    }
    flash.hidden = !isFlash;
    if (!isFlash) return;

    flash.querySelector('[data-flash-title]').textContent = information.promotionName;
    flash.querySelector('[data-flash-quota]').textContent = information.quota ?
        'Còn ' + information.remaining + '/' + information.quota + ' suất' : '';
    const deadline = Date.parse(information.promotionEnds);
    const output = flash.querySelector('[data-flash-time]');
    const countdown = () => {
        const seconds = Math.max(0, Math.ceil((deadline - Date.now()) / 1000));
        const time = [Math.floor(seconds / 3600), Math.floor(seconds / 60) % 60, seconds % 60];
        output.textContent = time.map(value => String(value).padStart(2, '0')).join(' : ');
        if (!seconds) {
            clearInterval(promotionTimer);
            output.textContent = 'Đã kết thúc · tải lại để xem giá mới';
        }
    };
    promotionTimer = setInterval(countdown, 1000);
    countdown();
}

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
    add.textContent = stock <= 0 ? 'Hết hàng' : 'Thêm vào giỏ hàng';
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
    updatePromotion(variant);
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
updatePromotion(selected);
watchCart(showCartCount);
options.disabled = selected === null;
