import { loadJson, sendJson } from './store-api.js';
import { button, el, notice, timeText } from './admin/blog-ui.js';

const root = document.querySelector('[data-blog-reading]');
const base = root.dataset.base;
const form = root.querySelector('[data-engagement-form]');
const commentForm = root.querySelector('[data-comment-form]');
const feedback = root.querySelector('[data-community-status]');
const list = root.querySelector('[data-public-comments]');
let parentId = null;
let updating = false;

async function load() {
    const { reactions, comments } = await loadJson(base + '/Engagement');
    const counts = new Map(reactions.counts.map(item => [item.type, item.count]));
    for (const item of root.querySelectorAll('[data-reaction]')) {
        const type = Number(item.dataset.reaction);
        item.setAttribute('aria-pressed', String(reactions.selected === type));
        item.querySelector('span').textContent = counts.get(type) ?? 0;
    }
    const byParent = new Map();
    for (const comment of comments) {
        if (!byParent.has(comment.parentCommentId)) byParent.set(comment.parentCommentId, []);
        byParent.get(comment.parentCommentId).push(comment);
    }
    const parents = byParent.get(null) ?? [];
    list.replaceChildren(...(parents.length ? parents.map(item => {
        const thread = renderComment(item);
        for (const reply of byParent.get(item.id) ?? []) thread.append(renderComment(reply));
        return thread;
    }) : [el('p', '', 'Chưa có bình luận.')]));
    list.setAttribute('aria-busy', 'false');
}

function renderComment(comment) {
    const box = el('article', 'reading-comment');
    if (comment.parentCommentId) box.classList.add('reading-comment-reply');
    const header = el('div', 'reading-comment-author');
    header.append(el('strong', '', comment.author), el('time', '', timeText.format(new Date(comment.createdAt))));
    if (comment.isAuthorReply) header.append(el('small', '', 'Tác giả'));
    if (comment.isVerifiedBuyer) header.append(el('small', '', 'Khách đã mua'));
    const like = button('Thích · ' + comment.likes, () => apply(like, () => sendJson(base + '/Comments/' + comment.id + '/Like', form, {})),
        'btn btn-sm lumi-btn-outline');
    like.setAttribute('aria-pressed', String(comment.liked));
    const actions = el('div', 'reading-comment-actions');
    actions.append(like);
    if (commentForm && !comment.parentCommentId) {
        actions.append(button('Trả lời', () => selectParent(comment), 'btn btn-sm lumi-btn-outline'));
    }
    box.append(header, el('p', 'reading-comment-text', comment.content), actions);
    return box;
}

function selectParent(comment) {
    parentId = comment?.id ?? null;
    const target = commentForm.querySelector('[data-reply-to]');
    target.hidden = !parentId;
    target.querySelector('span').textContent = comment ? 'Đang trả lời ' + comment.author : '';
    if (comment) commentForm.elements.content.focus();
}

async function apply(control, action) {
    if (updating) return;
    updating = true;
    control.disabled = true;
    notice(feedback, '');
    try {
        await action();
        await load();
    } catch (error) {
        notice(feedback, error.message, true);
    } finally {
        updating = false;
        control.disabled = false;
    }
}

form.addEventListener('click', event => {
    const reaction = event.target.closest('[data-reaction]');
    if (reaction) apply(reaction, () => sendJson(base + '/Reaction', form, { reactionType: Number(reaction.dataset.reaction) }));
});
if (commentForm) {
    commentForm.querySelector('[data-cancel-reply]').addEventListener('click', () => selectParent(null));
    commentForm.addEventListener('submit', event => {
        event.preventDefault();
        apply(event.submitter, async () => {
            const result = await sendJson(base + '/Comments', form, {
                content: commentForm.elements.content.value, guestName: commentForm.elements.guestName?.value, parentId
            });
            commentForm.elements.content.value = '';
            selectParent(null);
            notice(feedback, result.approved ? 'Đã gửi bình luận.' : 'Bình luận đã được gửi và đang chờ duyệt.');
        });
    });
}
load().catch(error => {
    list.setAttribute('aria-busy', 'false');
    notice(feedback, error.message, true);
});
