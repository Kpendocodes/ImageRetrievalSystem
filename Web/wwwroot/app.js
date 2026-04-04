const $ = (id) => document.getElementById(id);

function setStatus(message, { error = false } = {}) {
  const el = $("status");
  el.textContent = message || "";
  el.classList.toggle("status--error", !!error);
}

function addActivity(message, { error = false } = {}) {
  const root = $("activity");
  const row = document.createElement("li");
  row.className = `activity__item${error ? " activity__item--error" : ""}`;
  row.textContent = `[${new Date().toLocaleTimeString()}] ${message}`;
  root.prepend(row);

  while (root.children.length > 25) {
    root.removeChild(root.lastChild);
  }
}

async function apiRequest(url, options = {}) {
  const response = await fetch(url, options);
  let data = null;
  try {
    data = await response.json();
  } catch {
    data = null;
  }

  if (!response.ok) {
    const message = data?.message || data?.Message || `Request failed with status ${response.status}.`;
    throw new Error(message);
  }

  return data;
}

function updateStatusSnapshot(snapshot) {
  $("connectedValue").textContent = snapshot?.isConnected ? "Yes" : "No";
  $("authValue").textContent = snapshot?.isAuthenticated ? "Yes" : "No";
  $("stateValue").textContent = snapshot?.currentState || "IDLE";
  $("userValue").textContent = snapshot?.username || "-";
}

async function refreshStatus() {
  try {
    const snapshot = await apiRequest("/api/client/status");
    updateStatusSnapshot(snapshot);
  } catch (e) {
    setStatus(`Status refresh failed: ${e.message}`, { error: true });
  }
}

async function connectClient() {
  const host = $("host").value.trim() || "127.0.0.1";
  const port = Number($("port").value || 5051);

  try {
    const result = await apiRequest("/api/client/connect", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ host, port })
    });

    setStatus(result.message);
    addActivity(`CONNECT: ${result.message}`);
    await refreshStatus();
  } catch (e) {
    setStatus(e.message, { error: true });
    addActivity(`CONNECT ERROR: ${e.message}`, { error: true });
  }
}

async function disconnectClient() {
  try {
    const result = await apiRequest("/api/client/disconnect", { method: "POST" });
    setStatus(result.message);
    addActivity(`DISCONNECT: ${result.message}`);
    await refreshStatus();
  } catch (e) {
    setStatus(e.message, { error: true });
    addActivity(`DISCONNECT ERROR: ${e.message}`, { error: true });
  }
}

async function loginClient() {
  const username = $("username").value.trim();
  const password = $("password").value;

  try {
    const result = await apiRequest("/api/client/login", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ username, password })
    });

    setStatus(result.message);
    addActivity(`LOGIN: ${result.message}`);
    await refreshStatus();
  } catch (e) {
    setStatus(e.message, { error: true });
    addActivity(`LOGIN ERROR: ${e.message}`, { error: true });
  }
}

async function setServerState() {
  const targetState = $("targetState").value;

  try {
    const result = await apiRequest("/api/client/state", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ targetState })
    });

    setStatus(result.message);
    addActivity(`SET_STATE(${targetState}): ${result.message}`);
    await refreshStatus();
  } catch (e) {
    setStatus(e.message, { error: true });
    addActivity(`SET_STATE ERROR: ${e.message}`, { error: true });
  }
}

async function requestImage() {
  const imageName = $("imageName").value.trim();

  try {
    const result = await apiRequest("/api/client/request-image", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ imageName })
    });

    const imageUrl = result.imageUrl;
    if (imageUrl) {
      $("imagePreview").src = `${imageUrl}?t=${Date.now()}`;
      $("imageWrap").hidden = false;
      $("empty").hidden = true;
    }

    const sizeKb = (result.bytesReceived / 1024).toFixed(1);
    $("imageMeta").textContent = `Received ${sizeKb} KB (${result.bytesReceived} bytes). Meets 1MB requirement: ${result.meetsLargeTransferRequirement ? "Yes" : "No"}.`;

    setStatus(result.message);
    addActivity(`REQUEST_IMAGE: ${result.message} (${result.bytesReceived} bytes)`);
    await refreshStatus();
  } catch (e) {
    setStatus(e.message, { error: true });
    addActivity(`REQUEST_IMAGE ERROR: ${e.message}`, { error: true });
  }
}

function wireUp() {
  $("btnConnect").addEventListener("click", connectClient);
  $("btnDisconnect").addEventListener("click", disconnectClient);
  $("btnLogin").addEventListener("click", loginClient);
  $("btnSetState").addEventListener("click", setServerState);
  $("btnRequestImage").addEventListener("click", requestImage);

  $("imageName").addEventListener("keydown", (e) => {
    if (e.key === "Enter") requestImage();
  });

  refreshStatus();
}

wireUp();
