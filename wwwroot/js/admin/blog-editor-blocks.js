import { button, el, glyph as iconGlyph, iconButton, localImage } from './blog-ui.js';
import { dragHandle, dropAt, moveAcrossBoundary, rowBoundary } from './blog-block-drag.js';
import { watchImageDrop } from './blog-media.js';
import { formatPrice } from '../store-api.js';

const glyph = (icon, family = 'solid') => iconGlyph('fa-' + family + ' ' + icon);

export const blockTypes = [
    { type: 'paragraph', label: 'Đoạn văn', icon: 'fa-paragraph', group: 'Cơ bản', keywords: 'chữ văn bản', data: () => ({ html: '', align: 'left' }) },
    { type: 'heading', label: 'Tiêu đề', icon: 'fa-heading', group: 'Cơ bản', keywords: 'h2 h3 mục', data: () => ({ level: 2, text: '', eyebrow: '' }) },
    { type: 'image', label: 'Ảnh', icon: 'fa-image', group: 'Cơ bản', keywords: 'hình ảnh photo', data: () => ({ src: '', alt: '', caption: '', width: 'content' }) },
    { type: 'list', label: 'Danh sách', icon: 'fa-list-ul', group: 'Cơ bản', keywords: 'liệt kê gạch đầu dòng', data: () => ({ style: 'ul', items: [''] }) },
    { type: 'gallery', label: 'Bộ ảnh', icon: 'fa-images', group: 'Cơ bản', keywords: 'gallery hình ảnh', data: () => ({ items: [] }) },
    { type: 'divider', label: 'Đường phân cách', icon: 'fa-minus', group: 'Cơ bản', keywords: 'kẻ ngang', data: () => ({}) },
    { type: 'quote', label: 'Trích dẫn', icon: 'fa-quote-left', group: 'Widget LUMI', keywords: 'câu nói nguồn', data: () => ({ text: '', cite: '' }) },
    { type: 'steps', label: 'Các bước', icon: 'fa-list-check', group: 'Widget LUMI', keywords: 'quy trình hướng dẫn', data: () => ({ title: '', icon: '', items: [{ bold: '', text: '' }] }) },
    { type: 'note', label: 'Ô lưu ý', icon: 'fa-circle-info', group: 'Widget LUMI', keywords: 'thông tin cảnh báo ghi chú', data: () => ({ tone: 'info', title: '', text: '' }) },
    { type: 'product', label: 'Sản phẩm', icon: 'fa-bag-shopping', group: 'Widget LUMI', keywords: 'nến cửa hàng', data: () => ({ productId: 0 }) },
    { type: 'video', label: 'Nhúng YouTube', icon: 'fa-circle-play', group: 'Widget LUMI', keywords: 'video liên kết', data: () => ({ provider: 'youtube', videoId: '' }) },
    { type: 'breathing', label: 'Bài tập thở', icon: 'fa-wind', group: 'Widget LUMI', keywords: 'hít thở thư giãn', data: () => ({}) }
];

const inlineTags = new Set(['B', 'STRONG', 'I', 'EM', 'U', 'BR', 'A']);
export function validLink(value) {
    if (!value || /[\\\u0000-\u001f\u007f]/.test(value)) return false;
    try { return ['http:', 'https:', 'mailto:'].includes(new URL(value, window.location.href).protocol); }
    catch { return false; }
}

const inertDocument = new DOMParser();
export function inlineText(html) {
    return inertDocument.parseFromString((html ?? '').replace(/<br\s*\/?>/gi, ' '), 'text/html').body.textContent ?? '';
}

function writeInline(destination, html) {
    const parsed = inertDocument.parseFromString(html, 'text/html');
    function copy(source, to) {
        if (source.nodeType === Node.TEXT_NODE) {
            to.append(document.createTextNode(source.textContent));
            return;
        }
        if (source.nodeType !== Node.ELEMENT_NODE) return;
        if (inlineTags.has(source.tagName)) {
            const safe = el(source.tagName.toLowerCase());
            if (source.tagName === 'A') {
                const href = source.getAttribute('href');
                if (validLink(href)) safe.setAttribute('href', href);
            }
            to.append(safe);
            for (const child of source.childNodes) copy(child, safe);
        } else {
            for (const child of source.childNodes) copy(child, to);
        }
    }
    for (const node of parsed.body.childNodes) copy(node, destination);
}

export function newBlock(type, data = {}) {
    return { type, data: { ...blockTypes.find(item => item.type === type).data(), ...data } };
}

export function blockCaption(block) {
    const { type, data } = block;
    return (data.text || data.title || data.caption ||
        (type === 'paragraph' && inlineText(data.html)) ||
        (type === 'list' && inlineText(data.items[0])) ||
        (type === 'steps' && data.items[0]?.bold) || '').trim().replace(/\s+/g, ' ');
}

export function renderBlock(block, index, count, handlers, surface) {
    const kind = blockTypes.find(item => item.type === block.type);
    const section = el('section', 'blog-block');
    section.dataset.blockIndex = index;
    section.dataset.blockKind = block.type;
    section.tabIndex = -1;
    section.setAttribute('aria-label', kind.label + ' ' + (index + 1));

    const grip = el('span', 'blog-grip blog-block-grip');
    grip.title = 'Kéo để đổi thứ tự khối';
    grip.append(glyph('fa-grip-vertical'));
    const up = iconButton('fa-chevron-up', 'Đưa khối lên', () => handlers.move(index, index - 1, 'up'));
    const down = iconButton('fa-chevron-down', 'Đưa khối xuống', () => handlers.move(index, index + 1, 'down'));
    up.dataset.move = 'up';
    down.dataset.move = 'down';
    up.disabled = index === 0;
    down.disabled = index === count - 1;
    const more = iconButton('fa-ellipsis', 'Thao tác với khối', event => handlers.openMenu(index, event.currentTarget));
    more.setAttribute('aria-haspopup', 'menu');
    more.setAttribute('aria-expanded', 'false');

    const controls = el('div', 'blog-block-controls');
    controls.setAttribute('role', 'group');
    controls.setAttribute('aria-label', 'Thao tác ' + kind.label.toLocaleLowerCase('vi'));
    controls.append(grip, up, down, more);
    const label = el('span', 'blog-block-title');
    label.append(glyph(kind.icon), document.createTextNode(kind.label));

    section.append(controls, label, fields(block, handlers, index));
    dragHandle(grip, section, 'article-block', index, surface);
    dropAt(section, 'article-block', rowBoundary(section, index), handlers.drop);
    for (const event of ['focusin', 'click']) {
        section.addEventListener(event, () => { if (section.isConnected) handlers.select(index); });
    }
    return section;
}

function controlField(title, value, change, { length = 250, rows = 0, placeholder = '', options } = {}) {
    const node = el(options ? 'select' : rows ? 'textarea' : 'input', options ? 'form-select' : 'form-control');
    if (options) options.forEach(([key, name]) => node.add(new Option(name, key)));
    else {
        if (rows) node.rows = rows;
        node.maxLength = length;
        node.placeholder = placeholder;
    }
    node.value = value ?? '';
    node.addEventListener(options ? 'change' : 'input', () => change(node.value));
    const label = el('label', '', title);
    label.append(node);
    return label;
}

function textField(title, value, change, { length = 250, rows = 0, primary = false, className = '' } = {}) {
    const node = el(rows ? 'textarea' : 'input', 'blog-canvas-text ' + className);
    if (rows) node.rows = rows;
    node.maxLength = length;
    node.value = value ?? '';
    node.placeholder = title;
    node.setAttribute('aria-label', title);
    if (primary) node.dataset.primaryField = '';
    node.addEventListener('input', () => change(node.value));
    if (rows) {
        const fit = () => {
            if (CSS.supports('field-sizing', 'content')) return;
            node.style.height = 'auto';
            node.style.height = node.scrollHeight + 'px';
        };
        node.addEventListener('input', fit);
        requestAnimationFrame(() => { if (node.isConnected) fit(); });
    }
    return node;
}

function richField(title, html, change, { align, instructions, split } = {}) {
    const node = el('div', 'blog-rich-text');
    node.contentEditable = 'true';
    node.setAttribute('role', 'textbox');
    node.setAttribute('aria-multiline', 'true');
    node.setAttribute('aria-label', title);
    node.dataset.primaryField = '';
    node.dataset.placeholder = instructions ? 'Viết nội dung hoặc gõ / để thêm khối' : title;
    if (align) node.dataset.align = align;
    writeInline(node, html);
    node.addEventListener('input', () => {
        if (!node.textContent && !node.querySelector('a')) node.replaceChildren();
        change(node.innerHTML);
    });
    node.addEventListener('paste', event => {
        event.preventDefault();
        document.execCommand('insertText', false, event.clipboardData.getData('text/plain'));
    });
    node.addEventListener('keydown', event => {
        if (event.isComposing) return;
        if (event.key === '/' && instructions && !node.textContent.trim()) {
            event.preventDefault();
            instructions(node);
        }
        if (event.key !== 'Enter') return;
        event.preventDefault();
        const selection = window.getSelection();
        if (!split || event.shiftKey || !selection.rangeCount || !node.contains(selection.focusNode)) {
            document.execCommand('insertLineBreak');
            change(node.innerHTML);
            return;
        }
        const range = selection.getRangeAt(0);
        if (!node.contains(range.commonAncestorContainer)) return;
        const before = document.createRange();
        const after = document.createRange();
        before.selectNodeContents(node);
        after.selectNodeContents(node);
        before.setEnd(range.startContainer, range.startOffset);
        after.setStart(range.endContainer, range.endOffset);
        const parts = [before, after].map(part => {
            const container = el('div');
            container.append(part.cloneContents());
            return container.innerHTML;
        });
        split(...parts);
    });
    return node;
}

function imageFields(data, handlers, index, itemIndex = null) {
    const figure = el('div', 'blog-block-image');
    const drop = el('div', 'blog-image-target');
    const src = localImage(data.src);
    if (src) {
        const image = el('img');
        image.src = src;
        image.alt = data.alt;
        image.draggable = false;
        drop.append(image);
    } else {
        drop.append(glyph('fa-image'));
    }
    const pick = file => handlers.media.open(url => {
        handlers.structure(() => { data.src = url; });
        requestAnimationFrame(() => handlers.focusImage(index, itemIndex));
    }, file);
    const choose = button('', () => pick(null), 'blog-cover-button');
    choose.append(glyph('fa-image', 'regular'), document.createTextNode(src ? 'Đổi ảnh' : 'Chọn ảnh'));
    choose.dataset.primaryField = '';
    drop.append(choose);
    watchImageDrop(drop, pick);
    figure.append(drop);
    if (itemIndex === null) {
        figure.append(textField('Viết chú thích…', data.caption, value => {
            data.caption = value;
            handlers.change();
        }, { length: 300, className: 'blog-block-caption' }));
    }
    const details = el('div', 'blog-block-settings');
    const alt = controlField('Mô tả thay thế', data.alt, value => {
        data.alt = value;
        drop.querySelector('img')?.setAttribute('alt', value);
        handlers.change();
    });
    alt.querySelector('input').dataset.imageAlt = '';
    details.append(alt);
    if (itemIndex === null) {
        details.append(controlField('Chiều rộng ảnh', data.width, value => {
            data.width = value;
            figure.dataset.width = value;
            handlers.change();
        }, { options: [['content', 'Vừa nội dung'], ['wide', 'Mở rộng']] }));
        figure.dataset.width = data.width;
    }
    figure.append(details);
    return figure;
}

function items(parent, data, handlers, blockIndex, { limit, addLabel, create, render, itemName, inline = false }) {
    const scope = 'sub-' + blockIndex;
    const list = el('div', inline ? 'blog-sub-items blog-gallery-fields' : 'blog-sub-items');
    const move = (from, boundary) => {
        const target = boundary > from ? boundary - 1 : boundary;
        if (target === from || target < 0 || target >= data.items.length) return;
        handlers.structure(() => moveAcrossBoundary(data.items, from, boundary));
        handlers.focusItem(blockIndex, target);
    };
    data.items.forEach((item, index) => {
        const row = el('div', 'blog-sub-item');
        row.dataset.subRow = index;
        const actions = el('div', 'blog-sub-actions');
        const grip = el('span', 'blog-grip');
        grip.title = 'Kéo để đổi thứ tự ' + itemName;
        grip.append(glyph('fa-grip-vertical'));
        const up = iconButton('fa-chevron-up', 'Đưa ' + itemName + ' lên', () => move(index, index - 1));
        const down = iconButton('fa-chevron-down', 'Đưa ' + itemName + ' xuống', () => move(index, index + 2));
        up.disabled = index === 0;
        down.disabled = index + 1 === data.items.length;
        const remove = iconButton('fa-xmark', 'Gỡ ' + itemName, () => {
            handlers.structure(() => data.items.splice(index, 1));
            handlers.focusItem(blockIndex, Math.min(index, data.items.length - 1));
        });
        actions.append(grip, up, down, remove);
        row.append(render(item, index), actions);
        list.append(row);
        dragHandle(grip, row, scope, index, list);
        dropAt(row, scope, rowBoundary(row, index, inline), move);
    });
    const add = button('', () => {
        const index = data.items.length;
        handlers.structure(() => data.items.push(create()));
        handlers.focusItem(blockIndex, index);
    }, 'blog-text-action blog-sub-add');
    add.dataset.subAdd = '';
    add.append(glyph('fa-plus'), document.createTextNode(addLabel));
    add.disabled = data.items.length >= limit;
    parent.append(list, add);
}

function youtubeId(value) {
    const text = value.trim();
    if (/^[a-zA-Z0-9_-]{11}$/.test(text)) return text;
    try {
        const url = new URL(text);
        const name = url.hostname.toLowerCase();
        const segments = url.pathname.split('/').filter(Boolean);
        if (url.protocol !== 'https:' && url.protocol !== 'http:') return '';
        const id = name === 'youtu.be' ? segments[0] :
            ['youtube.com', 'www.youtube.com', 'm.youtube.com', 'www.youtube-nocookie.com'].includes(name) ?
                url.searchParams.get('v') || (['shorts', 'embed', 'live'].includes(segments[0]) ? segments[1] : '') : '';
        return /^[a-zA-Z0-9_-]{11}$/.test(id ?? '') ? id : '';
    } catch {
        return '';
    }
}

function fields(block, handlers, index) {
    const data = block.data;
    const group = el('div', 'blog-block-body');
    const set = key => value => {
        data[key] = value;
        handlers.change();
    };
    switch (block.type) {
        case 'paragraph':
            group.append(richField('Nội dung đoạn văn', data.html, set('html'), {
                align: data.align, instructions: anchor => handlers.insertMenu(index, anchor, { replace: true }),
                split: (before, after) => handlers.split(index, before, after)
            }));
            break;
        case 'heading': {
            const heading = textField('Tiêu đề mục', data.text, set('text'), { length: 220, rows: 1, primary: true });
            heading.dataset.level = data.level;
            const settings = el('div', 'blog-block-settings');
            settings.append(controlField('Cấp tiêu đề', data.level, value => {
                heading.dataset.level = value;
                set('level')(Number(value));
            }, { options: [[2, 'H2'], [3, 'H3']] }));
            const eyebrow = textField('Nhãn nhỏ (tùy chọn)', data.eyebrow, value => {
                eyebrow.classList.toggle('has-text', !!value);
                set('eyebrow')(value);
            }, { length: 80, className: 'blog-heading-eyebrow' });
            eyebrow.classList.toggle('has-text', !!data.eyebrow);
            group.append(eyebrow, heading, settings);
            break;
        }
        case 'image':
            group.append(imageFields(data, handlers, index));
            break;
        case 'gallery':
            items(group, data, handlers, index, {
                limit: 6, itemName: 'ảnh', addLabel: 'Thêm ảnh vào bộ', create: () => ({ src: '', alt: '' }),
                inline: true,
                render: (item, offset) => imageFields(item, handlers, index, offset)
            });
            break;
        case 'quote':
            group.append(glyph('fa-quote-left'),
                textField('Viết trích dẫn…', data.text, set('text'), { length: 1500, rows: 1, primary: true, className: 'blog-quote-text' }),
                textField('Nguồn trích dẫn', data.cite, set('cite'), { length: 100, className: 'blog-block-caption' }));
            break;
        case 'steps': {
            const settings = el('div', 'blog-block-settings');
            const icon = el('span', 'blog-widget-icon');
            const renderIcon = () => icon.replaceChildren(glyph('fa-' + (data.icon || 'list-check')));
            renderIcon();
            settings.append(controlField('Biểu tượng', data.icon, value => {
                set('icon')(value);
                renderIcon();
            }, { options: [['', 'Không dùng'], ['list-check', 'Các bước'], ['mug-hot', 'Tách trà'],
                ['seedling', 'Cây non'], ['fire', 'Ngọn lửa']] }));
            const title = el('div', 'blog-widget-heading');
            title.append(icon, textField('Tiêu đề các bước', data.title, set('title'), { length: 160, primary: true }));
            group.append(title);
            items(group, data, handlers, index, {
                limit: 16, itemName: 'bước', addLabel: 'Thêm bước', create: () => ({ bold: '', text: '' }),
                render: (item, offset) => {
                    const row = el('div', 'blog-step-fields');
                    const content = el('div');
                    const update = key => value => { item[key] = value; handlers.change(); };
                    content.append(textField('Tên bước', item.bold, update('bold'), { length: 120, primary: true }),
                        textField('Viết hướng dẫn…', item.text, update('text'), { length: 1000, rows: 1 }));
                    row.append(el('span', 'blog-step-number', String(offset + 1)), content);
                    return row;
                }
            });
            group.append(settings);
            break;
        }
        case 'note': {
            group.dataset.tone = data.tone;
            const heading = el('div', 'blog-widget-heading');
            heading.append(glyph('fa-circle-info'), textField('Tiêu đề lưu ý', data.title, set('title'), { length: 140, primary: true }));
            const settings = el('div', 'blog-block-settings');
            settings.append(controlField('Loại lưu ý', data.tone, value => {
                group.dataset.tone = value;
                set('tone')(value);
            }, { options: [['info', 'Thông tin'], ['warning', 'Cảnh báo']] }));
            group.append(heading, textField('Viết nội dung lưu ý…', data.text, set('text'), { length: 1800, rows: 2 }), settings);
            break;
        }
        case 'product': {
            const product = handlers.product(data.productId);
            if (product) {
                const row = el('div', 'blog-inserted-product');
                const src = localImage(product.image);
                if (src) {
                    const image = el('img');
                    image.src = src;
                    image.alt = '';
                    row.append(image);
                }
                const name = el('div');
                const price = product.price === null ? 'Chưa có giá' : formatPrice(product.price);
                name.append(el('strong', '', product.name), el('small', '', product.sku + ' · ' + price + ' · Tồn ' + product.stock));
                row.append(name);
                group.append(row);
            }
            const choose = button(product ? 'Đổi sản phẩm' : 'Chọn sản phẩm', () => handlers.products(result => {
                handlers.structure(() => { data.productId = result.productId; });
                requestAnimationFrame(() => handlers.focus(index));
            }), 'btn lumi-btn-outline');
            choose.dataset.primaryField = '';
            group.append(choose);
            break;
        }
        case 'video': {
            const card = el('div', 'blog-video-card');
            const mark = el('small');
            const update = () => { mark.textContent = data.videoId ? 'Video YouTube · ' + data.videoId : 'Video YouTube'; };
            update();
            const video = controlField('Liên kết hoặc mã video YouTube', data.videoId, value => {
                const id = youtubeId(value);
                feedback.textContent = value.trim() && !id ? 'Nhập URL YouTube hoặc mã video 11 ký tự.' : '';
                set('videoId')(id);
                update();
            }, { length: 300, placeholder: 'https://www.youtube.com/watch?v=…' });
            const input = video.querySelector('input');
            const feedback = el('small', 'blog-video-feedback');
            feedback.setAttribute('role', 'status');
            input.dataset.primaryField = '';
            card.append(glyph('fa-circle-play'), mark);
            group.append(card, video, feedback);
            break;
        }
        case 'list': {
            const settings = el('div', 'blog-block-settings');
            settings.append(controlField('Kiểu danh sách', data.style, value => {
                group.dataset.listStyle = value;
                set('style')(value);
            }, { options: [['ul', 'Dấu đầu dòng'], ['ol', 'Đánh số']] }));
            group.dataset.listStyle = data.style;
            items(group, data, handlers, index, {
                limit: 30, itemName: 'mục', addLabel: 'Thêm mục', create: () => '',
                render: (item, offset) => {
                    const line = el('div', 'blog-list-line');
                    line.append(el('span', 'blog-list-marker'),
                        richField('Nội dung mục ' + (offset + 1), item, value => { data.items[offset] = value; handlers.change(); }, {
                            split(before, after) {
                                if (data.items.length >= 30) return handlers.limit('Danh sách có tối đa 30 mục.');
                                handlers.structure(() => data.items.splice(offset, 1, before, after));
                                handlers.focusItem(index, offset + 1);
                            }
                        }));
                    return line;
                }
            });
            group.append(settings);
            break;
        }
        case 'divider':
            group.append(el('div', 'blog-editor-divider'));
            break;
        case 'breathing': {
            const preview = el('div', 'blog-breathing-sample');
            const copy = el('div');
            copy.append(el('strong', '', 'Một phút để thở'), el('span', '', 'Hít vào · Giữ lại · Thở ra'));
            preview.append(el('span', 'blog-breathing-orb'), copy);
            group.append(preview);
            break;
        }
    }
    return group;
}
