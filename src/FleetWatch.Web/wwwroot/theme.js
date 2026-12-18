(() => {
    const storageKey = "fleetwatch.theme";
    const modes = ["system", "light", "dark"];
    let preference = "system";
    try {
        const saved = localStorage.getItem(storageKey);
        if (modes.includes(saved)) preference = saved;
    } catch { /* System theme still works when storage is unavailable. */ }

    const root = document.documentElement;
    root.dataset.theme = preference;
    document.addEventListener("DOMContentLoaded", () => {
        const control = document.querySelector("#theme-mode");
        if (!control) return;
        control.value = preference;
        control.closest("label").hidden = false;
        control.addEventListener("change", () => {
            if (!modes.includes(control.value)) return;
            root.dataset.theme = control.value;
            try { localStorage.setItem(storageKey, control.value); }
            catch { /* The current page still applies the theme. */ }
        });
    });
})();
