import { anchoredPanel } from './blog-popover.js';
import { button, el, glyph, slugify } from './blog-ui.js';
import { watchImageDrop } from './blog-media.js';

export function createBlockInserter(root, types, insert, selectImage) {
    const picker = anchoredPanel(root, 'blog-block-inserter', 'blog-inserter-panel');
    const search = el('input', 'form-control blog-inserter-search');
    search.type = 'search';
    search.placeholder = 'Tìm khối…';
    search.setAttribute('aria-label', 'Tìm khối');
    const title = el('h2', '', 'Thêm khối');
    const heading = el('div', 'blog-inserter-heading');
    const close = button('×', () => picker.close(true), 'blog-icon');
    close.setAttribute('aria-label', 'Đóng bảng thêm khối');
    heading.append(title, close);
    const options = el('div', 'blog-inserter-options');
    picker.panel.setAttribute('role', 'dialog');
    picker.panel.setAttribute('aria-label', 'Thêm khối nội dung');
    const media = button('', () => imageAt(null), 'blog-inserter-media');
    media.append(glyph('fa-solid fa-cloud-arrow-up'), el('span', '', 'Thả ảnh vào đây hoặc chọn từ thư viện'));
    watchImageDrop(media, imageAt);
    picker.panel.append(heading, search, options, media);
    let position = 0;
    let replacement = false;
    let widgets = false;

    function imageAt(file) {
        picker.close();
        selectImage(position, replacement, file);
    }

    function choose(type) {
        picker.close();
        insert(position, type, replacement);
    }

    function render() {
        const query = slugify(search.value);
        media.hidden = Boolean(query);
        options.replaceChildren();
        for (const group of ['Cơ bản', 'Widget LUMI']) {
            if (!query && widgets && group === 'Cơ bản') continue;
            const matches = types.filter(item => item.group === group &&
                slugify([item.label, item.type, item.keywords].join(' ')).includes(query));
            if (matches.length === 0) continue;
            const grid = el('div', 'blog-inserter-grid');
            for (const item of matches) {
                const tile = button('', () => choose(item.type), 'blog-inserter-tile');
                tile.dataset.insertBlock = item.type;
                tile.append(glyph('fa-solid ' + item.icon), el('span', '', item.label));
                grid.append(tile);
            }
            options.append(el('h3', '', group), grid);
        }
        if (!options.childElementCount) options.append(el('p', 'blog-empty', 'Không tìm thấy khối phù hợp.'));
    }

    search.addEventListener('input', () => {
        render();
        picker.position();
    });
    picker.panel.addEventListener('keydown', event => {
        if (event.isComposing) return;
        const tiles = [...options.querySelectorAll('[data-insert-block]')];
        if (event.key === 'Tab') return;
        if (event.key === 'Enter' && event.target === search && tiles.length > 0) {
            event.preventDefault();
            tiles[0].click();
            return;
        }
        const current = tiles.indexOf(document.activeElement);
        const columns = tiles[0]?.parentElement ? getComputedStyle(tiles[0].parentElement).gridTemplateColumns.split(' ').length : 1;
        const offset = { ArrowRight: 1, ArrowLeft: -1, ArrowDown: columns, ArrowUp: -columns }[event.key];
        if (offset === undefined || (current < 0 && event.key !== 'ArrowDown') || tiles.length === 0) return;
        event.preventDefault();
        if (current >= 0 && current + offset < 0 && offset < 0) search.focus();
        else tiles[current < 0 ? 0 : Math.min(tiles.length - 1, current + offset)].focus();
    });
    picker.panel.addEventListener('focusout', event => {
        if (event.relatedTarget && !picker.panel.contains(event.relatedTarget)) picker.close();
    });

    return {
        open(index, anchor, { replace = false, onlyWidgets = false } = {}) {
            if (picker.isOpen(anchor)) { picker.close(true); return; }
            position = index;
            replacement = replace;
            widgets = onlyWidgets;
            title.textContent = onlyWidgets ? 'Widget LUMI' : 'Thêm khối';
            search.value = '';
            render();
            picker.open(anchor, '.blog-inserter-search');
        },
        close: picker.close
    };
}
