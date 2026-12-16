document.addEventListener("submit", event => {
    const form = event.target;
    if (!(form instanceof HTMLFormElement)) {
        return;
    }

    if (form.dataset.loading === "true") {
        event.preventDefault();
        return;
    }

    const message = form.dataset.confirm;
    if (message && !window.confirm(message)) {
        event.preventDefault();
        return;
    }

    const submitter = event.submitter;
    if (form.dataset.loadingMessage && submitter instanceof HTMLButtonElement) {
        form.dataset.loading = "true";
        form.setAttribute("aria-busy", "true");
        submitter.disabled = true;
        submitter.textContent = "Scanning...";

        const status = form.querySelector("[data-loading-status]");
        const statusText = form.querySelector("[data-loading-text]");
        if (status instanceof HTMLElement && statusText instanceof HTMLElement) {
            status.hidden = false;
            statusText.textContent = form.dataset.loadingMessage;
        }
    }
});
