import { loadJson, sendJson } from '../store-api.js';

export function createImageLibrary(form, rows, onChoose) {
    const modal = form.closest('.modal');
    const library = document.getElementById('product-library');
    const grid = document.getElementById('image-items');
    const template = document.getElementById('product-library-item').content.firstElementChild;
    const search = document.getElementById('image-search');
    const source = document.getElementById('image-source');
    const upload = document.getElementById('image-upload');
    const back = document.getElementById('image-back');
    const status = document.getElementById('image-feedback');
    const url = library.dataset.url;
    let entries = [];
    let target;
    let opener;
    let busy = false;
    let revision = 0;

    function report(message, failed = false) {
        status.textContent = message;
        status.classList.toggle('text-danger', failed);
    }

    function setBusy(value) {
        busy = value;
        upload.disabled = value;
        grid.inert = value;
        library.setAttribute('aria-busy', String(value));
    }

    function render() {
        const keyword = search.value.trim().toLocaleLowerCase('vi-VN');
        const pending = new Set(Array.from(rows.children, row => row.dataset.imagePath));
        const items = [];
        for (const entry of entries) {
            const used = entry.inUse || pending.has(entry.path);
            const canDelete = entry.uploadId && !used;
            if (!entry.name.toLocaleLowerCase('vi-VN').includes(keyword)
                || (source.value === 'bundled' && entry.uploadId)
                || (source.value === 'uploaded' && !entry.uploadId)
                || (source.value === 'unused' && !canDelete)) continue;

            const item = template.cloneNode(true);
            const choose = item.querySelector('.library-select');
            const remove = item.querySelector('[data-delete-file]');
            item.querySelector('img').src = form.dataset.root + entry.path.slice(1);
            item.querySelector('.library-name').textContent = entry.name;
            choose.title = entry.name;
            choose.disabled = !target;
            choose.setAttribute('aria-pressed', String(target?.dataset.imagePath === entry.path));
            choose.addEventListener('click', () => {
                onChoose(target, entry.path);
                close();
            });
            item.querySelector('.library-status').textContent = !entry.uploadId ? 'Có sẵn'
                : used ? 'Đang dùng' : 'Đã tải lên';
            remove.hidden = !canDelete;
            remove.setAttribute('aria-label', 'Xóa tệp ' + entry.name);
            remove.addEventListener('click', () => deleteImage(entry));
            items.push(item);
        }
        grid.replaceChildren(...items);
        report(items.length ? '' : 'Không có ảnh phù hợp.');
    }

    async function refresh() {
        const current = ++revision;
        entries = [];
        grid.replaceChildren();
        report('Đang tải thư viện ảnh…');
        try {
            const data = await loadJson(url);
            if (revision !== current) return;
            entries = data;
            render();
        } catch (error) {
            if (revision === current) report(error.message, true);
        }
    }

    async function deleteImage(entry) {
        if (busy || !window.confirm('Xóa vĩnh viễn tệp “' + entry.name + '” khỏi thư viện?')) return;
        setBusy(true);
        try {
            await sendJson(url + '/' + entry.uploadId, form, {}, 'DELETE');
            entries = entries.filter(item => item.path !== entry.path);
            render();
            report('Đã xóa tệp ảnh.');
            back.focus();
        } catch (error) {
            report(error.message, true);
        } finally {
            setBusy(false);
        }
    }

    upload.addEventListener('change', async () => {
        const file = upload.files[0];
        upload.value = '';
        if (!file || busy) return;
        if (file.size > 5 * 1024 * 1024 || !file.size) {
            report('Vui lòng chọn tệp ảnh không trống, tối đa 5 MB.', true);
            return;
        }
        setBusy(true);
        report('Đang tải ảnh lên…');
        const data = new FormData();
        data.append('image', file);
        try {
            const result = await sendJson(url, form, data);
            if (target) {
                onChoose(target, result.path);
                close();
            } else {
                search.value = '';
                source.value = 'uploaded';
                await refresh();
            }
        } catch (error) {
            report(error.message, true);
        } finally {
            setBusy(false);
        }
    });

    function open(row = null) {
        target = row;
        opener = document.activeElement;
        search.value = '';
        source.value = 'all';
        form.hidden = true;
        library.hidden = false;
        modal.setAttribute('aria-labelledby', 'image-library-title');
        back.textContent = target ? 'Quay lại' : 'Đóng';
        const label = target?.querySelector('[data-variant-name]').value.trim();
        document.getElementById('image-context').textContent = target
            ? 'Chọn ảnh cho ' + (label || 'biến thể mới')
            : 'Chỉ có thể xóa ảnh tải lên chưa được sử dụng.';
        library.querySelector('.modal-body').scrollTop = 0;
        back.focus();
        refresh();
    }

    function close() {
        revision++;
        library.hidden = true;
        form.hidden = false;
        modal.setAttribute('aria-labelledby', 'product-modal-title');
        if (target) opener?.focus();
        target = null;
        grid.replaceChildren();
    }

    search.addEventListener('input', render);
    source.addEventListener('change', render);
    modal.addEventListener('hide.bs.modal', event => {
        if (busy) event.preventDefault();
        else if (target) {
            event.preventDefault();
            close();
        }
    });
    modal.addEventListener('hidden.bs.modal', close);
    return { open };
}
