import { sendJson } from './store-api.js';

const carousel = document.getElementById('lumi-products-carousel');
const carouselStatus = document.getElementById('lumi-carousel-status');
const cards = Array.from(carousel.querySelectorAll('.carousel-item'));


function positionCards(activeIndex) {
    cards.forEach((card, index) => {
        let position = index - activeIndex;
        if (Math.abs(position) > cards.length / 2) {
            position -= Math.sign(position) * cards.length;
        }
        card.dataset.position = position;
        card.inert = index !== activeIndex;
    });
}

// An already running server can still serve the previous compiled Razor layout.
if (carousel.classList.contains('carousel-fade')) {
    carousel.classList.remove('slide', 'carousel-fade');
    carousel.querySelectorAll('.lumi-product-preview').forEach(image => image.remove());
    positionCards(0);
}

if (cards.length > 1) {
    // Bootstrap handles navigation. CSS moves the same cards, even if the direction changes mid-transition.
    bootstrap.Carousel.getOrCreateInstance(carousel, { pause: false });
    carousel.addEventListener('slid.bs.carousel', ({ from, to, relatedTarget }) => {
        const focused = cards[from].contains(document.activeElement) ? document.activeElement : null;
        positionCards(to);
        if (focused) {
            const selector = focused.matches('[data-favorite-sku]') ? '[data-favorite-sku]' : '.card-body a';
            relatedTarget.querySelector(selector).focus({ preventScroll: true });
        }
        carouselStatus.textContent = relatedTarget.querySelector('h3').textContent;
    });
}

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
