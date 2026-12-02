(() => {
  'use strict';
  const $ = (id) => document.getElementById(id);
  let authMode = 'login';
  let pollTimer = null;
  let logTimer = null;
  let logModal = null;

  const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const safeUrl = (u) => (/^https?:\/\//i.test(u || '') ? u : null);

  async function api(path, options = {}) {
    const res = await fetch(path, { credentials: 'same-origin', ...options });
    let body = null;
    try { body = await res.json(); } catch { /* no body */ }
    if (!res.ok) {
      const err = new Error((body && body.error) || `Request failed (${res.status})`);
      err.status = res.status;
      throw err;
    }
    return body;
  }

  function flash(message, type = 'danger') {
    $('alertBox').innerHTML = `<div class="alert alert-${type} alert-dismissible fade show" role="alert">${esc(message)}<button type="button" class="btn-close" data-bs-dismiss="alert"></button></div>`;
  }

  // ---------------------------------------------------------------- views
  function showAuth() {
    stopPolling();
    $('authView').classList.remove('d-none');
    $('dashView').classList.add('d-none');
    $('userBox').classList.add('d-none');
  }

  async function showDashboard(username) {
    $('authView').classList.add('d-none');
    $('dashView').classList.remove('d-none');
    $('userBox').classList.remove('d-none');
    $('userName').textContent = username;
    const cfg = await api('/api/config');
    $('maxMb').textContent = cfg.maxUploadMb;
    $('mode').innerHTML = cfg.modes.map((m) => `<option value="${esc(m)}"${m === cfg.defaultMode ? ' selected' : ''}>${esc(modeLabel(m))}</option>`).join('');
    $('instanceType').innerHTML = cfg.instanceTypes.map((t) => `<option>${esc(t)}</option>`).join('');
    toggleInstance();
    await refresh();
  }

  const modeLabel = (m) => ({ Simulate: 'Local demo (no IIS needed)', LocalIis: 'Local Windows IIS', Aws: 'AWS EC2 (Terraform + IIS)' }[m] || m);
  const toggleInstance = () => $('instanceWrap').classList.toggle('d-none', $('mode').value !== 'Aws');
  $('mode').addEventListener('change', toggleInstance);

  // ---------------------------------------------------------------- auth
  document.querySelectorAll('[data-tab]').forEach((btn) => btn.addEventListener('click', () => {
    authMode = btn.dataset.tab;
    document.querySelectorAll('[data-tab]').forEach((b) => b.classList.toggle('active', b === btn));
    $('authSubmit').textContent = authMode === 'login' ? 'Log in' : 'Create account';
    $('pwHint').hidden = authMode === 'login';
    $('password').autocomplete = authMode === 'login' ? 'current-password' : 'new-password';
  }));

  $('authForm').addEventListener('submit', async (e) => {
    e.preventDefault();
    try {
      const r = await api(`/api/auth/${authMode}`, {
        method: 'POST', headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ username: $('username').value, password: $('password').value })
      });
      $('password').value = '';
      $('alertBox').innerHTML = '';
      await showDashboard(r.username);
    } catch (err) { flash(err.message); }
  });

  $('logoutBtn').addEventListener('click', async () => {
    await api('/api/auth/logout', { method: 'POST' }).catch(() => {});
    showAuth();
  });

  // ---------------------------------------------------------------- deploy
  $('deployForm').addEventListener('submit', async (e) => {
    e.preventDefault();
    const file = $('zipFile').files[0];
    if (!file) return;
    const fd = new FormData();
    fd.append('file', file);
    fd.append('siteName', $('siteName').value);
    fd.append('mode', $('mode').value);
    fd.append('instanceType', $('instanceType').value);
    $('deployBtn').disabled = true;
    try {
      const r = await api('/api/deployments', { method: 'POST', body: fd });
      flash(`Deployment started for "${r.siteName}".`, 'info');
      $('deployForm').reset();
      toggleInstance();
      await refresh();
      openLog(r.id);
    } catch (err) { flash(err.message); }
    finally { $('deployBtn').disabled = false; }
  });

  // ---------------------------------------------------------------- monitoring
  const badge = (s) => {
    const cls = { Successful: 'success', Failed: 'danger', Running: 'primary', Queued: 'secondary' }[s] || 'secondary';
    return `<span class="badge text-bg-${cls} badge-status">${esc(s)}</span>`;
  };

  async function refresh() {
    let list;
    try { list = await api('/api/deployments'); }
    catch (err) { if (err.status === 401) showAuth(); return; }

    const rows = list.map((d) => {
      const url = safeUrl(d.websiteUrl);
      return `<tr>
        <td class="fw-semibold">${esc(d.websiteName)}</td>
        <td>${badge(d.status)}</td>
        <td>${esc(modeLabel(d.mode))}</td>
        <td>${url ? `<a href="${esc(url)}" target="_blank" rel="noopener">${esc(url)}</a>` : '<span class="text-muted">-</span>'}</td>
        <td class="text-nowrap small">${esc(new Date(d.createdAt).toLocaleString())}</td>
        <td class="text-nowrap">
          <button class="btn btn-sm btn-outline-secondary" data-log="${d.id}">Logs</button>
          <button class="btn btn-sm btn-outline-danger" data-del="${d.id}">Remove</button>
        </td></tr>`;
    }).join('');
    $('deployRows').innerHTML = rows || '<tr><td colspan="6" class="text-muted p-3">No deployments yet.</td></tr>';

    renderSummary(list[0]);
    const active = list.some((d) => d.status === 'Queued' || d.status === 'Running');
    if (active && !pollTimer) pollTimer = setInterval(refresh, 2500);
    if (!active) stopPolling();
  }

  function renderSummary(d) {
    $('summaryCard').classList.toggle('d-none', !d);
    if (!d) return;
    const url = safeUrl(d.websiteUrl);
    const row = (k, v) => `<tr><th class="w-25">${k}</th><td>${v}</td></tr>`;
    $('summaryBody').innerHTML =
      row('Website Name', esc(d.websiteName)) +
      row('Deployment Status', badge(d.status)) +
      row('Web Server', esc(d.webServer)) +
      row('Hosting Platform', esc(d.hostingPlatform || '-')) +
      row('Deployment Method', esc(d.deploymentMethod)) +
      row('Website URL', url ? `<a href="${esc(url)}" target="_blank" rel="noopener">${esc(url)}</a>` : esc(d.message || '-'));
  }

  function stopPolling() { if (pollTimer) { clearInterval(pollTimer); pollTimer = null; } }

  $('deployRows').addEventListener('click', async (e) => {
    const logBtn = e.target.closest('[data-log]');
    const delBtn = e.target.closest('[data-del]');
    if (logBtn) openLog(logBtn.dataset.log);
    if (delBtn && confirm('Remove this deployment and its hosted site?')) {
      try { await api(`/api/deployments/${delBtn.dataset.del}`, { method: 'DELETE' }); await refresh(); }
      catch (err) { flash(err.message); }
    }
  });

  // ---------------------------------------------------------------- logs
  async function loadLog(id) {
    try {
      const d = await api(`/api/deployments/${id}`);
      $('logTitle').textContent = `Log: ${d.websiteName} (${d.status})`;
      const pane = $('logBody');
      const atBottom = pane.scrollHeight - pane.scrollTop - pane.clientHeight < 40;
      pane.textContent = d.log || '(no output yet)';
      if (atBottom) pane.scrollTop = pane.scrollHeight;
      if (d.status !== 'Queued' && d.status !== 'Running') stopLogPolling();
    } catch (err) { stopLogPolling(); }
  }
  function stopLogPolling() { if (logTimer) { clearInterval(logTimer); logTimer = null; } }
  function openLog(id) {
    stopLogPolling();
    logModal = logModal || new bootstrap.Modal($('logModal'));
    $('logBody').textContent = 'Loading...';
    logModal.show();
    loadLog(id);
    logTimer = setInterval(() => loadLog(id), 1500);
  }
  $('logModal').addEventListener('hidden.bs.modal', stopLogPolling);

  // ---------------------------------------------------------------- boot
  (async () => {
    try { const me = await api('/api/auth/me'); await showDashboard(me.username); }
    catch { showAuth(); }
  })();
})();
