import { sendJson } from './store-api.js';

const contactForm = document.getElementById('contact-form');
const contactStatus = document.getElementById('contact-status');
const fields = contactForm.querySelector('fieldset');
const { fullname, email, topic, message } = contactForm.elements;
const requestedTopic = new URLSearchParams(window.location.search).get('topic');

if (Array.from(topic.options).some(option => option.value === requestedTopic)) {
    topic.value = requestedTopic;
}

if (contactForm.dataset.enabled === 'true') {
    let pending;
    fields.disabled = false;

    contactForm.addEventListener('input', event => {
        event.target.setCustomValidity('');
        contactStatus.textContent = '';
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

        fields.disabled = true;
        contactStatus.textContent = 'Đang gửi lời nhắn…';
        try {
            if (pending?.signature !== signature) {
                pending = { signature, requestId: crypto.randomUUID() };
            }
            await sendJson(contactForm.action, contactForm, { ...payload, requestId: pending.requestId });
            pending = undefined;
            contactForm.reset();
            contactStatus.textContent = 'Đã gửi lời nhắn. Quản trị viên có thể xem trong bản chạy thử.';
        } catch (error) {
            contactStatus.textContent = error.status ? error.message : 'Chưa nhận được phản hồi. Bạn có thể thử gửi lại.';
        } finally {
            fields.disabled = false;
        }
    });
}
