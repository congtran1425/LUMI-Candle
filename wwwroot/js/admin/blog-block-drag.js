function type(scope) {
    return 'application/x-lumi-' + scope;
}

// A boundary is a position between two items. The source still occupies its
// position when the boundary is measured, so adjust when moving forward.
export function moveAcrossBoundary(items, from, boundary) {
    if (!Number.isInteger(from) || !Number.isInteger(boundary) ||
        from < 0 || from >= items.length || boundary < 0 || boundary > items.length) return -1;
    const target = boundary > from ? boundary - 1 : boundary;
    if (from === target) return -1;
    const [item] = items.splice(from, 1);
    items.splice(target, 0, item);
    return target;
}

export function dragHandle(grip, row, scope, index, surface) {
    const marker = type(scope);
    grip.draggable = true;
    grip.addEventListener('dragstart', event => {
        event.dataTransfer.effectAllowed = 'move';
        event.dataTransfer.setData(marker, String(index));
        row.classList.add('is-dragging');
        surface.classList.add('is-reordering');
    });
    grip.addEventListener('dragend', () => {
        row.classList.remove('is-dragging');
        surface.classList.remove('is-reordering');
        surface.querySelectorAll('.is-insert-before, .is-insert-after').forEach(item => {
            item.classList.remove('is-insert-before', 'is-insert-after');
        });
    });
}

export function dropAt(element, scope, boundary, onDrop) {
    const marker = type(scope);
    const clear = () => element.classList.remove('is-insert-before', 'is-insert-after');
    element.addEventListener('dragover', event => {
        if (!event.dataTransfer?.types.includes(marker)) return;
        event.preventDefault();
        event.stopPropagation();
        event.dataTransfer.dropEffect = 'move';
        const target = boundary(event);
        element.classList.toggle('is-insert-before', !target.after);
        element.classList.toggle('is-insert-after', target.after);
    });
    element.addEventListener('dragleave', event => {
        if (!(event.relatedTarget instanceof Node) || !element.contains(event.relatedTarget)) clear();
    });
    element.addEventListener('drop', event => {
        if (!event.dataTransfer?.types.includes(marker)) return;
        event.preventDefault();
        event.stopPropagation();
        clear();
        const payload = event.dataTransfer.getData(marker);
        if (/^\d+$/.test(payload)) onDrop(Number(payload), boundary(event).index);
    });
}

export function rowBoundary(row, index, inline = false) {
    return event => {
        const rectangle = row.getBoundingClientRect();
        const after = inline ? event.clientX >= rectangle.left + rectangle.width / 2 :
            event.clientY >= rectangle.top + rectangle.height / 2;
        return { index: index + Number(after), after };
    };
}
