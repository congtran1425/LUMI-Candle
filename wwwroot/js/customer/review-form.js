const reviewSection = document.querySelector('#danh-gia');
const form = reviewSection.querySelector('[data-review-form]');

if (form) {
    const comment = form.elements.Comment;
    const count = form.querySelector('[data-review-count]');
    const rating = form.elements.Rating;
    const ratingDescription = form.querySelector('[data-rating-description]');
    const images = form.elements.Images;
    const previews = form.querySelector('[data-review-previews]');
    const fileMessage = form.querySelector('[data-review-file-message]');
    let previewUrls = [];

    function updateComment() {
        const length = comment.value.trim().length;
        count.textContent = length + ' / 1000';
        comment.setCustomValidity(length > 0 && length < 10 ? 'Nhập ít nhất 10 ký tự cho phần đánh giá.' : '');
    }

    function clearPreviews() {
        for (const url of previewUrls) {
            URL.revokeObjectURL(url);
        }
        previewUrls = [];
        previews.replaceChildren();
    }

    function showSelectedPhotos() {
        clearPreviews();
        const files = Array.from(images.files);
        const tooMany = files.length > 3;
        const tooLarge = files.some(file => file.size > 5 * 1024 * 1024);
        const message = tooMany ? 'Bạn có thể thêm tối đa 3 ảnh.'
            : tooLarge ? 'Mỗi ảnh cần có dung lượng tối đa 5 MB.' : '';

        images.setCustomValidity(message);
        fileMessage.hidden = !message;
        fileMessage.textContent = message;
        previews.hidden = Boolean(message) || files.length === 0;
        if (previews.hidden) {
            return;
        }

        for (const [index, file] of files.entries()) {
            const url = URL.createObjectURL(file);
            previewUrls.push(url);
            const preview = new Image(64, 64);
            preview.alt = 'Xem trước ảnh ' + (index + 1);
            preview.src = url;
            previews.append(preview);
        }
    }

    comment.addEventListener('input', updateComment);
    updateComment();
    for (const input of rating) {
        input.addEventListener('change', () => {
            if (input.checked) {
                ratingDescription.textContent = input.dataset.ratingHint;
            }
        });
    }
    images.addEventListener('change', showSelectedPhotos);
}

const lightbox = reviewSection.querySelector('[data-review-lightbox]');
const fullPhoto = lightbox.querySelector('img');
let previewTrigger;

reviewSection.addEventListener('click', event => {
    const link = event.target.closest('[data-review-photo]');
    if (!link || typeof lightbox.showModal !== 'function' || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) {
        return;
    }

    event.preventDefault();
    previewTrigger = link;
    fullPhoto.alt = link.querySelector('img').alt;
    fullPhoto.src = link.href;
    lightbox.showModal();
});

lightbox.addEventListener('close', () => {
    fullPhoto.removeAttribute('src');
    previewTrigger?.focus();
});

document.querySelector('.review-inline-summary a')?.addEventListener('click', event => {
    if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) {
        return;
    }

    event.preventDefault();
    if (location.hash !== '#danh-gia') {
        history.pushState(null, '', '#danh-gia');
    }
    reviewSection.scrollIntoView({ behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth' });
    const title = reviewSection.querySelector('h2');
    title.tabIndex = -1;
    title.focus({ preventScroll: true });
});
