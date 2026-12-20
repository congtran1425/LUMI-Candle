import { sendJson } from '../store-api.js';
import { addManyToCart } from './storage.js';
import { goToReorderedCart, renderSkippedItems } from './reorder-notice.js';

const resultPanel = document.getElementById('lumi-reorder-result');
const title = resultPanel.querySelector('[data-reorder-title]');
const items = resultPanel.querySelector('[data-reorder-items]');
const dismiss = resultPanel.querySelector('[data-reorder-dismiss]');
let trigger;
let busy = false;

function showProblem(message, skipped = []) {
    title.textContent = message;
    renderSkippedItems(items, skipped);
    items.hidden = !skipped.length;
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
    let navigating = false;
    try {
        const quote = await sendJson(form.action, form, {});
        const result = await addManyToCart(quote.added);
        const skippedInCart = result.skipped.map(entry => ({
            ...entry.line, quantity: entry.quantity, reason: entry.reason
        }));
        const skipped = [...quote.skipped, ...skippedInCart];
        const quantity = result.added.reduce((total, line) => total + line.quantity, 0);
        if (quantity > 0) {
            goToReorderedCart(resultPanel.dataset.cartUrl, { quantity, skipped });
            navigating = true;
        } else {
            showProblem('Chưa thêm được sản phẩm trong đơn này vào giỏ.', skipped);
        }
    } catch (error) {
        showProblem(error.status === 404 ? 'Không tìm thấy đơn hàng này.'
            : error.status ? error.message : 'Chưa mua lại được đơn hàng. Vui lòng thử lại.');
    } finally {
        if (!navigating) resetButton();
    }
});

function resetButton() {
    busy = false;
    if (!trigger) return;
    trigger.disabled = false;
    trigger.removeAttribute('aria-busy');
    trigger.querySelector('[data-reorder-icon]').classList.remove('fa-spin');
}

window.addEventListener('pageshow', event => {
    if (event.persisted) resetButton();
});
