const button = document.getElementById('receipt-copy');
const code = document.getElementById('receipt-code');
const status = document.getElementById('receipt-copy-status');

if (button && code && status && navigator.clipboard) {
    button.hidden = false;
    button.addEventListener('click', async () => {
        try {
            await navigator.clipboard.writeText(code.textContent);
            status.textContent = 'Đã sao chép mã đơn.';
            button.textContent = 'Đã sao chép';
        } catch {
            const selection = window.getSelection();
            const range = document.createRange();
            range.selectNodeContents(code);
            selection.removeAllRanges();
            selection.addRange(range);
            status.textContent = 'Mã đơn đã được chọn để sao chép.';
        }
    });
}
