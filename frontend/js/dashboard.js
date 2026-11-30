/**
 * Orquestador del tablero: filtros → AJAX → KPIs, gráficas, tabla y exportación.
 * Contrato de la API (.NET):
 *   GET /api/dashboard/catalogos
 *   GET /api/dashboard/resumen?desde&hasta&categoria&departamento&ciudad&segmento&granularidad&topMetrica
 *   GET /api/dashboard/detalle?<mismos filtros>&max=10000
 */
(function ($, global) {
  'use strict';
  const F = global.FormatoCO;
  const CFG = Object.assign({ apiBase: '', timeoutMs: 8000, autoRefreshMs: 300000, permitirDemo: false }, global.DASHBOARD_CONFIG);
  const MAX_TABLA = 10000, MAX_EXPORT = 50000;

  // ------------------------------------------------------------------ API
  const Api = {
    modo: null, // 'api' | 'demo'
    async get(ruta, params = {}) {
      if (this.modo !== 'demo' && (CFG.apiBase || !CFG.permitirDemo)) {
        try {
          const url = new URL(ruta, CFG.apiBase);
          Object.entries(params).forEach(([k, v]) => { if (v !== '' && v != null) url.searchParams.set(k, v); });
          const ctrl = new AbortController();
          const to = setTimeout(() => ctrl.abort(), CFG.timeoutMs);
          const r = await fetch(url, { signal: ctrl.signal, headers: { Accept: 'application/json' } });
          clearTimeout(to);
          if (r.status === 401) { irAlLogin(); throw Object.assign(new Error('Sesión expirada'), { http: true, sesion: true }); }
          if (r.status === 400) { const p = await r.json().catch(() => ({})); throw Object.assign(new Error(p.detail || p.title || 'Solicitud inválida'), { validacion: true }); }
          if (!r.ok) throw Object.assign(new Error(`La API respondió con error (HTTP ${r.status}).`), { http: true });
          this.setModo('api');
          return await r.json();
        } catch (e) {
          // Un error HTTP (p. ej. 500 por caída de la base de datos) NUNCA se oculta con datos demo:
          // la gerencia podría tomar decisiones sobre cifras falsas.
          if (e.validacion || e.http || !CFG.permitirDemo) throw e;
          console.warn('[Dashboard] API inalcanzable → modo demostración.', e);
          if (this.modo !== 'demo') toast('No se pudo conectar con la API. Se muestran datos de demostración.', 'warning');
        }
      }
      this.setModo('demo');
      return global.MockApi.get(ruta, params);
    },
    setModo(m) {
      if (this.modo === m) return;
      this.modo = m;
      const b = $('#badgeModo').removeClass('text-bg-secondary text-bg-success text-bg-warning');
      if (m === 'api') b.addClass('text-bg-success').find('span').text('API en vivo');
      else b.addClass('text-bg-warning').find('span').text('Datos de demostración');
    },
  };

  // ------------------------------------------------------------------ Sesión
  let modoDemostracion = true;

  function irAlLogin() {
    location.replace('/login.html?ReturnUrl=' + encodeURIComponent(location.pathname + location.search));
  }

  /** Verifica la sesión (401 → login), pinta el menú de usuario y el aviso de datos representativos. */
  async function iniciarSesionUI() {
    if (!CFG.requiereSesion) { mostrarAvisoDemo(true); return true; }
    const [yo, conf] = await Promise.all([
      fetch('/api/auth/yo', { headers: { Accept: 'application/json' } }),
      fetch('/api/auth/config', { headers: { Accept: 'application/json' } }).then(r => (r.ok ? r.json() : {})).catch(() => ({})),
    ]);
    if (yo.status === 401) { irAlLogin(); return false; }
    const u = await yo.json();
    const iniciales = u.nombre.split(/\s+/).filter(Boolean).slice(0, 2).map(p => p[0].toUpperCase()).join('') || '?';
    $('#lblIniciales').text(iniciales);
    $('#lblNombre, #lblNombreMenu').text(u.nombre);
    $('#lblEmail').text(u.email);
    $('#lblRol').text(u.rol);
    $('#menuUsuario').removeClass('d-none');
    mostrarAvisoDemo(conf.modoDemostracion !== false);
    return true;
  }

  function mostrarAvisoDemo(on) {
    modoDemostracion = on;
    $('#bannerDemo, #pieDemo').toggleClass('d-none', !on);
  }

  async function cerrarSesion() {
    try { await fetch('/api/auth/logout', { method: 'POST' }); } catch { /* se redirige igual */ }
    location.replace('/login.html');
  }

  // ------------------------------------------------------------------ KPIs
  const KPI_DEFS = [
    { k: 'ventaNeta', t: 'Venta total', icon: 'bi-cash-stack', fmt: F.copKpi,
      pie: (k) => 'Sin IVA' },
    { k: 'ventaConIva', t: 'Ventas con IVA', icon: 'bi-receipt', fmt: F.copKpi,
      pie: (k) => `IVA: ${F.copKpi(k.iva)}` },
    { k: 'margen', t: 'Margen de ganancia', icon: 'bi-graph-up-arrow', fmt: F.pct, pp: true,
      pie: (k) => `Utilidad: ${F.copCompact(k.utilidadBruta)}` },
    { k: 'churnRate', t: 'Churn de clientes', icon: 'bi-person-dash', fmt: F.pct, pp: true, inverso: true,
      pie: (k) => `${F.entero(k.clientesPerdidos)} de ${F.entero(k.clientesBaseChurn)} clientes` },
    { k: 'ticketPromedio', t: 'Ticket promedio', icon: 'bi-basket', fmt: F.cop,
      pie: (k) => 'Con IVA, por pedido' },
    { k: 'pedidos', t: 'Pedidos', icon: 'bi-bag-check', fmt: F.entero,
      pie: (k) => `${F.entero(k.clientesActivos)} clientes activos` },
  ];

  function pintarKpisEsqueleto() {
    $('#kpis').html(KPI_DEFS.map(d => `
      <div class="col"><div class="card panel kpi" id="kpi-${d.k}">
        <div class="kpi-head"><span class="kpi-label">${d.t}</span><span class="kpi-icon"><i class="bi ${d.icon}"></i></span></div>
        <div class="kpi-value"><span class="skeleton"></span></div>
        <div class="kpi-foot">&nbsp;</div>
      </div></div>`).join(''));
  }

  function delta(d, cur, prev) {
    if (prev == null || (!d.pp && !prev)) return '<span class="delta neutral">— sin base</span>';
    const v = d.pp ? (cur - prev) * 100 : (cur - prev) / Math.abs(prev);
    if (Math.abs(v) < (d.pp ? 0.05 : 0.0005)) return '<span class="delta neutral"><i class="bi bi-dash"></i> estable</span>';
    const sube = v > 0, bueno = d.inverso ? !sube : sube;
    const txt = d.pp ? `${sube ? '+' : ''}${v.toLocaleString('es-CO', { maximumFractionDigits: 1, minimumFractionDigits: 1 })} pp`
                     : `${sube ? '+' : ''}${F.pct(v)}`;
    return `<span class="delta ${bueno ? 'good' : 'bad'}" title="${bueno ? 'Mejora' : 'Empeora'} vs. periodo anterior">
      <i class="bi ${sube ? 'bi-arrow-up-right' : 'bi-arrow-down-right'}"></i>${txt}
      <span class="visually-hidden">${bueno ? '(mejora)' : '(empeora)'}</span></span>`;
  }

  function pintarKpis(res) {
    const k = res.kpis, a = res.kpisAnterior;
    for (const d of KPI_DEFS) {
      const el = $(`#kpi-${d.k}`);
      const exacto = d.fmt === F.copKpi ? F.cop(k[d.k]) : d.fmt(k[d.k]);
      el.find('.kpi-value').text(d.fmt(k[d.k])).attr('title', exacto).attr('aria-label', `${d.t}: ${exacto}`);
      el.find('.kpi-foot').html(`${delta(d, k[d.k], a ? a[d.k] : null)} <span>vs. periodo anterior</span><span class="w-100">${d.pie(k)}</span>`);
    }
  }

  // ------------------------------------------------------------------ Filtros
  const $f = {
    desde: $('#fDesde'), hasta: $('#fHasta'), categoria: $('#fCategoria'),
    departamento: $('#fDepartamento'), ciudad: $('#fCiudad'), segmento: $('#fSegmento'),
  };
  let catalogos = { departamentos: [] };

  function leerFiltros() {
    return {
      desde: $f.desde.val(), hasta: $f.hasta.val(),
      categoria: $f.categoria.val(), departamento: $f.departamento.val(),
      ciudad: $f.ciudad.val(), segmento: $f.segmento.val(),
      granularidad: $('input[name="gran"]:checked').val(),
      topMetrica: $('#selTopMetrica').val(),
    };
  }

  function validar(f) {
    if (!f.desde || !f.hasta) return 'Seleccione el rango de fechas.';
    if (f.desde > f.hasta) return 'La fecha "Desde" no puede ser posterior a "Hasta".';
    if (f.hasta > F.hoyISO()) return 'La fecha "Hasta" no puede ser futura (hora de Colombia).';
    if (F.diasEntre(f.desde, f.hasta) > 366 * 3) return 'El rango máximo es de 3 años.';
    return '';
  }

  function aplicarPreset(p) {
    const hoy = F.hoyISO(), y = Number(hoy.slice(0, 4)), m = Number(hoy.slice(5, 7));
    const r = {
      '30d':     [F.sumarDias(hoy, -29), hoy],
      'trim':    [`${y}-${String((Math.ceil(m / 3) - 1) * 3 + 1).padStart(2, '0')}-01`, hoy],
      'anio':    [`${y}-01-01`, hoy],
      '12m':     [(() => { const d = new Date(Date.UTC(y, m - 1 - 11, 1)); return d.toISOString().slice(0, 10); })(), hoy],
      'anioAnt': [`${y - 1}-01-01`, `${y - 1}-12-31`],
    }[p];
    if (!r) return;
    $f.desde.val(r[0]); $f.hasta.val(r[1]);
    $('[data-preset]').removeClass('active').filter(`[data-preset="${p}"]`).addClass('active');
  }

  const opcion = (v, t = v) => $('<option>').val(v).text(t);

  function llenarCatalogos(c) {
    catalogos = c;
    $f.categoria.append(c.categorias.map(x => opcion(x)));
    $f.departamento.append(c.departamentos.map(d => opcion(d.nombre)));
    $f.segmento.append(c.segmentos.map(x => opcion(x)));
  }

  function llenarCiudades() {
    const d = catalogos.departamentos.find(x => x.nombre === $f.departamento.val());
    $f.ciudad.empty().append(opcion('', 'Todas'));
    if (d) $f.ciudad.append(d.ciudades.map(x => opcion(x)));
    $f.ciudad.prop('disabled', !d);
  }

  function contarFiltros(f) {
    const n = ['categoria', 'departamento', 'ciudad', 'segmento'].filter(k => f[k]).length;
    $('#lblFiltrosActivos').text(n).toggleClass('d-none', n === 0).attr('title', `${n} filtro(s) activo(s)`);
  }

  // ------------------------------------------------------------------ Tabla
  let tabla;
  function crearTabla() {
    const num = (fmt) => (v, type) => (type === 'display' || type === 'filter' ? fmt(v) : v);
    tabla = new DataTable('#tblDetalle', {
      data: [],
      deferRender: true,
      responsive: true,
      pageLength: 15,
      lengthMenu: [10, 15, 25, 50, 100],
      order: [[1, 'desc']],
      columns: [
        { data: 'pedido' },
        { data: 'fecha', render: (v, type) => (type === 'display' || type === 'filter' ? F.fechaHora(v) : v) },
        { data: 'cliente', className: 'seud' },
        { data: 'segmento' },
        { data: 'departamento' },
        { data: 'ciudad' },
        { data: 'categoria' },
        { data: 'producto' },
        { data: 'metodoPago' },
        { data: 'cantidad', className: 'num', render: num(F.entero) },
        { data: 'subtotal', className: 'num', render: num(F.cop) },
        { data: 'iva', className: 'num', render: num(F.cop) },
        { data: 'total', className: 'num fw-semibold', render: num(F.cop) },
      ],
      columnDefs: [{ responsivePriority: 1, targets: [0, 12] }, { responsivePriority: 2, targets: [1, 7] }],
      language: {
        decimal: ',', thousands: '.',
        lengthMenu: 'Mostrar _MENU_', search: 'Buscar:', zeroRecords: 'Sin resultados para los filtros aplicados',
        info: '_START_ a _END_ de _TOTAL_ líneas', infoEmpty: '0 líneas', infoFiltered: '(de _MAX_)',
        emptyTable: 'No hay ventas en el periodo seleccionado', loadingRecords: 'Cargando…',
        paginate: { first: '«', last: '»', next: '›', previous: '‹' },
        aria: { orderable: 'Ordenar por esta columna', orderableReverse: 'Invertir orden' },
      },
    });
  }

  // ------------------------------------------------------------------ Carga
  let seq = 0, ultimo = null;

  async function cargar({ silencioso = false } = {}) {
    const f = leerFiltros();
    const err = validar(f);
    $('#msgFiltros').text(err);
    $f.desde.add($f.hasta).toggleClass('is-invalid', !!err);
    if (err) return;

    const mio = ++seq; // descarta respuestas viejas si el usuario cambia filtros rápido
    contarFiltros(f);
    setCargando(true, silencioso);
    try {
      const [resumen, detalle] = await Promise.all([
        Api.get('/api/dashboard/resumen', f),
        Api.get('/api/dashboard/detalle', { ...f, max: MAX_TABLA }),
      ]);
      if (mio !== seq) return;
      ultimo = { filtros: f, resumen, detalle };
      pintarKpis(resumen);
      Graficas.actualizar(resumen, f);
      tabla.clear().rows.add(detalle.filas).draw();
      $('#lblFilas').text(F.entero(detalle.total));
      $('#avisoTope').toggleClass('d-none', !detalle.truncado)
        .html(`<i class="bi bi-info-circle"></i> La tabla muestra las ${F.entero(detalle.filas.length)} líneas más recientes de ${F.entero(detalle.total)}. La exportación a Excel incluye hasta ${F.entero(MAX_EXPORT)}.`);
      $('#lblActualizado').text(F.fechaHora(resumen.generadoEn || new Date()));
      $('#subTop').text(f.topMetrica === 'unidades' ? 'Por unidades vendidas' : 'Por venta neta (COP)');
    } catch (e) {
      if (mio !== seq || e.sesion) return;
      console.error(e);
      toast(e.validacion || e.http ? e.message : 'No fue posible conectar con la API de datos. Intente de nuevo.', 'danger');
    } finally {
      if (mio === seq) setCargando(false);
    }
  }

  function setCargando(on, silencioso) {
    $('#contenido').toggleClass('cargando', on && !silencioso);
    $('#cargando').toggleClass('d-none', !on || silencioso);
    $('#btnRefrescar').toggleClass('girando', on).prop('disabled', on);
  }

  // ------------------------------------------------------------------ Exportación
  async function exportar(tipo, $btn) {
    if (!ultimo) return;
    const html = $btn.html();
    $btn.prop('disabled', true).html('<span class="spinner-border spinner-border-sm"></span> Generando…');
    try {
      if (tipo === 'excel') {
        let detalle = ultimo.detalle;
        if (detalle.truncado) detalle = await Api.get('/api/dashboard/detalle', { ...ultimo.filtros, max: MAX_EXPORT });
        await Exportacion.excel({ ...ultimo, detalle, modoDemostracion });
      } else {
        // El PDF siempre se genera con la paleta clara (legible impreso)
        const oscuro = document.documentElement.getAttribute('data-bs-theme') === 'dark';
        if (oscuro) { setTema('light', false); await new Promise(r => setTimeout(r, 450)); }
        const imagenes = Graficas.imagenes();
        if (oscuro) setTema('dark', false);
        await Exportacion.pdf({ ...ultimo, imagenes, modoDemostracion });
      }
      toast(`Reporte ${tipo === 'excel' ? 'Excel' : 'PDF'} generado (datos seudonimizados).`, 'success');
    } catch (e) {
      console.error(e);
      toast('No se pudo generar el archivo.', 'danger');
    } finally {
      $btn.prop('disabled', false).html(html);
    }
  }

  // ------------------------------------------------------------------ Tema / UI
  function setTema(t, guardar = true) {
    document.documentElement.setAttribute('data-bs-theme', t);
    if (guardar) localStorage.setItem('dv-tema', t);
    $('#btnTema i').attr('class', t === 'dark' ? 'bi bi-sun' : 'bi bi-moon-stars');
    Graficas.aplicarTema();
  }

  function toast(msg, tipo = 'info') {
    const icon = { success: 'bi-check-circle', warning: 'bi-exclamation-triangle', danger: 'bi-x-octagon', info: 'bi-info-circle' }[tipo];
    const $t = $(`<div class="toast align-items-center text-bg-${tipo} border-0" role="alert" aria-live="assertive" aria-atomic="true">
      <div class="d-flex"><div class="toast-body"><i class="bi ${icon} me-1"></i></div>
      <button type="button" class="btn-close ${tipo === 'warning' ? '' : 'btn-close-white'} me-2 m-auto" data-bs-dismiss="toast" aria-label="Cerrar"></button></div></div>`);
    $t.find('.toast-body').append(document.createTextNode(msg));
    $('#toasts').append($t);
    const t = new bootstrap.Toast($t[0], { delay: 4500 });
    $t.on('hidden.bs.toast', () => $t.remove());
    t.show();
  }

  let timerAuto = null;
  function setAuto(on) {
    clearInterval(timerAuto);
    localStorage.setItem('dv-auto', on ? '1' : '0');
    if (on) timerAuto = setInterval(() => document.visibilityState === 'visible' && cargar({ silencioso: true }), CFG.autoRefreshMs);
  }

  // ------------------------------------------------------------------ Init
  async function init() {
    try { if (!(await iniciarSesionUI())) return; }
    catch (e) { console.error(e); toast('No fue posible verificar la sesión. Recarga la página.', 'danger'); return; }
    $('#btnSalir').on('click', cerrarSesion);
    pintarKpisEsqueleto();
    Graficas.crear();
    setTema(document.documentElement.getAttribute('data-bs-theme'), false);
    crearTabla();
    aplicarPreset('12m');
    $f.desde.add($f.hasta).attr('max', F.hoyISO());

    try { llenarCatalogos(await Api.get('/api/dashboard/catalogos')); }
    catch (e) { toast('No se pudieron cargar los catálogos de filtros.', 'danger'); }

    // Eventos
    $('#frmFiltros').on('submit', (e) => { e.preventDefault(); cargar(); });
    $('#frmFiltros').on('reset', () => setTimeout(() => { aplicarPreset('12m'); llenarCiudades(); cargar(); }, 0));
    $f.departamento.on('change', llenarCiudades);
    $f.desde.add($f.hasta).on('change', () => $('[data-preset]').removeClass('active'));
    $('[data-preset]').on('click', function () { aplicarPreset(this.dataset.preset); cargar(); });
    $('input[name="gran"], #selTopMetrica').on('change', () => cargar());
    $('#btnRefrescar').on('click', () => cargar());
    $('#btnTema').on('click', () => setTema(document.documentElement.getAttribute('data-bs-theme') === 'dark' ? 'light' : 'dark'));
    $('#btnExcel').on('click', function () { exportar('excel', $(this)); });
    $('#btnPdf').on('click', function () { exportar('pdf', $(this)); });
    $('#chkAuto').prop('checked', localStorage.getItem('dv-auto') === '1').on('change', function () { setAuto(this.checked); });
    setAuto($('#chkAuto').is(':checked'));
    Graficas.onClicDepartamento((d) => {
      $f.departamento.val($f.departamento.val() === d ? '' : d);
      llenarCiudades();
      cargar();
    });
    matchMedia('(prefers-color-scheme: dark)').addEventListener('change', (e) => {
      if (!localStorage.getItem('dv-tema')) setTema(e.matches ? 'dark' : 'light', false);
    });

    await cargar();
  }

  $(init);
})(jQuery, window);
