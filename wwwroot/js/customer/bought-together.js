import { addManyToCart, formatPrice } from './storage.js';

const bundle = document.querySelector('[data-bought-together]');
if (bundle) {
    const rows = [...bundle.querySelectorAll('[data-bundle-item]')].map(root => ({
        root,
        check: root.querySelector('[data-bundle-check]'),
        select: root.querySelector('[data-bundle-variant]'),
        image: root.querySelector('[data-bundle-image]'),
        price: root.querySelector('[data-bundle-price]'),
        original: root.querySelector('[data-bundle-original]')
    }));
    const count = bundle.querySelector('[data-bundle-count]');
    const total = bundle.querySelector('[data-bundle-total]');
    const add = bundle.querySelector('[data-bundle-add]');
    const feedback = bundle.querySelector('[data-bundle-feedback]');
    const cartLink = bundle.querySelector('[data-bundle-cart-link]');
    const mainOptions = document.getElementById('catalog-variants');
    const current = rows.find(row => row.root.dataset.current === 'true');
    let busy = false;

    function updateRow(row) {
        const option = row.select.selectedOptions[0];
        const available = option && Number(option.dataset.stock) > 0;
        const wasDisabled = row.check.disabled;
        row.check.disabled = !available;
        if (!available) row.check.checked = false;
        else if (wasDisabled) row.check.checked = true;
        row.root.classList.toggle('is-unselected', !row.check.checked);
        if (option) {
            row.select.title = option.textContent.trim();
            row.image.src = option.dataset.image;
            row.price.textContent = formatPrice(option.dataset.price);
            row.original.textContent = formatPrice(option.dataset.originalPrice);
            row.original.hidden = option.dataset.originalPrice === option.dataset.price;
        }
    }

    function selectedLines() {
        return rows.filter(row => row.check.checked && !row.check.disabled).map(row => {
            const option = row.select.selectedOptions[0];
            return {
                id: Number(row.root.dataset.productId),
                variantId: Number(option.value),
                sku: row.root.dataset.sku,
                name: row.root.dataset.name,
                variant: option.textContent.trim(),
                price: option.dataset.price,
                stock: Number(option.dataset.stock),
                image: option.dataset.image,
                quantity: 1
            };
        });
    }

    function render() {
        rows.forEach(updateRow);
        const lines = selectedLines();
        const amount = lines.reduce((sum, line) => sum + BigInt(line.price), 0n);
        count.textContent = 'Tổng cho ' + lines.length + ' sản phẩm đã chọn';
        total.textContent = formatPrice(amount);
        add.querySelector('span').textContent = 'Thêm ' + lines.length + ' sản phẩm vào giỏ';
        add.disabled = busy || lines.length === 0;
    }

    function syncMainSelection() {
        const option = mainOptions?.querySelector('[aria-pressed="true"][data-variant-id]');
        if (option && current) {
            current.select.value = option.dataset.variantId;
            render();
        }
    }

    for (const row of rows) {
        row.check.addEventListener('change', render);
        row.select.addEventListener('change', () => {
            if (row === current) {
                [...mainOptions.querySelectorAll('[data-variant-id]')]
                    .find(option => option.dataset.variantId === row.select.value)?.click();
            }
            render();
        });
    }
    mainOptions?.addEventListener('click', syncMainSelection);
    add.addEventListener('click', async () => {
        if (busy) return;
        busy = true;
        render();
        cartLink.hidden = true;
        try {
            const result = await addManyToCart(selectedLines());
            const quantity = result.added.reduce((sum, line) => sum + line.quantity, 0);
            feedback.textContent = (quantity ? 'Đã thêm ' + quantity + ' sản phẩm vào giỏ.' : 'Chưa thêm được sản phẩm.') +
                (result.skipped.length ? ' Một số phân loại đã đạt tồn kho hiện tại.' : '');
            cartLink.hidden = quantity === 0;
        } catch {
            feedback.textContent = 'Chưa thể cập nhật giỏ hàng. Vui lòng thử lại.';
        } finally {
            busy = false;
            render();
        }
    });
    syncMainSelection();
    render();
}

const related = document.querySelector('[data-related-products]');
if (related) {
    const track = related.querySelector('[data-related-track]');
    const prev = related.querySelector('[data-related-prev]');
    const next = related.querySelector('[data-related-next]');
    const refresh = () => {
        const max = Math.max(0, track.scrollWidth - track.clientWidth);
        prev.disabled = track.scrollLeft <= 1;
        next.disabled = track.scrollLeft >= max - 1;
        related.querySelector('.lumi-related-controls').hidden = max <= 1;
    };
    const scroll = direction => track.scrollBy({
        left: direction * track.clientWidth,
        behavior: window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth'
    });
    prev.addEventListener('click', () => scroll(-1));
    next.addEventListener('click', () => scroll(1));
    track.addEventListener('scroll', refresh, { passive: true });
    window.addEventListener('resize', refresh);
    refresh();
}
