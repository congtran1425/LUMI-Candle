const root = document.getElementById('home-promotions');
let refreshing = false;

function setCampaign(button) {
    root.querySelectorAll('[aria-controls^="lumi-campaign-"]').forEach(item => {
        item.setAttribute('aria-pressed', String(item === button));
    });
    root.querySelectorAll('[data-flash-campaign]').forEach(campaign => {
        campaign.hidden = campaign.id !== button.getAttribute('aria-controls');
    });
}

root?.addEventListener('click', event => {
    const button = event.target.closest('[aria-controls^="lumi-campaign-"]');
    if (button) setCampaign(button);
});

async function refresh() {
    if (refreshing) return;
    refreshing = true;
    try {
        const response = await fetch(root.dataset.refreshUrl, { credentials: 'same-origin', cache: 'no-store' });
        if (!response.ok) return;
        const fragment = new DOMParser().parseFromString(await response.text(), 'text/html');
        root.replaceChildren(...fragment.body.children);
    } catch {
        // Retry with the next periodic refresh while the page is open.
    } finally {
        setTimeout(() => { refreshing = false; }, 6000);
    }
}

function tick() {
    let expired = false;
    for (const timer of root.querySelectorAll('[data-offer-until]')) {
        const seconds = Math.max(0, Math.ceil((Date.parse(timer.dataset.offerUntil) - Date.now()) / 1000));
        const parts = [Math.floor(seconds / 3600), Math.floor(seconds / 60) % 60, seconds % 60];
        timer.textContent = parts.map(part => String(part).padStart(2, '0')).join(' : ');
        expired ||= seconds === 0;
    }
    if (expired) void refresh();
}

if (root?.querySelector('[data-offer-until]')) {
    tick();
    setInterval(tick, 1000);
}
