/* Pantalla de inicio de sesión: POST /api/auth/login (cookie HttpOnly) y redirección al tablero. */
(function () {
  'use strict';
  const $ = (id) => document.getElementById(id);
  const form = $('frmLogin'), btn = $('btnEntrar'), err = $('msgError');

  // ---- Tema claro/oscuro (comparte la preferencia con el tablero) ----
  const pintarIconoTema = () => {
    $('btnTema').querySelector('i').className = document.documentElement.getAttribute('data-bs-theme') === 'dark' ? 'bi bi-sun' : 'bi bi-moon-stars';
  };
  $('btnTema').addEventListener('click', () => {
    const t = document.documentElement.getAttribute('data-bs-theme') === 'dark' ? 'light' : 'dark';
    document.documentElement.setAttribute('data-bs-theme', t);
    localStorage.setItem('dv-tema', t);
    pintarIconoTema();
  });
  pintarIconoTema();

  // ---- Destino tras iniciar sesión: sólo rutas internas (evita redirecciones abiertas) ----
  function destino() {
    const r = new URLSearchParams(location.search).get('ReturnUrl') || '/';
    return r.startsWith('/') && !r.startsWith('//') && !r.startsWith('/\\') ? r : '/';
  }

  // ---- Si ya hay sesión, ir directo al tablero ----
  fetch('/api/auth/yo', { headers: { Accept: 'application/json' } })
    .then((r) => { if (r.ok) location.replace(destino()); })
    .catch(() => {});

  // ---- Aviso de demostración y credenciales de prueba ----
  fetch('/api/auth/config', { headers: { Accept: 'application/json' } })
    .then((r) => (r.ok ? r.json() : null))
    .then((c) => {
      if (!c) return;
      if (c.requiereConfiguracion) { mostrarConfiguracionInicial(); return; }
      $('avisoDemo').classList.toggle('d-none', !c.modoDemostracion);
      if (c.demo) {
        $('demoEmail').textContent = c.demo.email;
        $('demoPass').textContent = c.demo.password;
        $('credencialesDemo').classList.remove('d-none');
        $('btnUsarDemo').addEventListener('click', () => {
          $('email').value = c.demo.email;
          $('password').value = c.demo.password;
          btn.focus();
        });
      }
    })
    .catch(() => {});

  // ---- Mostrar / ocultar contraseña y aviso de Bloq Mayús ----
  $('btnVer').addEventListener('click', function () {
    const ver = $('password').type === 'password';
    $('password').type = ver ? 'text' : 'password';
    this.setAttribute('aria-pressed', String(ver));
    this.setAttribute('aria-label', ver ? 'Ocultar contraseña' : 'Mostrar contraseña');
    this.querySelector('i').className = ver ? 'bi bi-eye-slash' : 'bi bi-eye';
  });
  $('password').addEventListener('keyup', (e) => {
    $('avisoMayus').classList.toggle('d-none', !(e.getModifierState && e.getModifierState('CapsLock')));
  });

  function mostrarError(msg) {
    err.textContent = msg;
    err.classList.remove('d-none');
  }
  function cargando(on) {
    btn.disabled = on;
    btn.querySelector('.spinner-border').classList.toggle('d-none', !on);
    btn.querySelector('.txt').textContent = on ? 'Ingresando…' : 'Ingresar';
  }

  // ---- Configuración inicial: crear el primer administrador ----
  function mostrarConfiguracionInicial() {
    $('vistaLogin').classList.add('d-none');
    $('vistaConfig').classList.remove('d-none');
    $('cfgCodigo').focus();
  }

  $('frmConfig').addEventListener('submit', async (e) => {
    e.preventDefault();
    const errC = $('msgErrorConfig'), b = $('btnConfig'), f = e.currentTarget;
    const fallo = (m, campo) => { errC.textContent = m; errC.classList.remove('d-none'); if (campo) { campo.classList.add('is-invalid'); campo.focus(); } };
    errC.classList.add('d-none');
    f.querySelectorAll('.is-invalid').forEach((x) => x.classList.remove('is-invalid'));
    const clave = $('cfgClave').value;
    if (!f.checkValidity()) { const inv = f.querySelector(':invalid'); return fallo('Completa los campos marcados.', inv); }
    if (!/[a-z]/i.test(clave) || !/\d/.test(clave)) return fallo('La contraseña debe combinar letras y números.', $('cfgClave'));
    if (clave !== $('cfgClave2').value) return fallo('Las contraseñas no coinciden.', $('cfgClave2'));

    b.disabled = true; b.querySelector('.spinner-border').classList.remove('d-none');
    try {
      const r = await fetch('/api/auth/configuracion-inicial', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
        body: JSON.stringify({ codigo: $('cfgCodigo').value.trim(), nombre: $('cfgNombre').value.trim(), email: $('cfgEmail').value.trim(), password: clave }),
      });
      if (r.ok) { location.replace('/'); return; }
      const p = await r.json().catch(() => ({}));
      if (r.status === 409) { location.reload(); return; }
      fallo(p.detail || (r.status === 429 ? 'Demasiados intentos. Espera un minuto.' : 'No fue posible crear la cuenta.'));
    } catch {
      fallo('No hay conexión con el servidor.');
    } finally {
      b.disabled = false; b.querySelector('.spinner-border').classList.add('d-none');
    }
  });

  form.addEventListener('submit', async (e) => {
    e.preventDefault();
    err.classList.add('d-none');
    form.querySelectorAll('.is-invalid').forEach((x) => x.classList.remove('is-invalid'));
    if (!form.checkValidity()) {
      const inv = form.querySelector(':invalid');
      inv.classList.add('is-invalid');
      inv.focus();
      mostrarError(inv.type === 'email' ? 'Ingresa un correo electrónico válido.' : 'Ingresa tu contraseña.');
      return;
    }
    cargando(true);
    try {
      const r = await fetch('/api/auth/login', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
        body: JSON.stringify({ email: $('email').value.trim(), password: $('password').value, recordar: $('recordar').checked }),
      });
      if (r.ok) { location.replace(destino()); return; }
      const p = await r.json().catch(() => ({}));
      if (r.status === 429 && !p.detail) mostrarError('Demasiados intentos. Espera un minuto e inténtalo de nuevo.');
      else mostrarError(p.detail || 'No fue posible iniciar sesión. Inténtalo de nuevo.');
      $('password').select();
    } catch {
      mostrarError('No hay conexión con el servidor. Si el servicio estaba inactivo, puede tardar hasta un minuto en responder.');
    } finally {
      cargando(false);
    }
  });
})();
