// Streams bytes produced on the server to a browser file download.
// Prefers stream() over arrayBuffer(): the latter materialises the whole export as one contiguous
// buffer *and* then copies it into the blob, which is a lot of memory for a large filtered set.
window.downloadFileFromStream = async (fileName, contentStreamReference) => {
    let blob;
    if (typeof contentStreamReference.stream === 'function' && typeof Response === 'function') {
        blob = await new Response(await contentStreamReference.stream()).blob();
    } else {
        blob = new Blob([await contentStreamReference.arrayBuffer()]);
    }

    const url = URL.createObjectURL(blob);
    const anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = fileName ?? 'download';
    document.body.appendChild(anchor);
    anchor.click();
    anchor.remove();
    URL.revokeObjectURL(url);
};

// Prints an HTML document (a report in the preview) from a hidden frame. The frame is removed after the print
// dialog closes, so the app page itself is never what gets printed.
window.printHtmlDocument = (html) => {
    const frame = document.createElement('iframe');
    frame.setAttribute('aria-hidden', 'true');
    frame.style.position = 'fixed';
    frame.style.right = '0';
    frame.style.bottom = '0';
    frame.style.width = '0';
    frame.style.height = '0';
    frame.style.border = '0';
    frame.onload = () => {
        try {
            frame.contentWindow.focus();
            frame.contentWindow.print();
        } finally {
            setTimeout(() => frame.remove(), 1000);
        }
    };
    document.body.appendChild(frame);
    frame.srcdoc = html ?? '';
};

// Page zoom for the whole window, set from the sidebar selector. CSS zoom on the root element scales
// everything, and the chosen level is kept in local storage so it survives a restart.
window.setPageZoom = (level) => {
    const value = Number(level) || 1;
    document.documentElement.style.zoom = value === 1 ? '' : String(value);
    try { localStorage.setItem('alyce.pageZoom', String(value)); } catch { /* storage unavailable: zoom still applies */ }
};

window.getStoredPageZoom = () => {
    try {
        const value = Number(localStorage.getItem('alyce.pageZoom'));
        return value > 0 ? value : null;
    } catch { return null; }
};

// Reports the browser's own zoom (Ctrl+wheel, Ctrl+plus) to .NET as a ratio of the level at startup.
// Browser zoom changes the device pixel ratio and fires resize; the app's CSS zoom changes neither.
window.watchBrowserZoom = (dotNetRef) => {
    const baseline = window.devicePixelRatio || 1;
    let last = null;
    const report = () => {
        const ratio = Math.round(((window.devicePixelRatio || baseline) / baseline) * 100) / 100;
        if (ratio !== last) {
            last = ratio;
            dotNetRef.invokeMethodAsync('OnBrowserZoomChanged', ratio);
        }
    };
    window.addEventListener('resize', report);
    report();
};

window.copyTextToClipboard = async (text) => {
    if (navigator.clipboard && window.isSecureContext) {
        await navigator.clipboard.writeText(text ?? '');
        return;
    }

    const textarea = document.createElement('textarea');
    textarea.value = text ?? '';
    textarea.style.position = 'fixed';
    textarea.style.left = '-9999px';
    textarea.style.top = '0';
    document.body.appendChild(textarea);
    textarea.focus();
    textarea.select();

    try {
        document.execCommand('copy');
    } finally {
        textarea.remove();
    }
};

window.registerNativeDropInput = (dropZone, inputId) => {
    if (!dropZone || dropZone.__nativeDropHandlers) return;

    const input = document.getElementById(inputId);
    if (!input) return;

    const setDropActive = (active) => dropZone.classList.toggle('drag-over', active);

    const assignFiles = (files) => {
        if (!files || files.length === 0) return false;
        try {
            const transfer = new DataTransfer();
            for (const file of files) transfer.items.add(file);
            input.files = transfer.files;
            input.dispatchEvent(new Event('change', { bubbles: true }));
            return true;
        } catch { return false; }
    };

    const extractFiles = (event) => {
        const dt = event.dataTransfer;
        if (!dt) return [];
        if (dt.items && dt.items.length > 0) {
            const files = [];
            for (const item of dt.items) {
                if (item.kind === 'file') { const f = item.getAsFile(); if (f) files.push(f); }
            }
            return files;
        }
        return Array.from(dt.files || []);
    };

    const onDragOver = (e) => { e.preventDefault(); e.stopPropagation(); setDropActive(true); };
    const onDragLeave = (e) => { e.preventDefault(); e.stopPropagation(); setDropActive(false); };
    const onDrop = (e) => {
        e.preventDefault(); e.stopPropagation(); setDropActive(false);
        assignFiles(extractFiles(e));
    };

    dropZone.addEventListener('dragenter', onDragOver);
    dropZone.addEventListener('dragover', onDragOver);
    dropZone.addEventListener('dragleave', onDragLeave);
    dropZone.addEventListener('drop', onDrop);
    dropZone.__nativeDropHandlers = { onDragOver, onDragLeave, onDrop };
};

window.unregisterNativeDropInput = (dropZone) => {
    if (!dropZone || !dropZone.__nativeDropHandlers) return;
    const { onDragOver, onDragLeave, onDrop } = dropZone.__nativeDropHandlers;
    dropZone.removeEventListener('dragenter', onDragOver);
    dropZone.removeEventListener('dragover', onDragOver);
    dropZone.removeEventListener('dragleave', onDragLeave);
    dropZone.removeEventListener('drop', onDrop);
    dropZone.classList.remove('drag-over');
    delete dropZone.__nativeDropHandlers;
};

// Recently used paths for the folder / live-file boxes (see PathHistory).
// Kept in localStorage so they survive a restart; failures are swallowed because
// history is a convenience and private-mode / policy can block storage.
window.pathHistoryLoad = (key) => {
    try {
        const raw = localStorage.getItem(key);
        const list = raw ? JSON.parse(raw) : [];
        return Array.isArray(list) ? list.filter(v => typeof v === 'string') : [];
    } catch {
        return [];
    }
};

window.pathHistorySave = (key, values) => {
    try {
        localStorage.setItem(key, JSON.stringify(values ?? []));
    } catch { }
};

// Pasting log lines from the clipboard (see LoadPanel).
// readClipboardText backs the Paste button; it returns null when the clipboard API is missing or
// blocked, so the caller can point the user at Ctrl+V, which needs no permission at all.
window.readClipboardText = async () => {
    try {
        if (navigator.clipboard && navigator.clipboard.readText)
            return await navigator.clipboard.readText();
    } catch { }
    return null;
};

// Ctrl+V anywhere on the page loads the pasted text — unless the user is typing into a field,
// where pasting must keep its normal meaning.
window.registerLogPaste = (dotNetRef, ownerId) => {
    if (window.__logPasteHandler) document.removeEventListener('paste', window.__logPasteHandler);

    const handler = (e) => {
        const target = e.target;
        if (target && (target.isContentEditable ||
            ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName))) return;

        const text = e.clipboardData ? e.clipboardData.getData('text/plain') : '';
        if (!text || !text.trim()) return;

        e.preventDefault();
        dotNetRef.invokeMethodAsync('OnTextPasted', text);
    };

    document.addEventListener('paste', handler);
    window.__logPasteHandler = handler;
    window.__logPasteOwner = ownerId;
};

window.unregisterLogPaste = (ownerId) => {
    // Navigating mounts the next page's panel before the old one is disposed; only the panel
    // that registered last may take the listener down.
    if (window.__logPasteOwner !== ownerId || !window.__logPasteHandler) return;
    document.removeEventListener('paste', window.__logPasteHandler);
    delete window.__logPasteHandler;
    delete window.__logPasteOwner;
};

// Where a header control sits in the window, so TimeRangeFilter can place its panel beside it.
window.getAnchorRect = (el) => {
    const r = el.getBoundingClientRect();
    return { left: r.left, top: r.top, bottom: r.bottom, viewportWidth: window.innerWidth, viewportHeight: window.innerHeight };
};

// Applies a skin by setting its colours as CSS custom properties on <html>, which override app.css and Radzen.
// Keys set by an earlier call and missing from this one are removed, so a skin never keeps a stale colour.
window.applySkinVariables = (variables) => {
    try {
        const root = document.documentElement;
        const next = variables ?? {};
        for (const key of window.__skinKeys ?? []) {
            if (!(key in next)) root.style.removeProperty(key);
        }
        for (const [name, value] of Object.entries(next)) {
            if (name.startsWith('--') && typeof value === 'string') root.style.setProperty(name, value);
        }
        window.__skinKeys = Object.keys(next);
    } catch { }
};

// Dragging floating panels (see FloatingPanel): one document-wide handler, so a panel needs no interop
// of its own. The first move switches it from its CSS position (right/top) to explicit left/top.
document.addEventListener('pointerdown', (e) => {
    const handle = e.target.closest && e.target.closest('.float-panel-handle');
    if (!handle || e.button !== 0 || e.target.closest('.float-panel-close')) return;
    const panel = handle.closest('.float-panel');
    const rect = panel.getBoundingClientRect();
    const dx = e.clientX - rect.left, dy = e.clientY - rect.top;
    e.preventDefault();

    const move = (ev) => {
        const left = Math.min(Math.max(0, ev.clientX - dx), window.innerWidth - 60);
        const top = Math.min(Math.max(0, ev.clientY - dy), window.innerHeight - 30);
        panel.style.right = 'auto';
        panel.style.left = left + 'px';
        panel.style.top = top + 'px';
    };
    const up = () => {
        document.removeEventListener('pointermove', move);
        document.removeEventListener('pointerup', up);
        document.removeEventListener('pointercancel', up);
    };
    document.addEventListener('pointermove', move);
    document.addEventListener('pointerup', up);
    document.addEventListener('pointercancel', up);
});

// Collapses the mobile navigation (the checkbox toggler) after a menu tap.
window.collapseNavMenu = () => {
    const toggler = document.querySelector('.navbar-toggler');
    if (toggler) toggler.click();
};
