/**
 * Exportación de la data filtrada:
 *  - Excel (XLSX, SheetJS): hojas Resumen, Detalle y Metadatos. Valores numéricos reales
 *    con formato de moneda COP (se pueden sumar/filtrar en Excel/WPS).
 *  - PDF consolidado (jsPDF + AutoTable): KPIs, gráficas, top productos y departamentos.
 *
 * Ley 1581 de 2012 (Habeas Data): los reportes sólo llevan columnas de una LISTA BLANCA.
 * El cliente aparece únicamente como seudónimo (CLI-XXXXXXXX) generado en el servidor con
 * HMAC; si llegara un identificador no seudonimizado se re-seudonimiza aquí (defensa en profundidad).
 */
(function (global) {
  'use strict';
  const F = global.FormatoCO;

  const COLUMNAS = [
    { k: 'pedido',       t: 'Pedido' },
    { k: 'fecha',        t: 'Fecha (hora Colombia)' },
    { k: 'cliente',      t: 'Cliente (seudónimo)' },
    { k: 'segmento',     t: 'Segmento' },
    { k: 'departamento', t: 'Departamento' },
    { k: 'ciudad',       t: 'Ciudad' },
    { k: 'categoria',    t: 'Categoría' },
    { k: 'producto',     t: 'Producto' },
    { k: 'metodoPago',   t: 'Método de pago' },
    { k: 'cantidad',     t: 'Cantidad', num: '#,##0' },
    { k: 'subtotal',     t: 'Subtotal (COP)', num: '"$" #,##0' },
    { k: 'iva',          t: 'IVA (COP)', num: '"$" #,##0' },
    { k: 'total',        t: 'Total (COP)', num: '"$" #,##0' },
  ];
  const SEUD_RE = /^CLI-[0-9A-F]{8,}$/;
  const AVISO_DEMO = 'Versión de demostración: los datos son representativos y se usan para la muestra de funcionalidad; no corresponden a una empresa real.';
  const AVISO_LEGAL =
    'Información de clientes seudonimizada conforme a la Ley 1581 de 2012 y el Decreto 1377 de 2013 (compilado en el Decreto 1074 de 2015). ' +
    'No contiene nombres, documentos de identidad, correos ni teléfonos. Uso interno exclusivo para análisis comercial; prohibida su re-identificación.';

  async function seudonimo(valor) {
    const buf = await crypto.subtle.digest('SHA-256', new TextEncoder().encode('dv-export|' + valor));
    return 'CLI-' + [...new Uint8Array(buf)].slice(0, 4).map(b => b.toString(16).padStart(2, '0')).join('').toUpperCase();
  }

  /** Aplica lista blanca + seudonimización a cada fila. */
  async function sanear(filas) {
    const cache = new Map();
    const out = [];
    for (const f of filas) {
      const r = {};
      for (const c of COLUMNAS) r[c.k] = f[c.k];
      if (!SEUD_RE.test(String(r.cliente))) {
        if (!cache.has(r.cliente)) cache.set(r.cliente, await seudonimo(String(r.cliente)));
        r.cliente = cache.get(r.cliente);
      }
      out.push(r);
    }
    return out;
  }

  /** Fecha ISO con offset → texto 'dd/mm/aaaa hh:mm' en hora de Colombia. */
  const fechaTexto = (iso) => F.fechaHora(iso).replace(/ /g, ' ');
  const limpio = (s) => String(s).replace(/[  ]/g, ' ');

  function describirFiltros(f, catalogoVacio = 'Todos') {
    return [
      ['Periodo', `${F.fecha(f.desde)} – ${F.fecha(f.hasta)}`],
      ['Categoría', f.categoria || 'Todas'],
      ['Departamento', f.departamento || catalogoVacio],
      ['Ciudad', f.ciudad || 'Todas'],
      ['Segmento', f.segmento || catalogoVacio],
    ];
  }

  // ===================== EXCEL =====================
  async function excel({ filtros, resumen, detalle, modoDemostracion }) {
    const filas = await sanear(detalle.filas);
    const wb = XLSX.utils.book_new();
    wb.Props = { Title: 'Reporte de ventas', Subject: 'Datos seudonimizados – Ley 1581', Author: 'Dashboard Ejecutivo', CreatedDate: new Date() };

    // --- Resumen ---
    const k = resumen.kpis;
    const aoaRes = [
      ['Reporte consolidado de ventas'],
      [`Generado: ${limpio(F.fechaHora(new Date()))} (hora de Colombia, UTC-5)`],
      ...(modoDemostracion ? [[AVISO_DEMO]] : []),
      [],
      ...describirFiltros(filtros),
      [],
      ['Indicador', 'Valor'],
      ['Venta neta (sin IVA)', k.ventaNeta],
      ['IVA', k.iva],
      ['Venta con IVA', k.ventaConIva],
      ['Costo', k.costo],
      ['Utilidad bruta', k.utilidadBruta],
      ['Margen bruto', k.margen],
      ['Pedidos', k.pedidos],
      ['Ticket promedio (con IVA)', k.ticketPromedio],
      ['Clientes activos', k.clientesActivos],
      ['Churn rate', k.churnRate],
      [],
      ['Top productos', 'Unidades', 'Venta neta'],
      ...resumen.topProductos.map(p => [p.producto, p.unidades, p.ventaNeta]),
      [],
      ['Departamento', 'Pedidos', 'Venta neta'],
      ...resumen.departamentos.map(d => [d.departamento, d.pedidos, d.ventaNeta]),
      [],
      ['Método de pago', 'Pedidos', 'Venta con IVA'],
      ...resumen.metodosPago.map(m => [m.metodo, m.pedidos, m.ventaConIva]),
    ];
    const wsRes = XLSX.utils.aoa_to_sheet(aoaRes);
    // Formatos numéricos
    const moneda = '"$" #,##0', pct = '0.0%', ent = '#,##0';
    const fmtFila = { 'Venta neta (sin IVA)': moneda, 'IVA': moneda, 'Venta con IVA': moneda, 'Costo': moneda, 'Utilidad bruta': moneda,
      'Margen bruto': pct, 'Pedidos': ent, 'Ticket promedio (con IVA)': moneda, 'Clientes activos': ent, 'Churn rate': pct };
    aoaRes.forEach((row, r) => {
      if (fmtFila[row[0]] && typeof row[1] === 'number') wsRes[XLSX.utils.encode_cell({ r, c: 1 })].z = fmtFila[row[0]];
      if (row.length === 3 && typeof row[1] === 'number') {
        wsRes[XLSX.utils.encode_cell({ r, c: 1 })].z = ent;
        wsRes[XLSX.utils.encode_cell({ r, c: 2 })].z = moneda;
      }
    });
    wsRes['!cols'] = [{ wch: 32 }, { wch: 20 }, { wch: 20 }];
    XLSX.utils.book_append_sheet(wb, wsRes, 'Resumen');

    // --- Detalle ---
    const aoaDet = [COLUMNAS.map(c => c.t), ...filas.map(f => COLUMNAS.map(c => (c.k === 'fecha' ? fechaTexto(f.fecha) : f[c.k])))];
    const wsDet = XLSX.utils.aoa_to_sheet(aoaDet);
    COLUMNAS.forEach((c, ci) => {
      if (!c.num) return;
      for (let r = 1; r < aoaDet.length; r++) { const cell = wsDet[XLSX.utils.encode_cell({ r, c: ci })]; if (cell) cell.z = c.num; }
    });
    wsDet['!cols'] = COLUMNAS.map(c => ({ wch: Math.max(10, c.t.length + 2) }));
    wsDet['!autofilter'] = { ref: XLSX.utils.encode_range({ s: { r: 0, c: 0 }, e: { r: Math.max(aoaDet.length - 1, 1), c: COLUMNAS.length - 1 } }) };
    XLSX.utils.book_append_sheet(wb, wsDet, 'Detalle');

    // --- Metadatos / aviso legal ---
    const wsMeta = XLSX.utils.aoa_to_sheet([
      ['Aviso de protección de datos'],
      [AVISO_LEGAL],
      ...(modoDemostracion ? [[], ['Datos de demostración'], [AVISO_DEMO]] : []),
      [],
      ['Moneda', 'Peso colombiano (COP)'],
      ['Zona horaria', 'America/Bogota (UTC-5)'],
      ['Filas exportadas', filas.length],
      ['Filas totales del filtro', detalle.total],
      ['¿Exportación truncada?', detalle.truncado ? 'Sí — ajuste los filtros para exportar el detalle completo' : 'No'],
    ]);
    wsMeta['!cols'] = [{ wch: 28 }, { wch: 100 }];
    XLSX.utils.book_append_sheet(wb, wsMeta, 'Metadatos');

    XLSX.writeFile(wb, `ventas_${F.sello()}.xlsx`, { compression: true });
  }

  // ===================== PDF =====================
  async function pdf({ filtros, resumen, imagenes, modoDemostracion }) {
    const { jsPDF } = global.jspdf;
    const doc = new jsPDF({ orientation: 'landscape', unit: 'mm', format: 'a4' });
    const W = doc.internal.pageSize.getWidth(), H = doc.internal.pageSize.getHeight(), M = 12;
    const AZUL = [27, 79, 156], GRIS = [92, 99, 112], TEXTO = [25, 25, 25];
    const k = resumen.kpis;

    // Encabezado
    doc.setFillColor(...AZUL); doc.rect(0, 0, W, 22, 'F');
    doc.setTextColor(255); doc.setFont('helvetica', 'bold'); doc.setFontSize(15);
    doc.text('Reporte Ejecutivo de Ventas y Clientes', M, 10);
    doc.setFont('helvetica', 'normal'); doc.setFontSize(9);
    doc.text(limpio(`Periodo: ${F.fecha(filtros.desde)} – ${F.fecha(filtros.hasta)}   ·   Generado: ${F.fechaHora(new Date())} (hora de Colombia)`), M, 17);

    // Filtros
    doc.setTextColor(...GRIS); doc.setFontSize(8.5);
    doc.text(limpio(describirFiltros(filtros).slice(1).map(([a, b]) => `${a}: ${b}`).join('   |   ')), M, 29);
    if (modoDemostracion) {
      // Franja de aviso en la esquina superior derecha del encabezado
      doc.setFont('helvetica', 'bold'); doc.setFontSize(8); doc.setTextColor(255, 197, 107);
      doc.text('DATOS REPRESENTATIVOS · DEMOSTRACIÓN', W - M, 10, { align: 'right' });
      doc.setFont('helvetica', 'normal');
    }

    // KPIs (6 tarjetas)
    const kp = [
      ['Venta neta', F.cop(k.ventaNeta)], ['Venta con IVA', F.cop(k.ventaConIva)], ['Margen bruto', F.pct(k.margen)],
      ['Churn rate', F.pct(k.churnRate)], ['Ticket promedio', F.cop(k.ticketPromedio)], ['Pedidos', F.entero(k.pedidos)],
    ];
    const gap = 3, cw = (W - 2 * M - gap * 5) / 6;
    kp.forEach(([t, v], i) => {
      const x = M + i * (cw + gap), y = 33;
      doc.setDrawColor(226, 230, 238); doc.setFillColor(248, 249, 252); doc.roundedRect(x, y, cw, 18, 2, 2, 'FD');
      doc.setFillColor(...AZUL); doc.rect(x, y, 1.2, 18, 'F');
      doc.setTextColor(...GRIS); doc.setFontSize(7.5); doc.setFont('helvetica', 'bold'); doc.text(t.toUpperCase(), x + 4, y + 6);
      doc.setTextColor(...TEXTO); doc.setFontSize(12); doc.text(limpio(v), x + 4, y + 14);
    });

    // Gráficas
    const img = (im, x, y, w) => { const h = w * im.h / im.w; doc.addImage(im.data, 'PNG', x, y, w, h); return h; };
    const titulo = (t, x, y) => { doc.setFont('helvetica', 'bold'); doc.setFontSize(10); doc.setTextColor(...TEXTO); doc.text(t, x, y); };
    const colW = (W - 2 * M - 6) / 2;
    titulo('Comportamiento de ventas (venta neta vs. utilidad bruta)', M, 59);
    const h1 = img(imagenes.tendencia, M, 61, colW);
    titulo('Métodos de pago (venta con IVA)', M + colW + 6, 59);
    img(imagenes.pagos, M + colW + 6 + colW * .15, 61, Math.min(colW * .7, h1 * imagenes.pagos.w / imagenes.pagos.h));

    // Página 2: barras + tablas
    doc.addPage();
    titulo('Top 5 productos', M, 14);
    img(imagenes.top, M, 16, colW);
    titulo('Ventas por departamento', M + colW + 6, 14);
    const h4 = img(imagenes.region, M + colW + 6, 16, colW);
    let y = Math.max(16 + colW * imagenes.top.h / imagenes.top.w, 16 + h4) + 6;

    const estilos = { styles: { fontSize: 8, cellPadding: 1.6, textColor: TEXTO }, headStyles: { fillColor: AZUL, textColor: 255 },
      alternateRowStyles: { fillColor: [245, 247, 251] }, columnStyles: { 1: { halign: 'right' }, 2: { halign: 'right' } } };
    doc.autoTable({ ...estilos, startY: y, margin: { left: M, right: W / 2 + 3 }, head: [['Producto', 'Unidades', 'Venta neta']],
      body: resumen.topProductos.map(p => [p.producto, F.entero(p.unidades), limpio(F.cop(p.ventaNeta))]) });
    doc.autoTable({ ...estilos, startY: y, margin: { left: W / 2 + 3, right: M }, head: [['Departamento', 'Pedidos', 'Venta neta']],
      body: resumen.departamentos.map(d => [d.departamento, F.entero(d.pedidos), limpio(F.cop(d.ventaNeta))]) });

    // Pie de página en todas las hojas
    const n = doc.getNumberOfPages();
    for (let i = 1; i <= n; i++) {
      doc.setPage(i);
      doc.setFont('helvetica', 'normal'); doc.setFontSize(7); doc.setTextColor(...GRIS);
      const pie = (modoDemostracion ? AVISO_DEMO + ' ' : '') + AVISO_LEGAL + ' Cifras en COP. Hora de Colombia (UTC-5).';
      doc.text(doc.splitTextToSize(pie, W - 2 * M - 25), M, H - 10);
      doc.text(`Página ${i} de ${n}`, W - M, H - 5, { align: 'right' });
    }
    doc.save(`reporte_ventas_${F.sello()}.pdf`);
  }

  global.Exportacion = { excel, pdf, COLUMNAS };
})(window);
