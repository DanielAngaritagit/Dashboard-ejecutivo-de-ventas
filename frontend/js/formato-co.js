/**
 * Utilidades de formato para Colombia.
 *  - Moneda COP: "$ 1.234.567" (miles con punto, decimales con coma — es-CO).
 *  - Zona horaria America/Bogota (UTC-5, sin horario de verano).
 */
(function (global) {
  'use strict';

  const TZ = 'America/Bogota';
  const LOCALE = 'es-CO';

  const nf = {
    cop:        new Intl.NumberFormat(LOCALE, { style: 'currency', currency: 'COP', minimumFractionDigits: 0, maximumFractionDigits: 0 }),
    copDec:     new Intl.NumberFormat(LOCALE, { style: 'currency', currency: 'COP', minimumFractionDigits: 2, maximumFractionDigits: 2 }),
    dec1:       new Intl.NumberFormat(LOCALE, { maximumFractionDigits: 1 }),
    entero:     new Intl.NumberFormat(LOCALE, { maximumFractionDigits: 0 }),
    pct:        new Intl.NumberFormat(LOCALE, { style: 'percent', minimumFractionDigits: 1, maximumFractionDigits: 1 }),
  };

  const dfFecha     = new Intl.DateTimeFormat(LOCALE, { timeZone: TZ, day: '2-digit', month: 'short', year: 'numeric' });
  const dfFechaHora = new Intl.DateTimeFormat(LOCALE, { timeZone: TZ, day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: true });
  const dfIso       = new Intl.DateTimeFormat('en-CA', { timeZone: TZ, year: 'numeric', month: '2-digit', day: '2-digit' });
  const MESES = ['ene', 'feb', 'mar', 'abr', 'may', 'jun', 'jul', 'ago', 'sep', 'oct', 'nov', 'dic'];

  /** Convierte 'YYYY-MM-DD' en un Date al mediodía de Bogotá (evita corrimientos de día). */
  function fechaLocal(iso) {
    return new Date(iso.length === 10 ? `${iso}T12:00:00-05:00` : iso);
  }

  const FormatoCO = {
    TZ,
    cop: (v) => nf.cop.format(Math.round(Number(v) || 0)),
    copDec: (v) => nf.copDec.format(Number(v) || 0),
    /** Abreviado al estilo de informes colombianos: "$ 7.112,3 M" (millones), "$ 850 mil". */
    copCompact(v) {
      const n = Number(v) || 0, a = Math.abs(n);
      if (a >= 1e6) return `$ ${nf.dec1.format(n / 1e6)} M`;
      if (a >= 1e3) return `$ ${nf.dec1.format(n / 1e3)} mil`;
      return nf.cop.format(n);
    },
    /** Para tarjetas KPI: cifra completa hasta 999 millones; desde mil millones, en millones. */
    copKpi(v) { return Math.abs(Number(v) || 0) >= 1e9 ? FormatoCO.copCompact(v) : FormatoCO.cop(v); },
    entero: (v) => nf.entero.format(Number(v) || 0),
    pct: (v) => nf.pct.format(Number(v) || 0),

    /** Fecha corta: "05 nov 2026" */
    fecha: (iso) => (iso ? dfFecha.format(fechaLocal(iso)) : ''),
    /** Fecha y hora en Colombia: "05/11/2026, 02:30 p. m." */
    fechaHora: (isoOrDate) => dfFechaHora.format(isoOrDate instanceof Date ? isoOrDate : new Date(isoOrDate)),

    /** Hoy en Colombia como 'YYYY-MM-DD', sin importar la zona del equipo. */
    hoyISO: () => dfIso.format(new Date()),
    /** Desplaza una fecha ISO n días (aritmética de calendario pura). */
    sumarDias(iso, n) {
      const [y, m, d] = iso.split('-').map(Number);
      const dt = new Date(Date.UTC(y, m - 1, d + n));
      return dt.toISOString().slice(0, 10);
    },
    diasEntre(a, b) {
      const pa = a.split('-').map(Number), pb = b.split('-').map(Number);
      return Math.round((Date.UTC(pb[0], pb[1] - 1, pb[2]) - Date.UTC(pa[0], pa[1] - 1, pa[2])) / 86400000);
    },

    /** Etiqueta legible de periodo: '2026-03' → 'mar 26'; '2026-T1' → 'T1 2026'. */
    periodo(p) {
      if (/^\d{4}-T\d$/.test(p)) { const [y, t] = p.split('-'); return `${t} ${y}`; }
      if (/^\d{4}-\d{2}$/.test(p)) return `${MESES[Number(p.slice(5, 7)) - 1]} ${p.slice(2, 4)}`;
      return p;
    },

    /** Nombre de archivo con marca de tiempo de Colombia: reporte_2026-11-30_1530 */
    sello() {
      const parts = new Intl.DateTimeFormat('en-CA', { timeZone: TZ, year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
        .formatToParts(new Date()).reduce((a, p) => (a[p.type] = p.value, a), {});
      return `${parts.year}-${parts.month}-${parts.day}_${parts.hour}${parts.minute}`;
    },
  };

  global.FormatoCO = FormatoCO;
})(window);
