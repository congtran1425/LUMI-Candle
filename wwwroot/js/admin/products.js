import { sendJson } from '../store-api.js';
import { setText } from './ui.js';
import { bindProductGallery } from '../product-gallery.js';
import { createImageLibrary } from './product-images.js';

const editingProduct = JSON.parse(document.getElementById('product-current').textContent);
const savedKey = 'lumi.admin.savedProduct';
try {
    if (editingProduct && sessionStorage.getItem(savedKey) === String(editingProduct.id)) {
        setText('product-feedback', 'Đã lưu sản phẩm.');
        setTimeout(() => setText('product-feedback', ''), 3000);
    }
    sessionStorage.removeItem(savedKey);
} catch {
    // Storage is optional for the one-time success message.
}

const tools = document.getElementById('product-tools');
if (tools) {
    const searchInput = document.getElementById('product-search');
    const scentFilter = document.getElementById('product-filter');
    const cards = document.querySelectorAll('#catalog-grid .catalog-card');

    function filterCards() {
        const keyword = searchInput.value.trim().toLocaleLowerCase('vi-VN');
        let visible = 0;
        for (const card of cards) {
            card.hidden = !card.dataset.search.toLocaleLowerCase('vi-VN').includes(keyword)
                || (scentFilter.value !== '' && card.dataset.scentId !== scentFilter.value);
            if (!card.hidden) visible++;
        }
        if (cards.length) document.getElementById('product-empty').hidden = visible > 0;
    }

    tools.addEventListener('shown.bs.collapse', () => searchInput.focus());
    tools.addEventListener('hide.bs.collapse', () => {
        searchInput.value = '';
        scentFilter.value = '';
        filterCards();
    });
    searchInput.addEventListener('input', filterCards);
    scentFilter.addEventListener('change', filterCards);
}

bindProductGallery();

const modal = document.getElementById('product-modal');
const form = document.getElementById('product-form');
const fields = form.elements;
const saveButton = form.querySelector('[type=submit]');
const reloadButton = document.getElementById('product-reload');
const variantRows = document.getElementById('product-variants');
const variantTemplate = document.getElementById('product-variant-template').content.firstElementChild;
const url = form.dataset.url;
let saving = false;
let modalReady = false;
const preview = document.getElementById('product-photo-preview');
const coverPicker = document.getElementById('cover-image-picker');
const library = createImageLibrary(form, variantRows, setImage);

function imageUrl(path) {
    return form.dataset.root + path.slice(1);
}

function syncCover() {
    const rows = [...variantRows.children];
    const isActive = row => row.querySelector('[data-variant-active]').checked;
    const hasActive = rows.some(isActive);
    let first;
    for (const row of rows) {
        const radio = row.querySelector('[data-variant-cover]');
        radio.disabled = !row.dataset.imagePath || (hasActive && !isActive(row));
        if (radio.disabled) radio.checked = false;
        else first ??= radio;
    }
    if (!variantRows.querySelector('[data-variant-cover]:checked') && first) first.checked = true;
    const row = variantRows.querySelector('[data-variant-cover]:checked')?.closest('[data-variant-row]');
    const path = row?.dataset.imagePath;
    preview.hidden = !path;
    document.getElementById('product-photo-empty').hidden = Boolean(path);
    if (path) preview.src = imageUrl(path);
    else preview.removeAttribute('src');
    const variantName = row?.querySelector('[data-variant-name]').value.trim();
    setText('cover-name', row ? (variantName || 'Biến thể mới') : 'Chọn ảnh cho biến thể đầu tiên.');
    coverPicker.textContent = row ? 'Thay ảnh' : 'Chọn ảnh';
}

function setImage(row, path) {
    if (reloadButton.hidden) setText('product-form-feedback', '');
    row.dataset.imagePath = path || '';
    const thumbnail = row.querySelector('.variant-image');
    const image = thumbnail.querySelector('img');
    if (path) image.src = imageUrl(path);
    else image.removeAttribute('src');
    image.hidden = !path;
    thumbnail.querySelector('i').hidden = Boolean(path);
    row.querySelector('.btn[data-pick-image]').textContent = path ? 'Thay ảnh' : 'Chọn ảnh';
    row.querySelector('[data-clear-image]').hidden = !path;
    row.querySelector('[data-undo-image]').hidden = row.dataset.imagePath === row.dataset.originalImage;
    syncCover();
}

coverPicker.addEventListener('click', () => {
    const target = variantRows.querySelector('[data-variant-active]:checked');
    const cover = variantRows.querySelector('[data-variant-cover]:checked');
    library.open((cover ?? target)?.closest('[data-variant-row]') ?? variantRows.firstElementChild);
});

variantRows.addEventListener('input', event => {
    if (event.target.matches('[data-variant-name], [data-variant-active], [data-variant-cover]')) syncCover();
});

function updateVariantButtons() {
    for (const row of variantRows.children) {
        const button = row.querySelector('[data-remove-variant]');
        button.hidden = Boolean(row.dataset.variantId);
        button.disabled = variantRows.children.length === 1;
    }
}

function addVariant(variant) {
    const row = variantTemplate.cloneNode(true);
    if (variant) {
        row.dataset.variantId = variant.id;
        row.querySelector('[data-variant-name]').value = variant.name;
        row.querySelector('[data-variant-price]').value = variant.price;
        row.querySelector('[data-variant-stock]').value = variant.stock;
        row.querySelector('[data-variant-weight]').value = variant.weightGrams ?? '';
        row.querySelector('[data-variant-wick]').value = variant.wickType ?? '';
        row.querySelector('[data-variant-active]').checked = variant.isActive;
    }
    row.dataset.originalImage = variant?.imagePath ?? '';
    row.querySelector('[data-variant-cover]').checked = variant?.isCover ?? false;
    variantRows.append(row);
    setImage(row, variant?.imagePath);
    updateVariantButtons();
    return row;
}

function fillForm(product) {
    form.reset();
    variantRows.replaceChildren();
    reloadButton.hidden = true;
    setText('product-form-feedback', '');
    if (product) {
        fields.sku.value = product.sku;
        fields.name.value = product.name;
        fields.categoryId.value = product.categoryId;
        fields.scentGroupId.value = product.scentGroupId;
        fields.description.value = product.description ?? '';
        fields.topNotes.value = product.notes.top ?? '';
        fields.heartNotes.value = product.notes.heart ?? '';
        fields.baseNotes.value = product.notes.base ?? '';
        fields.status.value = product.isActive ? 'active' : 'inactive';
        product.variants.forEach(addVariant);
        const cover = product.variants.find(v => v.isCover);
        if (cover) variantRows.querySelector('[data-variant-id="' + cover.id + '"] [data-variant-cover]').checked = true;
    }
    if (!variantRows.children.length) {
        addVariant();
    }
    syncCover();
}

function readVariantEdits(product) {
    const previous = new Map(product?.variants.map(variant => [variant.id, variant]));
    return [...variantRows.children].flatMap(row => {
        const id = Number(row.dataset.variantId) || null;
        const original = previous.get(id);
        const name = row.querySelector('[data-variant-name]').value.trim();
        const price = row.querySelector('[data-variant-price]').value;
        const stock = row.querySelector('[data-variant-stock]').valueAsNumber;
        const weight = row.querySelector('[data-variant-weight]');
        const weightGrams = weight.value === '' ? null : weight.valueAsNumber;
        const wickType = row.querySelector('[data-variant-wick]').value || null;
        const isActive = row.querySelector('[data-variant-active]').checked;
        const imagePath = row.dataset.imagePath || null;
        const isCover = row.querySelector('[data-variant-cover]').checked;
        const changedStock = !original || stock !== original.stock;
        const changedImage = imagePath !== original?.imagePath || isCover !== original?.isCover;
        const changedAttributes = weightGrams !== (original?.weightGrams ?? null) || wickType !== (original?.wickType ?? null);
        if (original && !changedStock && !changedImage && !changedAttributes &&
            name === original.name && price === original.price && isActive === original.isActive) {
            return [];
        }
        return [{
            id, name, price, stock: changedStock ? stock : undefined, isActive, rowVersion: original?.rowVersion,
            weightGrams, wickType, imagePath, isCover, removeImage: Boolean(original?.imagePath && !imagePath)
        }];
    });
}

document.getElementById('product-add-variant').addEventListener('click', () => {
    addVariant().querySelector('[data-variant-name]').focus();
});
variantRows.addEventListener('click', event => {
    const row = event.target.closest('[data-variant-row]');
    if (!row) return;
    if (event.target.closest('[data-pick-image]')) {
        library.open(row);
    } else if (event.target.closest('[data-clear-image], [data-undo-image]')) {
        setImage(row, event.target.closest('[data-undo-image]') ? row.dataset.originalImage : null);
        row.querySelector('[data-pick-image]').focus();
    } else if (event.target.closest('[data-remove-variant]:enabled') && !row.dataset.variantId) {
        row.remove();
        updateVariantButtons();
        syncCover();
        document.getElementById('product-add-variant').focus();
    }
});

modal.addEventListener('show.bs.modal', event => {
    if (saving) {
        event.preventDefault();
        return;
    }
    modalReady = false;
    saveButton.disabled = true;
    if (event.relatedTarget?.id === 'product-library-open') {
        variantRows.replaceChildren();
        library.open();
    } else {
        fillForm(editingProduct);
        form.querySelector('.modal-body').scrollTop = 0;
    }
});
modal.addEventListener('shown.bs.modal', () => {
    if (form.hidden) return;
    modalReady = true;
    saveButton.disabled = false;
    fields.name.focus({ preventScroll: true });
});
modal.addEventListener('hide.bs.modal', event => {
    if (event.defaultPrevented) return;
    if (saving) {
        event.preventDefault();
        return;
    }
    modalReady = false;
    saveButton.disabled = true;
});

reloadButton.addEventListener('click', () => location.reload());

form.addEventListener('submit', async event => {
    event.preventDefault();
    if (saving || form.hidden || !modalReady || !reloadButton.hidden) {
        return;
    }

    for (const row of variantRows.children) {
        if (!row.dataset.imagePath && row.querySelector('[data-variant-active]').checked) {
            setText('product-form-feedback', 'Hãy chọn ảnh cho từng biến thể đang bán.');
            row.querySelector('[data-pick-image]').focus();
            return;
        }
    }

    const payload = {
        sku: fields.sku.value.trim(),
        name: fields.name.value.trim(),
        categoryId: Number(fields.categoryId.value),
        scentGroupId: Number(fields.scentGroupId.value),
        description: fields.description.value.trim(),
        notes: {
            top: fields.topNotes.value.trim(),
            heart: fields.heartNotes.value.trim(),
            base: fields.baseNotes.value.trim()
        },
        isActive: fields.status.value === 'active',
        updatedAt: editingProduct?.updatedAt ?? null,
        variants: readVariantEdits(editingProduct)
    };

    saving = true;
    saveButton.disabled = true;
    setText('product-form-feedback', '');
    try {
        const endpoint = editingProduct ? url + '/' + editingProduct.id : url;
        const product = await sendJson(endpoint, form, payload, editingProduct ? 'PUT' : 'POST');
        try {
            sessionStorage.setItem(savedKey, product.id);
        } catch {
            // A blocked storage API must not interrupt navigation after saving.
        }
        const detailUrl = form.dataset.listUrl + '/' + product.id;
        if (editingProduct) location.replace(detailUrl);
        else location.assign(detailUrl);
    } catch (error) {
        setText('product-form-feedback', error.message);
        reloadButton.hidden = error.code !== 'catalog_changed';
        saving = false;
        saveButton.disabled = !reloadButton.hidden;
    }
});
