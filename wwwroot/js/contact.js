import { sendJson } from './store-api.js';

const contactForm = document.getElementById('contact-form');
const contactStatus = document.getElementById('contact-status');
const fields = contactForm.querySelector('fieldset');
const requestId = contactForm.elements.namedItem('requestId');
const fullname = document.getElementById('contact-fullname');
const email = document.getElementById('contact-email');
const topic = document.getElementById('contact-topic');
const message = document.getElementById('contact-message');

// A normal form submission remains available when JavaScript or randomUUID is unavailable.
if (typeof globalThis.crypto?.randomUUID === 'function') {
    let pending;

    contactForm.addEventListener('input', event => {
        event.target.setCustomValidity('');
        event.target.classList.remove('input-validation-error');
        contactStatus.textContent = '';
        contactForm.querySelectorAll('[data-contact-error]').forEach(error => {
            error.hidden = true;
        });
    });

    contactForm.addEventListener('submit', async event => {
        event.preventDefault();
        if (fields.disabled) {
            return;
        }

        for (const field of [fullname, message]) {
            if (!field.value.trim()) {
                field.setCustomValidity('Vui lòng nhập nội dung cho mục này.');
                field.reportValidity();
                return;
            }
        }

        const payload = {
            fullName: fullname.value.trim(),
            email: email.value.trim(),
            topic: topic.value,
            message: message.value.trim()
        };
        const signature = JSON.stringify(payload);
        if (pending && pending.signature !== signature) {
            requestId.value = crypto.randomUUID();
        }
        pending = { signature, requestId: requestId.value };

        fields.disabled = true;
        contactStatus.textContent = 'Đang gửi lời nhắn…';
        try {
            await sendJson(contactForm.action, contactForm, { ...payload, requestId: pending.requestId });
            pending = undefined;
            requestId.value = crypto.randomUUID();
            fullname.value = '';
            email.value = '';
            topic.value = '';
            message.value = '';
            contactStatus.textContent = 'Đã gửi lời nhắn. Lumi đã tiếp nhận thông tin của bạn.';
        } catch (error) {
            if (error.status === 409) {
                pending = undefined;
                requestId.value = crypto.randomUUID();
            }
            contactStatus.textContent = error.status === 429
                ? 'Bạn đã gửi quá nhiều yêu cầu. Vui lòng đợi vài phút rồi gửi lại.'
                : error.status ? error.message : 'Chưa nhận được phản hồi. Bạn có thể gửi lại.';
        } finally {
            fields.disabled = false;
        }
    });
}
