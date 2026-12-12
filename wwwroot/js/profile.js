(() => {
    const view = document.querySelector('[data-profile-view]');
    const form = document.querySelector('[data-profile-form]');
    if (!view || !form) return;

    view.querySelector('[data-profile-edit]')?.addEventListener('click', () => {
        view.hidden = true;
        form.hidden = false;
        form.elements.Name.focus();
    });
})();
