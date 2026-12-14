const priceFormat = new Intl.NumberFormat('vi-VN');

export function formatPrice(price) {
    return priceFormat.format(BigInt(price)) + 'đ';
}

export function loadJson(url) {
    return requestJson(url);
}

export function sendJson(url, form, payload, method = 'POST') {
    const multipart = payload instanceof FormData;
    return requestJson(url, {
        method,
        headers: {
            ...(!multipart && { 'Content-Type': 'application/json' }),
            RequestVerificationToken: form.elements.__RequestVerificationToken.value
        },
        body: multipart ? payload : JSON.stringify(payload)
    });
}

async function requestJson(url, options) {
    const response = await fetch(url, { cache: 'no-store', signal: AbortSignal.timeout(15000), ...options });
    const data = response.headers.get('Content-Type')?.includes('json') ? await response.json() : null;
    if (!response.ok || data === null) {
        if (response.status === 401) {
            const returnUrl = `${window.location.pathname}${window.location.search}${window.location.hash}`;
            window.location.href = `/Home/SignIn?returnUrl=${encodeURIComponent(returnUrl)}`;
        }
        const details = Object.values(data?.errors ?? {}).flat()[0];
        const fallback = response.redirected ? 'Phiên truy cập đã thay đổi. Hãy tải lại trang.' : 'Không thể xử lý yêu cầu này.';
        const error = new Error(response.status === 403 ? 'Vui lòng đăng nhập bằng tài khoản khách hàng để đặt hàng.' : response.status === 413 ? 'Tệp tải lên quá lớn.' : data?.message ?? details ?? data?.detail ?? fallback);
        error.status = response.status;
        error.code = data?.code;
        error.block = data?.block;
        throw error;
    }
    return data;
}
