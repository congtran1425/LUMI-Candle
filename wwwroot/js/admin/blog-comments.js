import { api, button, connectDialogs, debounce, el, inputCheck, notice, openDialog, optionList,
    pagination, pill, setCounts, timeText } from './blog-ui.js';

const root = document.querySelector('[data-blog-comments]');
const blog = api(root);
const query = selector => root.querySelector(selector);
const filter = { status: 'pending', page: 1 };
const selected = new Set();
const dialog = query('[data-comment-dialog]');
const feedback = query('[data-notice]');
const form = query('[data-settings]');
const articleFilter = query('[data-article-filter]');
const search = query('[data-search]');
let keywords = [];
let latest = 0;
const fromArticle = new URLSearchParams(window.location.search).get('articleId');
let initialArticle = /^[1-9]\d*$/.test(fromArticle ?? '') && Number(fromArticle) <= 2147483647 ? fromArticle : '';

connectDialogs(root);

async function load(page = 1) {
    const request = ++latest;
    const params = new URLSearchParams({ status: filter.status, q: search.value, page });
    const articleId = initialArticle || articleFilter.value;
    if (articleId) params.set('articleId', articleId);
    try {
        const data = await blog.get('/Comments/Data?' + params);
        if (request !== latest) return;
        filter.page = data.page;
        selected.clear();
        setCounts(root, { ...data.stats, removed: data.stats.hidden + data.stats.spam }, data.stats);
        optionList(articleFilter, data.articles, 'Tất cả bài viết');
        if (initialArticle) {
            const exists = [...articleFilter.options].some(option => option.value === initialArticle);
            initialArticle = '';
            if (!exists) return load();
            articleFilter.value = articleId;
        }
        query('[data-comments]').replaceChildren(...(data.rows.length ? data.rows.map(card) : [el('p', 'blog-empty', 'Chưa có bình luận trong mục này.')]));
        pagination(query('[data-pages]'), data, load);
        updateSelection();
    } catch (error) {
        if (request === latest) notice(feedback, error.message, true);
    }
}

function updateSelection() {
    query('[data-bulk]').hidden = selected.size === 0;
    query('[data-selection]').textContent = selected.size + ' bình luận đã chọn';
}

function card(comment) {
    const box = el('article', 'blog-comment-card');
    box.dataset.commentState = comment.status;
    const upper = el('div', 'blog-comment-head');
    const check = inputCheck('Chọn bình luận của ' + comment.authorName, checked => {
        if (checked) selected.add(comment.id);
        else selected.delete(comment.id);
        updateSelection();
    });
    const avatar = el('div', 'blog-avatar', [...comment.authorName][0]?.toUpperCase() ?? 'L');
    avatar.setAttribute('aria-hidden', 'true');
    const info = el('div');
    const author = el('strong', '', comment.authorName);
    const time = el('small', 'blog-subtext', [comment.email, timeText.format(new Date(comment.createdAt))].filter(Boolean).join(' · '));
    const article = el('a', 'blog-subtext', comment.title);
    article.href = root.dataset.public + '/' + encodeURIComponent(comment.slug);
    article.target = '_blank';
    article.rel = 'noopener';
    info.append(author, time, article);
    const markers = el('div', 'blog-actions blog-comment-markers');
    if (comment.isVerifiedBuyer) markers.append(pill('Khách đã mua', 'sage'));
    if (comment.isAuthorReply) markers.append(pill('Tác giả', 'sand'));
    if (comment.spamReason) markers.append(pill('Nghi spam · ' + comment.spamReason, 'rose'));
    if (comment.blocked) markers.append(pill('Đã chặn bình luận', 'stone'));
    upper.append(check, avatar, info, markers);
    const body = el('p', 'blog-comment-text', comment.content);
    const actions = el('div', 'blog-actions');
    const path = '/Comments/Data/' + comment.id;
    const run = (action, data = {}) => actionNotice(() => blog.send(path + '/' + action, data));
    if (comment.status !== 'approved') actions.append(button('Duyệt', () => run('approve')));
    if (!comment.parentCommentId && ['approved', 'pending'].includes(comment.status)) {
        actions.append(button('Trả lời', event => openReply(box, path, event.currentTarget)));
    }
    if (comment.status !== 'hidden') actions.append(button('Ẩn', () => run('hide')));
    if (comment.status !== 'spam' || (comment.canBlock && !comment.blocked)) {
        actions.append(button('Spam', () => {
            const block = inputCheck('Chặn tài khoản này bình luận', () => {});
            const label = el('label', 'blog-check');
            label.append(block, ' Chặn tài khoản này bình luận');
            label.hidden = !comment.canBlock || comment.blocked;
            openDialog(dialog, 'Đánh dấu spam', label, button('Đánh dấu spam', () => run('spam', { blockUser: block.checked })));
        }));
    }
    actions.append(button('Xóa', () => confirmRemoval([comment.id], () => blog.send(path, {}, 'DELETE')),
        'btn btn-sm blog-button-danger'));
    box.append(upper, body, actions);
    return box;
}

function openReply(box, path, trigger) {
    const existing = box.querySelector('form');
    if (existing) {
        existing.querySelector('textarea').focus();
        return;
    }
    const editor = el('form', 'blog-fields blog-reply');
    const heading = el('label', '', 'Trả lời với tên LUMI Candle');
    const content = el('textarea', 'form-control');
    content.rows = 3;
    content.maxLength = 2000;
    content.required = true;
    heading.append(content);
    const actions = el('div', 'blog-actions');
    const send = el('button', 'btn btn-sm lumi-btn-primary', 'Gửi trả lời');
    send.type = 'submit';
    actions.append(send, button('Hủy', () => { editor.remove(); trigger.focus(); }));
    editor.append(heading, actions);
    editor.addEventListener('submit', async event => {
        event.preventDefault();
        send.disabled = true;
        await actionNotice(() => blog.send(path + '/Reply', { content: content.value.trim() }));
        send.disabled = false;
    });
    box.append(editor);
    content.focus();
}

function confirmRemoval(ids, execute) {
    openDialog(dialog, 'Xóa bình luận', el('p', '', 'Xóa ' + ids.length + ' bình luận đã chọn và các trả lời của chúng?'),
        button('Xác nhận xóa', () => actionNotice(execute), 'btn blog-button-danger'));
}

async function actionNotice(run) {
    try {
        await run();
        if (dialog.open) dialog.close();
        notice(feedback, 'Đã cập nhật bình luận.');
        await load(filter.page);
    } catch (error) {
        if (dialog.open) {
            const body = dialog.querySelector('[data-dialog-content]');
            body.querySelector('.blog-error-text')?.remove();
            body.prepend(el('p', 'blog-error-text', error.message));
        } else notice(feedback, error.message, true);
    }
}

async function showReactions() {
    const days = query('[data-reaction-days]').value;
    const place = query('[data-reactions]');
    try {
        const data = await blog.get('/Reactions/Summary?days=' + days);
        if (query('[data-reaction-days]').value !== days) return;
        place.replaceChildren(...(data.rows.length ? data.rows.map(row => {
            const item = el('div', 'blog-reaction-summary');
            const stats = el('small', '', ['❤️ ' + row.love, '🕯️ ' + row.warm, '💡 ' + row.helpful, '😌 ' + row.calm].join(' · '));
            const bars = el('div', 'blog-reaction-bars');
            bars.setAttribute('role', 'img');
            bars.setAttribute('aria-label', 'Tỷ lệ cảm xúc: ' + stats.textContent);
            for (const key of ['love', 'warm', 'helpful', 'calm']) {
                const bar = el('span');
                bar.dataset.reactionType = key;
                bar.style.flexGrow = row[key];
                bars.append(bar);
            }
            item.append(el('strong', '', row.title), bars, stats);
            return item;
        }) : [el('p', 'blog-empty', 'Chưa có cảm xúc trong khoảng thời gian này.')]));
    } catch (error) {
        notice(place, error.message, true);
    }
}

function renderKeywords() {
    query('[data-keywords]').replaceChildren(...keywords.map(word => button(word + ' ×', () => {
        keywords = keywords.filter(item => item !== word);
        renderKeywords();
    }, 'blog-pill blog-keyword')));
}

function addKeywords() {
    const entered = form.elements.keyword.value.split(',').map(word => word.trim()).filter(Boolean);
    keywords = [...new Set([...keywords, ...entered])];
    form.elements.keyword.value = '';
    renderKeywords();
}

async function loadSettings() {
    const state = await blog.get('/Comments/Settings');
    for (const field of form.querySelectorAll('input[type=checkbox]')) field.checked = state[field.name];
    keywords = state.blockedKeywords.split(',').map(word => word.trim()).filter(Boolean);
    renderKeywords();
    form.querySelector('button[type=submit]').disabled = false;
}

form.elements.keyword.addEventListener('keydown', event => {
    if (event.key === 'Enter' && !event.isComposing) {
        event.preventDefault();
        addKeywords();
    }
});
form.addEventListener('submit', async event => {
    event.preventDefault();
    addKeywords();
    const data = Object.fromEntries([...form.querySelectorAll('input[type=checkbox]')].map(field => [field.name, field.checked]));
    const submit = form.querySelector('button[type=submit]');
    submit.disabled = true;
    try {
        await blog.send('/Comments/Settings', { ...data, blockedKeywords: keywords.join(', ') }, 'PUT');
        notice(query('[data-settings-status]'), 'Đã lưu cài đặt.');
    } catch (error) {
        notice(query('[data-settings-status]'), error.message, true);
    } finally {
        submit.disabled = false;
    }
});
root.querySelectorAll('[data-state]').forEach(tab => tab.addEventListener('click', () => {
    filter.status = tab.dataset.state;
    root.querySelectorAll('[data-state]').forEach(item => item.setAttribute('aria-pressed', String(item === tab)));
    load();
}));
search.addEventListener('input', debounce(() => load()));
articleFilter.addEventListener('change', () => load());
query('[data-reaction-days]').addEventListener('change', showReactions);
root.querySelectorAll('[data-bulk-action]').forEach(control => control.addEventListener('click', () => {
    const action = control.dataset.bulkAction;
    const ids = [...selected];
    const execute = () => blog.send('/Comments/Data/Bulk', { ids, action });
    if (action === 'delete') confirmRemoval(ids, execute);
    else actionNotice(execute);
}));

load();
showReactions();
loadSettings().catch(error => notice(query('[data-settings-status]'), error.message, true));
