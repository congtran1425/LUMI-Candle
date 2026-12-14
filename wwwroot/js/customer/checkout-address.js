const vietnamese = new Intl.Collator('vi');

function searchText(value) {
    return value.toLowerCase().normalize('NFD')
        .replace(/\p{M}/gu, '').replaceAll('đ', 'd')
        .replace(/[^\p{L}\p{N}]+/gu, ' ').trim();
}

function shortPlaceName(value) {
    return value.replace(/^(?:tinh|thanh pho|phuong|xa|dac khu)\s+/, '');
}

export function createAddressCombobox(root, onSelect = () => {}) {
    const input = root.querySelector('[role="combobox"]');
    const code = root.querySelector('input[type="hidden"]');
    const popup = root.querySelector('[data-address-popup]');
    const list = popup.querySelector('[role="listbox"]');
    const empty = popup.querySelector('[data-address-empty]');
    let options = [];
    let matches = [];
    let active = -1;

    function close() {
        popup.hidden = true;
        input.setAttribute('aria-expanded', 'false');
        input.removeAttribute('aria-activedescendant');
        active = -1;
    }

    function setValue(option) {
        const previousCode = code.value;
        code.value = option?.code ?? '';
        if (option) input.value = option.name;
        input.setCustomValidity(!option && input.value.trim() ? root.dataset.selectionMessage : '');
        if (code.value !== previousCode) onSelect(option);
    }

    function select(option) {
        setValue(option);
        close();
    }

    function render() {
        const words = code.value ? [] : searchText(input.value).split(' ').filter(Boolean);
        matches = options.filter(option => words.every(word => option.query.includes(word)));
        active = -1;
        input.removeAttribute('aria-activedescendant');
        list.replaceChildren(...matches.map((option, index) => {
            const row = document.createElement('li');
            row.id = list.id + '-' + option.code;
            row.dataset.index = index;
            row.setAttribute('role', 'option');
            row.setAttribute('aria-selected', String(option.code === code.value));
            row.textContent = option.name;
            return row;
        }));
        list.scrollTop = 0;
        empty.hidden = matches.length > 0;
        popup.hidden = false;
        input.setAttribute('aria-expanded', 'true');
    }

    function activate(index) {
        if (matches.length === 0) return;
        active = (index + matches.length) % matches.length;
        for (const [position, row] of [...list.children].entries()) {
            row.setAttribute('aria-selected', String(position === active));
        }
        const row = list.children[active];
        input.setAttribute('aria-activedescendant', row.id);
        row.scrollIntoView({ block: 'nearest' });
    }

    function matchTypedName() {
        const typed = searchText(input.value);
        const exact = options.filter(option => option.query === typed || shortPlaceName(option.query) === typed);
        if (exact.length === 1) select(exact[0]);
    }

    function open() {
        if (!input.matches(':disabled') && popup.hidden) render();
    }

    input.addEventListener('focus', open);
    input.addEventListener('click', open);
    input.addEventListener('input', () => {
        const selected = options.find(option => option.code === code.value);
        if (selected?.name !== input.value) setValue(null);
        render();
    });
    input.addEventListener('blur', () => {
        if (!code.value) matchTypedName();
        close();
    });
    input.addEventListener('keydown', event => {
        if (event.isComposing) return;
        switch (event.key) {
            case 'ArrowDown':
            case 'ArrowUp':
                event.preventDefault();
                open();
                activate(active < 0 && event.key === 'ArrowUp' ? matches.length - 1 :
                    active + (event.key === 'ArrowDown' ? 1 : -1));
                break;
            case 'Enter':
                if (popup.hidden) break;
                event.preventDefault();
                if (active >= 0) select(matches[active]);
                else if (!code.value && matches.length === 1) select(matches[0]);
                else if (!code.value) matchTypedName();
                else close();
                break;
            case 'Escape':
                if (popup.hidden) break;
                event.preventDefault();
                close();
                break;
        }
    });

    list.addEventListener('mousedown', event => {
        if (event.target.closest('[role="option"]')) event.preventDefault();
    });
    list.addEventListener('click', event => {
        const row = event.target.closest('[role="option"]');
        if (row) select(matches[Number(row.dataset.index)]);
    });

    return {
        setOptions(values, placeholder) {
            options = values.map(option => ({ ...option, query: searchText(option.name) }))
                .sort((first, second) => vietnamese.compare(shortPlaceName(first.query), shortPlaceName(second.query)));
            input.value = '';
            input.placeholder = placeholder;
            input.disabled = !options.length;
            setValue(null);
            close();
        }
    };
}
