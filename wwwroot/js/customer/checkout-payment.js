import { loadJson } from '../store-api.js';

const screen = document.getElementById('payment-screen');
const qr = document.getElementById('payment-qr');
const qrHelp = document.getElementById('payment-qr-help');
const clock = document.getElementById('payment-clock');
const stateText = document.getElementById('payment-state');
const open = document.getElementById('payment-open');
const refreshButton = document.getElementById('payment-refresh');
const expiresAt = Date.parse(screen.dataset.expires);
const messages = {
    paid: 'Đã ghi nhận thanh toán thử qua ZaloPay Sandbox.',
    expired: 'Giao dịch đã hết hạn. Bạn có thể đặt lại đơn hàng.',
    review: 'Giao dịch đang cần đối soát. Hãy liên hệ LUMI với mã đơn bên cạnh.'
};
let state = screen.dataset.state;
let checking = false;

function renderTime() {
    const remaining = Math.max(0, Math.ceil((expiresAt - Date.now()) / 1000));
    clock.hidden = state !== 'pending' || remaining === 0;
    if (!clock.hidden) {
        const minutes = Math.floor(remaining / 60);
        const seconds = String(remaining % 60).padStart(2, '0');
        clock.textContent = 'Mã hết hạn sau ' + minutes + ':' + seconds;
    }

    if (remaining === 0) {
        qr.hidden = true;
        qrHelp.hidden = true;
        open.hidden = true;
        if (state === 'pending') {
            stateText.textContent = 'Đang đối soát giao dịch với ZaloPay.';
        }
    }
}

async function refresh() {
    if (checking || state !== 'pending') {
        return;
    }

    checking = true;
    refreshButton.disabled = true;
    try {
        const result = await loadJson(screen.dataset.statusUrl);
        state = result.state;
        const canPay = result.canPay && Date.now() < expiresAt;
        qr.hidden = !canPay || !result.hasQr;
        if (!qr.hidden && !qr.getAttribute('src')) {
            qr.src = screen.dataset.qrUrl;
        }

        qrHelp.hidden = qr.hidden;
        qrHelp.textContent = result.hasProviderQr
            ? 'Quét mã bằng ứng dụng thanh toán hỗ trợ.'
            : 'Dùng điện thoại quét mã để mở ví ZaloPay Sandbox.';
        open.hidden = !canPay || !result.orderUrl;
        if (!open.hidden) {
            open.href = result.orderUrl;
        }
        stateText.textContent = messages[state] ||
            (canPay ? 'Chờ thanh toán qua ZaloPay Sandbox.' : 'Đang đối soát giao dịch với ZaloPay.');
        refreshButton.hidden = state !== 'pending';
        renderTime();
    } catch (error) {
        stateText.textContent = 'Chưa tải được trạng thái. Hãy thử kiểm tra lại.';
    } finally {
        checking = false;
        refreshButton.disabled = false;
    }
}

refreshButton.addEventListener('click', refresh);
renderTime();
if (state === 'pending') {
    const timer = setInterval(() => {
        if (state !== 'pending') {
            clearInterval(timer);
            return;
        }
        renderTime();
    }, 1000);
    const polling = setInterval(() => {
        if (state !== 'pending') {
            clearInterval(polling);
            return;
        }
        void refresh();
    }, 5000);
}
