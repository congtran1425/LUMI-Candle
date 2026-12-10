const storageKey = 'lumi-customer-v1';
const legacyCartKey = 'candle_cart';
const imageDirectory = new URL('../../images/lumi/', import.meta.url);
const skuPattern = /^CANDLE-[A-Z]+-\d{3}$/;
const priceFormat = new Intl.NumberFormat('vi-VN');

function readJson(key) {
    const value = localStorage.getItem(key);
    try {
        return JSON.parse(value);
    } catch {
        return null;
    }
}

function normalizeCart(cart) {
    if (!Array.isArray(cart)) {
        return [];
    }

    return cart.flatMap(line => {
        if (typeof line?.name !== 'string' || !line.name.trim()) {
            return [];
        }

        const price = Number(line.price);
        const quantity = Number(line.quantity);
        if (!Number.isSafeInteger(price) || price < 0 || !Number.isSafeInteger(quantity) || quantity < 1) {
            return [];
        }

        const id = Number(line.id);
        const variantId = Number(line.variantId);
        const sku = typeof line.sku === 'string' ? line.sku : '';
        const imageSku = skuPattern.test(sku) ? sku : String(line.image ?? '')
            .match(/(?:^|\/)(CANDLE-[A-Z]+-\d{3})\.png(?:[?#].*)?$/)?.[1];

        return [{
            id: Number.isSafeInteger(id) && id > 0 ? id : null,
            variantId: Number.isSafeInteger(variantId) && variantId > 0 ? variantId : null,
            sku,
            name: line.name,
            variant: typeof line.variant === 'string' ? line.variant : '',
            price,
            quantity,
            image: imageSku ? new URL(`${imageSku}.png`, imageDirectory).href : ''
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
        checkoutRequestId: typeof stored?.checkoutRequestId === 'string' ? stored.checkoutRequestId : null
    };
}

function withCartLock(change) {
    return navigator.locks ? navigator.locks.request(storageKey, change) : Promise.resolve().then(change);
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
        const cart = change(state.cart);
        localStorage.setItem(storageKey, JSON.stringify({ ...state, cart, checkoutRequestId: null }));
        return cart;
    });
}

export function getCheckoutRequestId() {
    return withCartLock(() => {
        const state = readState();
        if (state.checkoutRequestId) {
            return state.checkoutRequestId;
        }

        const requestId = crypto.randomUUID();
        localStorage.setItem(storageKey, JSON.stringify({ ...state, checkoutRequestId: requestId }));
        return requestId;
    });
}

export function clearCartAfterSuccessfulCheckout() {
    return withCartLock(() => {
        const state = readState();
        localStorage.setItem(storageKey, JSON.stringify({ ...state, cart: [], checkoutRequestId: null }));
    });
}

export function saveOrder(details) {
    return withCartLock(() => {
        const { cart, orders } = readState();
        if (cart.length === 0) {
            return null;
        }

        const order = {
            id: Date.now(),
            ...details,
            payment: 'COD',
            products: cart,
            total: cartTotals(cart).subtotal,
            status: 'Chờ xác nhận'
        };
        localStorage.setItem(storageKey, JSON.stringify({ cart: [], orders: [...orders, order], checkoutRequestId: null }));
        return order;
    });
}

export function watchCart(render) {
    render(readCart());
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
    return JSON.stringify([line.id ?? (line.sku || line.name), line.variant]);
}

export function cartTotals(cart) {
    return cart.reduce((totals, line) => {
        totals.quantity += line.quantity;
        totals.subtotal += line.quantity * line.price;
        return totals;
    }, { quantity: 0, subtotal: 0 });
}

export function formatPrice(price) {
    return `${priceFormat.format(price)}đ`;
}
