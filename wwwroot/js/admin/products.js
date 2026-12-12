import { loadJson, sendJson } from '../store-api.js';
import { formatPrice, replaceTableRows, setStatus, setText } from './ui.js';

const searchInput = document.getElementById('product-search');
const scentFilter = document.getElementById('product-filter');
const tableBody = document.getElementById('product-table-body');
const rowTemplate = document.getElementById('product-row-template').content.firstElementChild;
const addButton = document.getElementById('product-add');
const modal = document.getElementById('product-modal');
const form = document.getElementById('product-form');
const fields = form.elements;
const saveButton = form.querySelector('[type=submit]');
const reloadButton = document.getElementById('product-reload');
const variantRows = document.getElementById('product-variants');
const variantTemplate = document.getElementById('product-variant-template').content.firstElementChild;
const feedback = document.getElementById('product-feedback');
const url = form.dataset.url;
const photo = document.getElementById('product-photo');
const preview = document.getElementById('product-photo-preview');
const removePhoto = document.getElementById('product-photo-remove');
const undoPhoto = document.getElementById('product-photo-undo');
const photoStatus = document.getElementById('product-photo-status');

let data = { products: [], categories: [], scentGroups: [] };
let editingProduct;
let saving = false;
let modalReady = false;
let photoUrl;
let selectedFile;
let removingPhoto = false;

function imageUrl(path) {
    return path ? form.dataset.root + path.slice(1) : '';
}

function stagePhoto(file = null, remove = false) {
    if (!photo) return;
    if (photoUrl) URL.revokeObjectURL(photoUrl);
    selectedFile = file;
    removingPhoto = remove;
    photoUrl = file ? URL.createObjectURL(file) : null;
    const src = photoUrl || (!remove && imageUrl(editingProduct?.imagePath));
    if (src) preview.src = src;
    else preview.removeAttribute('src');
    preview.hidden = !src;
    document.getElementById('product-photo-empty').hidden = Boolean(src);
    photo.labels[0].textContent = src ? 'Thay ảnh' : 'Chọn ảnh';
    removePhoto.hidden = !src;
    undoPhoto.hidden = !file && !remove;
    photoStatus.classList.remove('text-danger');
    photoStatus.textContent = remove ? 'Ảnh sẽ được gỡ khi lưu sản phẩm.' : file?.name ?? '';
}

photo?.addEventListener('change', () => {
    const file = photo.files[0];
    if (!file) return;
    photo.value = '';
    if (!/\.(png|jpe?g|webp)$/i.test(file.name) || !file.size || file.size > 5 * 1024 * 1024) {
        stagePhoto();
        photoStatus.classList.add('text-danger');
        photoStatus.textContent = 'Chưa chọn được ảnh. Hãy chọn tệp JPG, PNG hoặc WebP tối đa 5 MB.';
        return;
    }
    stagePhoto(file);
});
preview?.addEventListener('error', () => {
    if (!selectedFile) return;
    stagePhoto();
    photoStatus.classList.add('text-danger');
    photoStatus.textContent = 'Không đọc được ảnh. Vui lòng chọn tệp khác.';
});
removePhoto?.addEventListener('click', () => stagePhoto(null, Boolean(editingProduct?.imagePath)));
undoPhoto?.addEventListener('click', () => stagePhoto());
modal.addEventListener('hidden.bs.modal', () => {
    editingProduct = null;
    stagePhoto();
});

function productBody(payload) {
    if (!selectedFile) return payload;
    const body = new FormData();
    const { variants, ...product } = payload;
    function appendFields(fields, prefix = '') {
        for (const [key, value] of Object.entries(fields)) {
            if (value != null) body.append(prefix + key, value);
        }
    }
    appendFields(product);
    variants.forEach((variant, i) => appendFields(variant, `variants[${i}].`));
    body.append('image', selectedFile);
    return body;
}

function renderProducts() {
    const keyword = searchInput.value.trim().toLocaleLowerCase('vi-VN');
    const scentId = Number(scentFilter.value);
    const filtered = data.products.filter(product => {
        const searchable = (product.sku + ' ' + product.name).toLocaleLowerCase('vi-VN');
        return searchable.includes(keyword) && (!scentId || product.scentGroupId === scentId);
    });
    const rows = filtered.map(product => {
        const row = rowTemplate.cloneNode(true);
        const [code, name, scent, price, stock, status, actions] = row.cells;
        const active = product.variants.filter(variant => variant.isActive);
        const priced = active.length ? active : product.variants;
        const lowest = priced.map(variant => BigInt(variant.price))
            .reduce((first, second) => first === null || second < first ? second : first, null);
        row.dataset.productId = product.id;
        code.textContent = product.sku;
        (name.querySelector('span') ?? name).textContent = product.name;
        const thumbnail = name.querySelector('img');
        if (thumbnail && product.imagePath) {
            thumbnail.src = imageUrl(product.imagePath);
            thumbnail.hidden = false;
        }
        scent.textContent = data.scentGroups.find(group => group.id === product.scentGroupId)?.name ?? '';
        price.textContent = lowest === null ? '—' : formatPrice(lowest);
        stock.textContent = product.variants.reduce((quantity, variant) => quantity + variant.stock, 0);
        setStatus(status.firstElementChild, product.isActive && active.length ? 'active' : 'inactive');
        actions.querySelector('[data-bs-toggle]').setAttribute('aria-label', 'Sửa ' + product.sku);
        const stop = actions.querySelector('[data-stop-product]');
        stop.hidden = !product.isActive;
        stop.setAttribute('aria-label', 'Ngừng bán ' + product.sku);
        return row;
    });

    replaceTableRows(tableBody, rows, 'Không tìm thấy sản phẩm phù hợp.');
    setText('product-count', 'Hiển thị ' + filtered.length + ' / ' + data.products.length + ' sản phẩm');
    setText('products-total', data.products.length);
    setText('products-active', data.products.filter(product => product.isActive && product.variants.some(variant => variant.isActive)).length);
    setText('products-categories', data.scentGroups.length);
}

function fillGroups(select, groups) {
    const value = select.value;
    select.replaceChildren(select.options[0], ...groups.map(group => new Option(group.name, group.id)));
    select.value = groups.some(group => String(group.id) === value) ? value : '';
}

async function loadCatalog() {
    data = await loadJson(url);
    fillGroups(scentFilter, data.scentGroups);
    fillGroups(fields.categoryId, data.categories);
    fillGroups(fields.scentGroupId, data.scentGroups);
    renderProducts();
    addButton.disabled = false;
}

function showFeedback(message, failed = false) {
    feedback.textContent = message;
    feedback.classList.toggle('text-danger', failed);
}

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
        row.querySelector('[data-variant-active]').checked = variant.isActive;
    }
    variantRows.append(row);
    updateVariantButtons();
    return row;
}

function updateLocalProduct(product) {
    const index = data.products.findIndex(item => item.id === product.id);
    if (index >= 0) {
        data.products[index] = product;
    } else {
        data.products.push(product);
    }
    renderProducts();
}

function fillForm(product) {
    editingProduct = product;
    form.reset();
    stagePhoto();
    variantRows.replaceChildren();
    reloadButton.hidden = true;
    setText('product-form-feedback', '');
    setText('product-modal-title', product ? 'Chỉnh sửa sản phẩm' : 'Thêm sản phẩm');
    if (product) {
        fields.sku.value = product.sku;
        fields.name.value = product.name;
        fields.categoryId.value = product.categoryId;
        fields.scentGroupId.value = product.scentGroupId;
        fields.description.value = product.description ?? '';
        fields.status.value = product.isActive ? 'active' : 'inactive';
        product.variants.forEach(addVariant);
    }
    if (!variantRows.children.length) {
        addVariant();
    }
}

function readVariantEdits(product) {
    const previous = new Map(product?.variants.map(variant => [variant.id, variant]));
    return [...variantRows.children].flatMap(row => {
        const id = Number(row.dataset.variantId) || null;
        const original = previous.get(id);
        const name = row.querySelector('[data-variant-name]').value.trim();
        const price = row.querySelector('[data-variant-price]').value;
        const stock = row.querySelector('[data-variant-stock]').valueAsNumber;
        const isActive = row.querySelector('[data-variant-active]').checked;
        const changedStock = !original || stock !== original.stock;
        if (original && !changedStock && name === original.name && price === original.price && isActive === original.isActive) {
            return [];
        }
        return [{ id, name, price, stock: changedStock ? stock : undefined, isActive, rowVersion: original?.rowVersion }];
    });
}

searchInput.addEventListener('input', renderProducts);
scentFilter.addEventListener('change', renderProducts);
document.getElementById('product-add-variant').addEventListener('click', () => {
    addVariant().querySelector('[data-variant-name]').focus();
});
variantRows.addEventListener('click', event => {
    const button = event.target.closest('[data-remove-variant]');
    if (button && !button.disabled) {
        button.closest('[data-variant-row]').remove();
        updateVariantButtons();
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
    const id = Number(event.relatedTarget?.closest('[data-product-id]')?.dataset.productId);
    fillForm(data.products.find(item => item.id === id));
});
modal.addEventListener('shown.bs.modal', () => {
    modalReady = true;
    saveButton.disabled = false;
    fields.name.focus();
});
modal.addEventListener('hide.bs.modal', () => {
    modalReady = false;
    saveButton.disabled = true;
});

reloadButton.addEventListener('click', async () => {
    const id = editingProduct.id;
    reloadButton.disabled = true;
    try {
        await loadCatalog();
        if (modalReady && editingProduct?.id === id) {
            const product = data.products.find(item => item.id === id);
            if (!product) {
                setText('product-form-feedback', 'Không tìm thấy sản phẩm.');
                return;
            }
            fillForm(product);
            setText('product-form-feedback', 'Đã tải lại dữ liệu. Hãy kiểm tra rồi nhập lại thay đổi cần lưu.');
            saveButton.disabled = false;
            fields.name.focus();
        }
    } catch (error) {
        setText('product-form-feedback', error.message);
    } finally {
        reloadButton.disabled = false;
    }
});

form.addEventListener('submit', async event => {
    event.preventDefault();
    if (saving || !modalReady || !reloadButton.hidden) {
        return;
    }

    const editing = editingProduct;
    const payload = {
        sku: fields.sku.value.trim(),
        name: fields.name.value.trim(),
        categoryId: Number(fields.categoryId.value),
        scentGroupId: Number(fields.scentGroupId.value),
        description: fields.description.value,
        isActive: fields.status.value === 'active',
        updatedAt: editing?.updatedAt ?? null,
        removeImage: removingPhoto,
        variants: readVariantEdits(editing)
    };

    saving = true;
    saveButton.disabled = true;
    setText('product-form-feedback', '');
    try {
        const product = await sendJson(editing ? url + '/' + editing.id : url, form, productBody(payload), editing ? 'PUT' : 'POST');
        updateLocalProduct(product);
        showFeedback(editing ? 'Đã cập nhật sản phẩm.' : 'Đã thêm sản phẩm.');
        modal.addEventListener('hidden.bs.modal', () => addButton.focus(), { once: true });
        bootstrap.Modal.getInstance(modal).hide();
    } catch (error) {
        setText('product-form-feedback', error.message);
        if (error.code === 'catalog_changed') {
            reloadButton.hidden = false;
        }
    } finally {
        saving = false;
        saveButton.disabled = !modalReady || !reloadButton.hidden;
    }
});

tableBody.addEventListener('click', async event => {
    const button = event.target.closest('[data-stop-product]');
    if (!button) {
        return;
    }
    const id = Number(button.closest('tr').dataset.productId);
    const product = data.products.find(item => item.id === id);
    if (!product?.isActive || !window.confirm('Ngừng bán “' + product.name + '”?')) {
        return;
    }
    button.disabled = true;
    try {
        updateLocalProduct(await sendJson(url + '/' + id + '/Stop', form, { updatedAt: product.updatedAt }));
        showFeedback('Đã ngừng bán sản phẩm.');
        addButton.focus();
    } catch (error) {
        showFeedback(error.message, true);
        if (error.code === 'catalog_changed') {
            await loadCatalog().catch(() => {});
        }
    } finally {
        button.disabled = false;
    }
});

loadCatalog().catch(error => showFeedback(error.message, true));
