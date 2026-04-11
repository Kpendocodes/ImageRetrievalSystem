const $ = (id) => document.getElementById(id);

let authToken = localStorage.getItem("authToken") || "";
let currentUsername = localStorage.getItem("username") || "";

function setStatus(message, options = {}) {
    const el = $("status");
    el.textContent = message || "";
    el.classList.toggle("status--error", !!options.error);
    el.classList.toggle("status--success", !!options.success);
}

function escapeHtml(value) {
    return String(value ?? "")
        .replaceAll("&", "&amp;")
        .replaceAll("<", "&lt;")
        .replaceAll(">", "&gt;")
        .replaceAll('"', "&quot;")
        .replaceAll("'", "&#039;");
}

function formatBytes(bytes) {
    if (bytes < 1024) return `${bytes} B`;
    if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
    return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
}

function formatDate(value) {
    const date = new Date(value);
    return isNaN(date) ? "" : date.toLocaleString();
}

function clearResults() {
    $("results").innerHTML = "";
    $("empty").hidden = false;
}

function showLoggedOutView() {
    $("loginPanel").hidden = false;
    $("appPanel").hidden = true;
    $("userBadge").hidden = true;
    $("btnLogoutTop").hidden = true;
    setStatus("");
    clearResults();
}

function showLoggedInView() {
    $("loginPanel").hidden = true;
    $("appPanel").hidden = false;
    $("userBadge").hidden = false;
    $("btnLogoutTop").hidden = false;
    $("userBadge").textContent = `Logged in as ${currentUsername}`;
}

function saveSession(token, username) {
    authToken = token;
    currentUsername = username;
    localStorage.setItem("authToken", token);
    localStorage.setItem("username", username);
}

function clearSession() {
    authToken = "";
    currentUsername = "";
    localStorage.removeItem("authToken");
    localStorage.removeItem("username");
}

function getAuthHeaders() {
    return authToken ? { "X-Auth-Token": authToken } : {};
}

function renderResults(results) {
    const root = $("results");
    root.innerHTML = "";

    if (!results || results.length === 0) {
        $("empty").hidden = false;
        return;
    }

    $("empty").hidden = true;

    results.forEach((r, index) => {
        const card = document.createElement("div");
        card.className = "card";

        card.innerHTML = `
      <img class="card__img" src="${r.url}" alt="${escapeHtml(r.fileName)}" loading="lazy" />
      <div class="card__body">
        <div class="card__name">${escapeHtml(r.fileName)}</div>
        <div class="card__meta">ID: ${escapeHtml(r.id)}</div>
        <div class="card__meta">Type: ${escapeHtml(r.fileType)}</div>
        <div class="card__meta">Size: ${formatBytes(r.sizeBytes)}</div>
        <div class="card__meta">Modified: ${escapeHtml(formatDate(r.modifiedUtc))}</div>
        <div class="card__actions">
          <a class="card__link" href="${r.url}" target="_blank" rel="noreferrer">Open</a>
          <span class="badge">#${index + 1}</span>
        </div>
      </div>
    `;

        root.appendChild(card);
    });
}

async function login() {
    const username = $("username").value.trim();
    const password = $("password").value.trim();

    if (!username || !password) {
        alert("Enter both username and password.");
        return;
    }

    $("btnLogin").disabled = true;

    try {
        const response = await fetch("/api/login", {
            method: "POST",
            headers: {
                "Content-Type": "application/json"
            },
            body: JSON.stringify({ username, password })
        });

        if (!response.ok) {
            alert("Invalid login.");
            return;
        }

        const data = await response.json();
        saveSession(data.token, data.username);
        showLoggedInView();
        setStatus("Login successful.", { success: true });
    } catch (error) {
        alert("Login failed: " + error);
    } finally {
        $("btnLogin").disabled = false;
    }
}

async function logout() {
    try {
        if (authToken) {
            await fetch("/api/logout", {
                method: "POST",
                headers: getAuthHeaders()
            });
        }
    } catch {
        // ignore logout errors
    }

    clearSession();
    showLoggedOutView();
}

async function validateSession() {
    if (!authToken) {
        showLoggedOutView();
        return;
    }

    try {
        const response = await fetch("/api/session", {
            headers: getAuthHeaders()
        });

        if (!response.ok) {
            clearSession();
            showLoggedOutView();
            return;
        }

        const data = await response.json();
        currentUsername = data.username || currentUsername;
        localStorage.setItem("username", currentUsername);
        showLoggedInView();
    } catch {
        clearSession();
        showLoggedOutView();
    }
}

async function searchFiles() {
    const query = $("search").value.trim();
    const maxResults = Number($("maxResults").value || 50);
    const fileType = $("fileType").value;
    const sortBy = $("sortBy").value;

    if (!query) {
        setStatus("Type a query first.", { error: true });
        clearResults();
        return;
    }

    $("btnSearch").disabled = true;
    setStatus("Searching...");

    try {
        const response = await fetch("/api/search", {
            method: "POST",
            headers: {
                "Content-Type": "application/json",
                ...getAuthHeaders()
            },
            body: JSON.stringify({
                query,
                maxResults,
                fileType,
                sortBy
            })
        });

        if (response.status === 401) {
            clearSession();
            showLoggedOutView();
            alert("Your session expired. Please log in again.");
            return;
        }

        if (!response.ok) {
            const text = await response.text();
            setStatus(`Search failed (${response.status}): ${text}`, { error: true });
            clearResults();
            return;
        }

        const data = await response.json();
        renderResults(data.results || []);
        setStatus(`Found ${data.count || 0} file(s) matching "${data.query}".`, { success: true });
    } catch (error) {
        setStatus(`Error: ${error}`, { error: true });
        clearResults();
    } finally {
        $("btnSearch").disabled = false;
    }
}

function wireUp() {
    $("btnLogin").addEventListener("click", login);

    $("btnFillDemo").addEventListener("click", () => {
        $("username").value = "admin";
        $("password").value = "password123";
        $("username").focus();
    });

    $("btnLogoutTop").addEventListener("click", logout);

    $("btnSearch").addEventListener("click", searchFiles);

    $("btnClear").addEventListener("click", () => {
        $("search").value = "";
        $("fileType").value = "all";
        $("sortBy").value = "name";
        $("maxResults").value = "50";
        setStatus("");
        clearResults();
        $("search").focus();
    });

    $("password").addEventListener("keydown", (e) => {
        if (e.key === "Enter") login();
    });

    $("search").addEventListener("keydown", (e) => {
        if (e.key === "Enter") searchFiles();
    });

    clearResults();
    validateSession();
}

wireUp();