import { cartTotals, clearCart, watchCart } from './storage.js';

const cartCount = document.querySelector('.lumi-cart-count');
if (cartCount) {
    if (cartCount.dataset.signedIn === 'true') {
        watchCart(cart => {
            cartCount.textContent = String(cartTotals(cart).quantity);
        });
    } else {
        cartCount.textContent = '0';
    }
}

document.querySelector('[data-sign-out-form]')?.addEventListener('submit', clearCart);
