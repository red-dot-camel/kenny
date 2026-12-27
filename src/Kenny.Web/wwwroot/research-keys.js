let previewOrigin = null;
let previewOpen = false;

document.addEventListener("keydown", event => {
    const explorer = document.querySelector(".research-explorer");
    if (!explorer || event.defaultPrevented || event.isComposing) return;

    if ((event.ctrlKey || event.metaKey) && !event.altKey && event.key.toLowerCase() === "k" &&
        !explorer.querySelector(".research-modal")) {
        event.preventDefault();
        document.querySelector("#research-search")?.focus();
    } else if (event.key === "Escape") {
        const close = explorer.querySelector("[data-research-close]");
        if (close) {
            event.preventDefault();
            close.click();
        }
    } else if (event.key === " " && !event.repeat && !event.ctrlKey && !event.metaKey && !event.altKey && !event.shiftKey &&
        event.target instanceof Element && event.target.matches("[data-research-document]")) {
        const preview = event.target.closest("article")?.querySelector("[data-research-preview]");
        if (preview) {
            event.preventDefault();
            previewOrigin = event.target;
            preview.click();
        }
    } else if (event.key === "Tab") {
        const dialog = explorer.querySelector(".research-modal");
        if (!dialog) return;
        const controls = [...dialog.querySelectorAll("button:not(:disabled), a[href]")];
        if (controls.length && (event.shiftKey && document.activeElement === controls[0] ||
            !event.shiftKey && document.activeElement === controls[controls.length - 1])) {
            event.preventDefault();
            (event.shiftKey ? controls[controls.length - 1] : controls[0]).focus();
        }
    }
});

document.addEventListener("click", event => {
    if (!(event.target instanceof Element)) return;
    if (event.target.closest("[data-research-preview]")) {
        previewOrigin ??= document.activeElement;
        previewObserver.observe(document.body, { childList: true, subtree: true });
        queueMicrotask(syncPreview);
    }
    const option = event.target.closest("[data-research-select]");
    if (option?.closest(".research-explorer")) option.closest("details")?.removeAttribute("open");
});

function syncPreview() {
    const close = document.querySelector(".research-modal [data-research-close]");
    if (close && !previewOpen) {
        previewOpen = true;
        close.focus();
    } else if (!close && previewOpen) {
        previewOpen = false;
        previewObserver.disconnect();
        if (previewOrigin?.isConnected) previewOrigin.focus();
        previewOrigin = null;
    }
}

const previewObserver = new MutationObserver(syncPreview);

// The prerendered page is replaced when it becomes interactive. Text typed and the focus in the prerendered search box
// move to the new box, which then searches; a person can start typing as soon as Research appears.
const typedBoxes = new WeakSet();
let searchBox = null;

document.addEventListener("input", event => {
    const box = event.target;
    if (!(box instanceof HTMLInputElement) || box.id !== "research-search") return;
    typedBoxes.add(box);
    // A pasted or chosen query is complete: search at once instead of waiting for the typing pause. The submit follows
    // the input event that Blazor has just sent.
    if (event.inputType === "insertFromPaste" || event.inputType === "insertFromDrop" || event.inputType === "insertReplacementText")
        setTimeout(() => box.isConnected && box.form?.hasAttribute("data-research-live") && box.form.requestSubmit(), 0);
}, true);

// Before the page is interactive, Enter would reload it and lose the text; the text is searched once it is interactive.
document.addEventListener("submit", event => {
    if (event.target instanceof HTMLFormElement && event.target.querySelector("#research-search") &&
        !event.target.hasAttribute("data-research-live")) event.preventDefault();
}, true);

document.addEventListener("click", event => {
    if (event.target instanceof Element && event.target.closest("[data-research-clear]"))
        document.querySelector("#research-search")?.focus();
});

// The last box is kept while it is briefly missing during the switch to interactivity; a new page starts afresh.
function adoptSearchBox() {
    const box = document.querySelector("#research-search");
    if (!box || box === searchBox) return;
    const previous = searchBox;
    searchBox = box;
    const hadFocus = previous && !previous.isConnected && (document.activeElement === null || document.activeElement === document.body);
    if (previous && typedBoxes.has(previous) && previous.value !== box.value) {
        box.value = previous.value;
        box.dispatchEvent(new Event("input", { bubbles: true }));
    }
    if (hadFocus && previous === lastFocused) {
        box.focus({ preventScroll: true });
        box.setSelectionRange(previous.selectionStart, previous.selectionEnd);
    } else if (!previous && !matchMedia("(pointer: coarse)").matches &&
        (document.activeElement === null || document.activeElement === document.body)) {
        // Research opens ready for typing, except on touch screens, where the keyboard would cover the results. The saved
        // search is selected: typing starts a new one, an arrow key keeps it.
        box.focus({ preventScroll: true });
        box.select();
    }
}

let lastFocused = null;
document.addEventListener("focusin", event => {
    if (event.target instanceof HTMLInputElement && event.target.id === "research-search") lastFocused = event.target;
});
document.addEventListener("focusout", event => {
    if (event.target === lastFocused && event.relatedTarget) lastFocused = null;
});

// Back from a document returns to the same place in the results. Blazor rebuilds the page after the browser would have
// restored the position, so it is restored here once the results are there again. Positions stay in this tab's memory.
const scrollPositions = new Map();
let pendingScroll = null;
document.addEventListener("click", event => {
    if (event.target instanceof Element && event.target.closest(".research-explorer a[href]"))
        scrollPositions.set(location.href, scrollY);
}, true);
addEventListener("popstate", () => { pendingScroll = scrollPositions.get(location.href) ?? null; });

function restoreScroll(done) {
    if (pendingScroll === null || !document.querySelector(".research-explorer .research-result")) return;
    scrollTo(0, pendingScroll);
    if (done) pendingScroll = null;
}

window.Blazor?.addEventListener?.("enhancedload", () => { searchBox = null; lastFocused = null; adoptSearchBox(); restoreScroll(false); });
new MutationObserver(() => {
    const previous = searchBox;
    adoptSearchBox();
    // The interactive page has replaced the prerendered one.
    if (previous && previous !== searchBox) restoreScroll(true);
}).observe(document.documentElement, { childList: true, subtree: true });
adoptSearchBox();
