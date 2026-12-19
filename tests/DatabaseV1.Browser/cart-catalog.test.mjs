import assert from 'node:assert/strict';
import test from 'node:test';
import { resolveCart } from '../../wwwroot/js/customer/cart-catalog.js';
import { canRetryCheckout, placeCartOrder, readCart } from '../../wwwroot/js/customer/storage.js';

const lavender = {
    id: 1, sku: 'CANDLE-LAV-001', name: 'Midnight Lavender',
    variants: [
        { id: 1, name: '150g - Bấc cotton', price: '189000', stock: 4 },
        { id: 2, name: '150g - Bấc gỗ', price: '209000', stock: 3 }
    ]
};
const legacy = {
    id: 1, sku: 'CANDLE-LAV-001', name: 'Nến Thơm Midnight Lavender',
    variant: '150g - Bấc cotton', price: '178000', quantity: 2
};

test('transfers the exact legacy variant and merges it with the same SQL variant once', () => {
    const quote = resolveCart([legacy, { ...legacy, variantId: 1, price: '189000', quantity: 1 }], [lavender]);
    assert.equal(quote.cart.length, 1);
    assert.equal(quote.cart[0].previousPrice, '178000');
    assert.deepEqual(quote.items, [{ variantId: 1, quantity: 3, expectedUnitPrice: '189000' }]);
    assert.deepEqual(resolveCart(quote.cart, [lavender]), quote);
});

test('refreshes an old cart image on replacement and removal without changing checkout items', () => {
    const cart = [{ ...legacy, image: '/images/lumi/CANDLE-LAV-001.png' }];
    const uploaded = '/media/products/' + 'a'.repeat(32) + '.webp';
    const updated = resolveCart(cart, [{ ...lavender, image: uploaded }]);
    assert.equal(updated.cart[0].image, uploaded);
    const removed = resolveCart(updated.cart, [{ ...lavender, image: '/images/lumi/logo.jpg' }]);
    assert.equal(removed.cart[0].image, '/images/lumi/logo.jpg');
    assert.deepEqual(removed.items, updated.items);
});

test('cart keeps the selected variant photo when the product cover differs', () => {
    const image = '/media/products/' + 'a'.repeat(32) + '.webp';
    const cover = '/images/products/defaults/CANDLE-LAV-001.png';
    const catalog = [{ ...lavender, image: cover,
        variants: [{ ...lavender.variants[0], image }, lavender.variants[1]] }];
    const quote = resolveCart([{ ...legacy, image: cover }, { ...legacy, variantId: 2 }], catalog);
    assert.equal(quote.cart[0].image, image);
    assert.equal(quote.cart[1].image, cover);
    assert.deepEqual(quote.items.map(item => item.variantId), [1, 2]);
});

test('preserves an unavailable legacy variant for explicit selection', () => {
    const wood250g = { ...legacy, variant: '250g - Bấc gỗ' };
    const quote = resolveCart([legacy, wood250g], [lavender]);
    assert.equal(quote.cart[0].variantId, 1);
    assert.deepEqual(quote.cart[1], wood250g);
    assert.equal(quote.rows[1].product, lavender);
    assert.match(quote.rows[1].issue, /chọn lại/u);
    assert.equal(quote.items, null);
});

test('retains the requested quantity and offers an alternative when stock is insufficient', () => {
    const quote = resolveCart([{ ...legacy, variantId: 1, quantity: 6 }], [lavender]);
    assert.equal(quote.cart[0].quantity, 6);
    assert.equal(quote.rows[0].product, lavender);
    assert.match(quote.rows[0].issue, /Chỉ còn 4/u);
    assert.equal(quote.items, null);
});

test('reuses the original request and price after an uncertain checkout response', async () => {
    const storage = new Map();
    Object.defineProperty(globalThis, 'localStorage', { value: {
        getItem: key => storage.get(key) ?? null,
        setItem: (key, value) => storage.set(key, value)
    } });
    Object.defineProperty(globalThis, 'window', { value: new EventTarget() });
    const quote = resolveCart([legacy], [lavender]);
    storage.set('lumi-customer-v1', JSON.stringify({ cart: quote.cart }));
    const contact = { recipientName: 'Test Buyer', phone: '0900000000', shippingAddress: 'Test order shipping address' };
    let first;
    await assert.rejects(placeCartOrder(readCart(), contact, quote.items, request => {
        first = request;
        throw new TypeError('Response lost');
    }), /Response lost/u);
    assert.equal(canRetryCheckout(readCart()), true);
    const result = await placeCartOrder(readCart(), contact, null, request => {
        assert.deepEqual(request, first);
        return { orderCode: 'LUMI-TEST' };
    });
    assert.equal(result.receipt.orderCode, 'LUMI-TEST');
    assert.equal(result.cartUpdated, true);
    assert.deepEqual(readCart(), []);

    storage.set('lumi-customer-v1', JSON.stringify({ cart: quote.cart }));
    const original = { ...contact, delivery: { addressLine: '12', street: 'Đội Cấn' } };
    const updated = { ...contact, delivery: { addressLine: '12, Đội Cấn' } };
    await assert.rejects(placeCartOrder(readCart(), original, quote.items, request => {
        first = request;
        throw new TypeError('Response lost');
    }), /Response lost/u);
    const recovered = await placeCartOrder(readCart(), updated, null, request => {
        assert.equal(request.checkoutRequestId, first.checkoutRequestId);
        assert.equal(request.replayOnly, true);
        assert.deepEqual(request.items, first.items);
        return { orderCode: 'LUMI-RECOVERED' };
    });
    assert.equal(recovered.receipt.orderCode, 'LUMI-RECOVERED');

    storage.set('lumi-customer-v1', JSON.stringify({ cart: quote.cart }));
    const viewedOffer = { ...original, expectedMerchandiseSubtotal: '130000' };
    const expiredOffer = { ...original, expectedMerchandiseSubtotal: '189000' };
    await assert.rejects(placeCartOrder(readCart(), viewedOffer, quote.items, request => {
        first = request;
        throw new TypeError('Response lost');
    }), /Response lost/u);
    await placeCartOrder(readCart(), expiredOffer, null, request => {
        assert.equal(request.expectedMerchandiseSubtotal, '130000');
        assert.deepEqual(request, first);
        return { orderCode: 'LUMI-PROMOTION' };
    });
});
