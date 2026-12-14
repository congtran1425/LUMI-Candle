import { el } from './blog-ui.js';

export function anchoredPanel(root, name, className = '') {
    const panel = el('div', 'blog-popover ' + className);
    panel.id = name;
    panel.hidden = true;
    root.append(panel);
    let trigger = null;

    function position() {
        if (!trigger?.isConnected) return close();
        const target = trigger.getBoundingClientRect();
        const margin = 10;
        const width = document.documentElement.clientWidth;
        const height = document.documentElement.clientHeight;
        if (target.bottom < 0 || target.top > height) return close();
        const bounds = panel.getBoundingClientRect();
        const left = panel.classList.contains('blog-popover-align-end') ? target.right - bounds.width : target.left;
        const maxLeft = width - bounds.width - margin;
        const below = target.bottom + 7;
        const above = target.top - bounds.height - 7;
        panel.style.left = Math.max(margin, Math.min(left, maxLeft)) + 'px';
        panel.style.top = Math.max(margin, Math.min(
            below + bounds.height <= height - margin || above < margin ? below : above,
            height - margin - bounds.height
        )) + 'px';
    }

    function close(focus = false) {
        const previous = trigger;
        trigger = null;
        panel.hidden = true;
        previous?.setAttribute('aria-expanded', 'false');
        if (focus && previous?.isConnected) previous.focus({ preventScroll: true });
    }

    function open(anchor, focus) {
        if (trigger && trigger !== anchor) close();
        trigger = anchor;
        trigger.setAttribute('aria-controls', panel.id);
        trigger.setAttribute('aria-expanded', 'true');
        panel.hidden = false;
        position();
        if (focus) panel.querySelector(focus)?.focus({ preventScroll: true });
    }

    document.addEventListener('pointerdown', event => {
        if (trigger && !trigger.contains(event.target) && !panel.contains(event.target)) close();
    });
    document.addEventListener('keydown', event => {
        if (!trigger || event.key !== 'Escape' || event.defaultPrevented) return;
        event.preventDefault();
        close(true);
    });
    window.addEventListener('resize', () => { if (trigger) position(); });
    window.addEventListener('scroll', event => {
        if (trigger && (!(event.target instanceof Node) || !panel.contains(event.target))) position();
    }, true);

    return { panel, open, close, position, isOpen: anchor => trigger === anchor };
}

export function menuNavigation(panel, close) {
    panel.addEventListener('keydown', event => {
        const controls = [...panel.querySelectorAll('[role="menuitem"]:not(:disabled)')];
        const index = controls.indexOf(document.activeElement);
        if (event.key === 'Tab') {
            close(true);
            return;
        }

        const next = {
            ArrowDown: (index + 1) % controls.length,
            ArrowUp: (index - 1 + controls.length) % controls.length,
            Home: 0,
            End: controls.length - 1
        }[event.key];
        if (next === undefined || !controls.length) return;
        event.preventDefault();
        controls[next]?.focus();
    });
}
