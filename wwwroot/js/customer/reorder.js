import { sendJson } from '../store-api.js';
import { addManyToCart } from './storage.js';

const resultPanel = document.getElementById('lumi-reorder-result');
const title = resultPanel.querySelector('[data-reorder-title]');
const icon = resultPanel.querySelector('[data-reorder-result-icon]');
const items = resultPanel.querySelector('[data-reorder-items]');
const note = resultPanel.querySelector('[data-reorder-price]');
const dismiss = resultPanel.querySelector('[data-reorder-dismiss]');
const cartLink = resultPanel.querySelector('[data-reorder-cart]');
let trigger;
let busy = false;

function renderResult(added, skipped, error = null) {
    const success = added.length > 0;
    title.textContent = error || (success ? 'Đã thêm ' + added.length + ' sản phẩm vào giỏ'
        : 'Chưa thêm được sản phẩm trong đơn này vào giỏ');
    icon.classList.toggle('fa-circle-check', success);
    icon.classList.toggle('fa-circle-exclamation', !success);
    icon.classList.toggle('is-error', !success);
    items.replaceChildren();
    for (const line of added) {
        const item = document.createElement('li');
        item.textContent = line.name + ' · ' + line.variant + ' ×' + line.quantity;
        items.append(item);
    }
    for (const line of skipped) {
        const item = document.createElement('li');
        item.className = 'lumi-reorder-skipped';
        item.textContent = line.name + ' · ' + line.variant + ' ×' + line.quantity + ' · ' + line.reason + ', chưa thêm';
        items.append(item);
    }
    items.hidden = !items.children.length;
    note.hidden = !success;
    cartLink.hidden = !success;
    dismiss.textContent = success ? 'Ở lại trang' : 'Đóng';
    resultPanel.hidden = false;
    resultPanel.focus({ preventScroll: true });
}

function closeResult() {
    resultPanel.hidden = true;
    trigger?.focus({ preventScroll: true });
}

dismiss.addEventListener('click', closeResult);
resultPanel.addEventListener('keydown', event => {
    if (event.key === 'Escape') closeResult();
});

document.addEventListener('submit', async event => {
    const form = event.target;
    if (!(form instanceof HTMLFormElement) || !form.matches('[data-order-reorder]')) return;
    event.preventDefault();
    if (busy) return;

    trigger = form.querySelector('button');
    const spinner = trigger.querySelector('[data-reorder-icon]');
    busy = true;
    trigger.disabled = true;
    trigger.setAttribute('aria-busy', 'true');
    spinner.classList.add('fa-spin');
    resultPanel.hidden = true;
    try {
        const quote = await sendJson(form.action, form, {});
        const result = await addManyToCart(quote.added);
        const skippedInCart = result.skipped.map(entry => ({
            ...entry.line, quantity: entry.quantity, reason: entry.reason
        }));
        renderResult(result.added, [...quote.skipped, ...skippedInCart]);
    } catch (error) {
        renderResult([], [], error.status === 404 ? 'Không tìm thấy đơn hàng này.'
            : error.status ? error.message : 'Chưa mua lại được đơn hàng. Vui lòng thử lại.');
    } finally {
        busy = false;
        trigger.disabled = false;
        trigger.removeAttribute('aria-busy');
        spinner.classList.remove('fa-spin');
    }
});
