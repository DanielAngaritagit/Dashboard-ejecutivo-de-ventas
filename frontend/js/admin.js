/* Página de Administración: cuentas de usuario y ajustes. Requiere rol Administrador (lo valida el servidor). */
(function () {
  'use strict';
  const F = window.FormatoCO, C = window.Cuenta, esc = C.esc;
  const $ = (id) => document.getElementById(id);
  let yo = null, usuarios = [], editando = null, reseteando = null;

  // ---------------- API ----------------
  async function api(metodo, ruta, cuerpo) {
    const r = await fetch(ruta, {
      method: metodo,
      headers: { Accept: 'application/json', ...(cuerpo ? { 'Content-Type': 'application/json' } : {}) },
      body: cuerpo ? JSON.stringify(cuerpo) : undefined,
    });
    if (r.status === 401) { C.irAlLogin(); throw new Error('sesión'); }
    if (r.status === 403) { location.replace('/'); throw new Error('sin permiso'); }
    if (!r.ok) {
      const p = await r.json().catch(() => ({}));
      const det = p.detail || (p.errors ? Object.values(p.errors).flat().join(' ') : '') || `Error HTTP ${r.status}`;
      throw Object.assign(new Error(det), { visible: true });
    }
    return r.status === 204 ? null : r.json();
  }

  // ---------------- Usuarios ----------------
  const BADGE_ROL = { Administrador: 'text-bg-primary', Gerente: 'text-bg-secondary', Demo: 'text-bg-warning' };

  function estado(u) {
    if (!u.activo) return '<span class="estado inactivo"><i class="bi bi-slash-circle"></i> Inactiva</span>';
    if (u.bloqueado) return '<span class="estado bloqueado"><i class="bi bi-lock"></i> Bloqueada</span>';
    return '<span class="estado activo"><i class="bi bi-check-circle"></i> Activa</span>';
  }

  function pintarUsuarios() {
    $('tbUsuarios').innerHTML = usuarios.map((u) => `
      <tr class="${u.activo ? '' : 'fila-inactiva'}">
        <td>
          <div class="fw-semibold">${esc(u.nombre)}${u.id === yo.id ? ' <span class="badge rounded-pill text-bg-light border">Tú</span>' : ''}
            ${u.accesoDemoVisible ? ' <span class="badge rounded-pill text-bg-warning" title="Se muestra en la pantalla de login">En login</span>' : ''}</div>
          <div class="small text-body-secondary text-break">${esc(u.email)}</div>
        </td>
        <td><span class="badge ${BADGE_ROL[u.rol] || 'text-bg-light'}">${esc(u.rol)}</span></td>
        <td>${estado(u)}</td>
        <td class="d-none d-lg-table-cell small">${u.ultimoAcceso ? esc(F.fechaHora(u.ultimoAcceso)) : '<span class="text-body-secondary">Nunca</span>'}</td>
        <td class="text-end text-nowrap">
          <button class="btn btn-sm btn-outline-secondary" data-editar="${u.id}" aria-label="Editar ${esc(u.nombre)}" title="Editar"><i class="bi bi-pencil"></i></button>
          <button class="btn btn-sm btn-outline-secondary" data-reset="${u.id}" aria-label="Restablecer contraseña de ${esc(u.nombre)}" title="Restablecer contraseña"><i class="bi bi-key"></i></button>
        </td>
      </tr>`).join('') || '<tr><td colspan="5" class="text-center py-4">Sin usuarios</td></tr>';
  }

  async function cargarUsuarios() {
    usuarios = await api('GET', '/api/admin/usuarios');
    yo.id = usuarios.find((u) => u.email.toLowerCase() === yo.email.toLowerCase())?.id;
    pintarUsuarios();
  }

  // ---------------- Modal crear / editar ----------------
  const modalUsuario = new bootstrap.Modal('#modalUsuario');
  function mostrarGrupos() {
    const demo = $('usrRol').value === 'Demo';
    document.querySelector('.grupo-demo').classList.toggle('d-none', !demo || !!editando);
    if (!demo) $('usrMostrar').checked = false;
  }
  $('usrRol').addEventListener('change', mostrarGrupos);

  function abrirUsuario(u) {
    editando = u || null;
    $('frmUsuario').reset();
    $('usrError').classList.add('d-none');
    $('ttlModalUsuario').textContent = u ? 'Editar cuenta' : 'Nueva cuenta';
    $('usrNombre').value = u ? u.nombre : '';
    $('usrEmail').value = u ? u.email : '';
    $('usrEmail').disabled = !!u;                      // el correo identifica la cuenta: no se edita
    $('usrRol').value = u ? u.rol : 'Gerente';
    const propia = u && u.id === yo.id;
    $('usrRol').disabled = !!propia;
    document.querySelector('.grupo-clave').classList.toggle('d-none', !!u);
    $('usrClave').required = !u;
    document.querySelector('.grupo-activo').classList.toggle('d-none', !u || propia);
    $('usrActivo').checked = u ? u.activo : true;
    mostrarGrupos();
    modalUsuario.show();
  }
  $('modalUsuario').addEventListener('shown.bs.modal', () => $('usrNombre').focus());
  $('btnNuevo').addEventListener('click', () => abrirUsuario(null));

  $('frmUsuario').addEventListener('submit', async (e) => {
    e.preventDefault();
    const err = $('usrError'), btn = $('usrGuardar');
    const fallo = (m) => { err.textContent = m; err.classList.remove('d-none'); };
    if (!e.currentTarget.checkValidity()) return fallo('Revise los campos: nombre, correo válido y contraseña de al menos 10 caracteres.');
    btn.disabled = true;
    try {
      if (editando) {
        await api('PUT', `/api/admin/usuarios/${editando.id}`, { nombre: $('usrNombre').value.trim(), rol: $('usrRol').value, activo: $('usrActivo').checked });
        C.toast('Cuenta actualizada.', 'success');
      } else {
        await api('POST', '/api/admin/usuarios', {
          nombre: $('usrNombre').value.trim(), email: $('usrEmail').value.trim(), rol: $('usrRol').value,
          password: $('usrClave').value, mostrarEnLogin: $('usrMostrar').checked,
        });
        C.toast(`Cuenta creada para ${$('usrEmail').value.trim()}.`, 'success');
      }
      modalUsuario.hide();
      await Promise.all([cargarUsuarios(), cargarAjustes()]);
    } catch (ex) {
      if (ex.visible) fallo(ex.message);
    } finally {
      btn.disabled = false;
    }
  });

  // ---------------- Modal restablecer ----------------
  const modalReset = new bootstrap.Modal('#modalReset');
  function abrirReset(u) {
    reseteando = u;
    $('frmReset').reset();
    $('rstError').classList.add('d-none');
    $('rstNombre').textContent = `${u.nombre} (${u.email})`;
    $('rstGrupoDemo').classList.toggle('d-none', u.rol !== 'Demo');
    $('rstMostrar').checked = u.accesoDemoVisible;
    modalReset.show();
  }
  $('modalReset').addEventListener('shown.bs.modal', () => $('rstClave').focus());
  $('frmReset').addEventListener('submit', async (e) => {
    e.preventDefault();
    const err = $('rstError'), btn = $('rstGuardar');
    if (!e.currentTarget.checkValidity()) { err.textContent = 'La contraseña debe tener al menos 10 caracteres.'; err.classList.remove('d-none'); return; }
    btn.disabled = true;
    try {
      await api('POST', `/api/admin/usuarios/${reseteando.id}/clave`, { password: $('rstClave').value, mostrarEnLogin: $('rstMostrar').checked });
      modalReset.hide();
      C.toast('Contraseña restablecida. Compártala con la persona por un canal seguro.', 'success');
      await Promise.all([cargarUsuarios(), cargarAjustes()]);
    } catch (ex) {
      if (ex.visible) { err.textContent = ex.message; err.classList.remove('d-none'); }
    } finally {
      btn.disabled = false;
    }
  });

  $('tbUsuarios').addEventListener('click', (e) => {
    const ed = e.target.closest('[data-editar]'), rs = e.target.closest('[data-reset]');
    if (ed) abrirUsuario(usuarios.find((u) => u.id === Number(ed.dataset.editar)));
    if (rs) abrirReset(usuarios.find((u) => u.id === Number(rs.dataset.reset)));
  });

  // Generador de contraseñas: 14 caracteres sin ambiguos, con letras y números garantizados
  document.addEventListener('click', (e) => {
    const b = e.target.closest('[data-generar]');
    if (!b) return;
    const letras = 'abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ', nums = '23456789', todo = letras + nums + '!#%*-_';
    const azar = (s) => s[crypto.getRandomValues(new Uint32Array(1))[0] % s.length];
    let c = azar(letras) + azar(nums);
    while (c.length < 14) c += azar(todo);
    c = [...c].sort(() => crypto.getRandomValues(new Uint8Array(1))[0] - 128).join('');
    $(b.dataset.generar).value = c;
  });

  // ---------------- Ajustes ----------------
  async function cargarAjustes() {
    const a = await api('GET', '/api/admin/ajustes');
    $('chkModoDemo').checked = a.modoDemostracion;
    C.avisoDemo(a.modoDemostracion);
    $('infoAccesoDemo').innerHTML = a.accesoDemo
      ? `Se muestra <code>${esc(a.accesoDemo)}</code> con su contraseña para que cualquier visitante pueda probar el tablero.
         <button class="btn btn-sm btn-outline-danger ms-2" id="btnOcultarDemo" type="button">Dejar de mostrar</button>`
      : `<span class="text-body-secondary">No se muestra ningún acceso. Para mostrarlo, cree una cuenta con rol <strong>Demo</strong>
         y marque "Mostrar este correo y contraseña en la pantalla de login".</span>`;
    $('btnOcultarDemo')?.addEventListener('click', async () => {
      await api('PUT', '/api/admin/ajustes', { modoDemostracion: $('chkModoDemo').checked, ocultarAccesoDemo: true });
      C.toast('El acceso demo ya no se muestra en el login.', 'success');
      await Promise.all([cargarUsuarios(), cargarAjustes()]);
    });
  }
  $('chkModoDemo').addEventListener('change', async function () {
    try {
      await api('PUT', '/api/admin/ajustes', { modoDemostracion: this.checked, ocultarAccesoDemo: false });
      C.avisoDemo(this.checked);
      C.toast(this.checked ? 'Aviso de datos representativos activado.' : 'Aviso de datos representativos desactivado.', 'success');
    } catch (ex) {
      this.checked = !this.checked;
      if (ex.visible) C.toast(ex.message, 'danger');
    }
  });

  // ---------------- Tema ----------------
  const iconoTema = () => { $('btnTema').querySelector('i').className = document.documentElement.getAttribute('data-bs-theme') === 'dark' ? 'bi bi-sun' : 'bi bi-moon-stars'; };
  $('btnTema').addEventListener('click', () => {
    const t = document.documentElement.getAttribute('data-bs-theme') === 'dark' ? 'light' : 'dark';
    document.documentElement.setAttribute('data-bs-theme', t);
    localStorage.setItem('dv-tema', t);
    iconoTema();
  });
  iconoTema();

  // ---------------- Inicio ----------------
  (async () => {
    try {
      const s = await C.iniciar({ pagina: 'admin' });
      if (!s) return;
      if (s.usuario.rol !== 'Administrador') { location.replace('/'); return; }
      yo = s.usuario;
      await Promise.all([cargarUsuarios(), cargarAjustes()]);
    } catch (ex) {
      if (ex.visible || ex.message === 'HTTP 500') C.toast('No fue posible cargar la administración.', 'danger');
    }
  })();
})();
