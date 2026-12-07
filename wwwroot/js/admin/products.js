import { formatPrice, readDemoData, replaceTableRows, saveDemoData, setStatus, setText, storageError } from './demo.js';

const searchInput = document.getElementById('product-search');
const categoryFilter = document.getElementById('product-filter');
const tableBody = document.getElementById('product-table-body');
const rowTemplate = document.getElementById('product-row-template').content.firstElementChild;
const addButton = document.getElementById('product-add');
const modalElement = document.getElementById('product-modal');
const productForm = document.getElementById('product-form');
const fields = productForm.elements;
const feedback = document.getElementById('product-feedback');

let data = readDemoData();
let editingProductId;

function renderProducts() {
    const keyword = searchInput.value.trim().toLowerCase();
    const category = categoryFilter.value;
    const filtered = data.products.filter(product => {
        const matchesSearch = product.name.toLowerCase().includes(keyword) || product.id.toLowerCase().includes(keyword);
        return matchesSearch && (!category || product.category === category);
    });

    const rows = filtered.map(product => {
        const row = rowTemplate.cloneNode(true);
        const [code, name, category, price, stock, status, actions] = row.cells;
        row.dataset.productId = product.id;
        code.textContent = product.id;
        name.textContent = product.name;
        category.textContent = product.category;
        price.textContent = formatPrice(product.price);
        stock.textContent = product.stock;
        setStatus(status.firstElementChild, product.status);
        actions.querySelector('[data-bs-toggle]').setAttribute('aria-label', `Sửa ${product.id}`);
        actions.querySelector('[data-delete-product]').setAttribute('aria-label', `Xóa ${product.id}`);
        return row;
    });

    replaceTableRows(tableBody, rows, 'Không tìm thấy sản phẩm phù hợp.');
    setText('product-count', `Hiển thị ${filtered.length} / ${data.products.length} sản phẩm`);
    setText('products-total', data.products.length);
    setText('products-active', data.products.filter(product => product.status === 'active').length);
    setText('products-categories', new Set(data.products.map(product => product.category)).size);
}

function setProductFeedback(message, failed = false) {
    feedback.textContent = message;
    feedback.classList.toggle('text-danger', failed);
}

searchInput.addEventListener('input', renderProducts);
categoryFilter.addEventListener('change', renderProducts);

modalElement.addEventListener('show.bs.modal', event => {
    const productId = event.relatedTarget?.closest('[data-product-id]')?.dataset.productId;
    const product = data.products.find(item => item.id === productId);
    editingProductId = product?.id;
    productForm.reset();
    fields.name.setCustomValidity('');
    setText('product-form-feedback', '');
    setText('product-modal-title', product ? 'Chỉnh sửa sản phẩm' : 'Thêm sản phẩm');

    if (product) {
        fields.name.value = product.name;
        fields.category.value = product.category;
        fields.price.value = product.price;
        fields.stock.value = product.stock;
        fields.status.value = product.status;
    }
});

modalElement.addEventListener('shown.bs.modal', () => fields.name.focus());
fields.name.addEventListener('input', () => fields.name.setCustomValidity(''));

productForm.addEventListener('submit', event => {
    event.preventDefault();
    if (!modalElement.classList.contains('show')) {
        return;
    }

    const name = fields.name.value.trim();
    if (!name) {
        fields.name.setCustomValidity('Vui lòng nhập tên sản phẩm.');
        fields.name.reportValidity();
        return;
    }

    const price = fields.price.valueAsNumber;
    const stock = fields.stock.valueAsNumber;
    if (!Number.isSafeInteger(price) || !Number.isSafeInteger(stock)) {
        setText('product-form-feedback', 'Giá bán và tồn kho phải là số nguyên hợp lệ.');
        return;
    }

    const product = {
        id: editingProductId ?? `SP${String(data.nextProductNumber).padStart(3, '0')}`,
        name,
        category: fields.category.value,
        price,
        stock,
        status: fields.status.value
    };
    const nextData = editingProductId
        ? { ...data, products: data.products.map(item => item.id === editingProductId ? product : item) }
        : { ...data, products: [...data.products, product], nextProductNumber: data.nextProductNumber + 1 };

    if (!saveDemoData(nextData)) {
        setText('product-form-feedback', storageError);
        return;
    }

    data = nextData;
    setProductFeedback(editingProductId ? 'Đã cập nhật sản phẩm mẫu.' : 'Đã thêm sản phẩm mẫu.');
    modalElement.addEventListener('hidden.bs.modal', () => addButton.focus(), { once: true });
    bootstrap.Modal.getInstance(modalElement).hide();
    renderProducts();
});

tableBody.addEventListener('click', event => {
    const button = event.target.closest('[data-delete-product]');
    if (!button) {
        return;
    }

    const productId = button.closest('tr').dataset.productId;
    const product = data.products.find(item => item.id === productId);
    if (!product || !window.confirm(`Xóa sản phẩm mẫu “${product.name}”?`)) {
        return;
    }

    const nextData = { ...data, products: data.products.filter(item => item.id !== productId) };
    if (!saveDemoData(nextData)) {
        setProductFeedback(storageError, true);
        return;
    }

    data = nextData;
    setProductFeedback('Đã xóa sản phẩm mẫu.');
    renderProducts();
    addButton.focus();
});

renderProducts();
addButton.disabled = false;
