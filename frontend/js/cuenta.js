/**
 * Sesión del usuario (compartido por el tablero y la página de Administración):
 *  - verifica la sesión (401 → pantalla de login),
 *  - pinta el menú de usuario (#menuUsuario) con: Administración (sólo administradores),
 *    Cambiar contraseña (no para la cuenta demo) y Cerrar sesión,
 *  - muestra el aviso de datos representativos (#bannerDemo, #pieDemo) según el ajuste.
 */
(function (global) {
  'use strict';
  const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const json = { headers: { Accept: 'application/json' } };

  function irAlLogin() {
    location.replace('/login.html?ReturnUrl=' + encodeURIComponent(location.pathname + location.search));
  }

  function avisoDemo(on) {
    document.querySelectorAll('#bannerDemo, #pieDemo').forEach((el) => el.classList.toggle('d-none', !on));
  }

  function pintarMenu(u, paginaActual) {
    const cont = document.getElementById('menuUsuario');
    if (!cont) return;
    const iniciales = u.nombre.split(/\s+/).filter(Boolean).slice(0, 2).map((p) => p[0].toUpperCase()).join('') || '?';
    const esAdmin = u.rol === 'Administrador';
    cont.innerHTML = `
      <button class="btn btn-usuario dropdown-toggle" type="button" data-bs-toggle="dropdown" aria-expanded="false" aria-label="Menú de usuario">
        <span class="avatar" aria-hidden="true">${esc(iniciales)}</span>
        <span class="d-none d-md-inline nombre-usuario">${esc(u.nombre)}</span>
      </button>
      <ul class="dropdown-menu dropdown-menu-end shadow">
        <li class="px-3 py-2">
          <strong class="d-block">${esc(u.nombre)}</strong>
          <span class="small text-body-secondary d-block">${esc(u.email)}</span>
          <span class="badge rounded-pill text-bg-light border mt-1">${esc(u.rol)}</span>
        </li>
        <li><hr class="dropdown-divider"></li>
        ${paginaActual === 'admin'
          ? '<li><a class="dropdown-item" href="/"><i class="bi bi-speedometer2 me-1"></i> Tablero</a></li>'
          : (esAdmin ? '<li><a class="dropdown-item" href="/admin.html"><i class="bi bi-people me-1"></i> Administración</a></li>' : '')}
        ${u.rol !== 'Demo' ? '<li><button class="dropdown-item" type="button" data-accion="clave"><i class="bi bi-key me-1"></i> Cambiar contraseña</button></li>' : ''}
        <li><button class="dropdown-item" type="button" data-accion="salir"><i class="bi bi-box-arrow-right me-1"></i> Cerrar sesión</button></li>
      </ul>`;
    cont.classList.remove('d-none');
    cont.querySelector('[data-accion="salir"]').addEventListener('click', cerrarSesion);
    cont.querySelector('[data-accion="clave"]')?.addEventListener('click', abrirCambioClave);
  }

  async function cerrarSesion() {
    try { await fetch('/api/auth/logout', { method: 'POST' }); } catch { /* se redirige igual */ }
    location.replace('/login.html');
  }

  // ---------------- Cambio de la propia contraseña ----------------
  let modal;
  function abrirCambioClave() {
    if (!modal) {
      document.body.insertAdjacentHTML('beforeend', `
        <div class="modal fade" id="modalClave" tabindex="-1" aria-labelledby="ttlClave" aria-hidden="true">
          <div class="modal-dialog modal-dialog-centered">
            <form class="modal-content" id="frmClave" novalidate>
              <div class="modal-header"><h2 class="modal-title h5" id="ttlClave">Cambiar contraseña</h2>
                <button type="button" class="btn-close" data-bs-dismiss="modal" aria-label="Cerrar"></button></div>
              <div class="modal-body">
                <div class="alert alert-danger py-2 d-none" id="clvError" role="alert"></div>
                <div class="mb-3"><label class="form-label" for="clvActual">Contraseña actual</label>
                  <input type="password" class="form-control" id="clvActual" required autocomplete="current-password"></div>
                <div class="mb-3"><label class="form-label" for="clvNueva">Nueva contraseña</label>
                  <input type="password" class="form-control" id="clvNueva" required minlength="10" autocomplete="new-password">
                  <div class="form-text">Mínimo 10 caracteres, con letras y números. Se cerrarán tus sesiones en otros dispositivos.</div></div>
                <div class="mb-1"><label class="form-label" for="clvNueva2">Confirmar nueva contraseña</label>
                  <input type="password" class="form-control" id="clvNueva2" required autocomplete="new-password"></div>
              </div>
              <div class="modal-footer">
                <button type="button" class="btn btn-outline-secondary" data-bs-dismiss="modal">Cancelar</button>
                <button type="submit" class="btn btn-primary" id="clvGuardar">Guardar</button>
              </div>
            </form>
          </div>
        </div>`);
      modal = new bootstrap.Modal('#modalClave');
      document.getElementById('modalClave').addEventListener('shown.bs.modal', () => document.getElementById('clvActual').focus());
      document.getElementById('frmClave').addEventListener('submit', guardarClave);
    }
    document.getElementById('frmClave').reset();
    document.getElementById('clvError').classList.add('d-none');
    modal.show();
  }

  async function guardarClave(e) {
    e.preventDefault();
    const err = document.getElementById('clvError'), btn = document.getElementById('clvGuardar');
    const nueva = document.getElementById('clvNueva').value;
    const fallo = (m) => { err.textContent = m; err.classList.remove('d-none'); };
    if (!e.currentTarget.checkValidity()) return fallo('Completa los campos. La nueva contraseña debe tener al menos 10 caracteres.');
    if (nueva !== document.getElementById('clvNueva2').value) return fallo('Las contraseñas nuevas no coinciden.');
    btn.disabled = true;
    try {
      const r = await fetch('/api/auth/cambiar-clave', {
        method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
        body: JSON.stringify({ actual: document.getElementById('clvActual').value, nueva }),
      });
      if (r.status === 401) return irAlLogin();
      if (!r.ok) { const p = await r.json().catch(() => ({})); return fallo(p.detail || 'No fue posible cambiar la contraseña.'); }
      modal.hide();
      Cuenta.toast('Contraseña actualizada.', 'success');
    } catch {
      fallo('No hay conexión con el servidor.');
    } finally {
      btn.disabled = false;
    }
  }

  function toast(msg, tipo = 'info') {
    let cont = document.getElementById('toasts');
    if (!cont) { cont = document.createElement('div'); cont.id = 'toasts'; cont.className = 'toast-container position-fixed bottom-0 end-0 p-3'; document.body.append(cont); }
    const icon = { success: 'bi-check-circle', warning: 'bi-exclamation-triangle', danger: 'bi-x-octagon', info: 'bi-info-circle' }[tipo];
    const el = document.createElement('div');
    el.className = `toast align-items-center text-bg-${tipo} border-0`;
    el.setAttribute('role', 'alert'); el.setAttribute('aria-live', 'assertive'); el.setAttribute('aria-atomic', 'true');
    el.innerHTML = `<div class="d-flex"><div class="toast-body"><i class="bi ${icon} me-1"></i></div>
      <button type="button" class="btn-close ${tipo === 'warning' ? '' : 'btn-close-white'} me-2 m-auto" data-bs-dismiss="toast" aria-label="Cerrar"></button></div>`;
    el.querySelector('.toast-body').append(document.createTextNode(msg));
    cont.append(el);
    el.addEventListener('hidden.bs.toast', () => el.remove());
    new bootstrap.Toast(el, { delay: 4500 }).show();
  }

  /**
   * Verifica la sesión y prepara la interfaz. Devuelve { usuario, config } o null si redirige al login.
   * @param {{ pagina?: 'tablero'|'admin' }} opciones
   */
  async function iniciar(opciones = {}) {
    const [yo, conf] = await Promise.all([
      fetch('/api/auth/yo', json),
      fetch('/api/auth/config', json).then((r) => (r.ok ? r.json() : {})).catch(() => ({})),
    ]);
    if (yo.status === 401) { irAlLogin(); return null; }
    if (!yo.ok) throw new Error('HTTP ' + yo.status);
    const usuario = await yo.json();
    pintarMenu(usuario, opciones.pagina);
    avisoDemo(conf.modoDemostracion !== false);
    return { usuario, config: conf };
  }

  global.Cuenta = { iniciar, irAlLogin, avisoDemo, toast, esc };
})(window);
