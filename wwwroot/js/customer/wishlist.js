import { loadJson, sendJson } from '../store-api.js';
import { addManyToCart } from './storage.js';

const settings = document.getElementById('lumi-wishlist-settings');
const toast = document.getElementById('lumi-favorite-toast');
const toastText = toast.querySelector('[data-favorite-toast-text]');
const toastLink = toast.querySelector('[data-favorite-toast-link]');
const undoButton = toast.querySelector('[data-favorite-toast-undo]');
const wishlistPage = document.querySelector('[data-wishlist-page]');
const signedIn = settings.dataset.signedIn === 'true';
const prefix = 'lumi-favorite-';
const favoriteSelector = '[data-favorite-product-id][data-favorite-sku]';
const pending = new Set();
let savedIds = new Set();
let ready = !signedIn;
let refreshPromise;
let refreshAfterMutation = false;
let toastTimer;
let undoAction;
let guestNoticeShown = false;

function showToast(message, { link, label, undo } = {}) {
    clearTimeout(toastTimer);
    toastText.textContent = message;
    toastLink.hidden = !link;
    if (link) {
        toastLink.href = link;
        toastLink.textContent = label;
    }
    undoAction = undo;
    undoButton.hidden = !undo;
    toast.hidden = false;
    toastTimer = setTimeout(() => {
        toast.hidden = true;
        undoAction = null;
    }, undo ? 5000 : 3000);
}

undoButton.addEventListener('click', () => {
    const undo = undoAction;
    undoAction = null;
    undoButton.hidden = true;
    if (undo) void undo();
});

function guestEntries() {
    const entries = [];
    try {
        for (let index = 0; index < localStorage.length; index++) {
            const key = localStorage.key(index);
            if (!key?.startsWith(prefix) || localStorage.getItem(key) !== '1') continue;
            const sku = key.slice(prefix.length).trim();
            if (sku && sku.length <= 50) entries.push({ key, sku });
        }
    } catch {
        // A browser that blocks storage still supports signed-in favorites.
    }
    return entries;
}

function guestSaved(sku) {
    try {
        return localStorage.getItem(prefix + sku) === '1';
    } catch {
        return false;
    }
}

function productName(button) {
    return button.dataset.favoriteName || button.closest('article')?.querySelector('h2, h3')?.textContent.trim()
        || button.dataset.favoriteSku;
}

function paint(button) {
    if (!ready) return;
    const id = Number(button.dataset.favoriteProductId);
    const active = signedIn ? savedIds.has(id) : guestSaved(button.dataset.favoriteSku);
    button.setAttribute('aria-pressed', String(active));
    button.setAttribute('aria-label', active
        ? 'Bỏ ' + productName(button) + ' khỏi Yêu thích'
        : 'Lưu ' + productName(button) + ' vào Yêu thích');
    const icon = button.querySelector('.fa-heart');
    icon?.classList.toggle('fa-solid', active);
    icon?.classList.toggle('fa-regular', !active);
    button.toggleAttribute('aria-busy', signedIn && pending.has(id));
}

function paintAll() {
    document.querySelectorAll(favoriteSelector).forEach(paint);
}

function paintTotals() {
    if (!signedIn || !ready) return;
    document.querySelectorAll('[data-wishlist-total]').forEach(element => {
        element.textContent = String(savedIds.size);
        if (element.hasAttribute('data-hide-zero')) element.hidden = savedIds.size === 0;
    });
}

function paintSaveCount(productId, count) {
    document.querySelectorAll('[data-favorite-save-count]').forEach(element => {
        if (Number(element.dataset.favoriteSaveCount) !== productId) return;
        element.querySelector('[data-favorite-saves-value]').textContent = String(count);
        element.hidden = count === 0;
    });
}

function updateEmpty() {
    if (!wishlistPage) return;
    const anyVisible = Boolean(wishlistPage.querySelector('[data-wishlist-item-id]:not([hidden])'));
    wishlistPage.querySelector('[data-wishlist-grid]').hidden = !anyVisible;
    wishlistPage.querySelector('[data-wishlist-empty]').hidden = anyVisible;
}

function findCard(productId) {
    return wishlistPage?.querySelector('[data-wishlist-item-id="' + productId + '"]');
}

function showCard(productId, active, animate = false) {
    const card = findCard(productId);
    if (!card) return;
    if (active) {
        card.hidden = false;
        card.classList.remove('is-removing');
        if (animate) card.parentElement.prepend(card);
    } else if (animate && !card.hidden) {
        card.classList.add('is-removing');
        setTimeout(() => {
            if (!savedIds.has(productId)) card.hidden = true;
            card.classList.remove('is-removing');
            updateEmpty();
        }, 180);
    } else {
        card.hidden = true;
        card.classList.remove('is-removing');
    }
    updateEmpty();
}

async function mergeGuestFavorites() {
    const entries = guestEntries().slice(0, 100);
    if (entries.length === 0) return;
    try {
        const merged = await sendJson(settings.dataset.mergeUrl, settings, { skus: entries.map(entry => entry.sku) });
        const reconciled = new Set([...(merged.savedSkus ?? []), ...(merged.ignoredSkus ?? [])]
            .map(sku => sku.toLocaleLowerCase('vi-VN')));
        for (const entry of entries) {
            // Only remove a key explicitly reconciled by the API. Valid
            // favorites deferred by the 100-item limit remain in the browser.
            if (reconciled.has(entry.sku.toLocaleLowerCase('vi-VN'))) localStorage.removeItem(entry.key);
        }
    } catch {
        // Keep browser favorites for the next signed-in page if synchronization fails.
    }
}

async function refreshServer(merge = false) {
    if (!signedIn) return;
    if (refreshPromise) return refreshPromise;
    if (pending.size > 0) {
        refreshAfterMutation = true;
        return;
    }

    refreshPromise = (async () => {
        try {
            if (merge) await mergeGuestFavorites();
            const values = await loadJson(settings.dataset.idsUrl);
            if (!Array.isArray(values)) throw new Error('Invalid wishlist response');
            // New actions wait for this request before changing optimistic state.
            savedIds = new Set(values);
            ready = true;
            paintAll();
            paintTotals();
            if (wishlistPage) {
                const displayed = new Set(Array.from(wishlistPage.querySelectorAll('[data-wishlist-item-id]'),
                    card => Number(card.dataset.wishlistItemId)));
                if (values.some(id => !displayed.has(id))) {
                    window.location.reload();
                    return;
                }
                displayed.forEach(id => showCard(id, savedIds.has(id)));
                updateEmpty();
            }
        } catch {
            // Do not overwrite last-known server state with localStorage or
            // an empty array when the request fails.
        }
    })().finally(() => { refreshPromise = null; });
    return refreshPromise;
}

const channel = signedIn && typeof BroadcastChannel === 'function' ? new BroadcastChannel('lumi-wishlist') : null;
if (channel) channel.onmessage = () => { void refreshServer(); };

async function setSaved(productId, desired) {
    if (pending.has(productId)) return;
    if (!ready || refreshPromise) await (refreshPromise ?? refreshServer());
    if (!ready) {
        showToast('Chưa xác nhận được danh sách yêu thích. Vui lòng thử lại.');
        return;
    }
    if (pending.has(productId)) return;

    const previous = savedIds.has(productId);
    pending.add(productId);
    if (desired) savedIds.add(productId);
    else savedIds.delete(productId);
    paintAll();
    paintTotals();

    try {
        const result = await sendJson(settings.dataset.toggleUrl + productId, settings, { saved: desired });
        if (result.saved) savedIds.add(productId);
        else savedIds.delete(productId);
        paintSaveCount(productId, result.count);
        showCard(productId, result.saved, true);
        if (result.saved) {
            showToast('Đã lưu vào Yêu thích', { link: settings.dataset.wishlistUrl, label: 'Xem danh sách' });
        } else {
            const card = findCard(productId);
            const canUndo = card && card.dataset.wishlistAvailable === 'true';
            showToast('Đã bỏ khỏi Yêu thích', canUndo
                ? { undo: () => setSaved(productId, true) } : {});
        }
        channel?.postMessage('changed');
    } catch (error) {
        if (previous) savedIds.add(productId);
        else savedIds.delete(productId);
        showCard(productId, previous);
        showToast(error.status === 429 ? 'Bạn thao tác hơi nhanh. Vui lòng thử lại sau ít phút.'
            : error.status ? error.message : 'Chưa lưu được, thử lại sau.');
    } finally {
        pending.delete(productId);
        paintAll();
        paintTotals();
        if (pending.size === 0 && refreshAfterMutation) {
            refreshAfterMutation = false;
            void refreshServer();
        }
    }
}

function toggleGuest(button) {
    const sku = button.dataset.favoriteSku;
    if (!sku || sku.length > 50) return;
    const key = prefix + sku;
    try {
        if (guestSaved(sku)) {
            localStorage.removeItem(key);
            showToast('Đã bỏ khỏi Yêu thích');
        } else {
            if (guestEntries().length >= 100) {
                showToast('Danh sách yêu thích đã đủ 100 sản phẩm.');
                return;
            }
            localStorage.setItem(key, '1');
            try {
                guestNoticeShown ||= sessionStorage.getItem('lumi-wishlist-guest-notified') === '1';
                sessionStorage.setItem('lumi-wishlist-guest-notified', '1');
            } catch {
                // The in-memory flag also works if sessionStorage is blocked.
            }
            showToast(guestNoticeShown ? 'Đã lưu vào Yêu thích trên trình duyệt này.' : 'Đã lưu trên trình duyệt này.', {
                link: settings.dataset.signinUrl,
                label: guestNoticeShown ? 'Đăng nhập' : 'Đăng nhập để xem lại trên mọi thiết bị.'
            });
            guestNoticeShown = true;
        }
        paintAll();
    } catch {
        showToast('Trình duyệt chưa lưu được mục yêu thích.');
    }
}

async function handleFavorite(button) {
    if (!signedIn) {
        toggleGuest(button);
        return;
    }
    const id = Number(button.dataset.favoriteProductId);
    if (!Number.isSafeInteger(id) || id <= 0) return;
    if (refreshPromise || !ready) await (refreshPromise ?? refreshServer());
    if (pending.has(id)) return;
    await setSaved(id, !savedIds.has(id));
}

async function quickAdd(button) {
    if (button.disabled) return;
    button.disabled = true;
    button.setAttribute('aria-busy', 'true');
    try {
        const line = await loadJson(button.dataset.wishlistCart);
        const result = await addManyToCart([line]);
        if (result.added.length > 0) {
            const added = result.added[0];
            showToast('Đã thêm ' + added.name + ' (' + added.variant + ') vào giỏ',
                { link: settings.dataset.cartUrl, label: 'Xem giỏ hàng' });
        } else {
            showToast(result.skipped[0]?.reason || 'Chưa thêm được sản phẩm vào giỏ.');
        }
    } catch (error) {
        showToast(error.status ? error.message : 'Chưa thêm được sản phẩm vào giỏ.');
    } finally {
        button.disabled = false;
        button.removeAttribute('aria-busy');
    }
}

document.addEventListener('click', event => {
    const button = event.target.closest(favoriteSelector);
    if (button) {
        event.preventDefault();
        void handleFavorite(button);
        return;
    }
    const add = event.target.closest('[data-wishlist-cart]');
    if (add) void quickAdd(add);
});

// Catalog filters, promotion refreshes and cart suggestions insert new cards
// asynchronously. Hydrate their buttons without binding new event handlers.
new MutationObserver(records => {
    for (const record of records) {
        for (const node of record.addedNodes) {
            if (!(node instanceof Element)) continue;
            if (node.matches(favoriteSelector)) paint(node);
            node.querySelectorAll(favoriteSelector).forEach(paint);
        }
    }
}).observe(document.body, { childList: true, subtree: true });

document.addEventListener('lumi:catalog-updated', paintAll);
window.addEventListener('storage', event => {
    if (!signedIn && (event.key === null || event.key.startsWith(prefix))) paintAll();
});
window.addEventListener('pageshow', event => {
    if (!event.persisted) return;
    if (signedIn) void refreshServer();
    else paintAll();
});

if (signedIn) void refreshServer(true);
else paintAll();
