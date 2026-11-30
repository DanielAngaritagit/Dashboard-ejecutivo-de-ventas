/**
 * Configuración de Chart.js para el tablero.
 *  - Los colores se leen de variables CSS → el cambio de tema claro/oscuro repinta todo.
 *  - Colores categóricos en orden fijo y ligados a la entidad (no al ranking).
 *  - Tooltips con formato COP; una sola escala Y por gráfica.
 *  - Los datos llegan por AJAX (dashboard.js) y se aplican con Graficas.actualizar(resumen).
 */
(function (global) {
  'use strict';
  const F = global.FormatoCO;

  const css = (v) => getComputedStyle(document.documentElement).getPropertyValue(v).trim();
  const tema = () => ({
    texto: css('--dv-text'), texto2: css('--dv-text-2'), grid: css('--dv-grid'), superficie: css('--dv-surface'),
    s: [css('--series-1'), css('--series-2'), css('--series-3'), css('--series-4'), css('--series-5')],
  });

  // El color sigue a la entidad: cada método de pago conserva su color aunque cambie el orden o falte alguno.
  const COLOR_METODO = { 'PSE': 0, 'Tarjeta': 1, 'Efectivo': 2, 'Transferencia': 3 };

  const graficas = {};
  let alClicDepartamento = null;

  function baseOpciones(t) {
    return {
      responsive: true,
      maintainAspectRatio: false,
      animation: { duration: matchMedia('(prefers-reduced-motion: reduce)').matches ? 0 : 400 },
      plugins: {
        legend: { labels: { color: t.texto2, usePointStyle: true, pointStyle: 'rectRounded', boxWidth: 10, boxHeight: 10, padding: 14, font: { size: 12 } } },
        tooltip: {
          backgroundColor: t.superficie, titleColor: t.texto, bodyColor: t.texto,
          borderColor: t.grid, borderWidth: 1, padding: 10, cornerRadius: 8,
          usePointStyle: true, boxPadding: 4,
        },
      },
    };
  }

  const ejeCop = (t, eje = 'y') => ({
    beginAtZero: true,
    border: { display: false },
    grid: { color: t.grid, drawTicks: false },
    ticks: { color: t.texto2, padding: 8, maxTicksLimit: 6, callback: (v) => F.copCompact(v) },
    ...(eje === 'x' ? { grid: { color: t.grid, drawTicks: false } } : {}),
  });
  const ejeCat = (t) => ({ border: { display: false }, grid: { display: false }, ticks: { color: t.texto2, autoSkipPadding: 12 } });

  // Plugin: total en el centro de la dona
  const centroDona = {
    id: 'centroDona',
    afterDraw(chart) {
      if (chart.config.type !== 'doughnut') return;
      const meta = chart.getDatasetMeta(0);
      if (!meta.data.length) return;
      const { x, y } = meta.data[0];
      const total = chart.data.datasets[0].data.reduce((a, b) => a + b, 0);
      const t = tema(), ctx = chart.ctx;
      ctx.save();
      ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
      ctx.fillStyle = t.texto2; ctx.font = '600 11px system-ui, sans-serif';
      ctx.fillText('TOTAL', x, y - 11);
      ctx.fillStyle = t.texto; ctx.font = '700 16px system-ui, sans-serif';
      ctx.fillText(F.copCompact(total), x, y + 8);
      ctx.restore();
    },
  };

  function crear() {
    const t = tema();
    Chart.defaults.font.family = getComputedStyle(document.body).fontFamily;

    // ---- Líneas: tendencia ----
    graficas.tendencia = new Chart(document.getElementById('chTendencia'), {
      type: 'line',
      data: { labels: [], datasets: [
        { label: 'Venta neta', data: [], borderColor: t.s[0], backgroundColor: t.s[0], borderWidth: 2, pointRadius: 0, pointHoverRadius: 5, tension: .3, fill: false },
        { label: 'Utilidad bruta', data: [], borderColor: t.s[1], backgroundColor: t.s[1], borderWidth: 2, pointRadius: 0, pointHoverRadius: 5, tension: .3, fill: false },
      ] },
      options: {
        ...baseOpciones(t),
        interaction: { mode: 'index', intersect: false },
        scales: { x: ejeCat(t), y: ejeCop(t) },
        plugins: {
          ...baseOpciones(t).plugins,
          legend: { ...baseOpciones(t).plugins.legend, position: 'top', align: 'end' },
          tooltip: { ...baseOpciones(t).plugins.tooltip, callbacks: {
            label: (c) => ` ${c.dataset.label}: ${F.cop(c.parsed.y)}`,
            footer: (items) => {
              const r = graficas.tendencia.$raw?.[items[0].dataIndex];
              return r ? `Pedidos: ${F.entero(r.pedidos)} · Con IVA: ${F.cop(r.ventaConIva)}` : '';
            },
          } },
        },
      },
    });

    // ---- Dona: métodos de pago ----
    graficas.pagos = new Chart(document.getElementById('chPagos'), {
      type: 'doughnut',
      data: { labels: [], datasets: [{ data: [], backgroundColor: [], borderColor: t.superficie, borderWidth: 2, hoverOffset: 6 }] },
      options: {
        ...baseOpciones(t),
        cutout: '64%',
        plugins: {
          ...baseOpciones(t).plugins,
          legend: { ...baseOpciones(t).plugins.legend, position: 'bottom',
            labels: { ...baseOpciones(t).plugins.legend.labels,
              generateLabels: (ch) => {
                const ds = ch.data.datasets[0], tot = ds.data.reduce((a, b) => a + b, 0) || 1;
                return ch.data.labels.map((l, i) => ({
                  text: `${l} ${F.pct(ds.data[i] / tot)}`, fillStyle: ds.backgroundColor[i], strokeStyle: ds.backgroundColor[i],
                  fontColor: tema().texto2, hidden: !ch.getDataVisibility(i), index: i, pointStyle: 'rectRounded',
                }));
              } } },
          tooltip: { ...baseOpciones(t).plugins.tooltip, callbacks: {
            label: (c) => {
              const tot = c.dataset.data.reduce((a, b) => a + b, 0) || 1;
              const r = graficas.pagos.$raw?.[c.dataIndex];
              return [` ${F.cop(c.parsed)} (${F.pct(c.parsed / tot)})`, r ? ` ${F.entero(r.pedidos)} pedidos` : ''];
            },
          } },
        },
      },
      plugins: [centroDona],
    });

    // ---- Barras: top 5 productos ----
    graficas.top = new Chart(document.getElementById('chTop'), {
      type: 'bar',
      data: { labels: [], datasets: [{ label: 'Venta neta', data: [], backgroundColor: t.s[0], borderRadius: 4, borderSkipped: 'start', maxBarThickness: 28 }] },
      options: {
        ...baseOpciones(t),
        indexAxis: 'y',
        scales: { x: ejeCop(t), y: ejeCat(t) },
        plugins: {
          ...baseOpciones(t).plugins,
          legend: { display: false },
          tooltip: { ...baseOpciones(t).plugins.tooltip, callbacks: {
            label: (c) => {
              const r = graficas.top.$raw?.[c.dataIndex];
              return r ? [` Venta neta: ${F.cop(r.ventaNeta)}`, ` Unidades: ${F.entero(r.unidades)}`, ` Categoría: ${r.categoria}`] : '';
            },
          } },
        },
      },
    });

    // ---- Barras: departamentos (clic = filtrar) ----
    graficas.region = new Chart(document.getElementById('chRegion'), {
      type: 'bar',
      data: { labels: [], datasets: [{ label: 'Venta neta', data: [], backgroundColor: t.s[0], borderRadius: 4, borderSkipped: 'start', maxBarThickness: 22 }] },
      options: {
        ...baseOpciones(t),
        indexAxis: 'y',
        scales: { x: ejeCop(t), y: ejeCat(t) },
        onHover: (e, el) => { e.native.target.style.cursor = el.length ? 'pointer' : 'default'; },
        onClick: (e, el) => { if (el.length && alClicDepartamento) alClicDepartamento(graficas.region.data.labels[el[0].index]); },
        plugins: {
          ...baseOpciones(t).plugins,
          legend: { display: false },
          tooltip: { ...baseOpciones(t).plugins.tooltip, callbacks: {
            label: (c) => {
              const r = graficas.region.$raw?.[c.dataIndex];
              const tot = c.dataset.data.reduce((a, b) => a + b, 0) || 1;
              return [` ${F.cop(c.parsed.x)} (${F.pct(c.parsed.x / tot)})`, r ? ` ${F.entero(r.pedidos)} pedidos` : ''];
            },
          } },
        },
      },
    });
  }

  function actualizar(res, opciones = {}) {
    const t = tema();
    const g = graficas;

    g.tendencia.$raw = res.tendencia;
    g.tendencia.data.labels = res.tendencia.map(r => F.periodo(r.periodo));
    g.tendencia.data.datasets[0].data = res.tendencia.map(r => r.ventaNeta);
    g.tendencia.data.datasets[1].data = res.tendencia.map(r => r.utilidadBruta);
    // Con un solo periodo, mostrar puntos para que la línea no "desaparezca"
    g.tendencia.data.datasets.forEach(d => (d.pointRadius = res.tendencia.length < 3 ? 4 : 0));
    g.tendencia.update();

    g.pagos.$raw = res.metodosPago;
    g.pagos.data.labels = res.metodosPago.map(r => r.metodo);
    g.pagos.data.datasets[0].data = res.metodosPago.map(r => r.ventaConIva);
    g.pagos.data.datasets[0].backgroundColor = res.metodosPago.map(r => t.s[COLOR_METODO[r.metodo] ?? 4]);
    g.pagos.update();

    const porUnidades = opciones.topMetrica === 'unidades';
    g.top.$raw = res.topProductos;
    g.top.data.labels = res.topProductos.map(r => r.producto);
    g.top.data.datasets[0].data = res.topProductos.map(r => (porUnidades ? r.unidades : r.ventaNeta));
    g.top.data.datasets[0].label = porUnidades ? 'Unidades' : 'Venta neta';
    g.top.options.scales.x.ticks.callback = porUnidades ? (v) => F.entero(v) : (v) => F.copCompact(v);
    g.top.options.plugins.tooltip.callbacks.label = (c) => {
      const r = g.top.$raw?.[c.dataIndex];
      return r ? [` Venta neta: ${F.cop(r.ventaNeta)}`, ` Unidades: ${F.entero(r.unidades)}`, ` Categoría: ${r.categoria}`] : '';
    };
    g.top.update();

    g.region.$raw = res.departamentos;
    g.region.$filtro = opciones.departamento || "";
    g.region.data.labels = res.departamentos.map(r => r.departamento);
    g.region.data.datasets[0].data = res.departamentos.map(r => r.ventaNeta);
    // Resalta el departamento filtrado, atenúa el resto
    g.region.data.datasets[0].backgroundColor = res.departamentos.map(r =>
      !opciones.departamento || r.departamento === opciones.departamento ? t.s[0] : t.s[0] + '55');
    g.region.update();
  }

  /** Re-aplica colores tras cambiar el tema (sin volver a pedir datos). */
  function aplicarTema() {
    const t = tema();
    Object.values(graficas).forEach(ch => {
      const o = ch.options;
      if (o.scales?.x) { o.scales.x.ticks.color = t.texto2; if (o.scales.x.grid) o.scales.x.grid.color = t.grid; }
      if (o.scales?.y) { o.scales.y.ticks.color = t.texto2; if (o.scales.y.grid) o.scales.y.grid.color = t.grid; }
      o.plugins.legend.labels && (o.plugins.legend.labels.color = t.texto2);
      Object.assign(o.plugins.tooltip, { backgroundColor: t.superficie, titleColor: t.texto, bodyColor: t.texto, footerColor: t.texto2, borderColor: t.grid });
    });
    graficas.tendencia.data.datasets.forEach((d, i) => { d.borderColor = d.backgroundColor = t.s[i]; });
    graficas.pagos.data.datasets[0].borderColor = t.superficie;
    graficas.pagos.data.datasets[0].backgroundColor = graficas.pagos.data.labels.map(l => t.s[COLOR_METODO[l] ?? 4]);
    graficas.top.data.datasets[0].backgroundColor = t.s[0];
    const sel = graficas.region.$filtro;
    graficas.region.data.datasets[0].backgroundColor = graficas.region.data.labels.map(l => (!sel || l === sel ? t.s[0] : t.s[0] + '55'));
    Object.values(graficas).forEach(ch => ch.update('none'));
  }

  /** Imágenes PNG (fondo sólido) para el reporte PDF. */
  function imagenes() {
    const fondo = '#ffffff';
    const out = {};
    for (const [k, ch] of Object.entries(graficas)) {
      const c = document.createElement('canvas');
      c.width = ch.canvas.width; c.height = ch.canvas.height;
      const ctx = c.getContext('2d');
      ctx.fillStyle = fondo; ctx.fillRect(0, 0, c.width, c.height);
      ctx.drawImage(ch.canvas, 0, 0);
      out[k] = { data: c.toDataURL('image/png'), w: c.width, h: c.height };
    }
    return out;
  }

  global.Graficas = {
    crear, actualizar, aplicarTema, imagenes,
    onClicDepartamento(fn) { alClicDepartamento = fn; },
    marcarDepartamento(d) { if (graficas.region) graficas.region.$filtro = d || ''; },
  };
})(window);
