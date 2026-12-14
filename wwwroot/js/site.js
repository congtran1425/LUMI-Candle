const mainNav = document.getElementById('lumi-main-nav');

mainNav.addEventListener('click', event => {
    if (event.target.closest('a') && mainNav.classList.contains('show')) {
        bootstrap.Collapse.getInstance(mainNav)?.hide();
    }
});

const chatLauncher = document.querySelector('[data-customer-chat-launcher]');
if (chatLauncher) {
    const chatToggle = chatLauncher.querySelector('summary');

    chatLauncher.addEventListener('keydown', event => {
        if (event.key === 'Escape' && chatLauncher.open) {
            event.preventDefault();
            chatLauncher.open = false;
            chatToggle.focus();
        }
    });

    document.addEventListener('click', event => {
        if (chatLauncher.open && !chatLauncher.contains(event.target)) {
            chatLauncher.open = false;
        }
    });
}
