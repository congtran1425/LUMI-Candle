(() => {
    const peekDuration = 3000;
    const hideControls = [];

    document.querySelectorAll('[data-password-peek]').forEach(button => {
        const input = document.getElementById(button.getAttribute('aria-controls'));
        const icon = button.querySelector('i');
        if (!input || !icon) return;

        let pointerId = null;
        let heldKey = null;
        let previewTimer;

        function show(visible) {
            input.type = visible ? 'text' : 'password';
            button.setAttribute('aria-pressed', String(visible));
            icon.classList.toggle('fa-eye', !visible);
            icon.classList.toggle('fa-eye-slash', visible);
        }

        function hide() {
            clearTimeout(previewTimer);
            pointerId = null;
            heldKey = null;
            show(false);
        }

        hideControls.push(hide);

        button.addEventListener('pointerdown', event => {
            if (event.button !== 0 || !event.isPrimary || pointerId !== null) return;
            event.preventDefault();
            hide();
            pointerId = event.pointerId;
            button.setPointerCapture(event.pointerId);
            show(true);
        });

        button.addEventListener('pointermove', event => {
            if (event.pointerId !== pointerId) return;
            const { left, right, top, bottom } = button.getBoundingClientRect();
            if (event.clientX < left || event.clientX > right || event.clientY < top || event.clientY > bottom)
                hide();
        });

        for (const type of ['pointerup', 'pointerleave', 'pointercancel', 'lostpointercapture']) {
            button.addEventListener(type, event => {
                if (event.pointerId === pointerId) hide();
            });
        }

        button.addEventListener('contextmenu', event => event.preventDefault());
        button.addEventListener('keydown', event => {
            if (event.key !== ' ' && event.key !== 'Enter') return;
            event.preventDefault();
            if (event.repeat || heldKey !== null || pointerId !== null) return;
            hide();
            heldKey = event.key;
            show(true);
        });

        button.addEventListener('keyup', event => {
            if (event.key !== ' ' && event.key !== 'Enter') return;
            event.preventDefault();
            if (event.key === heldKey) hide();
        });

        button.addEventListener('click', event => {
            // Some assistive tools activate the button without a key or pointer hold.
            if (event.detail !== 0 || pointerId !== null || heldKey !== null) return;
            if (input.type === 'text') {
                hide();
                return;
            }
            show(true);
            previewTimer = setTimeout(hide, peekDuration);
        });

        button.addEventListener('blur', hide);
        button.closest('form')?.addEventListener('submit', hide);
    });

    function hideAll() {
        hideControls.forEach(hide => hide());
    }

    document.addEventListener('keydown', event => {
        if (event.key === 'Escape') hideAll();
    });
    document.addEventListener('visibilitychange', () => {
        if (document.hidden) hideAll();
    });
    window.addEventListener('blur', hideAll);
    window.addEventListener('pagehide', hideAll);
})();
