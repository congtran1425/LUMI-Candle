import { cartItemKey, cartTotals, formatPrice, updateCart, watchCart } from './storage.js';

const items = document.getElementById('cart-items');
const itemTemplate = document.getElementById('cart-item-template').content.firstElementChild;
const emptyState = document.getElementById('cart-empty');
const continueShopping = document.getElementById('cart-continue');
const count = document.getElementById('cart-count');
const subtotal = document.getElementById('cart-subtotal');
const total = document.getElementById('cart-total');
const checkoutButton = document.getElementById('cart-checkout');
const notice = document.getElementById('cart-notice');

async function changeItem(key, amount, action) {
    try {
        const cart = await updateCart(current => {
            const index = current.findIndex(line => cartItemKey(line) === key);
            if (index !== -1) {
                const quantity = current[index].quantity + (amount ?? 0);
                if (amount === null || quantity <= 0) {
                    current.splice(index, 1);
                } else {
                    current[index].quantity = quantity;
                }
            }
            return current;
        });

        const restoreFocus = document.activeElement === action;
        notice.textContent = '';
        renderCart(cart);

        if (restoreFocus) {
            const row = items.querySelector(`[data-line-key="${CSS.escape(key)}"]`);
            const next = row?.querySelector(amount === null ? '[data-remove]' : `[data-quantity="${amount}"]`);
            (next ?? items.querySelector('button') ?? emptyState.querySelector('a')).focus();
        }
    } catch {
        notice.textContent = 'Không thể cập nhật giỏ hàng trên trình duyệt này.';
    }
}

function renderCart(cart) {
    const totals = cartTotals(cart);
    const empty = cart.length === 0;
    count.textContent = `${totals.quantity} sản phẩm`;
    subtotal.textContent = formatPrice(totals.subtotal);
    total.textContent = subtotal.textContent;
    emptyState.hidden = !empty;
    continueShopping.hidden = empty;
    checkoutButton.disabled = empty;

    const rows = cart.map(line => {
        const row = itemTemplate.cloneNode(true);
        const key = cartItemKey(line);
        row.dataset.lineKey = key;
        const image = row.querySelector('img');
        if (line.image) {
            image.src = line.image;
            image.hidden = false;
        }
        row.querySelector('h3').textContent = line.name;
        row.querySelector('[data-line-variant]').textContent = line.variant;
        row.querySelector('[data-line-price]').textContent = `${formatPrice(line.price)} / sản phẩm`;
        row.querySelector('output').value = line.quantity;
        row.querySelector('[data-line-total]').textContent = formatPrice(line.price * line.quantity);

        for (const button of row.querySelectorAll('[data-quantity]')) {
            button.addEventListener('click', () => changeItem(key, Number(button.dataset.quantity), button));
        }
        const remove = row.querySelector('[data-remove]');
        remove.setAttribute('aria-label', `Xóa ${line.name}${line.variant ? `, ${line.variant}` : ''}`);
        remove.addEventListener('click', () => changeItem(key, null, remove));
        return row;
    });

    items.replaceChildren(...rows);
}

watchCart(renderCart);
