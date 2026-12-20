import { sendJson } from './store-api.js';

const carousel = document.getElementById('lumi-products-carousel');
const carouselStatus = document.getElementById('lumi-carousel-status');
const viewport = carousel.querySelector('.lumi-carousel-viewport');
const track = carousel.querySelector('.lumi-carousel-track');
const realCards = Array.from(track.querySelectorAll('.lumi-product-card'));
const productCount = realCards.length;
const previousButton = carousel.querySelector('.lumi-carousel-prev');
const nextButton = carousel.querySelector('.lumi-carousel-next');
const indicators = Array.from(carousel.querySelectorAll('.lumi-carousel-dots [data-index]'));
const info = carousel.querySelector('.lumi-carousel-info');
const infoName = info.querySelector('.lumi-carousel-info-name');
const infoPrice = info.querySelector('.lumi-carousel-info-price');
const infoLink = info.querySelector('.lumi-carousel-info-link');
const sideMeasure = carousel.querySelector('.lumi-carousel-measure-side');
const centerMeasure = carousel.querySelector('.lumi-carousel-measure-center');
let measurements = { sideWidth: 0, centerWidth: 0, gap: 0 };
let index = productCount > 1 ? productCount : 0;
let lastInfoIndex = 0;
let restoreFavorite = false;
let pointerStart = null;
let resizeTimer = 0;

function prepareClone(card) {
    const clone = card.cloneNode(true);
    clone.classList.add('is-clone');
    clone.setAttribute('aria-hidden', 'true');
    clone.inert = true;
    [clone, ...clone.querySelectorAll('[id]')].forEach(element => element.removeAttribute('id'));
    clone.querySelectorAll('img').forEach(image => { image.loading = 'eager'; });
    return clone;
}

if (productCount > 1) {
    const before = realCards.map(prepareClone);
    const after = realCards.map(prepareClone);
    track.prepend(...before);
    track.append(...after);
}

const cards = Array.from(track.children);
const covers = cards.map(card => card.querySelector('.lumi-product-cover'));

function measureLayout() {
    measurements = {
        sideWidth: sideMeasure.getBoundingClientRect().width,
        centerWidth: centerMeasure.getBoundingClientRect().width,
        gap: Number.parseFloat(getComputedStyle(track).columnGap) || 0
    };
}

function productAt(centerIndex) {
    return ((centerIndex % productCount) + productCount) % productCount;
}

function setTilt() {
    const half = (measurements.centerWidth - measurements.sideWidth) / 2;
    cards.forEach((card, cardIndex) => {
        const distance = cardIndex - index;
        const angle = [0, 12, 20][Math.min(Math.abs(distance), 2)];
        const tilt = distance === 0 ? 0 : (distance < 0 ? 1 : -1) * angle;
        const shift = distance === 0 ? 0 : (distance < 0 ? -half : half);
        covers[cardIndex].style.setProperty('--lumi-tilt', `${tilt}deg`);
        card.style.setProperty('--lumi-shift', `${shift}px`);
    });
}

function updateInfo() {
    const activeProduct = productAt(index);
    if (activeProduct !== lastInfoIndex) {
        const source = realCards[activeProduct];
        const sourceLink = source.querySelector('.card-body a');
        info.classList.add('is-changing');
        void info.offsetWidth;
        infoName.textContent = source.querySelector('h3').textContent;
        infoPrice.innerHTML = source.querySelector('.lumi-product-price').innerHTML;
        infoLink.href = sourceLink.getAttribute('href');
        infoLink.innerHTML = sourceLink.innerHTML;
        info.classList.remove('is-changing');
        lastInfoIndex = activeProduct;
    }
    indicators.forEach(indicator => {
        const active = Number(indicator.dataset.index) === activeProduct;
        indicator.classList.toggle('active', active);
        if (active) indicator.setAttribute('aria-current', 'true');
        else indicator.removeAttribute('aria-current');
    });
    carouselStatus.textContent = realCards[activeProduct].querySelector('h3').textContent;
}

function updateInert() {
    realCards.forEach((card, productIndex) => {
        const centeredRealIndex = productCount === 1 ? 0 : index - productCount;
        card.inert = productIndex !== centeredRealIndex || (productCount > 1 && (index < productCount || index >= productCount * 2));
    });
    cards.filter(card => card.classList.contains('is-clone')).forEach(card => { card.inert = true; });
}

function place(animate) {
    const activeCard = cards[index];
    const transitions = [];
    if (!animate) {
        [track, ...cards, ...covers].forEach(element => {
            transitions.push([element, element.style.transition]);
            element.style.transition = 'none';
        });
    }

    cards.forEach(card => card.classList.toggle('is-center', card === activeCard));
    const viewportStyles = getComputedStyle(viewport);
    const viewportWidth = viewport.clientWidth
        - (Number.parseFloat(viewportStyles.paddingLeft) || 0)
        - (Number.parseFloat(viewportStyles.paddingRight) || 0);
    const x = viewportWidth / 2 - (index * (measurements.sideWidth + measurements.gap) + measurements.sideWidth / 2);
    track.style.transform = `translate3d(${x}px, 0, 0)`;
    setTilt();
    updateInert();
    updateInfo();

    if (!animate) {
        void track.offsetWidth;
        transitions.forEach(([element, transition]) => { element.style.transition = transition; });
    }
}

function normalizeIndex() {
    index = productAt(index) + productCount;
    place(false);
}

function restoreFocus() {
    if (!restoreFavorite || document.activeElement !== carousel || index < productCount || index >= productCount * 2) return;
    restoreFavorite = false;
    realCards[productAt(index)].querySelector('[data-favorite-sku]')?.focus({ preventScroll: true });
}

function go(step) {
    if (productCount < 2 || step === 0) return;
    const focused = document.activeElement;
    if (track.contains(focused)) {
        // Keep focus in the carousel while the outgoing card becomes inert.
        restoreFavorite = focused.matches('[data-favorite-sku]');
        carousel.focus({ preventScroll: true });
    }
    if (index < productCount - 2 || index > productCount * 2 + 1
        || index + step < 0 || index + step >= cards.length) normalizeIndex();
    index += step;
    place(true);
    if (window.matchMedia('(prefers-reduced-motion: reduce)').matches && (index < productCount || index >= productCount * 2))
        normalizeIndex();
    restoreFocus();
}

function finishTransition(event) {
    if (event.target !== track || event.propertyName !== 'transform') return;
    if (index < productCount || index >= productCount * 2) normalizeIndex();
    restoreFocus();
}

track.addEventListener('transitionend', finishTransition);
carousel.addEventListener('blur', () => { restoreFavorite = false; });
previousButton?.addEventListener('click', () => go(-1));
nextButton?.addEventListener('click', () => go(1));
indicators.forEach(indicator => indicator.addEventListener('click', () => {
    let step = Number(indicator.dataset.index) - productAt(index);
    if (step > productCount / 2) step -= productCount;
    if (step <= -productCount / 2) step += productCount;
    go(step);
}));

carousel.addEventListener('keydown', event => {
    if (event.key === 'ArrowLeft' || event.key === 'ArrowRight') {
        event.preventDefault();
        go(event.key === 'ArrowLeft' ? -1 : 1);
    }
});

viewport.addEventListener('pointerdown', event => {
    if (event.pointerType === 'touch') pointerStart = { x: event.clientX, y: event.clientY };
});
viewport.addEventListener('pointerup', event => {
    if (!pointerStart) return;
    const deltaX = event.clientX - pointerStart.x;
    const deltaY = event.clientY - pointerStart.y;
    pointerStart = null;
    if (Math.abs(deltaX) >= 40 && Math.abs(deltaX) > Math.abs(deltaY)) go(deltaX < 0 ? 1 : -1);
});
viewport.addEventListener('pointercancel', () => { pointerStart = null; });
window.addEventListener('resize', () => {
    if (productCount === 0) return;
    window.clearTimeout(resizeTimer);
    resizeTimer = window.setTimeout(() => {
        measureLayout();
        if (productCount > 1 && (index < productCount || index >= productCount * 2)) normalizeIndex();
        else place(false);
        restoreFocus();
    }, 100);
});

if (productCount > 0) {
    carousel.classList.add('is-ready');
    measureLayout();
    place(false);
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
