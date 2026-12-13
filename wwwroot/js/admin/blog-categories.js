import { api, button, connectDialogs, el, iconButton, inputCheck, localImage, notice, optionList,
    pill, slugify, wireDropHandle } from './blog-ui.js';
import { createMediaPicker, watchImageDrop } from './blog-media.js';

const root = document.querySelector('[data-blog-categories]');
const blog = api(root);
const query = selector => root.querySelector(selector);
const form = query('[data-category-form]');
const remove = query('[data-remove-category]');
const removeForm = query('[data-remove-form]');
const feedback = query('[data-notice]');
const picker = createMediaPicker(root, blog);
let rows = [];
let edited = null;
let removed = null;
let cover = '';
let busy = false;

connectDialogs(root);

function setCover(src) {
    cover = localImage(src);
    const image = query('[data-category-image]');
    if (cover) image.src = cover;
    else image.removeAttribute('src');
    image.hidden = !cover;
    query('[data-clear-cover]').hidden = !cover;
}

function edit(category) {
    edited = category?.id ?? null;
    form.reset();
    delete form.elements.slug.dataset.manual;
    for (const key of ['name', 'slug', 'description', 'colorKey']) {
        if (category) form.elements[key].value = category[key] ?? '';
    }
    form.elements.isVisible.checked = category?.isVisible ?? true;
    query('[data-form-title]').textContent = category ? 'Sửa danh mục' : 'Thêm danh mục';
    setCover(category?.coverImagePath);
    if (category) form.elements.name.focus();
}

async function refresh() {
    rows = await blog.get('/Categories/Data');
    query('[data-category-rows]').replaceChildren(...rows.map(makeRow));
    const filter = pill('Tất cả');
    filter.classList.add('blog-pill-all');
    query('[data-category-preview]').replaceChildren(filter, ...rows.map(item => {
        const chip = pill(item.name + ' · ' + item.publishedCount, item.colorKey);
        if (!item.isVisible || item.publishedCount === 0) {
            chip.classList.add('blog-pill-inactive');
            chip.title = item.isVisible ? 'Chưa có bài xuất bản' : 'Danh mục đang ẩn';
        }
        return chip;
    }));
}

function place(row, content) {
    const cell = el('td');
    cell.append(content);
    row.append(cell);
}

function makeRow(item, index) {
    const row = el('tr');
    row.dataset.reorderItem = '';
    const name = el('div', 'blog-category-name');
    name.append(pill(item.name, item.colorKey));
    if (item.description) name.append(el('small', 'blog-subtext', item.description));
    const controls = el('div', 'blog-actions blog-sort-controls');
    const grip = el('span', 'blog-grip');
    grip.innerHTML = '<i class="fa-solid fa-grip-vertical" aria-hidden="true"></i>';
    grip.title = 'Kéo để đổi thứ tự';
    const up = iconButton('fa-arrow-up', 'Đưa ' + item.name + ' lên', () => move(index, index - 1));
    const down = iconButton('fa-arrow-down', 'Đưa ' + item.name + ' xuống', () => move(index, index + 1));
    up.disabled = index === 0;
    down.disabled = index === rows.length - 1;
    controls.append(grip, up, down);
    const visibility = inputCheck('Hiển thị ' + item.name, visible => update(() =>
        blog.send('/Categories/Data/' + item.id, { ...item, isVisible: visible }, 'PUT'), 'Đã cập nhật hiển thị.'));
    visibility.checked = item.isVisible;
    visibility.classList.remove('form-check-input');
    visibility.setAttribute('role', 'switch');
    const actions = el('div', 'blog-actions blog-row-actions');
    actions.append(iconButton('fa-pen', 'Sửa ' + item.name, () => edit(item)),
        iconButton('fa-trash-can', 'Xóa ' + item.name, () => askRemove(item)));
    place(row, controls);
    place(row, name);
    place(row, el('small', 'blog-subtext', item.slug));
    place(row, String(item.articleCount));
    place(row, visibility);
    place(row, actions);
    wireDropHandle(grip, 'categories', index, move);
    return row;
}

async function update(run, message) {
    if (busy) return;
    busy = true;
    try {
        await run();
        notice(feedback, message);
        await refresh();
    } catch (error) {
        notice(feedback, error.message, true);
        try { await refresh(); } catch { /* The original error is already visible. */ }
    } finally {
        busy = false;
    }
}

function move(from, to) {
    if (from < 0 || to < 0 || from >= rows.length || to >= rows.length) return;
    const order = rows.map(row => row.id);
    order.splice(to, 0, ...order.splice(from, 1));
    update(() => blog.send('/Categories/Data/Reorder', { ids: order }), 'Đã lưu thứ tự danh mục.');
}

function askRemove(item) {
    removed = item;
    query('[data-remove-message]').textContent = 'Xóa danh mục «' + item.name + '»?';
    const destination = removeForm.elements.destination;
    optionList(destination, rows.filter(row => row.id !== item.id), 'Chọn danh mục');
    query('[data-destination-label]').hidden = item.articleCount === 0;
    destination.required = item.articleCount > 0;
    remove.showModal();
}

form.addEventListener('submit', event => {
    event.preventDefault();
    const fields = Object.fromEntries(new FormData(form));
    const key = edited;
    update(async () => {
        await blog.send(key ? '/Categories/Data/' + key : '/Categories/Data',
            { ...fields, coverImagePath: cover, isVisible: form.elements.isVisible.checked }, key ? 'PUT' : 'POST');
        edit(null);
    }, 'Đã lưu danh mục.');
});
form.elements.name.addEventListener('input', () => {
    if (!edited && !form.elements.slug.dataset.manual) form.elements.slug.value = slugify(form.elements.name.value, 120);
});
form.elements.slug.addEventListener('input', () => { form.elements.slug.dataset.manual = 'true'; });
query('[data-reset]').addEventListener('click', () => edit(null));
query('[data-pick-cover]').addEventListener('click', () => picker.open(setCover));
query('[data-clear-cover]').addEventListener('click', () => setCover(''));
watchImageDrop(query('[data-category-drop]'), file => picker.open(setCover, file));
removeForm.addEventListener('submit', event => {
    event.preventDefault();
    const move = Number(removeForm.elements.destination.value) || null;
    remove.close();
    update(async () => {
        await blog.send('/Categories/Data/' + removed.id, { moveToCategoryId: move }, 'DELETE');
        if (removed.id === edited) edit(null);
    }, 'Đã xóa danh mục.');
});

refresh().catch(error => notice(feedback, error.message, true));
