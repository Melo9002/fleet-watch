(() => {
    const panel = document.querySelector("#overview-results");
    const overview = document.querySelector("#overview-summary");
    const enabled = document.querySelector("#auto-refresh");
    const warning = document.querySelector("#refresh-warning");
    if (!panel || !overview || !enabled || !warning) return;

    const switches = [...document.querySelectorAll("[data-toggle-column]")];
    const storageKey = "fleetwatch.hiddenPrinterColumns";
    try {
        const hidden = JSON.parse(localStorage.getItem(storageKey) || "[]");
        for (const input of switches) input.checked = !hidden.includes(input.dataset.toggleColumn);
    } catch { /* Column preferences are optional. */ }
    function applyColumns() {
        const hidden = new Set(switches.filter(input => !input.checked).map(input => input.dataset.toggleColumn));
        for (const cell of panel.querySelectorAll("[data-column]")) cell.hidden = hidden.has(cell.dataset.column);
    }
    for (const input of switches) input.addEventListener("change", () => {
        applyColumns();
        try { localStorage.setItem(storageKey, JSON.stringify(switches.filter(item => !item.checked).map(item => item.dataset.toggleColumn))); }
        catch { /* The current page still applies the change. */ }
    });
    applyColumns();

    const color = document.querySelector("[data-apply-color]");
    color?.addEventListener("change", () => {
        const sort = color.form.elements.namedItem("Sort");
        if (!color.checked && ["Cyan", "Magenta", "Yellow"].includes(sort.value)) sort.value = "priority";
        color.form.requestSubmit();
    });

    const logLink = document.querySelector("#open-replacements");
    const dialog = document.querySelector("#replacement-dialog");
    const logBody = document.querySelector("#replacement-body");
    let logRequest;
    dialog?.addEventListener("close", () => logRequest?.abort());
    logLink?.addEventListener("click", async event => {
        if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey ||
            typeof dialog?.showModal !== "function" || !logBody) return;
        event.preventDefault();
        logBody.replaceChildren(document.querySelector("#replacement-loading").content.cloneNode(true));
        dialog.showModal();
        const request = new AbortController();
        logRequest = request;
        try {
            const signal = AbortSignal.any([request.signal, AbortSignal.timeout(8000)]);
            const response = await fetch(logLink.href, { cache: "no-store", redirect: "error", signal });
            if (!response.ok) throw new Error("replacement log");
            const html = await response.text();
            if (!request.signal.aborted) logBody.innerHTML = html;
        } catch {
            if (!request.signal.aborted) logBody.replaceChildren(document.querySelector("#replacement-error").content.cloneNode(true));
        }
    });

    let busy = false;
    async function refresh() {
        if (busy || document.hidden || panel.contains(document.activeElement)) return;
        busy = true;
        try {
            const url = new URL(window.location.href);
            url.searchParams.set("handler", "Panel");
            const response = await fetch(url, { cache: "no-store", credentials: "same-origin", redirect: "error",
                signal: AbortSignal.timeout(8000) });
            if (!response.ok) throw new Error("refresh");
            const html = document.createElement("template");
            html.innerHTML = await response.text();
            const updatedSummary = html.content.querySelector("#overview-summary");
            const updatedPanel = html.content.querySelector("#overview-results");
            if (!updatedSummary || !updatedPanel) throw new Error("missing dashboard");
            if (!panel.contains(document.activeElement)) {
                overview.replaceChildren(...updatedSummary.childNodes);
                panel.replaceChildren(...updatedPanel.childNodes);
                applyColumns();
            }
            warning.hidden = true;
        } catch {
            warning.hidden = false;
        } finally {
            busy = false;
        }
    }
    const refreshNow = document.querySelector("#refresh-now");
    if (refreshNow) {
        refreshNow.hidden = false;
        refreshNow.addEventListener("click", refresh);
    }
    window.setInterval(() => { if (enabled.checked) refresh(); }, 30000);
})();
