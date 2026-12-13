import { button, el, iconButton, localImage, wireDropHandle } from './blog-ui.js';
import { watchImageDrop } from './blog-media.js';

export const blockTypes = [
    { type: 'paragraph', label: 'Đoạn văn', group: 'Cơ bản', data: () => ({ html: '', align: 'left' }) },
    { type: 'heading', label: 'Tiêu đề mục', group: 'Cơ bản', data: () => ({ level: 2, text: '', eyebrow: '' }) },
    { type: 'image', label: 'Ảnh', group: 'Cơ bản', data: () => ({ src: '', alt: '', caption: '', width: 'content' }) },
    { type: 'gallery', label: 'Bộ ảnh', group: 'Cơ bản', data: () => ({ items: [] }) },
    { type: 'list', label: 'Danh sách', group: 'Cơ bản', data: () => ({ style: 'ul', items: [''] }) },
    { type: 'quote', label: 'Trích dẫn', group: 'Cơ bản', data: () => ({ text: '', cite: '' }) },
    { type: 'divider', label: 'Đường phân cách', group: 'Cơ bản', data: () => ({}) },
    { type: 'steps', label: 'Các bước', group: 'Widget LUMI', data: () => ({ title: '', icon: '', items: [{ bold: '', text: '' }] }) },
    { type: 'note', label: 'Ô lưu ý', group: 'Widget LUMI', data: () => ({ tone: 'info', title: '', text: '' }) },
    { type: 'product', label: 'Sản phẩm', group: 'Widget LUMI', data: () => ({ productId: 0 }) },
    { type: 'video', label: 'Video YouTube', group: 'Widget LUMI', data: () => ({ provider: 'youtube', videoId: '' }) },
    { type: 'breathing', label: 'Bài tập thở', group: 'Widget LUMI', data: () => ({}) }
];

const inlineTags = new Set(['B', 'STRONG', 'I', 'EM', 'U', 'BR', 'A']);
export function validLink(value) {
    if (!value || /[\\\u0000-\u001f\u007f]/.test(value)) return false;
    try { return ['http:', 'https:', 'mailto:'].includes(new URL(value, window.location.href).protocol); }
    catch { return false; }
}

const inertDocument = new DOMParser();
export function inlineText(html) {
    return inertDocument.parseFromString(html ?? '', 'text/html').body.textContent ?? '';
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

export function renderBlock(block, index, count, handlers) {
    const kind = blockTypes.find(item => item.type === block.type);
    const section = el('section', 'blog-block');
    section.dataset.reorderItem = '';
    section.dataset.blockIndex = index;
    section.dataset.blockKind = block.type;
    const header = el('header', 'blog-block-head');
    const heading = el('div', 'blog-actions');
    const grip = el('span', 'blog-grip');
    const gripIcon = el('i', 'fa-solid fa-grip-vertical');
    gripIcon.setAttribute('aria-hidden', 'true');
    grip.append(gripIcon);
    grip.title = 'Kéo để đổi thứ tự khối';
    heading.append(grip, el('span', 'blog-block-title', kind.label));
    const actions = el('div', 'blog-actions');
    const up = iconButton('fa-arrow-up', 'Đưa khối lên', () => handlers.move(index, index - 1, 'up'));
    const down = iconButton('fa-arrow-down', 'Đưa khối xuống', () => handlers.move(index, index + 1, 'down'));
    up.dataset.move = 'up';
    down.dataset.move = 'down';
    up.disabled = index === 0;
    down.disabled = index === count - 1;
    actions.append(up, down, iconButton('fa-copy', 'Nhân bản khối', () => handlers.duplicate(index)),
        iconButton('fa-trash-can', 'Xóa khối', () => handlers.remove(index)));
    header.append(heading, actions);
    section.append(header, fields(block, handlers, index));
    wireDropHandle(grip, 'blocks', index, handlers.move);
    section.addEventListener('focusin', () => handlers.select(index));
    section.addEventListener('click', () => { if (section.isConnected) handlers.select(index); });
    return section;
}

function labelFor(name, node) {
    const label = el('label', '', name);
    label.append(node);
    return label;
}

function field(title, value, change, { length = 250, rows = 0, placeholder = '' } = {}) {
    const node = el(rows ? 'textarea' : 'input', 'form-control');
    if (rows) node.rows = rows;
    node.maxLength = length;
    node.value = value ?? '';
    node.placeholder = placeholder;
    node.addEventListener('input', () => change(node.value));
    return labelFor(title, node);
}

function choice(title, options, value, change) {
    const input = el('select', 'form-select');
    options.forEach(([key, label]) => input.add(new Option(label, key)));
    input.value = value;
    input.addEventListener('change', () => change(input.value));
    return labelFor(title, input);
}

function editable(title, html, change, handlers, index, align = '') {
    const node = el('div', 'blog-rich-text');
    node.contentEditable = 'true';
    node.setAttribute('role', 'textbox');
    node.setAttribute('aria-multiline', 'true');
    node.setAttribute('aria-label', title);
    node.dataset.placeholder = title;
    node.dataset.align = align;
    writeInline(node, html);
    node.addEventListener('input', () => change(node.innerHTML));
    node.addEventListener('paste', event => {
        event.preventDefault();
        document.execCommand('insertText', false, event.clipboardData.getData('text/plain'));
    });
    node.addEventListener('keydown', event => {
        if (event.isComposing) return;
        if (event.key === '/' && !node.textContent.trim()) {
            event.preventDefault();
            handlers.menu(index + 1);
        }
        if (event.key === 'Enter') {
            event.preventDefault();
            document.execCommand('insertLineBreak');
        }
    });
    return node;
}

function imageFields(data, handlers, caption) {
    const group = el('div', 'blog-fields blog-repeat');
    const drop = el('div', 'blog-media-drop');
    const src = localImage(data.src);
    if (src) {
        const image = el('img');
        image.src = src;
        image.alt = data.alt;
        drop.append(image);
    }
    const pick = file => handlers.media.open(url => handlers.structure(() => { data.src = url; }), file);
    drop.append(button(src ? 'Đổi ảnh' : 'Chọn ảnh', () => pick(null)));
    watchImageDrop(drop, pick);
    group.append(drop, field('Mô tả ảnh', data.alt, value => {
        data.alt = value;
        drop.querySelector('img')?.setAttribute('alt', value);
        handlers.change();
    }, { length: 250 }));
    if (caption) group.append(field('Chú thích', data.caption, value => {
        data.caption = value;
        handlers.change();
    }, { length: 300 }));
    return group;
}

function repeat(parent, data, handlers, limit, label, create, render) {
    data.items.forEach((item, index) => {
        const group = el('div', 'blog-fields blog-repeat');
        group.append(render(item, index), button('Gỡ mục này', () => handlers.structure(() => data.items.splice(index, 1)),
            'btn btn-sm blog-button-danger'));
        parent.append(group);
    });
    const add = button(label, () => handlers.structure(() => data.items.push(create())));
    add.disabled = data.items.length >= limit;
    parent.append(add);
}

function fields(block, handlers, index) {
    const data = block.data;
    const group = el('div', 'blog-fields');
    const set = key => value => {
        data[key] = value;
        handlers.change();
    };
    switch (block.type) {
        case 'paragraph':
            group.append(editable('Nội dung đoạn văn', data.html, set('html'), handlers, index, data.align));
            break;
        case 'heading':
            group.append(choice('Cấp tiêu đề', [[2, 'H2'], [3, 'H3']], data.level, value => set('level')(Number(value))),
                field('Tiêu đề mục', data.text, set('text'), { length: 220 }),
                field('Nhãn nhỏ', data.eyebrow, set('eyebrow'), { length: 80, placeholder: 'Ví dụ Bước 1' }));
            break;
        case 'image':
            group.append(imageFields(data, handlers, true),
                choice('Chiều rộng ảnh', [['content', 'Vừa nội dung'], ['wide', 'Mở rộng']], data.width, set('width')));
            break;
        case 'gallery':
            repeat(group, data, handlers, 6, 'Thêm ảnh vào bộ ảnh', () => ({ src: '', alt: '' }),
                item => imageFields(item, handlers, false));
            break;
        case 'quote':
            group.append(field('Nội dung trích dẫn', data.text, set('text'), { length: 1500, rows: 3 }),
                field('Nguồn trích dẫn', data.cite, set('cite'), { length: 100 }));
            break;
        case 'steps':
            group.append(field('Tiêu đề khung', data.title, set('title'), { length: 160 }),
                choice('Biểu tượng', [['', 'Không dùng'], ['list-check', 'Các bước'], ['mug-hot', 'Tách trà'],
                    ['seedling', 'Cây non'], ['fire', 'Ngọn lửa']], data.icon, set('icon')));
            repeat(group, data, handlers, 16, 'Thêm bước', () => ({ bold: '', text: '' }), item => {
                const wrapper = el('div', 'blog-fields');
                wrapper.append(field('Tên bước', item.bold, value => { item.bold = value; handlers.change(); }, { length: 120 }),
                    field('Hướng dẫn', item.text, value => { item.text = value; handlers.change(); }, { length: 1000, rows: 2 }));
                return wrapper;
            });
            break;
        case 'note':
            group.append(choice('Loại lưu ý', [['info', 'Thông tin'], ['warning', 'Cảnh báo']], data.tone, set('tone')),
                field('Tiêu đề lưu ý', data.title, set('title'), { length: 140 }),
                field('Nội dung lưu ý', data.text, set('text'), { length: 1800, rows: 3 }));
            break;
        case 'product':
            group.append(button(handlers.productName(data.productId) || 'Chọn sản phẩm',
                () => handlers.products(product => handlers.structure(() => { data.productId = product.productId; }))));
            break;
        case 'video':
            group.append(field('Mã video YouTube', data.videoId, set('videoId'), { length: 11, placeholder: '11 ký tự' }));
            break;
        case 'list':
            group.append(choice('Kiểu danh sách', [['ul', 'Dấu đầu dòng'], ['ol', 'Đánh số']], data.style, set('style')));
            repeat(group, data, handlers, 30, 'Thêm mục', () => '', (item, offset) =>
                editable('Nội dung mục ' + (offset + 1), item, value => { data.items[offset] = value; handlers.change(); }, handlers, index));
            break;
        case 'divider':
            group.append(el('hr'));
            break;
        case 'breathing':
            group.append(el('span', 'blog-pill', 'Thử bài tập thở'));
            break;
    }
    return group;
}
