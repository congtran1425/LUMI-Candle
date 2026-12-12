(() => {
    const forgotButton = document.querySelector('[data-auth-forgot]');
    const feedback = document.querySelector('[data-auth-feedback]');

    forgotButton.addEventListener('click', () => {
        feedback.hidden = false;
    });
})();
