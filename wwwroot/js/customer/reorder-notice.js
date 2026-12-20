const noticeKey = 'lumi-reorder-notice';

export function goToReorderedCart(cartUrl, notice) {
    try {
        sessionStorage.setItem(noticeKey, JSON.stringify(notice));
    } catch {
        // Storage can be full even after the cart itself was saved. Carry the
        // receipt on this tab's cart history entry without putting it in the URL.
        history.pushState({ reorderNotice: notice }, '', cartUrl + '#mua-lai');
        location.reload();
        return;
    }
    location.assign(cartUrl + '#mua-lai');
}

export function renderSkippedItems(list, skipped) {
    list.replaceChildren(...skipped.map(line => {
        const item = document.createElement('li');
        item.textContent = [line.name, line.variant].filter(Boolean).join(' · ') + ' ×' + line.quantity + ' — ' + line.reason;
        return item;
    }));
}

export function showReorderNotice(panel) {
    if (location.hash !== '#mua-lai') return;
    const { reorderNotice, ...previousState } = history.state ?? {};
    history.replaceState(previousState, '', location.pathname + location.search);
    let notice = reorderNotice;
    if (!notice) {
        try {
            notice = JSON.parse(sessionStorage.getItem(noticeKey));
            sessionStorage.removeItem(noticeKey);
        } catch {
            return;
        }
    }
    if (!Number.isSafeInteger(notice?.quantity) || notice.quantity < 1 || !Array.isArray(notice.skipped)) return;
    const skipped = notice.skipped.filter(line => typeof line?.name === 'string' &&
        Number.isSafeInteger(line.quantity) && line.quantity > 0 && typeof line.reason === 'string');
    panel.querySelector('[data-reorder-summary]').textContent = 'Đã thêm ' + notice.quantity + ' sản phẩm từ đơn cũ vào giỏ.';
    renderSkippedItems(panel.querySelector('[data-reorder-items]'), skipped);
    panel.querySelector('[data-reorder-omissions]').hidden = skipped.length === 0;
    panel.hidden = false;
}
