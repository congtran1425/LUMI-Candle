(() => {
    const buttons = document.querySelectorAll('[data-password-peek]');
    const hideAll = () => buttons.forEach(button => button.hidePassword());

    buttons.forEach(button => {
        const inputId = button.getAttribute('aria-controls');
        const input = inputId ? document.getElementById(inputId) : null;
        const icon = button.querySelector('i');
        let activePointerId = null;

        if (!input || !icon) return;

        const hide = () => {
            input.type = 'password';
            button.setAttribute('aria-pressed', 'false');
            icon.classList.remove('fa-eye-slash');
            icon.classList.add('fa-eye');
            activePointerId = null;
        };

        button.hidePassword = hide;
        const reveal = () => {
            input.type = 'text';
            button.setAttribute('aria-pressed', 'true');
            icon.classList.remove('fa-eye');
            icon.classList.add('fa-eye-slash');
        };

        button.addEventListener('pointerdown', event => {
            if (event.button !== 0) return;
            event.preventDefault();
            activePointerId = event.pointerId;
            button.setPointerCapture?.(event.pointerId);
            reveal();
        });
        button.addEventListener('pointermove', event => {
            if (event.pointerId !== activePointerId) return;
            const bounds = button.getBoundingClientRect();
            if (event.clientX < bounds.left || event.clientX > bounds.right ||
                event.clientY < bounds.top || event.clientY > bounds.bottom) {
                hide();
            }
        });
        ['pointerup', 'pointerleave', 'pointercancel', 'lostpointercapture'].forEach(type => {
            button.addEventListener(type, () => hide());
        });
        button.addEventListener('contextmenu', event => event.preventDefault());

        button.addEventListener('keydown', event => {
            if (event.key !== ' ' && event.key !== 'Enter') return;
            event.preventDefault();
            if (event.repeat) return;
            reveal();
        });
        button.addEventListener('keyup', event => {
            if (event.key === ' ' || event.key === 'Enter') {
                event.preventDefault();
                hide();
            }
        });
        button.addEventListener('blur', hide);
        button.closest('form')?.addEventListener('submit', hide);
    });

    document.addEventListener('visibilitychange', () => {
        if (document.hidden) hideAll();
    });
    window.addEventListener('blur', hideAll);
})();
