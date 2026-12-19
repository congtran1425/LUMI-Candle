import { formatPrice, sendJson } from '../store-api.js';

export function createPromotionQuote(url, form, render) {
    let currentKey;
    let current;
    let revision = 0;
    const quote = (items, phone) => {
        if (!url || !items?.length) {
            if (currentKey !== undefined) revision++;
            currentKey = undefined;
            current = undefined;
            return undefined;
        }

        const key = JSON.stringify([phone, items]);
        if (key === currentKey) return current;
        currentKey = key;
        const requestRevision = ++revision;
        current = { loading: true };
        void sendJson(url, form, { items, phone: phone || null }).then(result => {
            if (requestRevision !== revision) return;
            const byVariant = new Map();
            for (const line of result.lines) {
                if (!byVariant.has(line.variantId)) byVariant.set(line.variantId, []);
                byVariant.get(line.variantId).push(line);
            }
            current = {
                subtotal: BigInt(result.subtotal), lines: result.lines, byVariant,
                savings: result.lines.reduce((total, line) =>
                    total + (BigInt(line.originalPrice) - BigInt(line.unitPrice)) * BigInt(line.quantity), 0n)
            };
            render();
        }).catch(error => {
            if (requestRevision !== revision) return;
            current = { error };
            render();
        });
        return current;
    };
    return { quote, reset() { revision++; currentKey = undefined; current = undefined; } };
}

export function displayPromotionLine(target, lines, fallback, suffix = '') {
    if (!lines?.some(line => line.promotionId)) {
        const price = lines?.[0]?.unitPrice ?? fallback;
        target.textContent = formatPrice(price) + suffix;
        return;
    }
    target.replaceChildren();
    for (const [index, line] of lines.entries()) {
        if (index !== 0) target.append(' + ');
        const price = document.createElement('strong');
        price.textContent = (lines.length > 1 ? line.quantity + ' × ' : '') + formatPrice(line.unitPrice);
        if (line.promotionId) price.className = 'lumi-order-promotion';
        target.append(price);
        if (BigInt(line.unitPrice) < BigInt(line.originalPrice)) {
            const original = document.createElement('del');
            original.textContent = formatPrice(line.originalPrice);
            target.append(' ', original);
        }
    }
}

export function promotionLineTotal(lines) {
    return lines?.reduce((total, line) => total + BigInt(line.unitPrice) * BigInt(line.quantity), 0n);
}
