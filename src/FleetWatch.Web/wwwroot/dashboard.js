(() => {
    const panel = document.querySelector("#overview-results");
    const enabled = document.querySelector("#auto-refresh");
    const warning = document.querySelector("#refresh-warning");
    if (!panel || !enabled || !warning) return;

    let busy = false;
    window.setInterval(async () => {
        if (!enabled.checked || busy || document.hidden || panel.contains(document.activeElement)) return;
        busy = true;
        try {
            const url = new URL(window.location.href);
            url.searchParams.set("handler", "Panel");
            const response = await fetch(url, { cache: "no-store", credentials: "same-origin", redirect: "error",
                signal: AbortSignal.timeout(8000) });
            if (!response.ok) throw new Error("refresh");
            const html = await response.text();
            if (!panel.contains(document.activeElement)) panel.innerHTML = html;
            warning.hidden = true;
        } catch {
            warning.hidden = false;
        } finally {
            busy = false;
        }
    }, 30000);
})();
