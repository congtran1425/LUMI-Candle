import { notice } from './blog-ui.js';

export function createCoverCrop(dialog, blog, commit) {
    const form = dialog.querySelector('[data-crop-form]');
    const canvas = dialog.querySelector('[data-crop-preview]');
    const report = dialog.querySelector('[data-crop-status]');
    const submit = form.querySelector('button[type="submit"]');
    const reset = dialog.querySelector('[data-reset-crop]');
    const close = dialog.querySelector('[data-close]');
    let image;
    let saving = false;
    let loading = 0;

    function draw() {
        if (!image) return;
        const zoom = Number(form.elements.zoom.value);
        const { naturalWidth: width, naturalHeight: height } = image;
        const scale = Math.max(canvas.width / width, canvas.height / height) * zoom;
        const cropWidth = canvas.width / scale;
        const cropHeight = canvas.height / scale;
        const x = Math.max(0, width - cropWidth) * Number(form.elements.x.value) / 100;
        const y = Math.max(0, height - cropHeight) * Number(form.elements.y.value) / 100;
        const context = canvas.getContext('2d');
        context.clearRect(0, 0, canvas.width, canvas.height);
        context.drawImage(image, x, y, cropWidth, cropHeight, 0, 0, canvas.width, canvas.height);
    }

    function resetFrame() {
        form.reset();
        draw();
    }

    async function open(src) {
        if (!src || saving) return;
        const token = ++loading;
        image = null;
        submit.disabled = true;
        canvas.getContext('2d').clearRect(0, 0, canvas.width, canvas.height);
        notice(report, 'Đang tải ảnh…');
        if (!dialog.open) dialog.showModal();
        try {
            const original = new Image();
            original.src = src;
            await original.decode();
            if (!dialog.open || token !== loading) return;
            image = original;
            resetFrame();
            notice(report, '');
            submit.disabled = false;
        } catch {
            if (dialog.open && token === loading) notice(report, 'Không mở được ảnh để cắt khung.', true);
        }
    }

    form.addEventListener('input', draw);
    reset.addEventListener('click', resetFrame);
    dialog.addEventListener('cancel', event => { if (saving) event.preventDefault(); });
    form.addEventListener('submit', async event => {
        event.preventDefault();
        if (!image || saving) return;
        saving = true;
        close.disabled = reset.disabled = submit.disabled = true;
        notice(report, 'Đang lưu khung ảnh…');
        try {
            draw();
            const blob = await new Promise(resolve => canvas.toBlob(resolve, 'image/webp', .92));
            if (!blob || blob.type !== 'image/webp') throw new Error('Trình duyệt chưa thể lưu khung ảnh WebP.');
            const payload = new FormData();
            payload.set('file', blob, 'anh-bia-da-cat.webp');
            const result = await blog.send('/Media', payload);
            commit(result.src);
            dialog.close();
        } catch (error) {
            notice(report, error.message, true);
        } finally {
            saving = false;
            close.disabled = reset.disabled = submit.disabled = false;
        }
    });
    return { open };
}
