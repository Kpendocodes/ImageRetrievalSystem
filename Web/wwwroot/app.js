const $ = (id) => document.getElementById(id);

function setStatus(msg, { error = false } = {}) {
  const el = $("status");
  el.textContent = msg || "";
  el.classList.toggle("status--error", !!error);
}

function escapeHtml(s) {
  return (s ?? "")
    .replaceAll("&","&amp;")
    .replaceAll("<","&lt;")
    .replaceAll(">","&gt;")
    .replaceAll('"',"&quot;")
    .replaceAll("'","&#039;");
}

function clearResults() {
  $("results").innerHTML = "";
  $("empty").hidden = false;
}

function renderResults(query, results) {
  const root = $("results");
  root.innerHTML = "";

  if (!results || results.length === 0) {
    $("empty").hidden = false;
    return;
  }

  $("empty").hidden = true;

  results.forEach((r, idx) => {
    const card = document.createElement("div");
    card.className = "card";

    card.innerHTML = `
      <img class="card__img" src="${r.url}" alt="${escapeHtml(r.fileName)}" loading="lazy" />
      <div class="card__body">
        <div class="card__name">${escapeHtml(r.fileName)}</div>
        <div class="card__meta">${escapeHtml(r.id)}</div>
        <div class="card__actions">
          <a class="card__link" href="${r.url}" target="_blank" rel="noreferrer">Open</a>
          <span class="badge">#${idx + 1} • match: "${escapeHtml(query)}"</span>
        </div>
      </div>
    `;

    root.appendChild(card);
  });
}

async function searchFiles() {
  const query = $("search").value.trim();
  const maxResults = Number($("maxResults").value || 50);

  if (!query) {
    setStatus("Type a query first (e.g. IMG_ or cat).", { error: true });
    clearResults();
    return;
  }

  $("btnSearch").disabled = true;
  setStatus("Searching...");

  try {
    const response = await fetch("/api/search", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ query, maxResults })
    });

    if (!response.ok) {
      const text = await response.text();
      setStatus(`Search failed (${response.status}): ${text}`, { error: true });
      clearResults();
      return;
    }

    const data = await response.json();
    renderResults(data.query, data.results || []);
    setStatus(`Found ${(data.results || []).length} file(s) matching "${data.query}".`);
  } catch (e) {
    setStatus(`Error: ${e}`, { error: true });
    clearResults();
  } finally {
    $("btnSearch").disabled = false;
  }
}

function wireUp() {
  $("btnSearch").addEventListener("click", searchFiles);
  $("btnClear").addEventListener("click", () => {
    $("search").value = "";
    setStatus("");
    clearResults();
    $("search").focus();
  });

  $("search").addEventListener("keydown", (e) => {
    if (e.key === "Enter") searchFiles();
  });

  clearResults();
}

wireUp();