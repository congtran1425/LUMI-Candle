import { loadJson } from '../store-api.js';

const screen = document.getElementById('payment-screen');
const qr = document.getElementById('payment-qr');
const qrHelp = document.getElementById('payment-qr-help');
const clock = document.getElementById('payment-clock');
const stateText = document.getElementById('payment-state');
const open = document.getElementById('payment-open');
const refreshButton = document.getElementById('payment-refresh');
const waiting = document.getElementById('payment-waiting');
const success = document.getElementById('payment-success');
const successTitle = document.getElementById('payment-success-title');
const expiresAt = Date.parse(screen.dataset.expires);
const pollDelay = 1800;
const pendingMessage = 'Chờ thanh toán qua ZaloPay Sandbox.';
const reconcilingMessage = 'Đang đối soát giao dịch với ZaloPay.';
const messages = {
    expired: 'Giao dịch đã hết hạn. Bạn có thể đặt lại đơn hàng.',
    review: 'Giao dịch đang cần đối soát. Hãy liên hệ LUMI với mã đơn bên cạnh.'
};
let state = screen.dataset.state;
let checking = false;
let poll;
let errors = 0;
let clockTimer;

function showStatus(message) {
    if (stateText.textContent !== message) stateText.textContent = message;
}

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
        if (state === 'pending' && errors === 0) showStatus(reconcilingMessage);
    }
}

function showSuccess() {
    waiting.hidden = true;
    success.hidden = false;
    document.title = successTitle.textContent + ' | LUMI Candle';
    successTitle.focus({ preventScroll: true });
    successTitle.scrollIntoView({ block: 'nearest' });
}

async function refresh() {
    if (checking || state !== 'pending' || document.hidden) return;

    clearTimeout(poll);
    checking = true;
    refreshButton.setAttribute('aria-busy', 'true');
    try {
        const result = await loadJson(screen.dataset.statusUrl);
        errors = 0;
        state = result.state;
        screen.dataset.state = state;
        if (state === 'paid') {
            showSuccess();
            return;
        }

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
        showStatus(messages[state] || (canPay ? pendingMessage : reconcilingMessage));
        refreshButton.hidden = state !== 'pending';
        renderTime();
    } catch {
        errors += 1;
        showStatus('Kết nối đang gián đoạn. LUMI sẽ tự kiểm tra lại trạng thái.');
    } finally {
        checking = false;
        refreshButton.removeAttribute('aria-busy');
        if (state !== 'pending') {
            clearInterval(clockTimer);
        } else if (!document.hidden) {
            const delay = errors ? Math.min(12000, 2500 * 2 ** (errors - 1)) : pollDelay;
            poll = setTimeout(refresh, delay);
        }
    }
}

if (state === 'pending') {
    refreshButton.addEventListener('click', refresh);
    window.addEventListener('focus', refresh);
    window.addEventListener('pageshow', event => {
        if (event.persisted) void refresh();
    });
    document.addEventListener('visibilitychange', () => {
        if (document.hidden) {
            clearTimeout(poll);
        } else {
            void refresh();
        }
    });
    renderTime();
    clockTimer = setInterval(renderTime, 1000);
    void refresh();
}
