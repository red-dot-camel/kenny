const viewers = new Map();

export function update(id) {
    const viewer = viewers.get(id);
    if (!viewer)
        return;
    const root = viewer.root;
    const frame = root.querySelector('[data-page-frame]');
    if (!frame)
        return;
    const height = Math.max(160, Math.floor(window.innerHeight - Math.max(0, frame.getBoundingClientRect().top) - 28));
    const value = `${height}px`;
    if (root.style.getPropertyValue('--fit-page-height') !== value)
        root.style.setProperty('--fit-page-height', value);
}

export function register(id) {
    const root = document.getElementById(id);
    if (!(root instanceof Element))
        return;
    unregister(id);
    const refresh = () => update(id);
    const observer = new ResizeObserver(refresh);
    observer.observe(root);
    window.addEventListener('resize', refresh);
    window.addEventListener('scroll', refresh, true);
    viewers.set(id, { root, refresh, observer });
    update(id);
}

export function unregister(id) {
    const viewer = viewers.get(id);
    if (!viewer)
        return;
    viewer.observer.disconnect();
    window.removeEventListener('resize', viewer.refresh);
    window.removeEventListener('scroll', viewer.refresh, true);
    viewers.delete(id);
}
