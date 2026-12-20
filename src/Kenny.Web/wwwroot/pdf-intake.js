const form = document.querySelector("#pdf-intake");
const results = document.querySelector("#pdf-intake-results");

if (form && results) {
    form.addEventListener("submit", async event => {
        event.preventDefault();
        const button = form.querySelector("button[type=submit]");
        button.disabled = true;
        button.textContent = "Adding…";
        results.classList.add("hidden");
        results.replaceChildren();

        try {
            const token = form.querySelector("[name=__RequestVerificationToken]").value;
            const response = await fetch(form.action, {
                method: "POST",
                body: new FormData(form),
                headers: { "Accept": "application/json", "RequestVerificationToken": token }
            });
            if (!response.ok)
                throw new Error(`Upload failed (${response.status})`);
            show(await response.json());
            form.reset();
        } catch (error) {
            message("The PDFs could not be added. Try again.", "alert-problem");
        } finally {
            button.disabled = false;
            button.textContent = "Add to inbox";
        }
    });
}

function show(items) {
    const list = document.createElement("ul");
    list.className = "divide-y divide-cream-200";
    for (const item of items) {
        const row = document.createElement("li");
        row.className = "flex flex-wrap items-center gap-2 py-2";
        const name = document.createElement("span");
        name.className = "font-semibold";
        name.textContent = item.fileName;
        row.append(name);
        if (item.problem) {
            const problem = document.createElement("span");
            problem.className = "badge";
            problem.textContent = problemText(item.problem);
            row.append(problem);
        } else {
            if (item.exactDuplicate) {
                const duplicate = document.createElement("span");
                duplicate.className = "badge";
                duplicate.textContent = "Exact duplicate";
                row.append(duplicate);
            }
            const link = document.createElement("a");
            link.className = "ml-auto font-semibold";
            link.href = `jobs/${item.jobId}`;
            link.textContent = "Open job →";
            row.append(link);
        }
        list.append(row);
    }
    results.append(list);
    results.classList.remove("hidden");
}

function message(text, style) {
    const paragraph = document.createElement("p");
    paragraph.className = `alert ${style}`;
    paragraph.setAttribute("role", "alert");
    paragraph.textContent = text;
    results.append(paragraph);
    results.classList.remove("hidden");
}

function problemText(problem) {
    const labels = {
        NoFile: "No file",
        NotPdf: "Not a PDF",
        TooLarge: "File is too large",
        TooManyFiles: "Too many files in one batch",
        TooManyPages: "PDF has too many pages",
        InvalidPdf: "Cannot read this PDF",
        ToolMissing: "PDF tools unavailable",
        Error: "Could not add this PDF"
    };
    return labels[problem] ?? problem;
}
