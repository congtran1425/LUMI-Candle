const dialog = document.getElementById('lumi-order-cancel-dialog');
let requestedForm = null;

document.addEventListener('submit', event => {
    const form = event.target;
    if (!(form instanceof HTMLFormElement) || !form.matches('[data-order-cancel]')) return;
    if (form === requestedForm) {
        requestedForm = null;
        return;
    }

    event.preventDefault();
    if (!dialog || typeof dialog.showModal !== 'function') {
        if (window.confirm('Bạn chắc chắn muốn hủy đơn này?')) HTMLFormElement.prototype.submit.call(form);
        return;
    }
    requestedForm = form;
    dialog.returnValue = '';
    dialog.showModal();
});

dialog?.addEventListener('close', () => {
    const form = requestedForm;
    if (dialog.returnValue === 'cancel' && form) {
        form.requestSubmit();
    } else {
        requestedForm = null;
    }
});

document.querySelectorAll('[data-order-copy]').forEach(button => {
    button.hidden = false;
    button.addEventListener('click', async () => {
        const code = document.getElementById(button.dataset.orderCopy);
        if (!code) return;
        const status = document.getElementById('lumi-order-copy-status');
        try {
            await navigator.clipboard.writeText(button.dataset.orderCode);
            status.textContent = 'Đã sao chép mã đơn.';
        } catch {
            const range = document.createRange();
            code.textContent = button.dataset.orderCode;
            range.selectNodeContents(code);
            const selection = window.getSelection();
            selection.removeAllRanges();
            selection.addRange(range);
            status.textContent = 'Mã đơn đã được chọn. Bạn có thể sao chép.';
        }
    });
});
