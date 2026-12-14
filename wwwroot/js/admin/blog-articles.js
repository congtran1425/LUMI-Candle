import { api, button, connectDialogs, debounce, el, glyph, iconButton, iconLink, inputCheck, localImage, notice, openDialog,
    optionList, pagination, pill, setCounts, slugify, states, timeText, wholeNumber } from './blog-ui.js';
import { anchoredPanel, menuNavigation } from './blog-popover.js';

const root = document.querySelector('[data-blog-articles]');
const blog = api(root);
const query = selector => root.querySelector(selector);
const filter = { status: 'all', page: 1 };
const selected = new Set();
const choices = query('[data-select-all]');
const dialog = query('[data-article-dialog]');
const preview = query('[data-list-preview]');
const menu = anchoredPanel(root, 'blog-article-actions', 'blog-popover-align-end blog-action-menu');
const feedback = query('[data-notice]');
const categoryFilter = query('[data-category]');
const search = query('[data-search]');
let categories = [];
let current = [];
let request = 0;
let writing = false;
let quickEdit = null;
let previewRequest = 0;

connectDialogs(root);
menu.panel.setAttribute('role', 'menu');
menuNavigation(menu.panel, menu.close);

function syncSelection() {
    query('[data-bulk]').hidden = selected.size === 0;
    query('[data-selection]').textContent = selected.size + ' bài đã chọn';
    choices.checked = current.length > 0 && selected.size === current.length;
    choices.indeterminate = selected.size > 0 && !choices.checked;
    choices.disabled = current.length === 0;
    for (const input of root.querySelectorAll('[data-row-check]')) {
        input.checked = selected.has(Number(input.dataset.rowCheck));
        input.closest('tr').classList.toggle('is-row-selected', input.checked);
    }
    for (const action of root.querySelectorAll('[data-bulk-action]')) {
        action.hidden = filter.status === 'trashed' ? action.dataset.bulkAction !== 'restore' : action.dataset.bulkAction === 'restore';
    }
}

async function load(page = 1) {
    const version = ++request;
    const params = new URLSearchParams({
        status: filter.status, q: search.value.trim(), sort: query('[data-sort]').value, page
    });
    if (categoryFilter.value) params.set('categoryId', categoryFilter.value);
    try {
        const data = await blog.get('/Articles/Data?' + params);
        if (version !== request) return;
        menu.close();
        quickEdit = null;
        filter.page = data.page;
        current = data.rows;
        selected.clear();
        setCounts(root, data.stats, data.counts);
        query('[data-rows]').replaceChildren(...(current.length ? current.map(makeRow) : [emptyRow('Không tìm thấy bài viết.')]));
        pagination(query('[data-pages]'), data, load, 'bài viết');
        syncSelection();
    } catch (error) {
        if (version === request) notice(feedback, error.message, true);
    }
}

function emptyRow(text) {
    const row = el('tr');
    const cell = el('td', 'blog-empty', text);
    cell.colSpan = 9;
    row.append(cell);
    return row;
}

function cell(value, className = '') {
    const column = el('td', className);
    column.append(value);
    return column;
}

function editPath(article) {
    return blog.base + '/Articles/' + article.id + '/Edit';
}

function publicPath(article) {
    return root.dataset.public + '/' + encodeURIComponent(article.slug);
}

function makeRow(article) {
    const row = el('tr');
    row.dataset.articleId = article.id;
    const check = inputCheck('Chọn bài ' + article.title, checked => {
        if (checked) selected.add(article.id);
        else selected.delete(article.id);
        syncSelection();
    });
    check.dataset.rowCheck = article.id;
    const summary = el('div', 'blog-post-summary');
    const cover = localImage(article.coverPath);
    if (cover) {
        const image = el('img', 'blog-thumb');
        image.src = cover;
        image.alt = '';
        image.loading = 'lazy';
        summary.append(image);
    } else {
        const image = el('span', 'blog-thumb blog-thumb-empty');
        image.append(glyph('fa-regular fa-image'));
        summary.append(image);
    }
    const text = el('div');
    const title = el(article.state === 'trashed' ? 'strong' : 'a', 'blog-post-title', article.title);
    if (title instanceof HTMLAnchorElement) title.href = editPath(article);
    const path = el('span', 'blog-subtext blog-article-slug', publicPath(article));
    path.title = publicPath(article);
    const info = el('div', 'blog-post-meta');
    info.append(path);
    if (article.isFeatured) {
        const star = el('span', 'blog-featured');
        star.append(glyph('fa-solid fa-star'), ' Nổi bật');
        info.append(star);
    }
    text.append(title, info);
    summary.append(text);

    const badge = el('span', 'admin-status', article.state === 'scheduled' ?
        'Lên lịch ' + timeText.format(new Date(article.publishedAt)) : states[article.state]);
    badge.dataset.status = article.state;
    const updated = el('time', 'blog-update-time', timeText.format(new Date(article.updatedAt)));
    updated.dateTime = article.updatedAt;
    const commentCount = el('div', 'blog-row-comments', numberOrDash(article.comments, article.state));
    if (article.pending) {
        const pending = el('a', 'blog-pending-pill', article.pending + ' chờ');
        pending.href = blog.base + '/Comments?articleId=' + article.id;
        pending.setAttribute('aria-label', article.pending + ' bình luận chờ duyệt của ' + article.title);
        commentCount.append(pending);
    }

    const actions = el('div', 'blog-actions blog-row-actions');
    if (article.state !== 'trashed') {
        actions.append(iconLink('fa-solid fa-pen', 'Sửa bài ' + article.title, editPath(article)));
        actions.append(article.state === 'published' ?
            iconLink('fa-regular fa-eye', 'Xem bài ' + article.title, publicPath(article), true) :
            iconButton('fa-eye', 'Xem trước bài ' + article.title, () => showPreview(article), 'fa-regular'));
    }
    const more = iconButton('fa-ellipsis', 'Thao tác với ' + article.title, event => showActions(article, row, event.currentTarget));
    more.setAttribute('aria-haspopup', 'menu');
    more.setAttribute('aria-expanded', 'false');
    actions.append(more);
    row.append(cell(check), cell(summary), cell(article.category ? pill(article.category, article.color) : 'Chưa phân loại'),
        cell(article.authorName), cell(badge), cell(numberOrDash(article.views, article.state), 'text-end'),
        cell(commentCount, 'text-end'), cell(updated), cell(actions));
    return row;
}

function numberOrDash(value, state) {
    return value === 0 && state !== 'published' ? '—' : wholeNumber.format(value);
}

async function actionNotice(run, message, control = null, inlineNotice = null) {
    if (writing) return;
    writing = true;
    if (control) control.disabled = true;
    try {
        await run();
        if (dialog.open) dialog.close();
        notice(feedback, message);
        await load(filter.page);
    } catch (error) {
        if (inlineNotice) {
            notice(inlineNotice, error.message, true);
        } else if (dialog.open) {
            const place = dialog.querySelector('[data-dialog-content]');
            place.querySelector('.blog-error-text')?.remove();
            place.prepend(el('p', 'blog-error-text', error.message));
        } else notice(feedback, error.message, true);
    } finally {
        writing = false;
        if (control?.isConnected) control.disabled = false;
    }
}

function changeState(article, status, message, control = null) {
    return actionNotice(() => blog.send('/Articles/Data/' + article.id + '/Status',
        { status, rowVersion: article.rowVersion }), message, control);
}

function confirmAction(title, description, label, execute) {
    openDialog(dialog, title, el('p', '', description),
        button(label, event => execute(event.currentTarget), 'btn blog-button-danger'));
}

function showActions(article, row, trigger) {
    if (menu.isOpen(trigger)) {
        menu.close(true);
        return;
    }
    menu.panel.setAttribute('aria-label', 'Thao tác với ' + article.title);
    menu.panel.replaceChildren();
    const add = (icon, text, run, danger = false) => {
        const item = button('', () => {
            menu.close(true);
            run();
        }, 'blog-menu-item' + (danger ? ' is-danger' : ''));
        item.setAttribute('role', 'menuitem');
        item.tabIndex = -1;
        item.append(glyph('fa-solid ' + icon), text);
        menu.panel.append(item);
    };
    if (article.state === 'trashed') {
        add('fa-rotate-left', 'Khôi phục về nháp', () => changeState(article, 'restore', 'Đã khôi phục bài về bản nháp.'));
        add('fa-trash-can', 'Xóa vĩnh viễn', () => confirmAction('Xóa vĩnh viễn bài viết',
            'Xóa bài «' + article.title + '» cùng bình luận và cảm xúc của bài?', 'Xác nhận xóa',
            control => actionNotice(() => blog.send('/Articles/Data/' + article.id, {}, 'DELETE'), 'Đã xóa bài viết.', control)), true);
    } else {
        add('fa-pen-to-square', 'Sửa nhanh', () => startQuickEdit(article, row, trigger));
        add('fa-copy', 'Nhân bản', () => actionNotice(async () => {
            const copy = await blog.send('/Articles/Data/' + article.id + '/Duplicate');
            window.location.assign(blog.base + '/Articles/' + copy.id + '/Edit');
        }, 'Đã nhân bản bài viết.'));
        if (article.state === 'draft') {
            add('fa-paper-plane', 'Xuất bản', () => openDialog(dialog, 'Xuất bản bài viết',
                el('p', '', 'Đưa bài «' + article.title + '» lên Góc thư giãn ngay?'),
                button('Xuất bản', event => changeState(article, 'published', 'Đã xuất bản bài viết.', event.currentTarget), 'btn lumi-btn-primary')));
        } else {
            add('fa-file-pen', 'Chuyển về nháp', () => confirmAction('Chuyển về bản nháp',
                'Bài «' + article.title + '» sẽ tạm gỡ khỏi Góc thư giãn.', 'Chuyển về nháp',
                control => changeState(article, 'draft', 'Đã chuyển bài về bản nháp.', control)));
        }
        add('fa-trash-can', 'Đưa vào thùng rác', () => confirmAction('Đưa vào thùng rác',
            'Bạn có thể khôi phục bài «' + article.title + '» từ thùng rác.', 'Đưa vào thùng rác',
            control => changeState(article, 'trashed', 'Đã đưa bài vào thùng rác.', control)), true);
    }
    menu.open(trigger, '[role="menuitem"]');
}

async function showPreview(article) {
    const version = ++previewRequest;
    const frame = query('[data-list-preview-frame]');
    frame.removeAttribute('src');
    if (!preview.open) preview.showModal();
    try {
        const result = await blog.send('/Articles/' + article.id + '/Preview');
        if (preview.open && version === previewRequest) frame.src = result.url;
    } catch (error) {
        if (version !== previewRequest) return;
        preview.close();
        notice(feedback, error.message, true);
    }
}
preview.addEventListener('close', () => {
    previewRequest++;
    query('[data-list-preview-frame]').removeAttribute('src');
});

function startQuickEdit(article, row, trigger) {
    quickEdit?.remove();
    const line = el('tr', 'blog-quick-row');
    quickEdit = line;
    const panel = el('td');
    panel.colSpan = 9;
    const form = el('form', 'blog-quick-edit');
    form.setAttribute('aria-label', 'Sửa nhanh ' + article.title);
    const fields = el('div', 'blog-quick-fields');
    const input = (name, label, value, max, required = false) => {
        const field = el('input', 'form-control');
        field.name = name;
        field.value = value ?? '';
        field.maxLength = max;
        field.required = required;
        const wrapper = el('label', '', label);
        wrapper.append(field);
        fields.append(wrapper);
        return field;
    };
    const title = input('title', 'Tiêu đề', article.title, 200, true);
    const slug = input('slug', 'Đường dẫn', article.slug, 220);
    slug.pattern = '[a-z0-9]+(?:-[a-z0-9]+)*';
    slug.addEventListener('blur', () => { slug.value = slugify(slug.value); });
    input('authorName', 'Tên tác giả', article.authorName, 100);
    const category = el('select', 'form-select');
    category.name = 'categoryId';
    category.required = article.publishedAt != null;
    optionList(category, categories, 'Chọn danh mục');
    category.value = String(article.blogCategoryId ?? '');
    const categoryLabel = el('label', '', 'Danh mục');
    categoryLabel.append(category);
    fields.append(categoryLabel);
    const report = el('p', 'blog-notice');
    report.setAttribute('role', 'status');
    const actions = el('div', 'blog-actions');
    const submit = el('button', 'btn lumi-btn-primary', 'Cập nhật');
    submit.type = 'submit';
    const cancel = () => {
        line.remove();
        quickEdit = null;
        trigger.focus();
    };
    actions.append(submit, button('Hủy', cancel));
    form.append(el('h3', 'blog-quick-title', 'Sửa nhanh'), fields, report, actions);
    form.addEventListener('submit', event => {
        event.preventDefault();
        const values = Object.fromEntries(new FormData(form));
        const payload = { ...values, categoryId: Number(category.value) || null, rowVersion: article.rowVersion };
        actionNotice(() => blog.send('/Articles/Data/' + article.id + '/QuickEdit', payload, 'PUT'), 'Đã cập nhật thông tin bài viết.', submit, report);
    });
    form.addEventListener('keydown', event => {
        if (event.key !== 'Escape') return;
        event.preventDefault();
        cancel();
    });
    panel.append(form);
    line.append(panel);
    row.after(line);
    title.focus();
}

choices.addEventListener('change', () => {
    selected.clear();
    if (choices.checked) current.forEach(article => selected.add(article.id));
    syncSelection();
});
root.querySelectorAll('[data-state]').forEach(tab => tab.addEventListener('click', () => {
    filter.status = tab.dataset.state;
    root.querySelectorAll('[data-state]').forEach(item => item.setAttribute('aria-pressed', String(item === tab)));
    load();
}));
search.addEventListener('input', debounce(() => load()));
categoryFilter.addEventListener('change', () => load());
query('[data-sort]').addEventListener('change', () => load());
for (const control of root.querySelectorAll('[data-bulk-action]')) control.addEventListener('click', () => {
    const action = control.dataset.bulkAction;
    const ids = [...selected];
    const update = (categoryId, buttonToDisable) => actionNotice(() => blog.send('/Articles/Data/Bulk', { ids, action, categoryId }),
        'Đã cập nhật ' + ids.length + ' bài viết.', buttonToDisable);
    if (action === 'category') {
        const select = el('select', 'form-select');
        select.setAttribute('aria-label', 'Danh mục mới');
        optionList(select, categories, 'Chọn danh mục');
        const apply = button('Đổi danh mục', event => update(Number(select.value), event.currentTarget), 'btn lumi-btn-primary');
        apply.disabled = true;
        select.addEventListener('change', () => { apply.disabled = !select.value; });
        openDialog(dialog, 'Đổi danh mục bài viết', select, apply);
    } else if (action === 'trashed' || action === 'draft') {
        const title = action === 'trashed' ? 'Đưa vào thùng rác' : 'Chuyển về nháp';
        confirmAction(title, 'Các bài công khai trong ' + ids.length + ' bài đã chọn sẽ được gỡ khỏi Góc thư giãn.',
            title, target => update(null, target));
    } else update(null, control);
});

blog.get('/Categories/Data').then(items => {
    categories = items;
    optionList(categoryFilter, items, 'Tất cả danh mục');
}).catch(error => notice(feedback, error.message, true));
load();
