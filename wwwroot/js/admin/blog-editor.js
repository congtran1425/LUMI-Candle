import { api, button, connectDialogs, debounce, el, iconButton, localImage, notice, pill, slugify,
    states, timeText, wholeNumber, wireDropHandle } from './blog-ui.js';
import { createMediaPicker, watchImageDrop } from './blog-media.js';
import { blockTypes, inlineText, newBlock, renderBlock, validLink } from './blog-editor-blocks.js';
import { formatPrice } from '../store-api.js';

const root = document.querySelector('[data-blog-editor]');
const query = selector => root.querySelector(selector);
const form = query('[data-editor-form]');
const blog = api(root, form);
const picker = createMediaPicker(root, blog);
const blocksHost = query('[data-blocks]');
const blockDialog = query('[data-block-dialog]');
const productDialog = query('[data-product-dialog]');
const previewDialog = query('[data-preview-dialog]');
const categoryDialog = query('[data-quick-category]');
const dayFormatter = new Intl.DateTimeFormat('vi-VN', {
    hour: '2-digit', minute: '2-digit', timeZone: 'Asia/Ho_Chi_Minh'
});
const editableFields = ['title', 'excerpt', 'coverAlt', 'authorName', 'slug', 'seoTitle', 'seoDescription', 'publishAt'];
const booleanFields = ['isFeatured', 'allowComments', 'showToc'];
const maxBlocks = 100;

let id = Number(root.dataset.id) || null;
let rowVersion = null;
let state = 'draft';
let cover = '';
let categories = [];
let blocks = [];
let related = [];
const products = new Map();
let activeIndex = -1;
let insertAt = 0;
let ready = false;
let conflicting = false;
let slugManual = id !== null;
let liveDate = null;
let liveDateField = '';
let revision = 0;
let savedRevision = 0;
let saving = null;
let snapshots = [];
let historyPosition = -1;
let productSelected = null;
let productRequest = 0;
let richSelection = null;

connectDialogs(root);

function categoryId() {
    return Number(form.elements.categoryId?.value) || null;
}

function fields() {
    return Object.fromEntries([...editableFields.map(key => [key, form.elements[key].value]),
        ...booleanFields.map(key => [key, form.elements[key].checked])]);
}

function snapshot() {
    return JSON.stringify({ blocks, related, cover, fields: fields(), categoryId: categoryId(), slugManual });
}

function checkpoint() {
    const current = snapshot();
    if (snapshots[historyPosition] === current) return;
    snapshots = snapshots.slice(0, historyPosition + 1);
    snapshots.push(current);
    if (snapshots.length > 60) snapshots.shift();
    historyPosition = snapshots.length - 1;
    syncHistory();
}

function syncHistory() {
    query('[data-undo]').disabled = historyPosition < 1;
    query('[data-redo]').disabled = historyPosition >= snapshots.length - 1;
}

function restore(position) {
    if (position < 0 || position >= snapshots.length) return;
    historyPosition = position;
    const value = JSON.parse(snapshots[position]);
    blocks = value.blocks;
    related = value.related;
    cover = value.cover;
    slugManual = value.slugManual;
    for (const key of editableFields) form.elements[key].value = value.fields[key];
    for (const key of booleanFields) form.elements[key].checked = value.fields[key];
    renderCategories(value.categoryId);
    render();
    syncHistory();
    changed(false);
}

const deferHistory = debounce(checkpoint, 350);
function changed(record = true) {
    revision++;
    if (record) deferHistory();
    refreshMeta();
}

function structure(run) {
    checkpoint();
    run();
    render();
    changed(false);
    checkpoint();
}

function focusBlock(index, control) {
    const target = blocksHost.querySelector('[data-block-index="' + index + '"]');
    if (!target) return;
    const next = (control && target.querySelector('[data-move="' + control + '"]:not(:disabled)')) ||
        target.querySelector('input, select, textarea, [contenteditable], button:not(:disabled)');
    next?.focus({ preventScroll: true });
    target.scrollIntoView({ block: 'nearest' });
}

function insert(index, type, data = {}) {
    if (blocks.length >= maxBlocks) {
        showError('Mỗi bài được dùng tối đa ' + maxBlocks + ' khối.');
        return;
    }
    structure(() => blocks.splice(index, 0, newBlock(type, data)));
    focusBlock(index);
}

function move(from, to, control) {
    if (from < 0 || to < 0 || from >= blocks.length || to >= blocks.length) return;
    structure(() => blocks.splice(to, 0, ...blocks.splice(from, 1)));
    focusBlock(to, control);
}

function select(index) {
    activeIndex = index;
    for (const item of blocksHost.querySelectorAll('[data-block-index]')) {
        item.classList.toggle('is-selected', Number(item.dataset.blockIndex) === index);
    }
    const selectType = query('[data-block-type]');
    if ([...selectType.options].some(option => option.value === blocks[index]?.type)) {
        selectType.value = blocks[index].type;
    }
}

function placeAfterActive() {
    return activeIndex < 0 ? blocks.length : Math.min(activeIndex + 1, blocks.length);
}

const blockActions = {
    move,
    duplicate: index => {
        if (blocks.length >= maxBlocks) { showError('Đã đạt giới hạn số khối.'); return; }
        structure(() => blocks.splice(index + 1, 0, structuredClone(blocks[index])));
        focusBlock(index + 1);
    },
    remove: index => {
        structure(() => blocks.splice(index, 1));
        if (blocks.length) focusBlock(Math.min(index, blocks.length - 1));
        else blocksHost.querySelector('button')?.focus();
    },
    select, change: changed, structure, media: picker,
    menu: index => showBlocks(index),
    products: callback => showProducts(callback),
    productName: key => products.get(key)?.name
};

function renderBlocks() {
    blocksHost.replaceChildren();
    richSelection = null;
    activeIndex = Math.min(activeIndex, blocks.length - 1);
    function gap(index) {
        const control = button('+ Thêm khối', () => showBlocks(index), 'blog-insert');
        control.setAttribute('aria-label', 'Thêm khối ở vị trí ' + (index + 1));
        watchImageDrop(control, file => picker.open(src => insert(index, 'image', { src }), file));
        return control;
    }
    blocks.forEach((block, index) => {
        blocksHost.append(gap(index), renderBlock(block, index, blocks.length, blockActions));
    });
    blocksHost.append(gap(blocks.length));
    if (activeIndex >= 0) select(activeIndex);
}

function markCover() {
    const image = query('[data-editor-cover]');
    if (cover) image.src = cover;
    else image.removeAttribute('src');
    image.alt = form.elements.coverAlt.value;
    image.hidden = !cover;
    query('[data-cover-alt]').hidden = !cover;
    query('[data-cover-clear]').hidden = !cover;
    query('[data-cover-pick]').lastChild.textContent = cover ? ' Đổi ảnh bìa' : ' Chọn ảnh bìa';
}

function showBlocks(index, widgetsOnly = false) {
    insertAt = index;
    const search = query('[data-block-search]');
    search.value = '';
    const filtered = () => renderMenu(widgetsOnly && !search.value);
    search.oninput = filtered;
    filtered();
    blockDialog.showModal();
    search.focus();
}

function renderMenu(widgetsOnly) {
    const term = slugify(query('[data-block-search]').value);
    const place = query('[data-block-menu]');
    place.replaceChildren();
    for (const group of ['Cơ bản', 'Widget LUMI']) {
        if (widgetsOnly && group === 'Cơ bản') continue;
        const choices = blockTypes.filter(item => item.group === group && slugify(item.label).includes(term));
        if (!choices.length) continue;
        const list = el('div', 'blog-block-menu');
        for (const item of choices) list.append(button(item.label, () => {
            blockDialog.close();
            insert(insertAt, item.type);
        }));
        place.append(el('h3', 'blog-label', group), list);
    }
    if (!place.childElementCount) place.append(el('p', 'blog-empty', 'Không tìm thấy loại khối.'));
}

function renderCategories(value) {
    const box = query('[data-editor-categories]');
    box.replaceChildren();
    for (const category of categories) {
        const label = el('label', 'blog-check');
        const radio = el('input', 'form-check-input');
        radio.type = 'radio';
        radio.name = 'categoryId';
        radio.value = category.id;
        radio.checked = category.id === value;
        label.append(radio, pill(category.name, category.colorKey));
        box.append(label);
    }
    if (!categories.length) box.append(el('small', '', 'Chưa có danh mục.'));
}

function productLabel(product, fallback) {
    const text = el('div');
    text.append(el('strong', '', product?.name ?? ('Sản phẩm #' + fallback)));
    if (product) {
        const price = product.price === null ? 'Chưa có giá' : formatPrice(product.price);
        text.append(el('small', 'blog-subtext', product.sku + ' · ' + price + ' · Tồn ' + product.stock));
    }
    return text;
}

function renderRelated() {
    const box = query('[data-related-products]');
    query('[data-product-count]').textContent = related.length + ' / 4';
    query('[data-add-related]').disabled = related.length >= 4;
    box.replaceChildren(...related.map((item, index) => {
        const row = el('div', 'blog-related-row');
        row.dataset.reorderItem = '';
        const grip = el('span', 'blog-grip', '⋮⋮');
        grip.title = 'Kéo để đổi thứ tự sản phẩm';
        const label = el('label', 'blog-check');
        const mention = el('input', 'form-check-input');
        mention.type = 'checkbox';
        mention.checked = item.isMentioned;
        mention.addEventListener('change', () => {
            item.isMentioned = mention.checked;
            changed();
        });
        label.append(mention, el('small', '', 'Trong bài viết'));
        const moveProduct = (from, to) => {
            if (from < 0 || to < 0 || from >= related.length || to >= related.length) return;
            structure(() => related.splice(to, 0, ...related.splice(from, 1)));
        };
        const up = iconButton('fa-arrow-up', 'Đưa sản phẩm lên', () => moveProduct(index, index - 1));
        const down = iconButton('fa-arrow-down', 'Đưa sản phẩm xuống', () => moveProduct(index, index + 1));
        up.disabled = index === 0;
        down.disabled = index === related.length - 1;
        row.append(grip, productLabel(products.get(item.productId), item.productId), label, up, down,
            iconButton('fa-xmark', 'Gỡ sản phẩm', () => structure(() => related.splice(index, 1))));
        wireDropHandle(grip, 'related-products', index, moveProduct);
        return row;
    }));
}

async function findProducts() {
    const request = ++productRequest;
    const search = query('[data-product-search]');
    const box = query('[data-product-matches]');
    try {
        const matches = await blog.get('/Products/Search?q=' + encodeURIComponent(search.value.trim()));
        if (request !== productRequest || !productDialog.open) return;
        box.replaceChildren(...(matches.length ? matches.map(product => {
            const option = button('', () => {
                products.set(product.productId, product);
                productSelected(product);
                productDialog.close();
            }, 'blog-product-option');
            const src = localImage(product.image);
            if (src) {
                const image = el('img');
                image.src = src;
                image.alt = '';
                option.append(image);
            }
            option.append(productLabel(product));
            return option;
        }) : [el('p', 'blog-empty', 'Không tìm thấy sản phẩm.')]));
    } catch (error) {
        if (request === productRequest && productDialog.open) notice(box, error.message, true);
    }
}

function showProducts(callback) {
    productSelected = callback;
    query('[data-product-search]').value = '';
    query('[data-product-matches]').replaceChildren();
    productDialog.showModal();
    findProducts();
}

function refreshMeta() {
    const headingPreview = blocks.flatMap((block, index) => block.type === 'heading' && block.data.text.trim() ?
        [{ ...block.data, index }] : []);
    const toc = query('[data-editor-toc]');
    toc.replaceChildren(...headingPreview.map(item => {
        const li = el('li', item.level === 3 ? 'is-subheading' : '');
        li.append(button(item.text, () => focusBlock(item.index), 'blog-toc-link'));
        return li;
    }));
    if (!headingPreview.length) toc.append(el('li', '', 'Thêm tiêu đề H2 hoặc H3 để tạo mục lục.'));
    const phrases = blocks.flatMap(({ type, data }) => {
        switch (type) {
            case 'paragraph': return [inlineText(data.html)];
            case 'heading':
            case 'quote': return [data.text];
            case 'image': return [data.caption];
            case 'list': return data.items.map(inlineText);
            case 'note': return [data.title, data.text];
            case 'steps': return [data.title, ...data.items.flatMap(item => [item.bold, item.text])];
            default: return [];
        }
    });
    const words = (phrases.join(' ').match(/[\p{L}\p{N}]+/gu) ?? []).length;
    query('[data-word-count]').textContent = wholeNumber.format(words) + ' từ · ' + Math.max(1, Math.ceil(words / 200)) + ' phút đọc';
    for (const [key, length] of [['seoTitle', 60], ['seoDescription', 160]]) {
        query('[data-seo-count="' + key + '"]').textContent = form.elements[key].value.length + ' / ' + length;
    }
    query('[data-seo-url]').textContent = root.dataset.public + '/' + (form.elements.slug.value || '…');
    query('[data-seo-title]').textContent = form.elements.seoTitle.value || form.elements.title.value || 'Tiêu đề bài viết';
    query('[data-seo-description]').textContent = form.elements.seoDescription.value || form.elements.excerpt.value;
    syncPublish();
}

function render() {
    markCover();
    renderBlocks();
    renderRelated();
    refreshMeta();
}

function vietnamField(date) {
    if (!date) return '';
    const shifted = new Date(Date.parse(date) + 7 * 60 * 60 * 1000);
    return shifted.toISOString().slice(0, 16);
}

function selectedDate() {
    const chosen = form.elements.publishAt.value;
    if (!chosen) return null;
    if (chosen === liveDateField && liveDate) return liveDate;
    return chosen + (chosen.length === 16 ? ':00' : '') + '+07:00';
}

function syncPublish() {
    const badge = query('[data-article-status]');
    badge.dataset.status = state;
    badge.textContent = states[state];
    const date = selectedDate();
    const scheduled = date && Date.parse(date) > Date.now();
    query('[data-publish] span').textContent = scheduled ? 'Lên lịch' : state === 'published' ? 'Cập nhật bài viết' : 'Xuất bản';
    query('[data-save="draft"]').textContent = ['published', 'scheduled'].includes(state) ? 'Chuyển về nháp' : 'Lưu nháp';
}

function dataFor(intent) {
    const date = selectedDate();
    return {
        ...fields(), categoryId: categoryId(), coverImagePath: cover, content: blocks, products: related,
        status: intent === 'publish' && date && Date.parse(date) > Date.now() ? 'scheduled' : intent === 'publish' ? 'published' : 'draft',
        publishedAt: date, rowVersion, autosave: intent === 'auto'
    };
}

function showError(message, block = null, focus = false) {
    const error = query('[data-editor-error]');
    error.hidden = !message;
    error.querySelector('p').textContent = message;
    query('[data-reload]').hidden = !conflicting;
    for (const item of blocksHost.querySelectorAll('.is-invalid')) item.classList.remove('is-invalid');
    if (block !== null) {
        blocksHost.querySelector('[data-block-index="' + block + '"]')?.classList.add('is-invalid');
        if (focus) focusBlock(block);
    } else if (message && focus) {
        error.focus();
    }
}

function initForm(data) {
    const input = data.input;
    blocks = (input.content ?? []).map(block => newBlock(block.type, block.data));
    related = input.products ?? [];
    cover = localImage(input.coverImagePath);
    rowVersion = input.rowVersion;
    state = data.status;
    liveDate = data.publishedAt;
    liveDateField = vietnamField(liveDate);
    for (const key of editableFields) form.elements[key].value = input[key] ?? '';
    form.elements.publishAt.value = vietnamField(input.publishedAt ?? liveDate);
    for (const key of booleanFields) form.elements[key].checked = input[key];
    for (const product of data.products) products.set(product.productId, product);
    renderCategories(input.categoryId);
    if (data.hasWorkingDraft) notice(query('[data-saved]'), 'Đã mở bản chỉnh sửa tự lưu.');
}

async function save(intent, force = false) {
    if (!ready || conflicting || state === 'trashed') return false;
    if (saving) {
        await saving;
        if (!force || conflicting) return false;
    }
    if (!force && revision === savedRevision) return true;
    const now = revision;
    const current = dataFor(intent);
    const previousId = id;
    const isAuto = intent === 'auto';
    const publicationFields = [form.elements.title, form.elements.coverAlt];
    if (intent === 'publish') {
        const missing = [
            !current.title.trim() && 'tiêu đề',
            !current.categoryId && 'danh mục',
            !current.coverImagePath && 'ảnh bìa',
            !current.coverAlt.trim() && 'mô tả ảnh bìa',
            !blocks.length && 'nội dung'
        ].filter(Boolean);
        if (missing.length) {
            showError('Hãy bổ sung ' + missing.join(', ') + '.', null, true);
            if (!current.title.trim()) publicationFields[0].focus();
            else if (cover && !current.coverAlt.trim()) publicationFields[1].focus();
            return false;
        }
    }
    notice(query('[data-saved]'), 'Đang lưu…');
    const job = async () => {
        try {
            const saved = await blog.send(previousId ? '/Articles/Data/' + previousId : '/Articles/Data',
                current, previousId ? 'PUT' : 'POST');
            id = saved.id;
            rowVersion = saved.input.rowVersion;
            state = saved.status;
            liveDate = saved.publishedAt;
            liveDateField = vietnamField(liveDate);
            savedRevision = now;
            if (revision === now) {
                if (!isAuto || !form.elements.slug.value || !slugManual) form.elements.slug.value = saved.input.slug;
                if (!isAuto) form.elements.publishAt.value = liveDateField;
            }
            if (id !== previousId) {
                window.history.replaceState(null, '', blog.base + '/Articles/' + id + '/Edit');
                query('h1').textContent = 'Soạn bài viết';
                document.title = 'Soạn bài viết | Quản trị LUMI Candle';
                const newLink = document.querySelector('[data-blog-nav-page="New"]');
                const listLink = document.querySelector('[data-blog-nav-page="Articles"]');
                newLink?.classList.remove('active');
                newLink?.removeAttribute('aria-current');
                listLink?.classList.add('active');
                listLink?.setAttribute('aria-current', 'page');
            }
            notice(query('[data-saved]'), (isAuto ? 'Đã tự lưu lúc ' : 'Đã lưu lúc ') + dayFormatter.format(new Date()));
            showError('');
            refreshMeta();
            return true;
        } catch (error) {
            conflicting = error.status === 409;
            notice(query('[data-saved]'), 'Chưa lưu được', true);
            showError(error.message, error.block ?? null, !isAuto);
            return false;
        }
    };
    saving = job();
    try { return await saving; }
    finally { saving = null; }
}

async function preview(mode) {
    const tab = mode === 'tab' ? window.open('about:blank', '_blank') : null;
    if (tab) tab.opener = null;
    try {
        if ((!id || revision !== savedRevision) && !await save('auto', true)) {
            tab?.close();
            return;
        }
        const { url } = await blog.send('/Articles/' + id + '/Preview');
        if (tab) {
            tab.location.href = url;
            return;
        }
        previewDialog.classList.toggle('is-mobile', mode === 'mobile');
        query('[data-preview-frame]').src = url;
        previewDialog.showModal();
    } catch (error) {
        tab?.close();
        showError(error.message, null, true);
    }
}

async function checkSlug() {
    const value = form.elements.slug.value;
    const result = query('[data-slug-status]');
    if (!value) { result.textContent = ''; return; }
    const params = new URLSearchParams({ slug: value });
    if (id) params.set('excludeId', id);
    try {
        const data = await blog.get('/Articles/Slug/Check?' + params);
        if (value === form.elements.slug.value) notice(result, data.available ? 'Đường dẫn khả dụng.' : 'Đường dẫn đã dùng hoặc không hợp lệ.', !data.available);
    } catch (error) {
        if (value === form.elements.slug.value) notice(result, error.message, true);
    }
}

function chooseCover(file = null) {
    picker.open(src => {
        checkpoint();
        cover = src;
        markCover();
        changed(false);
        checkpoint();
        form.elements.coverAlt.focus();
    }, file);
}

function format(action) {
    if (!richSelection) return;
    const { range, host } = richSelection;
    if (!host.isConnected) return;
    host.focus();
    const selection = window.getSelection();
    selection.removeAllRanges();
    selection.addRange(range);
    if (action === 'link') {
        const value = window.prompt('Địa chỉ liên kết', 'https://')?.trim();
        if (!value) return;
        if (!validLink(value)) { showError('Địa chỉ liên kết không hợp lệ.'); return; }
        if (selection.isCollapsed) {
            const anchor = el('a', '', value);
            anchor.setAttribute('href', value);
            selection.getRangeAt(0).insertNode(anchor);
            selection.collapseToEnd();
        } else {
            document.execCommand('createLink', false, value);
        }
    } else document.execCommand(action);
    host.dispatchEvent(new Event('input', { bubbles: true }));
}

document.addEventListener('selectionchange', () => {
    const selection = window.getSelection();
    const host = selection.anchorNode?.parentElement?.closest('.blog-rich-text');
    if (host && selection.rangeCount && host.contains(selection.focusNode)) {
        richSelection = { host, range: selection.getRangeAt(0).cloneRange() };
    }
});

root.querySelectorAll('[data-format]').forEach(control => {
    control.addEventListener('pointerdown', event => event.preventDefault());
    control.addEventListener('click', () => format(control.dataset.format));
});
root.querySelectorAll('[data-add-type]').forEach(control => control.addEventListener('click', () => {
    const type = control.dataset.addType;
    const active = blocks[activeIndex];
    if (type === 'heading' && active?.type === 'heading') {
        const index = activeIndex;
        structure(() => { active.data.level = Number(control.dataset.level); });
        focusBlock(index);
    } else {
        const data = control.dataset.level ? { level: Number(control.dataset.level) } : control.dataset.style ? { style: control.dataset.style } : {};
        insert(placeAfterActive(), type, data);
    }
}));
query('[data-block-type]').addEventListener('change', event => {
    const type = event.target.value;
    const active = blocks[activeIndex];
    if (!active || active.type === type) {
        if (!active) insert(blocks.length, type);
        return;
    }
    if (!['paragraph', 'heading', 'list', 'quote'].includes(active.type)) {
        insert(placeAfterActive(), type);
        return;
    }
    const index = activeIndex;
    const data = active.data;
    const plain = data.text ?? (active.type === 'list' ? data.items.map(inlineText).join(' ') : inlineText(data.html));
    const text = el('span', '', plain);
    const next = type === 'paragraph' ? { html: text.innerHTML } : type === 'list' ? { items: [text.innerHTML] } :
        { text: plain.slice(0, type === 'heading' ? 220 : 1500) };
    structure(() => { blocks[index] = newBlock(type, next); });
    focusBlock(index);
});
root.querySelectorAll('[data-align]').forEach(control => control.addEventListener('click', () => {
    const block = blocks[activeIndex];
    if (block?.type !== 'paragraph') return;
    block.data.align = control.dataset.align;
    blocksHost.querySelector('[data-block-index="' + activeIndex + '"] .blog-rich-text').dataset.align = block.data.align;
    changed();
}));
query('[data-widgets]').addEventListener('click', () => showBlocks(placeAfterActive(), true));
query('[data-cover-pick]').addEventListener('click', () => chooseCover());
query('[data-cover-clear]').addEventListener('click', () => {
    structure(() => { cover = ''; form.elements.coverAlt.value = ''; });
});
watchImageDrop(query('[data-cover-drop]'), chooseCover);
watchImageDrop(blocksHost, file => picker.open(src => insert(placeAfterActive(), 'image', { src }), file));
query('[data-undo]').addEventListener('click', () => { checkpoint(); restore(historyPosition - 1); });
query('[data-redo]').addEventListener('click', () => restore(historyPosition + 1));
query('[data-reload]').addEventListener('click', () => {
    if (window.confirm('Tải lại bài viết và bỏ các thay đổi chưa lưu trong tab này?')) {
        savedRevision = revision;
        window.location.reload();
    }
});
query('[data-preview-tab]').addEventListener('click', () => preview('tab'));
root.querySelectorAll('[data-preview-mode]').forEach(control => control.addEventListener('click', () => preview(control.dataset.previewMode)));
previewDialog.addEventListener('close', () => query('[data-preview-frame]').removeAttribute('src'));
query('[data-save="draft"]').addEventListener('click', () => {
    if (['published', 'scheduled'].includes(state) && !window.confirm('Chuyển bài về nháp sẽ gỡ bài khỏi trang công khai. Tiếp tục?')) return;
    save('draft', true);
});
form.addEventListener('submit', event => { event.preventDefault(); save('publish', true); });
const slugCheck = debounce(checkSlug);
form.addEventListener('input', event => {
    if (!event.target.name) return;
    if (event.target.name === 'slug') slugManual = !!event.target.value;
    if (event.target.name === 'title' && !slugManual) form.elements.slug.value = slugify(event.target.value);
    if (['slug', 'title'].includes(event.target.name)) slugCheck();
    if (event.target.name === 'coverAlt') query('[data-editor-cover]').alt = event.target.value;
    changed();
});
query('[data-product-search]').addEventListener('input', debounce(findProducts));
query('[data-add-related]').addEventListener('click', () => showProducts(product => {
    if (related.length >= 4 || related.some(item => item.productId === product.productId)) return;
    structure(() => related.push({ productId: product.productId, isMentioned: blocks.some(b => b.type === 'product' && b.data.productId === product.productId) }));
}));
query('[data-suggest]').addEventListener('click', async () => {
    const mentioned = [...new Set(blocks.filter(b => b.type === 'product' && b.data.productId).map(b => b.data.productId))];
    const params = new URLSearchParams();
    mentioned.forEach(key => params.append('ids', key));
    try {
        const suggestions = await blog.get('/Products/Suggestions?' + params);
        for (const product of suggestions) products.set(product.productId, product);
        structure(() => {
            related = suggestions.map(product => ({ productId: product.productId, isMentioned: mentioned.includes(product.productId) }));
        });
    } catch (error) { showError(error.message); }
});
query('[data-new-category]').addEventListener('click', () => categoryDialog.showModal());
query('[data-quick-category-form]').addEventListener('submit', async event => {
    event.preventDefault();
    const quick = event.currentTarget;
    const submit = quick.querySelector('button[type=submit]');
    submit.disabled = true;
    try {
        const added = await blog.send('/Categories/Data', Object.fromEntries(new FormData(quick)));
        categories = await blog.get('/Categories/Data');
        renderCategories(added.id);
        changed();
        quick.reset();
        notice(query('[data-quick-notice]'), '');
        categoryDialog.close();
    } catch (error) { notice(query('[data-quick-notice]'), error.message, true); }
    finally { submit.disabled = false; }
});

window.addEventListener('beforeunload', event => {
    if (revision === savedRevision) return;
    event.preventDefault();
    event.returnValue = '';
});

async function boot() {
    form.inert = true;
    try {
        const [list, article] = await Promise.all([blog.get('/Categories/Data'), id ? blog.get('/Articles/Data/' + id) : null]);
        categories = list;
        if (article) initForm(article);
        else {
            renderCategories(null);
            blocks = [newBlock('paragraph')];
        }
        render();
        checkpoint();
        if (state === 'trashed') { showError('Hãy khôi phục bài viết ở danh sách trước khi chỉnh sửa.'); return; }
        ready = true;
        form.inert = false;
        window.setInterval(() => save('auto'), 20000);
    } catch (error) { showError(error.message); }
}

boot();
