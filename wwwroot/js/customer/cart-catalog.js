import { formatPrice } from './storage.js';

const normalize = value => value.trim().normalize('NFC').toLocaleLowerCase('vi-VN');

export function resolveCart(cart, catalog) {
    if (!catalog) {
        return { cart, rows: cart.map(line => ({ line })), items: null };
    }

    const productsBySku = new Map();
    const knownVariants = new Map();
    for (const product of catalog) {
        const sku = normalize(product.sku);
        productsBySku.set(sku, productsBySku.has(sku) ? null : product);
        for (const variant of product.variants) {
            knownVariants.set(variant.id, { product, variant });
        }
    }
    const resolved = new Map();
    const rows = [];

    for (const saved of cart) {
        const product = productsBySku.get(normalize(saved.sku));
        const matchingVariants = !saved.variantId && product
            ? product.variants.filter(variant => normalize(variant.name) === normalize(saved.variant))
            : [];
        const match = saved.variantId ? knownVariants.get(saved.variantId)
            : matchingVariants.length === 1 ? { product, variant: matchingVariants[0] } : null;

        if (!match) {
            rows.push({
                line: saved,
                issue: product ? 'Phân loại này không còn bán hoặc cần chọn lại.'
                    : saved.sku ? 'Sản phẩm này không còn trong danh mục đang bán.'
                        : 'Dòng này thiếu mã sản phẩm. Hãy chọn lại từ danh mục.',
                product
            });
            continue;
        }

        const { variant } = match;
        const line = cartLineForVariant(saved, match.product, variant);
        const original = saved.previousPrice ?? saved.price;
        line.previousPrice = original === line.price ? null : original;
        const existing = resolved.get(variant.id);
        if (existing) {
            existing.line.quantity += line.quantity;
            existing.line.previousPrice ??= line.previousPrice;
        } else {
            const row = { line, stock: variant.stock, promotion: variant.promotionKind };
            resolved.set(variant.id, row);
            rows.push(row);
        }
    }

    for (const row of resolved.values()) {
        if (row.line.quantity > row.stock) {
            row.issue = row.stock === 0 ? 'Phân loại này đã hết hàng.' : 'Chỉ còn ' + row.stock + ' sản phẩm. Hãy giảm số lượng.';
            const product = knownVariants.get(row.line.variantId).product;
            if (product.variants.some(variant => variant.id !== row.line.variantId && variant.stock > 0)) {
                row.product = product;
            }
        }
    }

    const items = rows.length && rows.every(row => !row.issue) ? rows.map(({ line }) => ({
        variantId: line.variantId,
        quantity: line.quantity,
        expectedUnitPrice: line.price
    })) : null;
    return { cart: rows.map(row => row.line), rows, items };
}

export function cartLineForVariant(line, product, variant) {
    return {
        ...line,
        id: product.id,
        variantId: variant.id,
        sku: product.sku,
        image: variant.image ?? product.image ?? line.image,
        name: product.name,
        variant: variant.name,
        price: variant.price,
        previousPrice: null
    };
}

export function showLineStatus(element, { line, issue }) {
    const priceChange = line.previousPrice && line.previousPrice !== line.price
        ? 'Giá đã đổi từ ' + formatPrice(line.previousPrice) + ' thành ' + formatPrice(line.price) + '.'
        : '';
    element.textContent = [issue, priceChange].filter(Boolean).join(' ');
    element.hidden = !element.textContent;
}
