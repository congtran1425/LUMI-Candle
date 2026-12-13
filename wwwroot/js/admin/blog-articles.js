import { api, button, connectDialogs, debounce, el, iconButton, inputCheck, localImage, notice, openDialog,
    optionList, pagination, pill, setCounts, states, timeText, wholeNumber } from './blog-ui.js';

const root = document.querySelector('[data-blog-articles]');
const blog = api(root);
const query = selector => root.querySelector(selector);
const filter = { status: 'all', page: 1 };
const selected = new Set();
const choices = query('[data-select-all]');
const dialog = query('[data-article-dialog]');
const feedback = query('[data-notice]');
const categoryFilter = query('[data-category]');
const search = query('[data-search]');
let categories = [];
let current = [];
let request = 0;

connectDialogs(root);

function syncSelection() {
    query('[data-bulk]').hidden = selected.size === 0;
    query('[data-selection]').textContent = selected.size + ' bài đã chọn';
    choices.checked = current.length > 0 && selected.size === current.length;
    choices.indeterminate = selected.size > 0 && !choices.checked;
    choices.disabled = current.length === 0;
    for (const input of root.querySelectorAll('[data-row-check]')) input.checked = selected.has(Number(input.dataset.rowCheck));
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
        filter.page = data.page;
        current = data.rows;
        selected.clear();
        setCounts(root, data.stats, data.counts);
        query('[data-rows]').replaceChildren(...(current.length ? current.map(makeRow) : [emptyRow('Không tìm thấy bài viết.')]));
        pagination(query('[data-pages]'), data, load);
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
    if (value instanceof Node) column.append(value);
    else column.textContent = value;
    return column;
}

function makeRow(article) {
    const row = el('tr');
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
    }
    const text = el('div');
    const title = el('strong', 'blog-post-title', article.title);
    if (article.isFeatured) {
        const star = el('i', 'fa-solid fa-star blog-featured');
        star.title = 'Bài nổi bật';
        star.setAttribute('aria-label', 'Bài nổi bật');
        title.append(' ', star);
    }
    text.append(title, el('small', 'blog-subtext', article.slug));
    summary.append(text);
    const badge = el('span', 'admin-status', states[article.state]);
    badge.dataset.status = article.state;
    const updated = el('span', '', timeText.format(new Date(article.updatedAt)));
    if (article.state === 'scheduled') updated.title = 'Đăng lúc ' + timeText.format(new Date(article.publishedAt));
    const commentCount = el('div', '', wholeNumber.format(article.comments));
    if (article.pending) commentCount.append(el('small', 'blog-subtext', article.pending + ' chờ'));
    const actions = el('div', 'blog-actions blog-row-actions');
    if (article.state !== 'trashed') {
        const edit = el('a', 'btn btn-sm lumi-btn-outline', 'Sửa');
        edit.href = blog.base + '/Articles/' + article.id + '/Edit';
        actions.append(edit);
    }
    if (article.state === 'published') {
        const view = el('a', 'btn btn-sm lumi-btn-outline', 'Xem');
        view.href = root.dataset.public + '/' + encodeURIComponent(article.slug);
        view.target = '_blank';
        view.rel = 'noopener';
        actions.append(view);
    }
    actions.append(iconButton('fa-ellipsis', 'Thao tác với ' + article.title, () => showActions(article)));
    row.append(cell(check), cell(summary), cell(article.category ? pill(article.category, article.color) : 'Chưa phân loại'),
        cell(article.authorName), cell(badge), cell(wholeNumber.format(article.views), 'text-end'),
        cell(commentCount, 'text-end'), cell(updated), cell(actions));
    return row;
}

async function actionNotice(run, message) {
    try {
        await run();
        if (dialog.open) dialog.close();
        notice(feedback, message);
        await load(filter.page);
    } catch (error) {
        const place = dialog.open ? dialog.querySelector('[data-dialog-content]') : null;
        if (place) {
            place.querySelector('.blog-error-text')?.remove();
            place.prepend(el('p', 'blog-error-text', error.message));
        } else notice(feedback, error.message, true);
    }
}

function changeState(article, status) {
    return actionNotice(async () => {
        const data = await blog.get('/Articles/Data/' + article.id);
        await blog.send('/Articles/Data/' + article.id + '/Status', { status, rowVersion: data.input.rowVersion });
    }, status === 'trashed' ? 'Đã đưa bài vào thùng rác.' : 'Đã khôi phục bài về bản nháp.');
}

function showActions(article) {
    const actions = el('div', 'blog-actions');
    if (article.state === 'trashed') {
        actions.append(button('Khôi phục', () => changeState(article, 'restore')));
        actions.append(button('Xóa vĩnh viễn', () => openDialog(dialog, 'Xóa vĩnh viễn bài viết',
            el('p', '', 'Xóa bài «' + article.title + '» cùng bình luận và cảm xúc của bài?'),
            button('Xác nhận xóa', () => actionNotice(() => blog.send('/Articles/Data/' + article.id, {}, 'DELETE'),
                'Đã xóa bài viết.'), 'btn blog-button-danger')), 'btn blog-button-danger'));
    } else {
        actions.append(button('Nhân bản', () => actionNotice(async () => {
            const copy = await blog.send('/Articles/Data/' + article.id + '/Duplicate');
            window.location.assign(blog.base + '/Articles/' + copy.id + '/Edit');
        }, 'Đã nhân bản bài viết.')));
        actions.append(button('Đưa vào thùng rác', () => changeState(article, 'trashed'), 'btn blog-button-danger'));
    }
    openDialog(dialog, article.title, actions);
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
    const update = categoryId => actionNotice(() => blog.send('/Articles/Data/Bulk', { ids, action, categoryId }),
        'Đã cập nhật ' + ids.length + ' bài viết.');
    if (action === 'category') {
        const select = el('select', 'form-select');
        select.setAttribute('aria-label', 'Danh mục mới');
        optionList(select, categories, 'Chọn danh mục');
        const apply = button('Đổi danh mục', () => update(Number(select.value)), 'btn lumi-btn-primary');
        apply.disabled = true;
        select.addEventListener('change', () => { apply.disabled = !select.value; });
        openDialog(dialog, 'Đổi danh mục bài viết', select, apply);
    } else if (action === 'trashed') {
        openDialog(dialog, 'Đưa vào thùng rác', el('p', '', ids.length + ' bài sẽ được gỡ khỏi trang công khai.'),
            button('Đưa vào thùng rác', () => update(null), 'btn blog-button-danger'));
    } else update(null);
});

blog.get('/Categories/Data').then(items => {
    categories = items;
    optionList(categoryFilter, items, 'Tất cả danh mục');
}).catch(error => notice(feedback, error.message, true));
load();
