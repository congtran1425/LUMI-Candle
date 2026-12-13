import { api, button, connectDialogs, debounce, el, glyph, iconButton, localImage, notice, pill, slugify,
    states, wholeNumber, wireDropHandle } from './blog-ui.js';
import { createMediaPicker, watchImageDrop } from './blog-media.js';
import { blockCaption, blockTypes, inlineText, newBlock, renderBlock, validLink } from './blog-editor-blocks.js';
import { dragHandle, dropAt, moveAcrossBoundary, rowBoundary } from './blog-block-drag.js';
import { createBlockInserter } from './blog-block-inserter.js';
import { createCoverCrop } from './blog-cover-crop.js';
import { anchoredPanel, menuNavigation } from './blog-popover.js';
import { formatPrice } from '../store-api.js';

const root = document.querySelector('[data-blog-editor]');
const query = selector => root.querySelector(selector);
const form = query('[data-editor-form]');
const blog = api(root, form);
const picker = createMediaPicker(root, blog);
const blocksHost = query('[data-blocks]');
const outline = query('[data-outline]');
const outlineList = query('[data-outline-list]');
const moveDialog = query('[data-move-dialog]');
const unpublishDialog = query('[data-unpublish-dialog]');
const linkDialog = query('[data-link-dialog]');
const coverCrop = createCoverCrop(query('[data-crop-dialog]'), blog, src => setCover(src));
const blockMenu = anchoredPanel(root, 'blog-block-actions', 'blog-action-menu');
const inserter = createBlockInserter(root, blockTypes, (index, type, replace) => insert(index, type, {}, replace), pickImage);
blockMenu.panel.setAttribute('role', 'menu');
blockMenu.panel.setAttribute('aria-label', 'Thao tác với khối');
menuNavigation(blockMenu.panel, blockMenu.close);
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
let moveSource = -1;
let linkSelection = null;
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
const topBar = query('.blog-editor-top');
const stickyOffset = new ResizeObserver(() =>
    root.style.setProperty('--blog-editor-sticky-offset', (topBar.offsetHeight + 14) + 'px'));
stickyOffset.observe(topBar);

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
    blockMenu.close();
    inserter.close();
    run();
    render();
    changed(false);
    checkpoint();
}

function blockAt(index) {
    return blocksHost.querySelector('[data-block-index="' + index + '"]');
}

function focusBlock(index, control) {
    const target = blockAt(index);
    if (!target) return;
    select(index);
    const next = (control && target.querySelector('[data-move="' + control + '"]:not(:disabled)')) ||
        target.querySelector('[data-primary-field], [data-sub-add]:not(:disabled)') || target;
    next.focus({ preventScroll: true });
    target.scrollIntoView({ block: 'nearest' });
}

function focusItem(index, offset, selector = '[data-primary-field]') {
    const target = blockAt(index);
    if (!target) return;
    select(index);
    const row = target.querySelector('[data-sub-row="' + offset + '"]');
    const next = row?.querySelector(selector) || target.querySelector('[data-sub-add]') || target;
    next?.focus({ preventScroll: true });
    row?.scrollIntoView({ block: 'nearest' });
}

function insert(index, type, data = {}, replace = false) {
    const previous = blocks[index];
    const replacesBlank = replace && previous?.type === 'paragraph' && !inlineText(previous.data.html).trim();
    if (!replacesBlank && blocks.length >= maxBlocks) {
        showError('Mỗi bài được dùng tối đa ' + maxBlocks + ' khối.', null, true);
        return;
    }
    structure(() => blocks.splice(index, Number(replacesBlank), newBlock(type, data)));
    focusBlock(index);
    announce('Đã thêm ' + blockTypes.find(kind => kind.type === type).label.toLocaleLowerCase('vi') + ' vào vị trí ' + (index + 1) + '.');
    return true;
}

function splitBlock(index, before, after) {
    if (blocks.length >= maxBlocks) return showError('Mỗi bài được dùng tối đa ' + maxBlocks + ' khối.');
    const { align } = blocks[index].data;
    structure(() => {
        blocks[index].data.html = before;
        blocks.splice(index + 1, 0, newBlock('paragraph', { html: after, align }));
    });
    focusBlock(index + 1);
}

function announce(message) {
    query('[data-editor-announcement]').textContent = message;
}

function move(from, to, control, useOutline = false) {
    if (from < 0 || to < 0 || from >= blocks.length || to >= blocks.length || from === to) return;
    structure(() => moveAcrossBoundary(blocks, from, to > from ? to + 1 : to));
    if (useOutline) {
        select(to);
        const row = outlineList.querySelector('[data-outline-index="' + to + '"]');
        (row?.querySelector('[data-outline-move="' + control + '"]:not(:disabled)') ||
            row?.querySelector('[data-outline-pick]'))?.focus({ preventScroll: true });
    } else {
        focusBlock(to, control);
    }
    announce('Đã chuyển khối từ vị trí ' + (from + 1) + ' đến ' + (to + 1) + '.');
}

function dropBlock(from, boundary) {
    move(from, boundary > from ? boundary - 1 : boundary);
}

function select(index) {
    if (activeIndex !== index) richSelection = null;
    activeIndex = index;
    for (const item of blocksHost.querySelectorAll('[data-block-index]')) {
        item.classList.toggle('is-selected', Number(item.dataset.blockIndex) === index);
    }
    for (const item of outlineList.querySelectorAll('[data-outline-index]')) {
        item.querySelector('[data-outline-pick]').setAttribute('aria-current', String(Number(item.dataset.outlineIndex) === index));
    }
    const selectType = query('[data-block-type]');
    const type = blocks[index]?.type;
    selectType.value = [...selectType.options].some(option => option.value === type) ? type : '';
    const rich = type === 'paragraph' || type === 'list' || index < 0;
    for (const control of root.querySelectorAll('[data-format]')) control.disabled = !rich;
    syncFormatting();
    for (const control of root.querySelectorAll('[data-align]')) {
        const active = type === 'paragraph' && (blocks[index].data.align || 'left') === control.dataset.align;
        control.setAttribute('aria-pressed', String(active));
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
    select, change: changed, structure, media: picker, drop: dropBlock, openMenu: openBlockMenu,
    insertMenu: inserter.open, split: splitBlock, focus: focusBlock, focusItem, limit: showError,
    focusImage: (index, offset) => offset === null
        ? blockAt(index)?.querySelector('[data-image-alt]')?.focus()
        : focusItem(index, offset, '[data-image-alt]'),
    products: showProducts,
    product: key => products.get(key)
};

function renderBlocks() {
    blocksHost.classList.remove('is-reordering');
    blocksHost.replaceChildren();
    richSelection = null;
    activeIndex = Math.min(activeIndex, blocks.length - 1);
    function gap(index) {
        const slot = el('div', 'blog-insert-slot');
        const tail = index === blocks.length;
        if (tail) slot.classList.add('is-last');
        const control = button('', () => inserter.open(index, control), 'blog-insert');
        control.setAttribute('aria-haspopup', 'dialog');
        control.setAttribute('aria-expanded', 'false');
        control.setAttribute('aria-label', 'Thêm khối ở vị trí ' + (index + 1));
        control.title = 'Thêm khối';
        control.append(glyph('fa-solid fa-plus'));
        if (tail) control.append(el('span', '', 'Thêm khối'));
        watchImageDrop(slot, file => pickImage(index, false, file));
        dropAt(slot, 'article-block', () => ({ index, after: false }), dropBlock);
        slot.append(control);
        return slot;
    }
    blocks.forEach((block, index) => {
        blocksHost.append(gap(index), renderBlock(block, index, blocks.length, blockActions, blocksHost));
    });
    blocksHost.append(gap(blocks.length));
    renderOutline();
    select(activeIndex);
}

function renderOutline() {
    outlineList.classList.remove('is-reordering');
    outlineList.replaceChildren();
    for (const [index, block] of blocks.entries()) {
        const kind = blockTypes.find(item => item.type === block.type);
        const row = el('li', block.type === 'heading' && block.data.level === 3 ? 'is-subheading' : '');
        row.dataset.outlineIndex = index;
        const grip = el('span', 'blog-grip');
        grip.append(glyph('fa-solid fa-grip-vertical'));
        grip.title = 'Kéo để đổi thứ tự khối';
        const jump = button('', () => focusBlock(index), 'blog-outline-jump');
        jump.dataset.outlinePick = '';
        jump.append(glyph('fa-solid ' + kind.icon), el('span', 'blog-outline-label', blockCaption(block) || kind.label));
        const up = iconButton('fa-chevron-up', 'Đưa khối ' + (index + 1) + ' lên trong danh sách',
            () => move(index, index - 1, 'up', true));
        const down = iconButton('fa-chevron-down', 'Đưa khối ' + (index + 1) + ' xuống trong danh sách',
            () => move(index, index + 1, 'down', true));
        up.dataset.outlineMove = 'up';
        down.dataset.outlineMove = 'down';
        up.disabled = index === 0;
        down.disabled = index + 1 === blocks.length;
        row.append(grip, jump, up, down);
        outlineList.append(row);
        dragHandle(grip, row, 'article-block', index, outlineList);
        dropAt(row, 'article-block', rowBoundary(row, index), dropBlock);
    }
    if (!blocks.length) outlineList.append(el('li', 'blog-empty', 'Bài viết chưa có khối.'));
}

function openBlockMenu(index, trigger) {
    if (blockMenu.isOpen(trigger)) { blockMenu.close(true); return; }
    function action(icon, text, handler, danger = false) {
        const item = button('', () => {
            blockMenu.close(true);
            handler();
        }, 'blog-menu-item' + (danger ? ' is-danger' : ''));
        item.setAttribute('role', 'menuitem');
        item.tabIndex = -1;
        item.append(glyph('fa-solid ' + icon), el('span', '', text));
        return item;
    }
    const position = action('fa-arrows-up-down', 'Chuyển đến vị trí…', () => {
        moveSource = index;
        const input = query('[data-move-form]').elements.position;
        input.max = blocks.length;
        input.value = index + 1;
        query('[data-current-block]').textContent = 'Khối ' + (index + 1) + ' trong ' + blocks.length + ' khối.';
        moveDialog.showModal();
        input.select();
    });
    position.disabled = blocks.length < 2;
    blockMenu.panel.replaceChildren(
        action('fa-arrow-up', 'Chèn khối phía trên', () => inserter.open(index, trigger)),
        action('fa-arrow-down', 'Chèn khối phía dưới', () => inserter.open(index + 1, trigger)),
        position,
        action('fa-copy', 'Nhân bản khối', () => blockActions.duplicate(index)),
        action('fa-trash-can', 'Xóa khối', () => blockActions.remove(index), true));
    blockMenu.open(trigger, '[role="menuitem"]:not(:disabled)');
}

function markCover() {
    const image = query('[data-editor-cover]');
    if (cover) image.src = cover;
    else image.removeAttribute('src');
    image.alt = form.elements.coverAlt.value;
    image.hidden = !cover;
    query('[data-cover-alt]').hidden = !cover;
    query('[data-cover-clear]').hidden = !cover;
    query('[data-cover-crop]').hidden = !cover;
    query('[data-cover-hint]').hidden = Boolean(cover);
    query('[data-cover-drop]').classList.toggle('has-cover', Boolean(cover));
    query('[data-cover-pick] span').textContent = cover ? 'Đổi ảnh bìa' : 'Chọn ảnh bìa';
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
    if (!headingPreview.length) toc.append(el('li', 'blog-toc-placeholder', 'Thêm tiêu đề H2 hoặc H3 để tạo mục lục.'));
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
    for (const row of outlineList.querySelectorAll('[data-outline-index]')) {
        const block = blocks[Number(row.dataset.outlineIndex)];
        const label = blockTypes.find(item => item.type === block.type).label;
        row.querySelector('.blog-outline-label').textContent = blockCaption(block) || label;
        row.classList.toggle('is-subheading', block.type === 'heading' && block.data.level === 3);
    }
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
    const sidebar = query('[data-sidebar-state]');
    sidebar.textContent = states[state];
    sidebar.dataset.status = state;
    query('[data-unpublish]').hidden = !['published', 'scheduled'].includes(state);
}

function dataFor(intent) {
    const date = selectedDate();
    return {
        ...fields(), categoryId: categoryId(), coverImagePath: cover, content: blocks, products: related,
        status: intent === 'publish' && date && Date.parse(date) > Date.now() ? 'scheduled' : intent === 'publish' ? 'published' : 'draft',
        publishedAt: date, rowVersion, autosave: intent === 'auto' || intent === 'working-draft'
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
    if (data.hasWorkingDraft) notice(query('[data-saved]'), 'Đã mở bản nháp chỉnh sửa');
}

async function save(intent, force = false) {
    if (!ready || conflicting || state === 'trashed') return false;
    while (saving) {
        await saving;
        if (!force || conflicting) return false;
    }
    if (!force && revision === savedRevision) return true;
    const now = revision;
    const current = dataFor(intent);
    const previousId = id;
    const isAuto = intent === 'auto';
    const isStaged = intent === 'working-draft';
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
            if (!current.title.trim()) form.elements.title.focus();
            else if (!current.categoryId) query('[name="categoryId"]')?.focus();
            else if (!cover) query('[data-cover-pick]').focus();
            else if (!current.coverAlt.trim()) form.elements.coverAlt.focus();
            else blocksHost.querySelector('button')?.focus();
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
                if (!isAuto && !isStaged && intent === 'publish') form.elements.publishAt.value = liveDateField;
                if (intent === 'unpublish') form.elements.publishAt.value = '';
            }
            if (id !== previousId) {
                window.history.replaceState(null, '', blog.base + '/Articles/' + id + '/Edit');
                query('h1').textContent = 'Sửa bài viết';
                document.title = 'Sửa bài viết | Quản trị LUMI Candle';
                const newLink = document.querySelector('[data-blog-nav-page="New"]');
                const listLink = document.querySelector('[data-blog-nav-page="Articles"]');
                newLink?.classList.remove('active');
                newLink?.removeAttribute('aria-current');
                listLink?.classList.add('active');
                listLink?.setAttribute('aria-current', 'page');
            }
            const message = isStaged ? 'Đã lưu bản nháp chỉnh sửa' :
                (isAuto ? 'Đã tự lưu lúc ' : 'Đã lưu lúc ') + dayFormatter.format(new Date());
            notice(query('[data-saved]'), message);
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

function setCover(src) {
    const chosen = localImage(src);
    if (!chosen) return showError('Không mở được ảnh bìa.');
    checkpoint();
    cover = chosen;
    markCover();
    changed(false);
    checkpoint();
}

function pickImage(index, replace = false, file = null) {
    picker.open(src => {
        if (!insert(index, 'image', { src }, replace)) return;
        requestAnimationFrame(() => blockActions.focusImage(index, null));
    }, file);
}

function chooseCover(file = null) {
    picker.open(src => {
        setCover(src);
        requestAnimationFrame(() => form.elements.coverAlt.focus());
    }, file);
}

function containingElement(node) {
    return node instanceof Element ? node : node?.parentElement;
}

function restoreSelection({ range, host }) {
    if (!host.isConnected) return null;
    host.focus({ preventScroll: true });
    const selection = window.getSelection();
    selection.removeAllRanges();
    selection.addRange(range);
    return selection;
}

function format(action) {
    if (!richSelection) {
        const host = blockAt(activeIndex < 0 ? 0 : activeIndex)?.querySelector('.blog-rich-text');
        if (!host) return;
        const range = document.createRange();
        range.selectNodeContents(host);
        range.collapse(false);
        richSelection = { range, host };
    }
    const current = richSelection;
    if (!restoreSelection(current)) return;
    if (action === 'link') {
        const anchor = containingElement(current.range.commonAncestorContainer)?.closest('a');
        linkSelection = { ...current, anchor: current.host.contains(anchor) ? anchor : null };
        query('[data-link-form]').elements.href.value = linkSelection.anchor?.getAttribute('href') || '';
        query('[data-remove-link]').hidden = !linkSelection.anchor;
        notice(query('[data-link-notice]'), '');
        linkDialog.showModal();
        return;
    }
    document.execCommand(action);
    current.host.dispatchEvent(new Event('input', { bubbles: true }));
    syncFormatting();
}

function syncFormatting() {
    for (const control of root.querySelectorAll('[data-format]:not([data-format="link"])')) {
        control.setAttribute('aria-pressed', String(Boolean(richSelection) && document.queryCommandState(control.dataset.format)));
    }
}

query('[data-link-form]').addEventListener('submit', event => {
    event.preventDefault();
    if (!linkSelection) return;
    const value = event.currentTarget.elements.href.value.trim();
    if (!validLink(value)) {
        notice(query('[data-link-notice]'), 'Nhập một địa chỉ liên kết hợp lệ.', true);
        return;
    }
    const current = linkSelection;
    linkDialog.close();
    const selection = restoreSelection(current);
    if (!selection) return;
    if (current.anchor?.isConnected) current.anchor.setAttribute('href', value);
    else if (selection.isCollapsed) {
        const anchor = el('a', '', value);
        anchor.setAttribute('href', value);
        selection.getRangeAt(0).insertNode(anchor);
        selection.collapseToEnd();
    } else {
        document.execCommand('createLink', false, value);
    }
    current.host.dispatchEvent(new Event('input', { bubbles: true }));
});
query('[data-remove-link]').addEventListener('click', () => {
    const current = linkSelection;
    linkDialog.close();
    if (!current?.anchor?.isConnected || !restoreSelection(current)) return;
    current.anchor.replaceWith(...current.anchor.childNodes);
    current.host.dispatchEvent(new Event('input', { bubbles: true }));
});
linkDialog.addEventListener('close', () => { linkSelection = null; });
document.addEventListener('selectionchange', () => {
    const selection = window.getSelection();
    const host = containingElement(selection.anchorNode)?.closest('.blog-rich-text');
    if (host && selection.rangeCount && host.contains(selection.focusNode)) {
        richSelection = { host, range: selection.getRangeAt(0).cloneRange() };
        syncFormatting();
    }
});

root.querySelectorAll('[data-format]').forEach(control => {
    control.addEventListener('pointerdown', event => event.preventDefault());
    control.addEventListener('click', () => format(control.dataset.format));
});
function applyBlockType(type, options = {}) {
    const index = activeIndex;
    const active = blocks[index];
    if (!active || !['paragraph', 'heading', 'list', 'quote'].includes(active.type)) {
        insert(placeAfterActive(), type, options);
        return;
    }
    if (active.type === type) {
        if (!Object.keys(options).length) return;
        structure(() => Object.assign(active.data, options));
        focusBlock(index);
        return;
    }
    const { data } = active;
    const html = data.html ?? data.items?.join('<br>') ?? el('span', '', data.text).innerHTML;
    const plain = data.text ?? inlineText(html);
    let replacement;
    if (type === 'paragraph') replacement = { html };
    else if (type === 'list') replacement = { items: data.items ?? [html] };
    else replacement = { text: plain };
    const size = type === 'heading' ? [plain.length, 220] :
        type === 'quote' ? [plain.length, 1500] :
        type === 'list' ? [html.length, 2000] : [html.length, 16000];
    if (size[0] > size[1]) {
        showError('Nội dung đang dài hơn giới hạn của loại khối này. Hãy rút ngắn hoặc tạo một khối khác.');
        select(index);
        return;
    }
    structure(() => { blocks[index] = newBlock(type, { ...replacement, ...options }); });
    focusBlock(index);
}

root.querySelectorAll('[data-add-type]').forEach(control => control.addEventListener('click', () => {
    const { addType, level, style } = control.dataset;
    if (addType === 'image') {
        pickImage(placeAfterActive());
        return;
    }
    const options = level ? { level: Number(level) } : style ? { style } : {};
    applyBlockType(addType, options);
}));
query('[data-block-type]').addEventListener('change', event => {
    if (event.target.value) applyBlockType(event.target.value);
});
root.querySelectorAll('[data-align]').forEach(control => control.addEventListener('click', () => {
    const block = blocks[activeIndex];
    if (block?.type !== 'paragraph') return;
    block.data.align = control.dataset.align;
    blockAt(activeIndex).querySelector('.blog-rich-text').dataset.align = block.data.align;
    select(activeIndex);
    changed();
}));
query('[data-widgets]').addEventListener('click', event => inserter.open(placeAfterActive(), event.currentTarget, { onlyWidgets: true }));
query('[data-insert-global]').addEventListener('click', event => inserter.open(placeAfterActive(), event.currentTarget));
query('[data-cover-crop]').addEventListener('click', () => coverCrop.open(cover));
query('[data-outline-toggle]').addEventListener('click', () => {
    outline.hidden = !outline.hidden;
    query('[data-outline-toggle]').setAttribute('aria-expanded', String(!outline.hidden));
    if (!outline.hidden) {
        if (window.matchMedia('(max-width: 70rem)').matches) outline.scrollIntoView({ block: 'nearest' });
        (outlineList.querySelector('[aria-current="true"]') || outlineList.querySelector('[data-outline-pick]') ||
            query('[data-outline-close]')).focus({ preventScroll: true });
    }
});
query('[data-outline-close]').addEventListener('click', () => {
    outline.hidden = true;
    query('[data-outline-toggle]').setAttribute('aria-expanded', 'false');
    query('[data-outline-toggle]').focus();
});
query('[data-move-form]').addEventListener('submit', event => {
    event.preventDefault();
    const destination = Number(event.currentTarget.elements.position.value) - 1;
    if (!Number.isInteger(destination) || destination < 0 || destination >= blocks.length) return;
    moveDialog.close();
    move(moveSource, destination);
});
query('[data-cover-pick]').addEventListener('click', () => chooseCover());
query('[data-cover-clear]').addEventListener('click', () => {
    structure(() => { cover = ''; form.elements.coverAlt.value = ''; });
});
watchImageDrop(query('[data-cover-drop]'), chooseCover);
watchImageDrop(blocksHost, file => pickImage(placeAfterActive(), false, file));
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
    save(['published', 'scheduled'].includes(state) ? 'working-draft' : 'draft', true);
});
query('[data-unpublish]').addEventListener('click', () => {
    unpublishDialog.returnValue = '';
    unpublishDialog.showModal();
});
unpublishDialog.addEventListener('close', () => {
    if (unpublishDialog.returnValue === 'unpublish') save('unpublish', true);
});
form.addEventListener('submit', event => { event.preventDefault(); save('publish', true); });
form.addEventListener('keydown', event => {
    if (event.key === 'Enter' && !event.isComposing && event.target.matches('input[type="text"], input:not([type])')) event.preventDefault();
});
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
