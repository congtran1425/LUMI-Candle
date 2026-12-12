import { sendJson } from './store-api.js';

const carousel = document.getElementById('lumi-products-carousel');
const carouselStatus = document.getElementById('lumi-carousel-status');
const favorites = Array.from(carousel.querySelectorAll('[data-favorite-sku]'));
const favoritePrefix = 'lumi-favorite-';

if (carousel.querySelectorAll('.carousel-item').length > 1) {
    bootstrap.Carousel.getOrCreateInstance(carousel, { pause: false });
    carousel.addEventListener('slid.bs.carousel', event => {
        carouselStatus.textContent = event.relatedTarget.querySelector('h3').textContent;
    });
}

function updateFavorite(button) {
    const active = localStorage.getItem(favoritePrefix + button.dataset.favoriteSku) === '1';
    button.setAttribute('aria-pressed', String(active));
    button.querySelector('i').classList.toggle('fa-solid', active);
    button.querySelector('i').classList.toggle('fa-regular', !active);
}

for (const button of favorites) {
    try {
        updateFavorite(button);
        button.disabled = false;
    } catch {
        continue;
    }
    button.addEventListener('click', () => {
        try {
            const key = favoritePrefix + button.dataset.favoriteSku;
            if (localStorage.getItem(key) === '1') {
                localStorage.removeItem(key);
            } else {
                localStorage.setItem(key, '1');
            }
            updateFavorite(button);
        } catch {
            carouselStatus.textContent = 'Trình duyệt chưa lưu được mục yêu thích.';
        }
    });
}

function syncFavorites() {
    for (const button of favorites) {
        if (!button.disabled) {
            try {
                updateFavorite(button);
            } catch {
                button.disabled = true;
            }
        }
    }
}

window.addEventListener('storage', event => {
    if (event.key === null || event.key.startsWith(favoritePrefix)) {
        syncFavorites();
    }
});
window.addEventListener('pageshow', event => {
    if (event.persisted) {
        syncFavorites();
    }
});

const newsletter = document.getElementById('lumi-newsletter-form');
const newsletterFields = newsletter.querySelector('fieldset');
const newsletterStatus = document.getElementById('lumi-newsletter-status');

if (newsletter.dataset.enabled === 'true') {
    newsletterFields.disabled = false;
    newsletter.addEventListener('submit', async event => {
        event.preventDefault();
        if (newsletterFields.disabled) {
            return;
        }

        const email = newsletter.elements.email.value.trim();
        newsletterFields.disabled = true;
        newsletterStatus.textContent = 'Đang ghi nhận đăng ký…';
        try {
            await sendJson(newsletter.action, newsletter, { email });
            newsletter.reset();
            newsletterStatus.textContent = 'Đã ghi nhận email đăng ký trong bản chạy thử.';
        } catch (error) {
            newsletterStatus.textContent = error.status ? error.message : 'Chưa kết nối được máy chủ. Bạn có thể thử lại.';
        } finally {
            newsletterFields.disabled = false;
        }
    });
}
