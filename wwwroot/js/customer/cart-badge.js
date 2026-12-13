import { cartTotals, watchCart } from './storage.js';

const cartCount = document.querySelector('.lumi-cart-count');
if (cartCount) {
    watchCart(cart => {
        cartCount.textContent = String(cartTotals(cart).quantity);
    });
}
