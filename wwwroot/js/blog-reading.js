import { loadJson, sendJson } from './store-api.js';
import { button, el, notice, timeText } from './admin/blog-ui.js';
import { cartItemKey, updateCart } from './customer/storage.js';

const relativeFormatter = new Intl.RelativeTimeFormat('vi', { numeric: 'auto' });
const page = document.querySelector('[data-reading-page]');
if (page) {
    setupContents(page);
    setupRecommendations(page);
    const community = page.querySelector('[data-blog-reading]');
    if (community) setupDiscussion(community);
}

function setupContents(page) {
    const links = [...page.querySelectorAll('[data-reading-heading]')];
    const headings = [...new Set(links.map(link => document.getElementById(link.hash.slice(1))).filter(Boolean))];
    if (!headings.length) return;

    function highlightActive() {
        let current = headings[0];
        for (const heading of headings) {
            if (heading.getBoundingClientRect().top > 150) break;
            current = heading;
        }
        for (const link of links) {
            if (link.hash === '#' + current.id) link.setAttribute('aria-current', 'location');
            else link.removeAttribute('aria-current');
        }
    }

    if ('IntersectionObserver' in window) {
        const observer = new IntersectionObserver(highlightActive, { rootMargin: '-150px 0px -25% 0px' });
        headings.forEach(heading => observer.observe(heading));
    }
    window.addEventListener('hashchange', highlightActive);
    highlightActive();
    const mobile = page.querySelector('[data-reading-mobile-toc]');
    mobile.addEventListener('click', event => {
        const link = event.target.closest('a[href^="#"]');
        if (link) mobile.open = false;
    });
}

function setupRecommendations(page) {
    const status = page.querySelector('[data-reading-cart-notice]');
    if (!status) return;

    let toastTimer;
    function showToast(message) {
        clearTimeout(toastTimer);
        status.textContent = message;
        status.hidden = false;
        toastTimer = setTimeout(() => { status.hidden = true; }, 4200);
    }

    page.addEventListener('click', async event => {
        const action = event.target.closest('[data-reading-add]');
        if (!action || action.disabled) return;

        const { productId, sku, name, image, variantId, variant, price, stock } = action.dataset;
        const line = { id: Number(productId), sku, name, image, variantId: Number(variantId), variant, price, quantity: 1 };
        action.disabled = true;
        try {
            await updateCart(cart => {
                const existing = cart.find(item => cartItemKey(item) === cartItemKey(line));
                const nextQuantity = (existing?.quantity ?? 0) + 1;
                if (nextQuantity > Math.min(Number(stock), 50)) throw new Error('Số lượng trong giỏ đã đạt mức còn hàng.');
                if (existing) Object.assign(existing, line, { quantity: nextQuantity });
                else cart.push(line);
                return cart;
            });
            showToast('Đã thêm sản phẩm vào giỏ hàng.');
        } catch (error) {
            showToast(error.message === 'Số lượng trong giỏ đã đạt mức còn hàng.'
                ? error.message : 'Không thể cập nhật giỏ hàng. Bạn hãy thử lại.');
        } finally {
            action.disabled = false;
        }
    });
}

function setupDiscussion(root) {
    const base = root.dataset.base;
    const form = root.querySelector('[data-engagement-form]');
    const commentForm = root.querySelector('[data-comment-form]');
    const feedback = root.querySelector('[data-community-status]');
    const list = root.querySelector('[data-public-comments]');
    const pending = root.querySelector('[data-pending-comments]');
    const sort = root.querySelector('[data-comment-sort]');
    const more = root.querySelector('[data-more-comments]');
    const reactionButtons = [...root.querySelectorAll('[data-reaction]')];
    let selected = null;
    let counts = new Map();
    let parentId = null;
    let currentPage = 1;
    let loading = false;
    let writing = false;

    function showReactions() {
        for (const item of reactionButtons) {
            const type = Number(item.dataset.reaction);
            item.setAttribute('aria-pressed', String(selected === type));
            item.querySelector('[data-reaction-count]').textContent = counts.get(type) ?? 0;
        }
    }

    function renderComment(comment, replies = []) {
        const box = el('article', 'reading-comment');
        const avatar = comment.isAuthorReply ? el('img', 'reading-avatar') : el('span', 'reading-avatar', ([...comment.author.trim()][0] ?? 'L').toLocaleUpperCase('vi'));
        if (comment.isAuthorReply) {
            avatar.src = new URL('../images/lumi/logo.jpg', import.meta.url).href;
            avatar.alt = '';
        } else {
            avatar.setAttribute('aria-hidden', 'true');
        }
        const body = el('div', 'reading-comment-body');
        const header = el('div', 'reading-comment-author');
        header.append(el('strong', '', comment.author));
        if (comment.isAuthorReply) header.append(el('small', 'reading-author-tag', 'Tác giả'));
        if (comment.isVerifiedBuyer) header.append(el('small', 'reading-buyer-tag', 'Đã mua hàng'));
        const stamp = el('time', '', relativeTime(comment.createdAt));
        stamp.dateTime = comment.createdAt;
        stamp.title = timeText.format(new Date(comment.createdAt));
        header.append(stamp);

        const actions = el('div', 'reading-comment-actions');
        if (comment.pending) {
            actions.append(el('span', 'reading-pending-tag', 'Đang chờ duyệt'));
        } else {
            const like = button('♡ ' + comment.likes, async () => {
                await apply(like, async () => {
                    await sendJson(base + '/Comments/' + comment.id + '/Like', form, {});
                    comment.likes += comment.liked ? -1 : 1;
                    comment.liked = !comment.liked;
                    showLike();
                });
            }, 'reading-comment-link');
            function showLike() {
                like.textContent = (comment.liked ? '♥ ' : '♡ ') + comment.likes;
                like.setAttribute('aria-pressed', String(comment.liked));
                like.setAttribute('aria-label', (comment.liked ? 'Bỏ thích' : 'Thích') + ' bình luận, ' + comment.likes + ' lượt thích');
            }
            showLike();
            actions.append(like);
            if (commentForm && !comment.parentCommentId) {
                actions.append(button('Trả lời', () => selectParent(comment), 'reading-comment-link'));
            }
        }

        body.append(header, el('p', 'reading-comment-text', comment.content), actions);
        if (replies.length) {
            const thread = el('div', 'reading-comment-replies');
            thread.append(...replies.map(reply => renderComment(reply)));
            body.append(thread);
        }
        box.append(avatar, body);
        return box;
    }

    function renderComments(comments) {
        const replies = new Map();
        const threads = [];
        for (const comment of comments) {
            if (comment.parentCommentId == null) threads.push(comment);
            else {
                if (!replies.has(comment.parentCommentId)) replies.set(comment.parentCommentId, []);
                replies.get(comment.parentCommentId).push(comment);
            }
        }
        if (sort.value === 'newest') threads.reverse();
        return threads.map(item => renderComment(item, replies.get(item.id) ?? []));
    }

    function showDiscussion(data, next) {
        currentPage = next;
        selected = data.reactions.selected;
        counts = new Map(data.reactions.counts.map(item => [item.type, item.count]));
        showReactions();
        const rows = renderComments(data.comments);
        if (next === 1) list.replaceChildren(...(rows.length ? rows : [el('p', 'reading-comment-empty', 'Chưa có bình luận.')]));
        else list.append(...rows);
        for (const total of page.querySelectorAll('[data-comment-total]')) total.textContent = data.commentTotal;
        more.hidden = !data.remaining;
        more.textContent = 'Xem thêm ' + data.remaining + ' bình luận';
    }

    async function load(next = 1) {
        if (loading) return;
        loading = true;
        sort.disabled = true;
        more.disabled = true;
        list.setAttribute('aria-busy', 'true');
        try {
            const data = await loadJson(base + '/Engagement?' + new URLSearchParams({ page: next, sort: sort.value }));
            showDiscussion(data, next);
        } finally {
            loading = false;
            sort.disabled = false;
            more.disabled = false;
            list.setAttribute('aria-busy', 'false');
        }
    }

    function selectParent(comment) {
        parentId = comment?.id ?? null;
        const target = commentForm.querySelector('[data-reply-to]');
        target.hidden = !parentId;
        target.querySelector('span').textContent = comment ? 'Đang trả lời ' + comment.author : '';
        if (comment) commentForm.elements.content.focus();
    }

    async function apply(control, action) {
        if (writing || loading) return;
        writing = true;
        control.disabled = true;
        notice(feedback, '');
        try {
            await action();
        } catch (error) {
            notice(feedback, error.status === 429 ? 'Bạn thao tác hơi nhanh, thử lại sau ít phút nhé.' : error.message, true);
        } finally {
            writing = false;
            control.disabled = false;
        }
    }

    for (const reaction of reactionButtons) {
        reaction.addEventListener('click', () => apply(reaction, async () => {
            const oldSelection = selected;
            const oldCounts = new Map(counts);
            const type = Number(reaction.dataset.reaction);
            if (selected !== null) counts.set(selected, Math.max(0, (counts.get(selected) ?? 0) - 1));
            selected = selected === type ? null : type;
            if (selected !== null) counts.set(selected, (counts.get(selected) ?? 0) + 1);
            showReactions();
            try {
                await sendJson(base + '/Reaction', form, { reactionType: selected });
            } catch (error) {
                counts = oldCounts;
                selected = oldSelection;
                showReactions();
                throw error;
            }
        }));
    }

    if (commentForm) {
        const content = commentForm.elements.content;
        const count = commentForm.querySelector('[data-character-count]');
        const showLength = () => { count.textContent = content.value.length + ' / 2000'; };
        content.addEventListener('input', showLength);
        commentForm.querySelector('[data-cancel-reply]').addEventListener('click', () => selectParent(null));
        commentForm.addEventListener('submit', event => {
            event.preventDefault();
            apply(event.submitter, async () => {
                const text = content.value.trim();
                const guestName = commentForm.elements.guestName?.value;
                const website = commentForm.elements.website.value;
                const result = await sendJson(base + '/Comments', form, { content: text, guestName, parentId, website });
                if (!result.approved) {
                    pending.prepend(renderComment({
                        author: guestName || commentForm.dataset.author,
                        content: text, createdAt: new Date().toISOString(), pending: true
                    }));
                }
                content.value = '';
                showLength();
                selectParent(null);
                if (result.approved) sort.value = 'newest';
                await load();
                notice(feedback, result.approved ? 'Đã gửi bình luận.' : 'Cảm ơn bạn! Bình luận sẽ hiển thị sau khi được duyệt.');
            });
        });
    }
    sort.addEventListener('change', () => load().catch(error => notice(feedback, error.message, true)));
    more.addEventListener('click', () => load(currentPage + 1).catch(error => notice(feedback, error.message, true)));
    showDiscussion(JSON.parse(root.dataset.initialDiscussion), 1);
    list.setAttribute('aria-busy', 'false');
}


function relativeTime(date) {
    const minutes = Math.floor(Math.max(0, Date.now() - new Date(date).getTime()) / 60000);
    if (minutes < 1) return 'Vừa xong';
    if (minutes < 60) return relativeFormatter.format(-minutes, 'minute');
    if (minutes < 1440) return relativeFormatter.format(-Math.floor(minutes / 60), 'hour');
    if (minutes < 10080) return relativeFormatter.format(-Math.floor(minutes / 1440), 'day');
    return timeText.format(new Date(date));
}
