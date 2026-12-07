const mainNav = document.getElementById('lumi-main-nav');

mainNav.addEventListener('click', event => {
    if (event.target.closest('a') && mainNav.classList.contains('show')) {
        bootstrap.Collapse.getInstance(mainNav)?.hide();
    }
});
