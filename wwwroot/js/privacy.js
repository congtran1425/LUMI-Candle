const customerPolicies = document.getElementById('customer-policies');

function openLinkedPolicy() {
    const target = document.getElementById(window.location.hash.slice(1));

    if (target instanceof HTMLDetailsElement && customerPolicies.contains(target)) {
        target.open = true;
        target.scrollIntoView({ block: 'start' });
    }
}

openLinkedPolicy();
window.addEventListener('hashchange', openLinkedPolicy);
document.addEventListener('click', event => {
    const link = event.target.closest('a[href*="#"]');
    if (link?.href === window.location.href) {
        openLinkedPolicy();
    }
});
