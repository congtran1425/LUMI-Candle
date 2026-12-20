import { createPromotionQuote, displayPromotionLine, promotionLineTotal } from './promotion-quote.js';
import { loadJson } from '../store-api.js';
import { createCartSuggestions } from './cart-suggestions.js';
import { showReorderNotice } from './reorder-notice.js';
import { createVoucherPicker, renderVoucherTotals } from './voucher-picker.js';
import { cartLineForVariant, resolveCart, showLineStatus } from './cart-catalog.js';
import { canRetryCheckout, cartItemKey, cartTotals, formatPrice, lineTotal, readCart, updateCart, watchCart } from './storage.js';

const items = document.getElementById('cart-items');
const itemTemplate = document.getElementById('cart-item-template').content.firstElementChild;
const emptyState = document.getElementById('cart-empty');
const continueShopping = document.getElementById('cart-continue');
const count = document.getElementById('cart-count');
const subtotal = document.getElementById('cart-subtotal');
const total = document.getElementById('cart-total');
const checkoutButton = document.getElementById('cart-checkout');
showReorderNotice(document.getElementById('cart-reorder-notice'));
const notice = document.getElementById('cart-notice');
const availability = document.getElementById('cart-availability');
const catalogUrl = items.dataset.catalogUrl;
const refreshSuggestions = createCartSuggestions(document.getElementById('cart-suggestions'),
    document.getElementById('cart-promotion-token'));
const voucherPicker = createVoucherPicker(document.querySelector('[data-voucher-picker]'),
    values => renderVoucherTotals(values, subtotal, total));

let catalog;
const promotionPrices = createPromotionQuote(items.dataset.promotionUrl, document.getElementById('cart-promotion-token'),
    () => renderCart(readCart()));
let catalogMessage = catalogUrl ? 'Đang kiểm tra giá và tồn kho.' : '';

async function changeItem(key, change, action, focusSelector) {
    const restoreFocus = document.activeElement === action;
    try {
        const cart = await updateCart(current => {
            const lines = resolveCart(current, catalog).cart;
            const index = lines.findIndex(line => cartItemKey(line) === key);
            if (index !== -1) {
                const line = change(lines[index]);
                if (line) {
                    lines[index] = line;
                } else {
                    lines.splice(index, 1);
                }
            }
            return resolveCart(lines, catalog).cart;
        });

        notice.textContent = '';
        renderCart(cart);

        if (restoreFocus) {
            const row = items.querySelector(`[data-line-key="${CSS.escape(key)}"]`);
            const next = row?.querySelector(focusSelector);
            (next ?? items.querySelector('button') ?? emptyState.querySelector('a')).focus();
        }
    } catch {
        notice.textContent = 'Không thể cập nhật giỏ hàng trên trình duyệt này.';
    }
}

function renderCart(cart) {
    const quote = resolveCart(cart, catalog);
    const totals = cartTotals(quote.cart);
    const empty = cart.length === 0;
    count.textContent = `${totals.quantity} sản phẩm`;
    const promotion = promotionPrices.quote(quote.rows.some(row => row.promotion) ? quote.items : null);
    const pricedSubtotal = promotion?.subtotal ?? totals.subtotal;
    subtotal.textContent = formatPrice(pricedSubtotal);
    const saving = document.getElementById('cart-promotion-saving');
    saving.hidden = !(promotion?.savings > 0n);
    if (!saving.hidden) saving.querySelector('dd').textContent = formatPrice(promotion.savings);
    total.textContent = subtotal.textContent;
    emptyState.hidden = !empty;
    continueShopping.hidden = empty;
    const retry = canRetryCheckout(cart);
    checkoutButton.disabled = empty || Boolean(catalogUrl && !quote.items && !retry);
    availability.textContent = empty ? '' : catalogMessage || promotion?.error?.message ||
        (catalogUrl && !quote.items && !retry ? 'Vui lòng xử lý các dòng cần điều chỉnh trước khi đặt hàng.' : '');

    const rows = quote.rows.map(entry => {
        const { line, product, stock } = entry;
        const row = itemTemplate.cloneNode(true);
        const key = cartItemKey(line);
        row.dataset.lineKey = key;
        const image = row.querySelector('img');
        if (line.image) {
            image.addEventListener('error', () => { image.hidden = true; }, { once: true });
            image.src = line.image;
            image.hidden = false;
        }
        row.querySelector('h3').textContent = line.name;
        row.querySelector('[data-line-variant]').textContent = line.variant;
        const pricedLines = promotion?.byVariant?.get(line.variantId);
        displayPromotionLine(row.querySelector('[data-line-price]'), pricedLines, line.price, ' / sản phẩm');
        row.querySelector('output').value = line.quantity;
        row.querySelector('[data-line-total]').textContent = formatPrice(promotionLineTotal(pricedLines) ?? lineTotal(line));
        showLineStatus(row.querySelector('[data-line-status]'), entry);

        const replacement = row.querySelector('[data-replacement]');
        if (product) {
            replacement.hidden = false;
            replacement.setAttribute('aria-label', 'Chọn lại phân loại cho ' + line.name);
            const placeholder = new Option('Chọn lại phân loại', '', true, true);
            placeholder.disabled = true;
            const options = product.variants.map(variant => {
                const option = new Option(variant.name + ' · ' + formatPrice(variant.price), variant.id);
                option.disabled = variant.stock === 0 || variant.id === line.variantId;
                return option;
            });
            replacement.replaceChildren(placeholder, ...options);
            replacement.addEventListener('change', () => {
                const variant = product.variants.find(option => option.id === Number(replacement.value));
                if (variant) {
                    return changeItem(key, saved => cartLineForVariant(saved, product, variant), replacement, '[data-remove]');
                }
            });
        }

        for (const button of row.querySelectorAll('[data-quantity]')) {
            const amount = Number(button.dataset.quantity);
            button.disabled = amount > 0 && (line.quantity >= Number.MAX_SAFE_INTEGER || (stock !== undefined && line.quantity >= stock));
            button.addEventListener('click', () => changeItem(key, saved => {
                const quantity = saved.quantity + amount;
                return quantity > 0 ? { ...saved, quantity } : null;
            }, button, `[data-quantity="${amount}"]`));
        }
        const remove = row.querySelector('[data-remove]');
        remove.setAttribute('aria-label', `Xóa ${line.name}${line.variant ? `, ${line.variant}` : ''}`);
        remove.addEventListener('click', () => changeItem(key, () => null, remove, '[data-remove]'));
        return row;
    });

    items.replaceChildren(...rows);
    voucherPicker?.update({ items: quote.items, subtotal: pricedSubtotal, shippingFee: null });
}

watchCart(renderCart);

if (catalogUrl) {
    refreshCatalog();
    window.addEventListener('pageshow', event => {
        if (event.persisted) {
            refreshCatalog();
        }
    });
}

async function refreshCatalog() {
    try {
        catalog = await loadJson(catalogUrl);
        promotionPrices.reset();
        catalogMessage = '';
        const resolved = await updateCart(current => resolveCart(current, catalog).cart);
        renderCart(resolved);
        refreshSuggestions?.(resolved, catalog);
    } catch {
        catalogMessage = 'Chưa cập nhật được giá và tồn kho. Vui lòng tải lại trang.';
        renderCart(readCart());
    }
}
