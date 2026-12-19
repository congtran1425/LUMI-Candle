import { createPromotionQuote, displayPromotionLine, promotionLineTotal } from './promotion-quote.js';
import { loadJson, sendJson } from '../store-api.js';
import { resolveCart, showLineStatus } from './cart-catalog.js';
import { createVoucherPicker, renderVoucherTotals } from './voucher-picker.js';
import { createAddressCombobox } from './checkout-address.js';
import { canRetryCheckout, cartTotals, checkoutVoucherRetry, formatPrice, isLegacyCheckoutAttempt, lineTotal, placeCartOrder, readCart, saveOrder, updateCart, watchCart } from './storage.js';

const byId = id => document.getElementById(id);
const checkout = byId('checkout');
const form = byId('checkout-form');
const legacyForm = byId('checkout-legacy');
const contactFields = byId('checkout-contact-fields');
const deliveryFields = byId('checkout-delivery-fields');
const wardPicker = createAddressCombobox(byId('checkout-ward-picker'));
const provincePicker = createAddressCombobox(byId('checkout-province-picker'), province => {
    wardPicker.setOptions(province?.wards ?? [],
        province ? 'Gõ để tìm xã hoặc phường' : 'Chọn tỉnh hoặc thành phố trước');
});
const notice = byId('checkout-notice');
const items = byId('checkout-items');
const template = byId('checkout-item-template').content.firstElementChild;
const checkoutOnline = checkout.dataset.databaseCheckout === 'true';

let addressesLoaded = false;
let catalog;
let catalogMessage = checkoutOnline ? 'Đang kiểm tra giá và tồn kho.' : '';
let addressMessage = '';
let address;
let verifiedAddress;
let step = 'contact';
let busy = false;
const promotionPrices = createPromotionQuote(checkout.dataset.promotionUrl, form, () => render(readCart()));
let visiblePromotion;
let quotePhone = '';

const voucherPicker = createVoucherPicker(document.querySelector('[data-voucher-picker]'), values => {
    const total = renderVoucherTotals(values, byId('checkout-subtotal'), byId('checkout-total'), true);
    if (values.shippingFee != null) {
        const label = chosenPayment() === 'ZALOPAY' ? 'Tiếp tục với ZaloPay' : 'Đặt hàng';
        byId('checkout-submit').textContent = label + ' · ' + formatPrice(total);
    }
});

function showNotice(message, error = false) {
    notice.textContent = message;
    notice.dataset.error = String(error);
}

function chosenShipping() {
    const option = form.querySelector('input[name="shipping"]:checked');
    return { code: option.value, fee: Number(option.dataset.fee) };
}

function chosenPayment() {
    return form.querySelector('input[name="payment"]:checked').value;
}

function render(cart) {
    const quote = resolveCart(cart, catalog);
    const promoItems = quote.rows.some(row => row.promotion) ? quote.items : null;
    visiblePromotion = promotionPrices.quote(promoItems, step === 'delivery' ? verifiedAddress?.phone : quotePhone);
    items.replaceChildren(...quote.rows.map(entry => {
        const { line } = entry;
        const row = template.cloneNode(true);
        const image = row.querySelector('img');
        if (line.image) {
            image.src = line.image;
        } else {
            image.hidden = true;
        }
        row.querySelector('[data-line-name]').textContent = line.name;
        row.querySelector('[data-line-details]').textContent = [line.variant, '× ' + line.quantity].filter(Boolean).join(' · ');
        const pricedLines = visiblePromotion?.byVariant?.get(line.variantId);
        const linePromo = row.querySelector('[data-line-promotion]');
        linePromo.hidden = !pricedLines?.some(item => item.promotionId);
        if (!linePromo.hidden) displayPromotionLine(linePromo, pricedLines, line.price);
        row.querySelector('[data-line-total]').textContent = formatPrice(promotionLineTotal(pricedLines) ?? lineTotal(line));
        showLineStatus(row.querySelector('[data-line-status]'), entry);
        return row;
    }));

    const subtotal = visiblePromotion?.subtotal ?? cartTotals(quote.cart).subtotal;
    const saving = byId('checkout-promotion-saving');
    saving.hidden = !(visiblePromotion?.savings > 0n);
    if (!saving.hidden) saving.querySelector('dd').textContent = formatPrice(visiblePromotion.savings);
    const hasDelivery = step === 'delivery';
    const shippingFee = hasDelivery ? BigInt(chosenShipping().fee) : 0n;
    byId('checkout-subtotal').textContent = formatPrice(subtotal);
    byId('checkout-shipping-fee').textContent = hasDelivery ? formatPrice(shippingFee) : 'Chọn ở bước 2';
    byId('checkout-total').textContent = hasDelivery ? formatPrice(subtotal + shippingFee) : '—';
    byId('checkout-empty').hidden = cart.length !== 0;

    const retry = checkoutOnline && canRetryCheckout(cart);
    const recovering = checkoutOnline && isLegacyCheckoutAttempt(cart) && step !== 'receipt';
    const unavailable = checkoutOnline && !quote.items && !retry;
    const disabled = busy || !cart.length || unavailable;
    byId('checkout-contact-step').hidden = step !== 'contact' || recovering;
    byId('checkout-delivery-step').hidden = !hasDelivery || recovering;
    byId('checkout-receipt').hidden = step !== 'receipt';
    byId('checkout-summary').hidden = step === 'receipt';
    byId('checkout-progress').hidden = recovering || step === 'receipt';
    legacyForm.hidden = !recovering;

    contactFields.disabled = disabled || step !== 'contact' || recovering;
    deliveryFields.disabled = disabled || !hasDelivery || recovering || Boolean(!retry && (visiblePromotion?.loading || visiblePromotion?.error));
    byId('checkout-legacy-fields').disabled = disabled || !recovering;
    byId('checkout-continue').disabled = !addressesLoaded || disabled;
    byId('checkout-review-cart').hidden = !unavailable || !cart.length;
    byId('checkout-availability').textContent = !cart.length ? '' : catalogMessage || addressMessage || visiblePromotion?.error?.message ||
        (unavailable ? 'Có sản phẩm cần điều chỉnh trước khi đặt hàng.' : '');
    if (hasDelivery) {
        const next = chosenPayment() === 'ZALOPAY' ? 'Tiếp tục với ZaloPay' : 'Đặt hàng';
        byId('checkout-submit').textContent = next + ' · ' + formatPrice(subtotal + shippingFee);
    }

    voucherPicker?.update({
        items: quote.items, subtotal, shippingFee: hasDelivery ? shippingFee : null,
        shippingMethodCode: hasDelivery ? chosenShipping().code : null,
        paymentMethod: hasDelivery ? chosenPayment() : null,
        phone: hasDelivery ? verifiedAddress?.phone : quotePhone
    });

    for (const element of byId('checkout-progress').querySelectorAll('li')) {
        if (element.dataset.checkoutStep === (hasDelivery ? '2' : '1')) {
            element.setAttribute('aria-current', 'step');
        } else {
            element.removeAttribute('aria-current');
        }
    }
}

function goTo(next) {
    step = next;
    render(readCart());
    const heading = byId('checkout-' + next + '-title');
    heading?.focus();
}

async function refreshCatalog() {
    try {
        catalog = await loadJson(checkout.dataset.catalogUrl);
        promotionPrices.reset();
        catalogMessage = '';
        render(await updateCart(current => resolveCart(current, catalog).cart));
    } catch {
        catalogMessage = 'Chưa cập nhật được giá và tồn kho. Vui lòng tải lại trang.';
        render(readCart());
    }
}

async function loadAddresses() {
    try {
        const data = await loadJson(checkout.dataset.addressesUrl);
        provincePicker.setOptions(data.provinces, 'Gõ để tìm tỉnh hoặc thành phố');
        addressesLoaded = data.provinces.length > 0;
    } catch {
        addressMessage = 'Không tải được danh mục địa chỉ. Vui lòng tải lại trang.';
    }
    render(readCart());
}


async function verifyAddress(input) {
    const result = await sendJson(checkout.dataset.validateUrl, form, input);
    address = input;
    verifiedAddress = result;
    byId('checkout-recipient').textContent = result.recipientName;
    byId('checkout-recipient-phone').textContent = result.phone;
    byId('checkout-recipient-address').textContent = result.shippingAddress;
    goTo('delivery');
}

function displayReceipt(receipt, cartUpdated) {
    const nextUrl = receipt.paymentUrl ?? receipt.successUrl;
    if (nextUrl) {
        window.location.assign(nextUrl);
        return;
    }

    byId('checkout-receipt-code').textContent = receipt.orderCode ?? receipt.id;
    const amount = receipt.totalAmountText ?? receipt.totalAmount ?? receipt.total;
    byId('checkout-receipt-total').textContent = amount != null ? formatPrice(amount) : 'Chờ xác nhận phí giao';
    byId('checkout-receipt-message').textContent = cartUpdated
        ? 'LUMI sẽ liên hệ qua số điện thoại bạn đã cung cấp.'
        : 'Đơn đã được tạo. Giỏ hàng trên thiết bị này chưa cập nhật.';
    goTo('receipt');
}

async function sendOrder(target, details) {
    const cart = await updateCart(current => resolveCart(current, catalog).cart);
    const quote = resolveCart(cart, catalog);
    const pending = checkoutVoucherRetry(cart);
    const promo = visiblePromotion;
    if (pending === null && (promo?.loading || promo?.error)) {
        throw new Error('Vui lòng đợi cập nhật giá sản phẩm trước khi đặt hàng.');
    }
    const pricedItems = quote.items?.map(item => {
        const allocation = promo?.byVariant?.get(item.variantId);
        return allocation?.length ? { ...item, expectedUnitPrice: allocation[0].unitPrice } : item;
    });
    const voucherFields = pending ?? (target === form && voucherPicker ? await voucherPicker.checkoutFields() : {});
    const checkoutDetails = { ...details, ...voucherFields };
    if (promo?.subtotal != null) checkoutDetails.expectedMerchandiseSubtotal = String(promo.subtotal);
    const { receipt, cartUpdated } = await placeCartOrder(cart, checkoutDetails, pricedItems,
        payload => sendJson(target.action, target, payload));
    if (cartUpdated && receipt.voucherCode) voucherPicker?.clear();
    displayReceipt(receipt, cartUpdated);
}

async function placeOrder() {
    const { code, fee } = chosenShipping();
    const shipping = { shippingMethodCode: code, expectedShippingFee: fee, paymentMethod: chosenPayment() };
    if (checkoutOnline) {
        const { recipientName, phone, shippingAddress } = verifiedAddress;
        await sendOrder(form, { recipientName, phone, shippingAddress, delivery: address, ...shipping });
        return;
    }
    const receipt = await saveOrder({ ...verifiedAddress, shippingMethodCode: code }, fee);
    if (receipt) {
        displayReceipt(receipt, true);
    }
}

async function run(operation) {
    busy = true;
    showNotice('');
    render(readCart());
    try {
        await operation();
    } catch (error) {
        showNotice(error.message, true);
        if (error.code?.startsWith('voucher_')) voucherPicker?.reject(error);
        if (checkoutOnline && error.status === 409) {
            await refreshCatalog();
        }
    } finally {
        busy = false;
        render(readCart());
    }
}

form.addEventListener('submit', event => {
    event.preventDefault();
    if (busy) {
        return;
    }

    if (step === 'contact') {
        const input = Object.fromEntries(new FormData(form));
        delete input.__RequestVerificationToken;
        void run(() => verifyAddress(input));
    } else if (step === 'delivery') {
        void run(placeOrder);
    }
});

legacyForm.addEventListener('submit', event => {
    event.preventDefault();
    if (!busy) {
        const { recipientName, phone, shippingAddress } = Object.fromEntries(new FormData(legacyForm));
        const details = { recipientName: recipientName.trim(), phone: phone.trim(), shippingAddress: shippingAddress.trim() };
        void run(() => sendOrder(legacyForm, details));
    }
});

form.addEventListener('input', () => showNotice(''));
form.addEventListener('change', () => render(readCart()));
byId('checkout-edit').addEventListener('click', () => {
    if (!busy) {
        showNotice('');
        verifiedAddress = undefined;
        goTo('contact');
    }
});

byId('checkout-phone').addEventListener('blur', event => {
    const value = event.target.value.trim();
    if (value === quotePhone) return;
    quotePhone = value;
    render(readCart());
});

watchCart(render);
void loadAddresses();
if (checkoutOnline) {
    void refreshCatalog();
}
