export { formatPrice } from '../store-api.js';

const storageKey = 'lumi-customer-v1';
const legacyCartKey = 'candle_cart';
const appPath = new URL('../../', import.meta.url).pathname;
const productImage = /^(?:media\/products\/[a-f0-9]{32}\.webp|images\/products\/defaults\/(?:[A-Za-z0-9._~-]|%(?!2[Ff]|5[Cc])[a-fA-F0-9]{2})+\.(?:png|jpe?g|webp)|images\/lumi\/logo\.jpg)$/i;
const skuPattern = /^CANDLE-[A-Z]+-\d{3}$/;
const cartChanged = 'lumi-cart-changed';
let cartChanges = Promise.resolve();

function readJson(key) {
    const value = localStorage.getItem(key);
    try {
        return JSON.parse(value);
    } catch {
        return null;
    }
}

function normalizePrice(value) {
    const whole = String(value ?? '').match(/^(\d+)(?:\.0+)?$/)?.[1];
    return whole && whole.length <= 18 ? String(BigInt(whole)) : null;
}

function normalizeCart(cart) {
    if (!Array.isArray(cart)) {
        return [];
    }

    return cart.flatMap(line => {
        if (typeof line?.name !== 'string' || !line.name.trim()) {
            return [];
        }

        const price = normalizePrice(line.price);
        const quantity = Number(line.quantity);
        if (price === null || !Number.isSafeInteger(quantity) || quantity < 1) {
            return [];
        }

        const id = Number(line.id);
        const variantId = Number(line.variantId);
        const sku = typeof line.sku === 'string' ? line.sku.trim() : '';
        const imageSku = skuPattern.test(sku) ? sku : String(line.image ?? '')
            .match(/(?:^|\/)(CANDLE-[A-Z]+-\d{3})\.png(?:[?#].*)?$/)?.[1];

        const image = typeof line.image === 'string' && line.image.startsWith(appPath)
            && productImage.test(line.image.slice(appPath.length))
            ? line.image
            : imageSku ? appPath + 'images/products/defaults/' + imageSku + '.png' : '';
        return [{
            id: Number.isSafeInteger(id) && id > 0 ? id : null,
            variantId: Number.isSafeInteger(variantId) && variantId > 0 ? variantId : null,
            sku: sku || imageSku || '',
            name: line.name,
            variant: typeof line.variant === 'string' ? line.variant : '',
            price,
            previousPrice: normalizePrice(line.previousPrice),
            quantity,
            image
        }];
    });
}

function readState() {
    const stored = readJson(storageKey);
    const cart = stored?.cart ?? readJson(legacyCartKey);
    const orders = stored?.orders ?? readJson('orders');
    return {
        cart: normalizeCart(cart),
        orders: Array.isArray(orders) ? orders : [],
        checkoutRequestId: typeof stored?.checkoutRequestId === 'string' ? stored.checkoutRequestId : null,
        checkoutAttempt: stored?.checkoutAttempt ?? null
    };
}

function withCartLock(change) {
    if (navigator.locks) {
        return navigator.locks.request(storageKey, change);
    }
    const next = cartChanges.then(change);
    cartChanges = next.catch(() => {});
    return next;
}

export function readCart() {
    try {
        return readState().cart;
    } catch {
        return [];
    }
}

export function updateCart(change) {
    return withCartLock(() => {
        const state = readState();
        const original = JSON.stringify(state.cart);
        const signature = cartSignature(state.cart);
        const cart = change(state.cart);
        if (JSON.stringify(cart) !== original) {
            const next = { ...state, cart };
            if (cartSignature(cart) !== signature) {
                next.checkoutRequestId = null;
                next.checkoutAttempt = null;
            }
            writeCart(next);
        }
        return cart;
    });
}

function writeCart(state) {
    localStorage.setItem(storageKey, JSON.stringify(state));
    window.dispatchEvent(new Event(cartChanged));
}

function cartSignature(cart) {
    return JSON.stringify(cart.map(line => [cartItemKey(line), line.quantity]).sort());
}

export function canRetryCheckout(cart) {
    try {
        const state = readState();
        const signature = cartSignature(cart);
        return cart.length > 0 && (state.checkoutAttempt?.signature === signature ||
            Boolean(state.checkoutRequestId && cart.every(line => line.variantId) && signature === cartSignature(state.cart)));
    } catch {
        return false;
    }
}

export function checkoutVoucherRetry(cart) {
    const state = readState();
    if (cart.length && state.checkoutAttempt?.signature === cartSignature(cart)) {
        return state.checkoutAttempt.voucher ?? {};
    }
    return state.checkoutRequestId ? {} : null;
}

export function isLegacyCheckoutAttempt(cart) {
    const state = readState();
    if (!cart.length) {
        return false;
    }

    return state.checkoutAttempt?.signature === cartSignature(cart)
        ? state.checkoutAttempt.version !== 2
        : Boolean(state.checkoutRequestId && cart.every(line => line.variantId));
}

export function placeCartOrder(cart, contact, items, submit) {
    return withCartLock(async () => {
        const state = readState();
        const signature = cartSignature(cart);
        if (!cart.length || signature !== cartSignature(state.cart)) {
            throw new Error('Giỏ hàng vừa thay đổi. Vui lòng kiểm tra lại trước khi đặt.');
        }

        const { expectedMerchandiseSubtotal, ...requestContact } = contact;
        const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(JSON.stringify([signature, requestContact])));
        const fingerprint = Array.from(new Uint8Array(digest)).join(',');
        const pending = state.checkoutAttempt?.signature === signature ? state.checkoutAttempt : null;
        const differentContact = pending && pending.fingerprint !== fingerprint;
        if (differentContact && (pending.version !== 2 || !contact.delivery)) {
            throw new Error('Dùng lại cùng thông tin nhận hàng, giao hàng và thanh toán để kiểm tra lượt đặt trước.');
        }

        // PR #6 previously stored the ID alone and sent only variant IDs and quantities.
        const priorId = state.checkoutRequestId && cart.every(line => line.variantId) ? state.checkoutRequestId : null;
        const attempt = pending ?? {
            id: priorId ?? crypto.randomUUID(),
            signature,
            fingerprint,
            items: priorId ? cart.map(line => ({ variantId: line.variantId, quantity: line.quantity })) : items,
            replayOnly: Boolean(priorId),
            expectedMerchandiseSubtotal: priorId ? undefined : expectedMerchandiseSubtotal,
            version: contact.delivery ? 2 : undefined,
            voucher: contact.voucherCode ? { voucherCode: contact.voucherCode, expectedVoucherDiscount: contact.expectedVoucherDiscount } : undefined
        };
        if (!attempt.items?.length) {
            throw new Error('Vui lòng kiểm tra các dòng đang cần điều chỉnh trong giỏ hàng.');
        }
        localStorage.setItem(storageKey, JSON.stringify({ ...state, checkoutRequestId: null, checkoutAttempt: attempt }));

        let receipt;
        try {
            // The single address field can reproduce the same address with a different JSON shape.
            // On a mismatch, the server may recover the existing order but must not create one.
            receipt = await submit({ ...requestContact, checkoutRequestId: attempt.id, items: attempt.items,
                voucherCode: attempt.voucher?.voucherCode, expectedVoucherDiscount: attempt.voucher?.expectedVoucherDiscount,
                expectedMerchandiseSubtotal: attempt.expectedMerchandiseSubtotal,
                replayOnly: Boolean(differentContact || attempt.replayOnly) });
        } catch (error) {
            const latest = readState();
            const rejected = error.status === 400 || (error.status === 409 && error.code !== 'checkout_request_conflict') ||
                (error.status === 403 && error.code === 'customer_locked');
            if (rejected && latest.checkoutAttempt?.id === attempt.id) {
                localStorage.setItem(storageKey, JSON.stringify({ ...latest, checkoutAttempt: null }));
            }
            throw error;
        }

        try {
            const latest = readState();
            const purchased = new Map(cart.map(line => [cartItemKey(line), line.quantity]));
            latest.cart = latest.cart.flatMap(line => {
                const key = cartItemKey(line);
                const removed = Math.min(line.quantity, purchased.get(key) ?? 0);
                purchased.set(key, (purchased.get(key) ?? 0) - removed);
                const quantity = line.quantity - removed;
                return quantity > 0 ? [{ ...line, quantity }] : [];
            });
            if (latest.checkoutAttempt?.id === attempt.id) {
                latest.checkoutAttempt = null;
            }
            writeCart(latest);
            return { receipt, cartUpdated: true };
        } catch {
            return { receipt, cartUpdated: false };
        }
    });
}

export function saveOrder(details, shippingFee = 0) {
    return withCartLock(() => {
        const { cart, orders } = readState();
        if (cart.length === 0) {
            return null;
        }

        const total = cartTotals(cart).subtotal + BigInt(shippingFee);
        const order = {
            id: Date.now(),
            ...details,
            payment: 'COD',
            products: cart,
            shippingFee,
            total: total <= Number.MAX_SAFE_INTEGER ? Number(total) : total.toString(),
            status: 'Chờ xác nhận'
        };
        writeCart({ cart: [], orders: [...orders, order] });
        return order;
    });
}

export function watchCart(render) {
    render(readCart());
    window.addEventListener(cartChanged, () => render(readCart()));
    window.addEventListener('storage', event => {
        if (event.key === null || event.key === storageKey || event.key === legacyCartKey) {
            render(readCart());
        }
    });
    window.addEventListener('pageshow', event => {
        if (event.persisted) {
            render(readCart());
        }
    });
}

export function cartItemKey(line) {
    return line.variantId ? String(line.variantId) : JSON.stringify([line.sku || line.id || line.name, line.variant]);
}


// Reorder, recommendations and wishlists use the same locked cart update.
// Quantity is capped against stock including any legacy line already in the cart.
export async function addManyToCart(requests) {
    const added = [];
    const skipped = [];
    const cart = await updateCart(current => {
        for (const request of requests) {
            const stock = Number(request.stock);
            const quantity = Number(request.quantity ?? 1);
            const [line] = normalizeCart([{ ...request, quantity }]);
            if (!line || !Number.isSafeInteger(stock) || stock < 0) {
                skipped.push({ line: request, quantity, reason: 'Thông tin sản phẩm không hợp lệ.' });
                continue;
            }
            const matches = current.filter(item => cartItemKey(item) === cartItemKey(line) ||
                (line.variantId && !item.variantId && item.sku && item.sku.toLowerCase() === line.sku.toLowerCase() &&
                    item.variant.trim().normalize('NFC').toLocaleLowerCase('vi-VN') ===
                        line.variant.trim().normalize('NFC').toLocaleLowerCase('vi-VN')));
            const existingQuantity = matches.reduce((total, item) => total + item.quantity, 0);
            const increment = Math.min(quantity, Math.max(0, stock - existingQuantity));
            if (increment > 0) {
                const index = matches.length ? current.indexOf(matches[0]) : current.length;
                const existingPrice = matches[0]?.previousPrice ?? matches[0]?.price;
                const next = { ...line, quantity: existingQuantity + increment,
                    previousPrice: existingPrice && existingPrice !== line.price ? existingPrice : null };
                for (const match of matches) current.splice(current.indexOf(match), 1);
                current.splice(index, 0, next);
                added.push({ ...line, quantity: increment });
            }
            if (increment < quantity) {
                skipped.push({ line, quantity: quantity - increment, reason: stock === 0
                    ? 'Sản phẩm đã hết hàng.' : 'Số lượng trong giỏ đã đạt tồn kho hiện tại.' });
            }
        }
        return current;
    });
    return { cart, added, skipped };
}

export function undoCartAddition(added) {
    return updateCart(current => {
        for (const line of added) {
            const index = current.findIndex(item => cartItemKey(item) === cartItemKey(line));
            if (index < 0) continue;
            const remaining = current[index].quantity - line.quantity;
            if (remaining > 0) current[index] = { ...current[index], quantity: remaining };
            else current.splice(index, 1);
        }
        return current;
    });
}

export function cartTotals(cart) {
    return cart.reduce((totals, line) => {
        totals.quantity += line.quantity;
        totals.subtotal += lineTotal(line);
        return totals;
    }, { quantity: 0, subtotal: 0n });
}

export function lineTotal(line) {
    return BigInt(line.price) * BigInt(line.quantity);
}
