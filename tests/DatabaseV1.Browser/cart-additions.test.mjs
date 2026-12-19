import assert from 'node:assert/strict';
import test from 'node:test';
import { addManyToCart, readCart, undoCartAddition } from '../../wwwroot/js/customer/storage.js';

test('bulk additions count legacy stock, serialize concurrent changes, and undo only new units', async () => {
    const storage = new Map();
    Object.defineProperty(globalThis, 'localStorage', { value: {
        getItem: key => storage.get(key) ?? null,
        setItem: (key, value) => storage.set(key, value)
    } });
    Object.defineProperty(globalThis, 'window', { value: new EventTarget() });
    const base = {
        id: 1, sku: 'CANDLE-LAV-001', name: 'Midnight Lavender',
        variant: '150g - Bấc cotton', price: '189000', quantity: 2
    };
    storage.set('lumi-customer-v1', JSON.stringify({ cart: [base] }));
    const requested = { ...base, variantId: 1, quantity: 3, stock: 4, price: '169000' };
    const [first, second] = await Promise.all([addManyToCart([requested]), addManyToCart([requested])]);
    assert.deepEqual(first.added.map(line => line.quantity), [2]);
    assert.equal(first.skipped[0].quantity, 1);
    assert.equal(second.added.length, 0);
    assert.equal(second.skipped[0].quantity, 3);
    assert.equal(readCart().length, 1);
    assert.equal(readCart()[0].quantity, 4);
    assert.equal(readCart()[0].price, '169000');
    await undoCartAddition(first.added);
    assert.equal(readCart()[0].quantity, 2);
    const empty = await addManyToCart([{ ...requested, id: 2, variantId: 2, stock: 0 }]);
    assert.equal(empty.added.length, 0);
    assert.equal(readCart().length, 1);
});
