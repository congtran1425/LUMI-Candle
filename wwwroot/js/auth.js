document.querySelectorAll('[data-auth-form]').forEach(form => {
    const mode = form.dataset.authMode;
    const fieldset = form.querySelector('[data-auth-fields]');
    const fields = Array.from(fieldset.querySelectorAll('input'));
    const feedback = form.querySelector('[data-auth-feedback]');
    const password = form.elements.password;

    function validate(field) {
        let message = '';

        const isPasswordField = field.name === 'password' || field.name === 'confirmPassword';
        const isEmpty = isPasswordField ? field.value.length === 0 : !field.value.trim();

        if (field.required && isEmpty) {
            message = field.name === 'name'
                ? 'Vui lòng nhập họ và tên.'
                : field.name === 'confirmPassword'
                    ? 'Vui lòng xác nhận mật khẩu.'
                    : 'Vui lòng nhập thông tin này.';
        } else if (field.type === 'email' && field.validity.typeMismatch) {
            message = 'Vui lòng nhập email đúng định dạng.';
        } else if (field.name === 'confirmPassword' && field.value !== password.value) {
            message = 'Mật khẩu xác nhận chưa trùng khớp.';
        }

        const error = document.getElementById(`${field.id}-error`);
        field.setAttribute('aria-invalid', String(Boolean(message)));
        error.textContent = message;
        error.hidden = !message;
        return !message;
    }

    form.addEventListener('input', event => {
        const field = event.target;
        if (!(field instanceof HTMLInputElement)) return;

        feedback.hidden = true;
        if (field.getAttribute('aria-invalid') === 'true') validate(field);

        const confirmation = form.elements.confirmPassword;
        if (field === password && confirmation?.getAttribute('aria-invalid') === 'true') {
            validate(confirmation);
        }
    });

    form.addEventListener('submit', event => {
        event.preventDefault();
        feedback.hidden = true;

        const invalidFields = fields.filter(field => !validate(field));
        if (invalidFields.length) {
            invalidFields[0].focus();
            return;
        }

        feedback.textContent = mode === 'signup'
            ? 'Đăng ký demo thành công. Dữ liệu chưa được gửi hoặc lưu thành tài khoản.'
            : 'Đăng nhập demo thành công. Đây chỉ là phản hồi mô phỏng, chưa xác thực tài khoản.';
        feedback.hidden = false;
    });

    form.querySelector('[data-auth-forgot]')?.addEventListener('click', () => {
        feedback.textContent = 'Tính năng đặt lại mật khẩu đang được phát triển.';
        feedback.hidden = false;
    });

    fieldset.disabled = false;
    form.querySelector('[data-auth-unavailable]').hidden = true;
});
