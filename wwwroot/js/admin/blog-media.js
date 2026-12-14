import { el, button, localImage, notice } from './blog-ui.js';

const maxBytes = 5 * 1024 * 1024;

export function watchImageDrop(element, handler) {
    const isFile = event => event.dataTransfer?.types.includes('Files');
    element.addEventListener('dragover', event => {
        if (!isFile(event)) return;
        event.preventDefault();
        event.stopPropagation();
        element.classList.add('is-drop-target');
    });
    element.addEventListener('dragleave', event => {
        if (!element.contains(event.relatedTarget)) element.classList.remove('is-drop-target');
    });
    element.addEventListener('drop', event => {
        if (!isFile(event)) return;
        event.preventDefault();
        event.stopPropagation();
        element.classList.remove('is-drop-target');
        const file = event.dataTransfer.files[0];
        if (file) handler(file);
    });
}

export function createMediaPicker(root, api) {
    const dialog = root.querySelector('[data-media-dialog]');
    const status = dialog.querySelector('[data-media-message]');
    const list = dialog.querySelector('[data-media-list]');
    const fileInput = dialog.querySelector('input[type=file]');
    const progress = dialog.querySelector('progress');
    let commit;
    let uploadPending = false;

    async function refresh() {
        try {
            const photos = await api.get('/Media');
            list.replaceChildren(...photos.map(photo => {
                const option = button('', () => {
                    if (uploadPending) return;
                    commit?.(photo.src);
                    dialog.close();
                }, 'blog-media-option');
                const image = el('img');
                image.src = localImage(photo.src);
                image.alt = '';
                image.loading = 'lazy';
                option.append(image, el('span', '', photo.label ?? 'Ảnh đã tải lên'));
                return option;
            }));
        } catch (error) {
            notice(status, error.message, true);
        }
    }

    function upload(file) {
        if (!file.size || file.size > maxBytes) return Promise.reject(new Error('Chỉ nhận ảnh có dung lượng tối đa 5 MB.'));
        return new Promise((resolve, reject) => {
            const request = new XMLHttpRequest();
            request.open('POST', api.base + '/Media');
            request.timeout = 45000;
            request.responseType = 'json';
            request.setRequestHeader('RequestVerificationToken', api.token());
            request.upload.addEventListener('progress', event => {
                if (event.lengthComputable) progress.value = Math.round(event.loaded / event.total * 100);
            });
            request.addEventListener('load', () => {
                if (request.status === 200 && localImage(request.response?.src)) resolve(request.response.src);
                else reject(new Error(request.response?.message ?? (request.status === 413
                    ? 'Chỉ nhận ảnh có dung lượng tối đa 5 MB.' : 'Không tải được ảnh. Hãy thử lại.')));
            });
            request.addEventListener('error', () => reject(new Error('Mất kết nối khi tải ảnh.')));
            request.addEventListener('timeout', () => reject(new Error('Tải ảnh quá lâu. Hãy thử lại.')));
            const data = new FormData();
            data.set('file', file);
            request.send(data);
        });
    }

    async function chooseFile(file) {
        if (!file || uploadPending) return;
        uploadPending = true;
        progress.value = 0;
        progress.hidden = false;
        fileInput.disabled = true;
        notice(status, 'Đang tải ảnh…');
        try {
            const src = await upload(file);
            const selected = commit;
            if (dialog.open) {
                selected?.(src);
                dialog.close();
            }
        } catch (error) {
            notice(status, error.message, true);
        } finally {
            uploadPending = false;
            fileInput.disabled = false;
            fileInput.value = '';
            progress.hidden = true;
        }
    }

    function open(callback, file = null) {
        if (uploadPending) return;
        commit = callback;
        notice(status, '');
        list.replaceChildren();
        if (!dialog.open) dialog.showModal();
        if (file) chooseFile(file);
        else refresh();
    }

    fileInput.addEventListener('change', () => chooseFile(fileInput.files[0]));
    watchImageDrop(dialog.querySelector('[data-library-drop]'), chooseFile);
    return { open };
}
