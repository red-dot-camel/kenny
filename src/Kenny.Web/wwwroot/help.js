// Opens the contextual help dialog in place, so the page and anything typed into it stay untouched. Without this script
// (or without <dialog> support) the button is an ordinary link to the help center.
const external = (dialog) => {
    for (const link of dialog.querySelectorAll('a[href]')) {
        link.target = '_blank';
        link.rel = 'noopener';
    }
};

// The topic text is fetched when the dialog is first opened, so pages do not carry help they may never show.
const load = async (dialog) => {
    const holder = dialog.querySelector('[data-help-content]');
    if (!holder || holder.dataset.loaded === holder.dataset.helpContent) {
        return;
    }

    try {
        const response = await fetch(new URL(holder.dataset.helpContent, document.baseURI), { credentials: 'same-origin' });
        if (response.ok) {
            holder.innerHTML = await response.text();
            holder.dataset.loaded = holder.dataset.helpContent;
            external(dialog);
        }
    } catch {
        // The link to the help center below stays available.
    }
};

// Keep page shortcuts inactive while keyboard focus is inside contextual help.
window.addEventListener('keydown', (event) => {
    if (event.target instanceof Element && event.target.closest('dialog[data-help-dialog]')) {
        event.stopPropagation();
    }
}, true);

document.addEventListener('click', (event) => {
    const target = event.target;
    if (!(target instanceof Element)) {
        return;
    }

    const opener = target.closest('[data-help-open]');
    if (opener && event.button === 0 && !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey) {
        const dialog = document.getElementById(opener.getAttribute('data-help-open'));
        if (dialog instanceof HTMLDialogElement && typeof dialog.showModal === 'function') {
            event.preventDefault();
            if (!dialog.open) {
                dialog.showModal();
            }
            load(dialog);
        }
        return;
    }

    // A click on the backdrop lands on the dialog element itself, outside its box.
    if (target instanceof HTMLDialogElement && target.hasAttribute('data-help-dialog')) {
        const box = target.getBoundingClientRect();
        if (event.clientX < box.left || event.clientX > box.right || event.clientY < box.top || event.clientY > box.bottom) {
            target.close();
        }
    }
}, true); // capture phase, so Blazor's own link handling sees the click as already handled
