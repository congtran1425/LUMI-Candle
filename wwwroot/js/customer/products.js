import { cartTotals, watchCart } from './storage.js';

const catalogGrid = document.getElementById('catalog-grid');
const productCards = Array.from(catalogGrid.children);
const searchInput = document.getElementById('catalog-search');
const sortInput = document.getElementById('catalog-sort');
const filterBar = document.getElementById('catalog-filters');
const filterButtons = Array.from(filterBar.querySelectorAll('[data-scent]'));
const resultCount = document.getElementById('catalog-count');
const empty = document.getElementById('catalog-empty');
const cartCount = document.querySelector('[data-cart-count]');

let scent = '';

function renderProducts() {
    const keyword = searchInput.value.trim().toLocaleLowerCase('vi-VN');
    const visible = productCards.filter(card => {
        const matchesScent = !scent || card.dataset.scent === scent;
        return matchesScent && card.dataset.search.toLocaleLowerCase('vi-VN').includes(keyword);
    });

    if (sortInput.value === 'price-asc') {
        visible.sort((first, second) => Number(first.dataset.price) - Number(second.dataset.price));
    } else if (sortInput.value === 'price-desc') {
        visible.sort((first, second) => Number(second.dataset.price) - Number(first.dataset.price));
    }

    const visibleCards = new Set(visible);
    for (const card of productCards) {
        card.hidden = !visibleCards.has(card);
    }
    catalogGrid.append(...visible);
    resultCount.textContent = `Hiển thị ${visible.length} sản phẩm`;
    empty.hidden = visible.length !== 0;
}

searchInput.addEventListener('input', renderProducts);
sortInput.addEventListener('change', renderProducts);
filterBar.addEventListener('click', event => {
    const button = event.target.closest('[data-scent]');
    if (!button) {
        return;
    }

    scent = button.dataset.scent;
    for (const filter of filterButtons) {
        filter.setAttribute('aria-pressed', String(filter === button));
    }
    renderProducts();
});

renderProducts();
watchCart(cart => {
    cartCount.textContent = `(${cartTotals(cart).quantity})`;
});
