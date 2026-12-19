import { sendJson } from '../store-api.js';
import { addManyToCart, undoCartAddition, formatPrice, watchCart } from './storage.js';

export function createCartSuggestions(root, tokenForm) {
    if (!root || !tokenForm) return null;

    const track = root.querySelector('[data-suggestion-track]');
    const template = root.querySelector('[data-suggestion-template]');
    const toast = root.querySelector('[data-suggestion-toast]');
    const message = root.querySelector('[data-suggestion-message]');
    const undo = root.querySelector('[data-suggestion-undo]');
    let generation = 0;
    let noticeTimer;
    let lastAddition;
    let cards = [];

    function closePickers(except) {
        for (const card of cards) {
            if (card === except) continue;
            card.picker.hidden = true;
            card.actions.hidden = false;
            card.addButton.setAttribute('aria-expanded', 'false');
        }
    }

    function hideToast() {
        toast.hidden = true;
        undo.hidden = true;
        lastAddition = null;
    }

    function showToast(text, addition) {
        clearTimeout(noticeTimer);
        message.textContent = text;
        toast.hidden = false;
        lastAddition = addition;
        undo.hidden = !addition;
        noticeTimer = setTimeout(hideToast, 5000);
    }

    undo.addEventListener('click', async () => {
        const addition = lastAddition;
        if (!addition) return;
        undo.disabled = true;
        addition.card.busy = true;
        try {
            await undoCartAddition(addition.lines);
            addition.card.addButton.disabled = false;
            addition.card.addButton.classList.remove('is-added');
            addition.card.addButton.textContent = '+ Thêm';
            addition.card.added = null;
            if (lastAddition === addition) showToast('Đã hoàn tác thêm sản phẩm.', null);
        } catch {
            if (lastAddition === addition) showToast('Chưa thể hoàn tác. Bạn có thể chỉnh số lượng trong giỏ hàng.', null);
        } finally {
            undo.disabled = false;
            addition.card.busy = false;
        }
    });

    document.addEventListener('click', event => {
        const open = cards.find(card => !card.picker.hidden);
        if (open && !open.node.contains(event.target)) closePickers();
    });
    document.addEventListener('keydown', event => {
        if (event.key === 'Escape') {
            const open = cards.find(card => !card.picker.hidden);
            if (open) {
                closePickers();
                open.addButton.focus();
            }
        }
    });
    watchCart(cart => {
        for (const card of cards) {
            if (!card.added || card.busy) continue;
            if (!cart.some(line => line.variantId === card.added.variantId)) {
                card.added = null;
                if (lastAddition?.card === card) hideToast();
                card.addButton.textContent = '+ Thêm';
                card.addButton.classList.remove('is-added');
                card.addButton.disabled = false;
            }
        }
    });

    function buildCard(item, product) {
        const allowed = new Set(item.variants.filter(variant => variant.inStock).map(variant => Number(variant.variantId)));
        const variants = product.variants.filter(variant => variant.stock > 0 && allowed.has(variant.id))
            .sort((a, b) => BigInt(a.price) < BigInt(b.price) ? -1 : BigInt(a.price) > BigInt(b.price) ? 1 : a.id - b.id);
        if (!variants.length) return null;

        const node = template.content.firstElementChild.cloneNode(true);
        const card = {
            node,
            picker: node.querySelector('[data-suggestion-picker]'),
            actions: node.querySelector('[data-suggestion-actions]'),
            addButton: node.querySelector('[data-suggestion-add]'),
            confirm: node.querySelector('[data-suggestion-confirm]'),
            selected: variants.find(variant => variant.id === item.preferredVariantId) ?? variants[0],
            busy: false,
            added: null
        };
        node.querySelector('[data-suggestion-link]').href = item.detailUrl;
        const image = node.querySelector('[data-suggestion-image]');
        image.src = product.image;
        image.alt = product.name;
        const name = node.querySelector('[data-suggestion-name]');
        name.textContent = product.name;
        name.href = item.detailUrl;
        node.querySelector('[data-suggestion-reason]').textContent = item.reasonText;
        const favorite = node.querySelector('[data-favorite-product-id]');
        favorite.dataset.favoriteProductId = String(product.id);
        favorite.dataset.favoriteSku = product.sku;
        favorite.dataset.favoriteName = product.name;
        favorite.setAttribute('aria-label', 'Lưu ' + product.name + ' vào Yêu thích');

        const starting = variants[0];
        node.querySelector('[data-suggestion-price]').textContent = formatPrice(starting.price);
        const original = node.querySelector('[data-suggestion-original]');
        original.textContent = formatPrice(starting.originalPrice ?? starting.price);
        original.hidden = BigInt(starting.originalPrice ?? starting.price) <= BigInt(starting.price);
        const discount = node.querySelector('[data-suggestion-discount]');
        if (starting.discountPercent != null && !original.hidden) {
            discount.textContent = '−' + starting.discountPercent + '%';
            discount.hidden = false;
        }
        const choices = node.querySelector('[data-suggestion-options]');
        for (const variant of variants) {
            const button = document.createElement('button');
            button.type = 'button';
            button.className = 'lumi-suggestion-option';
            const label = document.createElement('span');
            label.textContent = variant.name;
            const price = document.createElement('strong');
            price.className = 'lumi-suggestion-option-price';
            price.textContent = formatPrice(variant.price);
            button.append(label, price);
            button.setAttribute('aria-pressed', String(variant === card.selected));
            button.addEventListener('click', () => {
                card.selected = variant;
                image.src = variant.image ?? product.image;
                for (const option of choices.querySelectorAll('button'))
                    option.setAttribute('aria-pressed', String(option === button));
            });
            choices.append(button);
        }

        async function addSelected() {
            if (card.busy || card.added) return;
            card.busy = true;
            card.confirm.disabled = card.addButton.disabled = true;
            const variant = card.selected;
            try {
                const result = await addManyToCart([{
                    id: product.id,
                    variantId: variant.id,
                    sku: product.sku,
                    name: product.name,
                    variant: variant.name,
                    image: variant.image ?? product.image,
                    price: variant.price,
                    stock: variant.stock,
                    quantity: 1
                }]);
                if (!result.added.length) {
                    showToast('Chưa thêm được ' + product.name + '. Số lượng trong giỏ đã đạt tồn kho hiện tại.', null);
                    return;
                }

                card.added = result.added[0];
                card.picker.hidden = true;
                card.actions.hidden = false;
                card.addButton.setAttribute('aria-expanded', 'false');
                card.addButton.textContent = '✓ Đã thêm';
                card.addButton.classList.add('is-added');
                showToast('Đã thêm ' + product.name + ' (' + variant.name + ') vào giỏ.',
                    { card, lines: result.added });
            } catch {
                showToast('Chưa thể cập nhật giỏ hàng. Vui lòng thử lại.', null);
            } finally {
                card.busy = false;
                card.confirm.disabled = false;
                card.addButton.disabled = Boolean(card.added);
            }
        }

        card.addButton.addEventListener('click', () => {
            if (variants.length === 1) return addSelected();
            closePickers(card);
            card.picker.hidden = false;
            card.actions.hidden = true;
            card.addButton.setAttribute('aria-expanded', 'true');
            choices.querySelector('[aria-pressed="true"]')?.focus();
        });
        card.confirm.addEventListener('click', addSelected);
        return card;
    }

    return async function refresh(cart, catalog) {
        const request = ++generation;
        root.hidden = true;
        const ids = [...new Set(cart.map(line => line.variantId)
            .filter(id => Number.isSafeInteger(id) && id > 0))].slice(0, 50);
        const existingProducts = new Set(cart.map(line => line.id).filter(Boolean));
        try {
            const suggestions = await sendJson(root.dataset.url, tokenForm, { variantIds: ids });
            if (request !== generation) return;
            const byId = new Map(catalog.map(product => [product.id, product]));
            cards = suggestions.filter(item => byId.has(item.productId) && !existingProducts.has(item.productId))
                .map(item => buildCard(item, byId.get(item.productId))).filter(Boolean);
            track.replaceChildren(...cards.map(card => card.node));
            root.querySelector('h2').textContent = cart.length ? 'Thêm vào đơn hàng' : 'Có thể bạn sẽ thích';
            root.querySelector('[data-suggestion-subtitle]').hidden = !cart.length;
            hideToast();
            root.hidden = !cards.length;
        } catch {
            if (request === generation) root.hidden = true;
        }
    };
}
