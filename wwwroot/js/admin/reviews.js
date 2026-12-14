const root = document.querySelector('[data-product-reviews]');

if (root) {
    const filter = root.querySelector('[data-review-filter]');
    const confirmDialog = root.querySelector('[data-review-confirm]');
    const photoDialog = root.querySelector('[data-review-photo]');
    const largePhoto = photoDialog.querySelector('[data-review-large-image]');
    let pendingForm;
    let confirmTrigger;

    filter.addEventListener('change', event => {
        if (event.target instanceof HTMLSelectElement) filter.requestSubmit();
    });

    function toggleEditor(row, open, trigger) {
        const panel = row.querySelector('[data-review-editor]');
        const reply = row.querySelector('[data-review-reply-preview]');
        panel.hidden = !open;
        if (reply) reply.hidden = open;
        for (const button of row.querySelectorAll('[data-review-toggle]')) {
            button.setAttribute('aria-expanded', String(open));
        }
        if (open) panel.querySelector('textarea').focus();
        else trigger?.focus();
    }

    root.addEventListener('click', event => {
        if (!(event.target instanceof Element)) return;
        const toggle = event.target.closest('[data-review-toggle]');
        if (toggle) {
            const row = toggle.closest('[data-review-row]');
            toggleEditor(row, row.querySelector('[data-review-editor]').hidden, toggle);
            return;
        }

        const cancel = event.target.closest('[data-review-cancel]');
        if (cancel) {
            const row = cancel.closest('[data-review-row]');
            toggleEditor(row, false, row.querySelector('[data-review-toggle]:not(.review-inline-edit)'));
            return;
        }

        const photo = event.target.closest('[data-review-photo-link]');
        if (photo && !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey && photoDialog.showModal) {
            event.preventDefault();
            largePhoto.src = photo.href;
            largePhoto.alt = photo.querySelector('img').alt;
            photoDialog.showModal();
        }
    });

    root.addEventListener('input', event => {
        if (event.target instanceof HTMLTextAreaElement && event.target.matches('[data-review-reply-input]')) {
            event.target.form.querySelector('[data-review-count]').value = String(event.target.value.length);
        }
    });

    root.addEventListener('submit', event => {
        const form = event.target;
        if (!(form instanceof HTMLFormElement) || !form.dataset.reviewConfirmMessage) return;
        if (!confirmDialog.showModal) {
            if (!window.confirm(form.dataset.reviewConfirmMessage)) event.preventDefault();
            return;
        }
        event.preventDefault();
        pendingForm = form;
        confirmTrigger = event.submitter;
        confirmDialog.returnValue = '';
        confirmDialog.querySelector('[data-review-confirm-message]').textContent = form.dataset.reviewConfirmMessage;
        confirmDialog.showModal();
    });

    confirmDialog.addEventListener('close', () => {
        const form = pendingForm;
        pendingForm = undefined;
        if (form && confirmDialog.returnValue === 'confirm') HTMLFormElement.prototype.submit.call(form);
        else confirmTrigger?.focus();
        confirmTrigger = undefined;
    });

    photoDialog.addEventListener('close', () => {
        largePhoto.removeAttribute('src');
        largePhoto.alt = '';
    });
}
