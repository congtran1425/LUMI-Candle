import { sendJson } from './store-api.js';

const carousel = document.getElementById('lumi-products-carousel');
const carouselStatus = document.getElementById('lumi-carousel-status');
const favoritePrefix = 'lumi-favorite-';
const ring = carousel.querySelector('.lumi-cylinder-ring');
const stage = carousel.querySelector('.lumi-cylinder-stage');
const dots = Array.from(carousel.querySelectorAll('.lumi-carousel-indicators button'));
const info = carousel.querySelector('.lumi-product-info-inner');
const infoName = info?.querySelector('h3');
const infoPrice = info?.querySelector('.lumi-product-price');
const infoLink = info?.querySelector('a');
const products = Array.from(ring.querySelectorAll('.lumi-product-card'));
const count = products.length;
const slots = count > 1 ? count * Math.ceil(10 / count) : count;
const cards = [...products];
for (let slot = count; slot < slots; slot++) {
    const clone = products[slot % count].cloneNode(true);
    clone.removeAttribute('id');
    clone.querySelectorAll('[id]').forEach(element => element.removeAttribute('id'));
    clone.setAttribute('aria-hidden', 'true');
    clone.inert = true;
    ring.appendChild(clone);
    cards.push(clone);
}
const favorites = Array.from(carousel.querySelectorAll('[data-favorite-sku]'));
const step = slots ? 360 / slots : 0;
let radius = 0, pos = 0, target = 0, velocity = 0, lastFrame = performance.now();
let dragging = false, dragMoved = false, suppressClickUntil = 0, startX = 0, startPos = 0, lastX = 0, lastTime = 0, flick = 0;
let infoIndex = -1, wheelLock = 0;
const speed = matchMedia('(prefers-reduced-motion: reduce)').matches ? 3 : .72;

function measure() {
    if (!count) return;
    const width = ring.offsetWidth;
    radius = (width / 2) / Math.tan(Math.PI / slots) * 1.12;
}

function render() {
    if (!count) return;
    const rotation = -pos * step;
    ring.style.transform = `translateZ(${-radius}px) rotateY(${rotation}deg)`;
    cards.forEach((card, index) => {
        card.style.transform = `rotateY(${index * step}deg) translateZ(${radius}px)`;
        const rel = ((index * step + rotation) % 360 + 540) % 360 - 180;
        const angle = Math.abs(rel), t = Math.min(angle / 90, 1);
        const cover = card.querySelector('.lumi-product-cover');
        cover.style.filter = `blur(${(t * t * 5).toFixed(2)}px) brightness(${(1 - t * .45).toFixed(3)})`;
        cover.style.opacity = angle >= 100 ? '0' : String(1 - Math.max(0, (angle - 70) / 30));
        card.style.setProperty('--shade-left', rel > 0 ? (t * .35).toFixed(3) : '0');
        card.style.setProperty('--shade-right', rel < 0 ? (t * .35).toFixed(3) : '0');
        card.style.pointerEvents = angle < 80 ? 'auto' : 'none';
        const favorite = card.querySelector('.lumi-wishlist');
        if (favorite) favorite.hidden = angle > 8;
        if (!card.hasAttribute('aria-hidden')) card.inert = angle > 45;
    });
}

function productIndexAt(slot) {
    return ((slot % slots) + slots) % slots % count;
}

function nearestTurn(productIndex) {
    const origin = Math.round(target);
    let nearest = origin, distance = Infinity;
    for (let lap = Math.floor(origin / slots) - 2; lap <= Math.floor(origin / slots) + 2; lap++) {
        for (let slot = productIndex; slot < slots; slot += count) {
            const candidate = lap * slots + slot;
            const delta = Math.abs(candidate - target);
            if (delta < distance) { nearest = candidate; distance = delta; }
        }
    }
    return nearest;
}

function updateInfo() {
    const slot = ((Math.round(pos) % slots) + slots) % slots;
    const index = productIndexAt(slot);
    if (slot === infoIndex) return;
    infoIndex = slot;
    dots.forEach((dot, i) => {
        dot.classList.toggle('active', i === index);
        if (i === index) dot.setAttribute('aria-current', 'true'); else dot.removeAttribute('aria-current');
    });
    const product = products[index];
    infoName.textContent = product.dataset.name.normalize('NFC');
    infoPrice.textContent = product.dataset.price.normalize('NFC');
    infoLink.href = product.dataset.url;
    infoLink.querySelector('span').textContent = product.dataset.cta.normalize('NFC');
    if (carouselStatus) carouselStatus.textContent = product.dataset.name.normalize('NFC');
}

function tick(now) {
    const dt = Math.min((now - lastFrame) / 1000, 1 / 30);
    lastFrame = now;
    if (!dragging && count > 1) {
        const k = 90 * speed * speed, damping = 2 * Math.sqrt(k);
        velocity += (k * (target - pos) - damping * velocity) * dt;
        pos += velocity * dt;
        if (Math.abs(target - pos) < .0005 && Math.abs(velocity) < .001) { pos = target; velocity = 0; }
    }
    render(); updateInfo();
    if (count > 1) requestAnimationFrame(tick);
}

if (count) {
    cards.forEach((card, index) => card.addEventListener('click', () => {
        const productIndex = Number(card.dataset.productIndex ?? index % count);
        if (Date.now() >= suppressClickUntil && !dragMoved && productIndex !== productIndexAt(((Math.round(pos) % slots) + slots) % slots)) target = nearestTurn(productIndex);
    }));
    cards.forEach((card, index) => { card.dataset.productIndex = String(index % count); });
    dots.forEach((dot, index) => dot.addEventListener('click', () => { target = nearestTurn(index); }));
    carousel.querySelector('.lumi-carousel-control.prev')?.addEventListener('click', () => { target = Math.round(target) - 1; });
    carousel.querySelector('.lumi-carousel-control.next')?.addEventListener('click', () => { target = Math.round(target) + 1; });
    carousel.addEventListener('keydown', event => {
        if (event.key === 'ArrowLeft' || event.key === 'ArrowRight') {
            target = Math.round(target) + (event.key === 'ArrowRight' ? 1 : -1); event.preventDefault();
        }
    });
    stage.addEventListener('pointerdown', event => {
        if (count < 2) return;
        dragging = true; dragMoved = false; startX = lastX = event.clientX; startPos = pos; lastTime = performance.now(); flick = 0;
        stage.setPointerCapture(event.pointerId); stage.classList.add('dragging');
    });
    stage.addEventListener('pointermove', event => {
        if (!dragging) return;
        const dx = event.clientX - startX;
        if (Math.abs(dx) > 4) dragMoved = true;
        pos = startPos - dx / (ring.offsetWidth * 1.1);
        const now = performance.now();
        flick = -(event.clientX - lastX) / (ring.offsetWidth * 1.1) / Math.max((now - lastTime) / 1000, .001);
        lastX = event.clientX; lastTime = now;
    });
    const endDrag = () => {
        if (!dragging) return;
        dragging = false; stage.classList.remove('dragging'); velocity = 0;
        target = Math.round(pos + Math.max(-2, Math.min(2, flick * .18)));
        if (dragMoved) suppressClickUntil = Date.now() + 250;
        setTimeout(() => { dragMoved = false; }, 300);
    };
    stage.addEventListener('pointerup', endDrag); stage.addEventListener('pointercancel', endDrag);
    stage.addEventListener('wheel', event => {
        if (Math.abs(event.deltaX) <= Math.abs(event.deltaY)) return;
        event.preventDefault(); const now = performance.now();
        if (now - wheelLock < 280) return;
        wheelLock = now; target = Math.round(target) + Math.sign(event.deltaX);
    }, { passive: false });
    measure(); render(); updateInfo();
    if (count > 1) requestAnimationFrame(tick);
    window.addEventListener('resize', () => { measure(); render(); });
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
            for (const relatedButton of favorites) {
                if (relatedButton.dataset.favoriteSku === button.dataset.favoriteSku) updateFavorite(relatedButton);
            }
        } catch {
            carouselStatus.textContent = 'Trình duyệt chưa lưu được mục yêu thích.'.normalize('NFC');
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
