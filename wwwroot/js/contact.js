const contactForm = document.getElementById('contact-form');
const contactStatus = document.getElementById('contact-status');
const { fullname, topic, message } = contactForm.elements;
const requestedTopic = new URLSearchParams(window.location.search).get('topic');

if (Array.from(topic.options).some(option => option.value === requestedTopic)) {
    topic.value = requestedTopic;
}

contactForm.addEventListener('input', event => {
    event.target.setCustomValidity('');
    contactStatus.textContent = '';
});

contactForm.addEventListener('submit', event => {
    event.preventDefault();

    for (const field of [fullname, message]) {
        if (!field.value.trim()) {
            field.setCustomValidity('Vui lòng nhập nội dung cho mục này.');
            field.reportValidity();
            return;
        }
    }

    contactForm.reset();
    contactStatus.textContent = 'Đã hoàn tất yêu cầu mô phỏng. Thông tin chỉ được xử lý trên trình duyệt.';
});

contactForm.querySelector('fieldset').disabled = false;
