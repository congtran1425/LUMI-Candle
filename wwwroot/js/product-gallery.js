import { formatPrice } from './store-api.js';

// Photos and options use the same variant order, even if several variants share a file.
export function bindProductGallery(onSelect) {
    const options = [...document.querySelectorAll('#catalog-variants [data-variant-id]')];
    const photos = [...document.querySelectorAll('.product-thumbnail')];
    const main = document.getElementById('catalog-main-image');
    const price = document.getElementById('detail-price');
    const stock = document.getElementById('detail-stock');
    const productName = main?.alt;

    function reveal(photo) {
        const strip = photo.parentElement;
        const bounds = strip.getBoundingClientRect();
        const item = photo.getBoundingClientRect();
        if (item.left < bounds.left || item.right > bounds.right)
            strip.scrollLeft += item.left - bounds.left - (bounds.width - item.width) / 2;
    }

    for (const [index, option] of options.entries()) {
        const photo = photos[index];
        photo.disabled = option.disabled;
        if (option.getAttribute('aria-pressed') === 'true') reveal(photo);
        photo.addEventListener('click', () => option.click());
        option.addEventListener('click', () => {
            options.forEach((item, i) => {
                const pressed = String(i === index);
                item.setAttribute('aria-pressed', pressed);
                photos[i].setAttribute('aria-pressed', pressed);
            });
            main.src = photo.querySelector('img').getAttribute('src');
            main.alt = productName + ' · ' + photo.title;
            reveal(photo);
            price.textContent = formatPrice(option.dataset.price);
            if (stock) stock.textContent = 'Tồn kho: ' + option.dataset.stock;
            onSelect?.(option);
        });
    }
    return options.find(option => option.getAttribute('aria-pressed') === 'true') ?? null;
}
