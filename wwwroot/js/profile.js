(() => {
    const view = document.querySelector('[data-profile-view]');
    const form = document.querySelector('[data-profile-form]');
    if (!view || !form) return;

    const editButton = view.querySelector('[data-profile-edit]');
    const cancelButton = form.querySelector('[data-profile-cancel]');
    const fields = ['Name', 'Phone', 'Address'].map(name => form.elements[name]);

    function showEdit() {
        view.hidden = true;
        form.hidden = false;
        form.elements.Name.focus();
    }

    function cancelEdit() {
        for (const field of fields) {
            const key = field.name.toLowerCase();
            const displayed = view.querySelector(`[data-profile-value="${key}"]`);
            field.value = displayed && displayed.textContent.trim() !== 'Chưa cập nhật'
                ? displayed.textContent.trim()
                : '';
        }
        view.hidden = false;
        form.hidden = true;
        editButton.focus();
    }

    editButton?.addEventListener('click', showEdit);
    cancelButton?.addEventListener('click', cancelEdit);
})();
