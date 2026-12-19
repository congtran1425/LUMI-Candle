const root = document.querySelector('[data-product-listing]');

if (root) {
    enhanceListing(root);
}

function enhanceListing(root) {
    const form = root.querySelector('[data-filter-form]');
    const panel = root.querySelector('[data-filter-panel]');
    const filterHome = root.querySelector('[data-filter-home]');
    const filterDialog = root.querySelector('[data-filter-dialog]');
    const sortDialog = root.querySelector('[data-sort-dialog]');
    const sortPopover = root.querySelector('[data-sort-popover]');
    const sortSelect = root.querySelector('#catalog-sort');
    const results = root.querySelector('[data-listing-results]');
    const grid = root.querySelector('[data-product-grid]');
    const template = root.querySelector('[data-product-card-template]');
    const chips = root.querySelector('[data-filter-chips]');
    const feedback = root.querySelector('[data-listing-feedback]');
    const applyButton = form.querySelector('[data-filter-apply]');
    const range = form.querySelector('[data-price-range]');
    const rangeMin = range.querySelector('[data-range-min]');
    const rangeMax = range.querySelector('[data-range-max]');
    const minInput = form.elements.min;
    const maxInput = form.elements.max;
    const media = window.matchMedia('(max-width: 767px)');
    const search = root.dataset.search === '1';
    const pageUrl = root.dataset.pageUrl;
    const dataUrl = root.dataset.dataUrl;

    let applied = new URLSearchParams(root.dataset.initialQuery);
    let total = Number(root.dataset.initialTotal);
    let pending;
    let previewRequest;
    let priceTimer;

    function priceValue(value) {
        const normalized = value.trim().replace(/[.₫đ]/g, '').trim();
        return /^\d{1,18}$/.test(normalized) ? BigInt(normalized).toString() : '';
    }

    function formatPrice(value) {
        return value ? BigInt(value).toLocaleString('vi-VN') + 'đ' : '';
    }

    function readForm() {
        const data = new FormData(form);
        const params = new URLSearchParams();
        const keyword = data.get('q')?.trim();
        if (keyword) params.set('q', keyword);
        for (const name of ['cat', 'scent', 'w', 'wick']) {
            const selected = data.getAll(name);
            if (selected.length) params.set(name, selected.join(','));
        }
        let min = priceValue(minInput.value);
        let max = priceValue(maxInput.value);
        if (min && max && BigInt(min) > BigInt(max)) [min, max] = [max, min];
        if (min) params.set('min', min);
        if (max) params.set('max', max);
        for (const name of ['rating', 'stock', 'sale']) {
            if (data.has(name)) params.set(name, data.get(name));
        }
        if (sortSelect.value !== 'featured') params.set('sort', sortSelect.value);
        return params;
    }

    function setPriceFields(min, max) {
        minInput.value = formatPrice(min);
        maxInput.value = formatPrice(max);
        updateRange();
        updatePricePills();
    }

    function updatePricePills() {
        const min = priceValue(minInput.value);
        const max = priceValue(maxInput.value);
        for (const button of form.querySelectorAll('[data-price-min]')) {
            const selected = (min !== '' || max !== '') &&
                min === button.dataset.priceMin && max === button.dataset.priceMax;
            button.classList.toggle('is-selected', selected);
            button.setAttribute('aria-pressed', String(selected));
        }
    }

    function updateRange() {
        const floor = Number(rangeMin.min);
        const ceiling = Number(rangeMin.max);
        const min = Number(priceValue(minInput.value) || rangeMin.min);
        const max = Number(priceValue(maxInput.value) || rangeMax.max);
        rangeMin.value = String(Math.min(min, max));
        rangeMax.value = String(Math.max(min, max));
        const span = Math.max(1, ceiling - floor);
        range.style.setProperty('--range-from', ((Number(rangeMin.value) - floor) / span * 100) + '%');
        range.style.setProperty('--range-to', ((Number(rangeMax.value) - floor) / span * 100) + '%');
    }

    function syncForm(params) {
        for (const checkbox of form.querySelectorAll('input[type="checkbox"],input[type="radio"]')) {
            checkbox.checked = params.getAll(checkbox.name)
                .flatMap(value => value.split(',')).includes(checkbox.value);
        }
        setPriceFields(params.get('min') || '', params.get('max') || '');
        sortSelect.value = params.get('sort') || 'featured';
        form.querySelector('[data-rating-clear]').hidden = !form.querySelector('[name="rating"]:checked');
        syncSort();
    }

    function syncSort() {
        const option = sortSelect.selectedOptions[0];
        for (const label of root.querySelectorAll('[data-sort-label]')) {
            label.textContent = option?.textContent || 'Nổi bật';
        }
        for (const button of root.querySelectorAll('[data-sort-option]')) {
            const checked = button.dataset.sortOption === sortSelect.value;
            button.classList.toggle('is-selected', checked);
            button.setAttribute('aria-pressed', String(checked));
            button.querySelector('i').hidden = !checked;
        }
    }

    function makeUrl(params, extra = {}) {
        const url = new URL(dataUrl, location.origin);
        url.search = params.toString();
        if (search) url.searchParams.set('search', '1');
        for (const [key, value] of Object.entries(extra)) url.searchParams.set(key, value);
        return url;
    }

    function updateCount(result) {
        for (const count of root.querySelectorAll('[data-result-count]')) {
            const number = document.createElement('strong');
            number.textContent = String(search ? result.total : result.shownCount);
            if (search) {
                count.replaceChildren('Tìm thấy ', number, ' sản phẩm cho “' + result.query.keyword + '”');
            } else {
                const ending = count.classList.contains('catalog-mobile-count') ? '' : ' phù hợp';
                count.replaceChildren(number, ' / ' + result.total + ' sản phẩm' + ending);
            }
        }
        const badge = root.querySelector('[data-filter-count]');
        badge.textContent = String(result.query.filterCount);
        badge.hidden = result.query.filterCount === 0;
    }

    function updateFacets(facets) {
        const groups = {
            cat: facets.categories, scent: facets.scentGroups, w: facets.weights,
            wick: facets.wicks, rating: facets.ratings,
            stock: facets.statuses.filter(option => option.value === 'stock'),
            sale: facets.statuses.filter(option => option.value === 'sale')
        };
        for (const small of form.querySelectorAll('[data-facet-count]')) {
            const option = groups[small.dataset.facetCount]?.find(item => item.value === small.dataset.facetValue);
            if (!option) continue;
            small.textContent = String(option.count);
            small.closest('label')?.classList.toggle('facet-zero', option.count === 0);
        }
        for (const [index, button] of [...form.querySelectorAll('[data-price-min]')].entries()) {
            const option = facets.prices[index];
            if (!option) continue;
            button.querySelector('[data-facet-price]').textContent = String(option.count);
            button.classList.toggle('facet-zero', option.count === 0);
        }
    }

    function buildCard(product) {
        const card = template.content.firstElementChild.cloneNode(true);
        card.dataset.productId = product.id;
        card.dataset.productSku = product.sku;
        card.querySelector('.catalog-card-link').href = root.dataset.root + 'Home/ProductDetail/' + encodeURIComponent(product.id);
        const picture = card.querySelector('img');
        picture.alt = product.name;
        const path = product.imagePath;
        picture.src = path.startsWith('~/') ? root.dataset.root + path.slice(2) : root.dataset.root + 'images/lumi/logo.jpg';
        card.querySelector('.catalog-scent').textContent = product.scent;
        card.querySelector('.catalog-name').textContent = product.name;
        const rating = card.querySelector('[data-card-rating]');
        rating.hidden = !product.ratingText;
        card.querySelector('[data-card-rating-value]').textContent = product.ratingText || '';
        const attributes = card.querySelector('[data-card-attributes]');
        attributes.hidden = !product.attributeText;
        attributes.textContent = (product.ratingText && product.attributeText ? ' · ' : '') + product.attributeText;
        card.querySelector('.catalog-card-meta').hidden = !product.ratingText && !product.attributeText;
        card.querySelector('[data-card-unavailable]').hidden = product.inStock;
        card.querySelector('[data-card-price]').textContent = product.priceText;
        const sale = product.discountPercent !== null && product.discountPercent !== undefined;
        card.querySelector('.lumi-sale-price').classList.toggle('is-discounted', sale);
        const previous = card.querySelector('[data-card-original-price]');
        previous.hidden = !sale;
        previous.textContent = product.originalPriceText;
        const tag = card.querySelector('[data-sale-tag]');
        tag.hidden = !sale;
        tag.textContent = sale ? '−' + product.discountPercent + '%' : '';
        const favorite = card.querySelector('.catalog-listing-favorite');
        favorite.dataset.favoriteProductId = product.id;
        favorite.dataset.favoriteSku = product.sku;
        favorite.dataset.favoriteName = product.name;
        favorite.setAttribute('aria-label', 'Lưu ' + product.name + ' vào yêu thích');
        return card;
    }

    function updateChips(result) {
        const buttons = result.activeFilters.map(chip => {
            const link = document.createElement('a');
            link.className = 'catalog-active-chip';
            link.href = pageUrl + chip.removeQuery;
            link.dataset.removeFilter = '';
            link.setAttribute('aria-label', 'Bỏ lọc ' + chip.label);
            const text = document.createElement('span');
            text.textContent = chip.label;
            const close = document.createElement('i');
            close.className = 'fa-solid fa-xmark';
            close.setAttribute('aria-hidden', 'true');
            link.append(text, close);
            return link;
        });
        const clear = document.createElement('a');
        clear.href = pageUrl + result.clearQuery;
        clear.className = 'catalog-clear-chips';
        clear.dataset.filterClear = '';
        clear.textContent = 'Xóa tất cả';
        chips.replaceChildren(...buttons, clear);
        chips.hidden = buttons.length === 0;
        form.querySelector('[data-filter-clear]').href = pageUrl + result.clearQuery;
    }

    function render(result, append) {
        const cards = result.items.map(buildCard);
        if (append) {
            grid.append(...cards);
        } else {
            grid.replaceChildren(...cards);
        }
        grid.hidden = grid.children.length === 0;
        total = result.total;
        updateCount(result);
        updateFacets(result.facets);
        updateChips(result);
        rangeMin.min = rangeMax.min = String(result.priceFloor);
        rangeMin.max = rangeMax.max = String(result.priceCeiling);
        minInput.placeholder = formatPrice(String(result.priceFloor));
        maxInput.placeholder = formatPrice(String(result.priceCeiling));

        const empty = root.querySelector('[data-listing-empty]');
        empty.hidden = result.total !== 0;
        const emptyClear = empty.querySelector('[data-empty-clear]');
        emptyClear.href = result.activeFilters.length
            ? pageUrl + result.clearQuery
            : root.dataset.root + 'Home/Products';
        emptyClear.textContent = result.activeFilters.length ? 'Xóa bộ lọc' : 'Xem tất cả sản phẩm';
        emptyClear.hidden = result.activeFilters.length === 0 && !search;

        const suggestion = root.querySelector('[data-filter-suggestion]');
        suggestion.hidden = !result.suggestion;
        if (result.suggestion) {
            const text = suggestion.querySelector('[data-suggestion-text]');
            const label = document.createElement('strong');
            label.textContent = result.suggestion.label;
            text.replaceChildren('Ít kết quả? Bỏ bớt bộ lọc ', label,
                ' để xem thêm ' + result.suggestion.additionalProducts + ' sản phẩm.');
            suggestion.querySelector('[data-suggestion-link]').href = pageUrl + result.suggestion.removeQuery;
        }

        root.querySelector('[data-catalog-more]').hidden = !result.total;
        const more = root.querySelector('[data-load-more]');
        more.hidden = !result.hasMore;
        more.textContent = 'Xem thêm ' + Math.min(12, Math.max(0, result.total - result.shownCount)) + ' sản phẩm';
        more.href = pageUrl + result.nextQuery;
        root.querySelector('[data-progress]').textContent = 'Đang xem ' + result.shownCount + ' / ' + result.total;
        document.dispatchEvent(new CustomEvent('lumi:catalog-updated'));
    }

    function updateHistory(queryString, push) {
        const next = pageUrl + queryString;
        if (push && location.pathname + location.search !== next) history.pushState(null, '', next);
        history.replaceState(history.state, '', next);
    }

    async function load(params, { append = false, previous = false, push = true } = {}) {
        clearTimeout(priceTimer);
        pending?.abort();
        previewRequest?.abort();
        const request = new AbortController();
        pending = request;
        results.setAttribute('aria-busy', 'true');
        feedback.hidden = true;

        try {
            const response = await fetch(makeUrl(params, previous ? { previous: '1' } : {}), {
                signal: request.signal, headers: { Accept: 'application/json' }
            });
            if (!response.ok) throw new Error('Catalog request failed');
            const result = await response.json();
            if (request.signal.aborted || pending !== request) return;
            if (append) {
                const oldIds = new Set([...grid.children].map(card => Number(card.dataset.productId)));
                if (result.query.page <= Number(applied.get('page') || '1') ||
                    result.items.some(product => oldIds.has(product.id))) {
                    await load(params, { previous: true, push });
                    return;
                }
            }
            render(result, append);
            applied = new URLSearchParams(result.queryString);
            syncForm(applied);
            updateHistory(result.queryString, push);
        } catch (error) {
            if (!request.signal.aborted) {
                feedback.textContent = 'Chưa tải được danh sách. Vui lòng thử lại.';
                feedback.hidden = false;
                syncForm(applied);
            }
        } finally {
            if (pending === request) {
                pending = undefined;
                results.setAttribute('aria-busy', 'false');
            }
        }
    }

    async function preview() {
        previewRequest?.abort();
        const request = new AbortController();
        previewRequest = request;
        applyButton.textContent = 'Đang đếm sản phẩm…';
        applyButton.disabled = true;
        try {
            const response = await fetch(makeUrl(readForm(), { count: '1' }), {
                signal: request.signal, headers: { Accept: 'application/json' }
            });
            if (!response.ok) throw new Error('Catalog count failed');
            const result = await response.json();
            if (!request.signal.aborted && filterDialog.open) {
                applyButton.textContent = 'Xem ' + result.total + ' sản phẩm';
            }
        } catch {
            if (!request.signal.aborted) applyButton.textContent = 'Xem sản phẩm';
        } finally {
            if (previewRequest === request) applyButton.disabled = false;
        }
    }

    function applyChanges() {
        clearTimeout(priceTimer);
        form.querySelector('[data-rating-clear]').hidden = !form.querySelector('[name="rating"]:checked');
        if (filterDialog.open) preview();
        else load(readForm());
    }

    function deferPrice() {
        clearTimeout(priceTimer);
        updateRange();
        updatePricePills();
        if (filterDialog.open) {
            previewRequest?.abort();
            applyButton.disabled = true;
        }
        priceTimer = setTimeout(applyChanges, 400);
    }

    function layoutChanged() {
        if (media.matches) {
            filterDialog.querySelector('[data-filter-slot]').append(panel);
        } else {
            if (filterDialog.open) filterDialog.close('cancel');
            if (sortDialog.open) sortDialog.close();
            filterHome.append(panel);
        }
    }

    function openFilter() {
        pending?.abort();
        syncForm(applied);
        applyButton.textContent = 'Xem ' + total + ' sản phẩm';
        applyButton.disabled = false;
        filterDialog.returnValue = '';
        filterDialog.showModal();
        form.querySelector('.catalog-filter-groups').scrollTop = 0;
        document.body.classList.add('catalog-sheet-open');
    }

    function cancelPriceAndPreview() {
        clearTimeout(priceTimer);
        previewRequest?.abort();
        applyButton.disabled = false;
    }

    function closeSheetOutside(event, dialog) {
        if (event.target !== dialog) return;
        const rect = dialog.getBoundingClientRect();
        if (event.clientY < rect.top || event.clientY > rect.bottom ||
            event.clientX < rect.left || event.clientX > rect.right) dialog.close('cancel');
    }

    root.querySelector('[data-open-filter]').addEventListener('click', openFilter);
    root.querySelector('[data-filter-close]').addEventListener('click', () => filterDialog.close('cancel'));
    root.querySelector('[data-open-sort]').addEventListener('click', () => {
        sortDialog.showModal();
        document.body.classList.add('catalog-sheet-open');
    });
    root.querySelector('[data-sort-close]').addEventListener('click', () => sortDialog.close());

    filterDialog.addEventListener('close', () => {
        document.body.classList.remove('catalog-sheet-open');
        cancelPriceAndPreview();
        if (filterDialog.returnValue !== 'apply') syncForm(applied);
    });
    sortDialog.addEventListener('close', () => document.body.classList.remove('catalog-sheet-open'));
    filterDialog.addEventListener('click', event => closeSheetOutside(event, filterDialog));
    sortDialog.addEventListener('click', event => closeSheetOutside(event, sortDialog));
    media.addEventListener('change', layoutChanged);

    form.addEventListener('submit', event => {
        event.preventDefault();
        const params = readForm();
        if (filterDialog.open) filterDialog.close('apply');
        load(params);
    });
    form.addEventListener('change', event => {
        if (event.target.matches('input[type="checkbox"],input[type="radio"]')) applyChanges();
    });
    form.querySelector('[data-rating-clear]').addEventListener('click', () => {
        for (const input of form.querySelectorAll('[name="rating"]')) input.checked = false;
        applyChanges();
    });
    for (const input of [minInput, maxInput]) {
        input.addEventListener('input', deferPrice);
        input.addEventListener('blur', () => {
            input.value = formatPrice(priceValue(input.value));
            updateRange();
            updatePricePills();
        });
    }
    rangeMin.addEventListener('input', () => {
        if (Number(rangeMin.value) > Number(rangeMax.value)) rangeMin.value = rangeMax.value;
        minInput.value = Number(rangeMin.value) === Number(rangeMin.min) ? '' : formatPrice(rangeMin.value);
        deferPrice();
    });
    rangeMax.addEventListener('input', () => {
        if (Number(rangeMax.value) < Number(rangeMin.value)) rangeMax.value = rangeMin.value;
        maxInput.value = Number(rangeMax.value) === Number(rangeMax.max) ? '' : formatPrice(rangeMax.value);
        deferPrice();
    });

    root.addEventListener('click', event => {
        if (event.target.closest('[data-price-min]')) {
            const button = event.target.closest('[data-price-min]');
            event.preventDefault();
            const selected = button.classList.contains('is-selected');
            setPriceFields(selected ? '' : button.dataset.priceMin, selected ? '' : button.dataset.priceMax);
            applyChanges();
            return;
        }

        const sort = event.target.closest('[data-sort-option]');
        if (sort) {
            event.preventDefault();
            sortSelect.value = sort.dataset.sortOption;
            syncSort();
            sortPopover.open = false;
            if (sortDialog.open) sortDialog.close();
            load(readForm());
            return;
        }

        const link = event.target.closest('a[data-filter-clear],a[data-remove-filter],a[data-empty-clear],a[data-suggestion-link],a[data-load-more]');
        if (!link || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        const url = new URL(link.href, location.origin);
        if (url.pathname !== pageUrl) return;
        event.preventDefault();

        if (link.hasAttribute('data-filter-clear') && filterDialog.open) {
            const params = readForm();
            for (const field of ['cat','scent','w','wick','min','max','rating','stock','sale','page']) params.delete(field);
            syncForm(params);
            preview();
            return;
        }

        if (link.hasAttribute('data-load-more') && pending) return;
        load(url.searchParams, { append: link.hasAttribute('data-load-more') });
    });

    document.addEventListener('click', event => {
        if (sortPopover.open && !sortPopover.contains(event.target)) sortPopover.open = false;
    });
    sortPopover.addEventListener('keydown', event => {
        if (event.key === 'Escape') {
            sortPopover.open = false;
            sortPopover.querySelector('summary').focus();
        }
    });

    window.addEventListener('popstate', () => {
        if (filterDialog.open) filterDialog.close('cancel');
        if (sortDialog.open) sortDialog.close();
        load(new URLSearchParams(location.search), { previous: true, push: false });
    });

    root.classList.add('filters-enhanced');
    layoutChanged();
    syncForm(applied);
    updateHistory(root.dataset.initialQuery, false);
}
