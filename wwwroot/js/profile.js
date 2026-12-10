const profileView = document.querySelector('[data-profile-view]');
const profileForm = document.querySelector('[data-profile-form]');
const profileFeedback = document.querySelector('[data-profile-feedback]');
const editProfileButton = document.querySelector('[data-profile-edit]');
const cancelProfileButton = document.querySelector('[data-profile-cancel]');
const profileFields = Array.from(profileForm.querySelectorAll('input, textarea'));
const profileFieldNames = ['name', 'email', 'phone', 'address'];
const profile = Object.fromEntries(profileFieldNames.map(name => {
    const displayedValue = profileView.querySelector(`[data-profile-value="${name}"]`).textContent.trim();
    return [name, displayedValue === 'Chưa cập nhật' ? '' : displayedValue];
}));

function showFieldError(field, message) {
    const error = document.getElementById(`${field.id}-error`);
    field.setAttribute('aria-invalid', String(Boolean(message)));
    error.textContent = message;
    error.hidden = !message;
}

function validateField(field) {
    const value = field.value.trim();
    let message = '';

    if (field.name === 'name' && !value) {
        message = 'Vui lòng nhập họ và tên.';
    } else if (field.name === 'email' && value && field.validity.typeMismatch) {
        message = 'Vui lòng nhập email đúng định dạng.';
    } else if (field.name === 'phone' && value) {
        const digits = value.replace(/\D/g, '');
        if (!/^\+?[0-9\s().-]+$/.test(value) || digits.length < 7 || digits.length > 15) {
            message = 'Vui lòng nhập số điện thoại hợp lệ (7–15 chữ số).';
        }
    }

    showFieldError(field, message);
    return !message;
}

function populateForm() {
    for (const field of profileFields) {
        field.value = profile[field.name];
        showFieldError(field, '');
    }
}

function renderProfile() {
    for (const name of profileFieldNames) {
        const valueElement = profileView.querySelector(`[data-profile-value="${name}"]`);
        valueElement.textContent = profile[name] || 'Chưa cập nhật';
    }
}

function enterEditMode() {
    populateForm();
    profileFeedback.hidden = true;
    profileView.hidden = true;
    profileForm.hidden = false;
    profileForm.elements.name.focus();
}

function leaveEditMode() {
    profileForm.hidden = true;
    profileView.hidden = false;
    profileFeedback.hidden = true;
    editProfileButton.focus();
}

editProfileButton.addEventListener('click', enterEditMode);
cancelProfileButton.addEventListener('click', leaveEditMode);

profileForm.addEventListener('input', event => {
    const field = event.target;
    if (!profileFields.includes(field)) return;

    profileFeedback.hidden = true;
    if (field.getAttribute('aria-invalid') === 'true') validateField(field);
});

profileForm.addEventListener('submit', event => {
    event.preventDefault();
    profileFeedback.hidden = true;

    const invalidFields = profileFields.filter(field => !validateField(field));
    if (invalidFields.length) {
        invalidFields[0].focus();
        return;
    }

    for (const field of profileFields) {
        profile[field.name] = field.value.trim();
    }
    renderProfile();
    leaveEditMode();
    profileFeedback.textContent = 'Đã lưu thay đổi trong bản demo trên trình duyệt. Thông tin chưa được gửi lên máy chủ.';
    profileFeedback.hidden = false;
});
