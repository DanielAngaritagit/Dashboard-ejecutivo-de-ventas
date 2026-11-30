/**
 * API simulada (modo demostración).
 * Replica EXACTAMENTE el contrato JSON del backend .NET (DashboardController) para que
 * el tablero funcione servido desde Apache sin la API encendida.
 * Datos sintéticos deterministas; los clientes ya vienen seudonimizados.
 */
(function (global) {
  'use strict';

  // PRNG determinista (LCG) → los mismos datos en cada carga
  let semilla = 20261130;
  const rnd = () => ((semilla = (Math.imul(semilla, 1664525) + 1013904223) >>> 0) / 4294967296);
  const entre = (a, b) => a + Math.floor(rnd() * (b - a + 1));
  const elegirPeso = (items) => {
    const total = items.reduce((s, i) => s + i.w, 0);
    let r = rnd() * total;
    for (const i of items) { if ((r -= i.w) <= 0) return i; }
    return items[items.length - 1];
  };

  const DEPARTAMENTOS = [
    { nombre: 'Bogotá D.C.',        ciudades: ['Bogotá'],                         w: 30 },
    { nombre: 'Antioquia',          ciudades: ['Medellín', 'Envigado', 'Rionegro'], w: 18 },
    { nombre: 'Valle del Cauca',    ciudades: ['Cali', 'Palmira', 'Buenaventura'],  w: 13 },
    { nombre: 'Atlántico',          ciudades: ['Barranquilla', 'Soledad'],          w: 9 },
    { nombre: 'Santander',          ciudades: ['Bucaramanga', 'Floridablanca'],     w: 7 },
    { nombre: 'Bolívar',            ciudades: ['Cartagena'],                        w: 6 },
    { nombre: 'Cundinamarca',       ciudades: ['Soacha', 'Chía', 'Zipaquirá'],      w: 6 },
    { nombre: 'Norte de Santander', ciudades: ['Cúcuta'],                           w: 4 },
    { nombre: 'Risaralda',          ciudades: ['Pereira', 'Dosquebradas'],          w: 3 },
    { nombre: 'Caldas',             ciudades: ['Manizales'],                        w: 2 },
    { nombre: 'Tolima',             ciudades: ['Ibagué'],                           w: 2 },
  ];
  const SEGMENTOS = [{ n: 'Persona natural', w: 55 }, { n: 'Pyme', w: 30 }, { n: 'Corporativo', w: 10 }, { n: 'Gobierno', w: 5 }];
  const METODOS = [{ n: 'PSE', w: 34 }, { n: 'Tarjeta', w: 30 }, { n: 'Efectivo', w: 18 }, { n: 'Transferencia', w: 18 }];
  // precio sin IVA (COP), costo como % del precio, tasa de IVA (19% general, 5% y 0% para algunos bienes)
  const PRODUCTOS = [
    { n: 'Portátil Pro 14"',          c: 'Tecnología', p: 3899000, k: .78, iva: .19, w: 4 },
    { n: 'Smartphone X5 128GB',       c: 'Tecnología', p: 1499000, k: .74, iva: .19, w: 7 },
    { n: 'Audífonos inalámbricos',    c: 'Tecnología', p: 289000,  k: .55, iva: .19, w: 10 },
    { n: 'Monitor 27" QHD',           c: 'Tecnología', p: 1199000, k: .72, iva: .19, w: 4 },
    { n: 'Silla ergonómica',          c: 'Hogar y oficina', p: 849000, k: .58, iva: .19, w: 5 },
    { n: 'Escritorio elevable',       c: 'Hogar y oficina', p: 1650000, k: .62, iva: .19, w: 2 },
    { n: 'Cafetera espresso',         c: 'Hogar y oficina', p: 529000, k: .60, iva: .19, w: 6 },
    { n: 'Café de origen 500 g',      c: 'Alimentos', p: 38000,  k: .45, iva: .05, w: 16 },
    { n: 'Panela orgánica x 6',       c: 'Alimentos', p: 21000,  k: .50, iva: 0,   w: 10 },
    { n: 'Cacao premium 250 g',       c: 'Alimentos', p: 29500,  k: .48, iva: .05, w: 9 },
    { n: 'Kit de cuidado facial',     c: 'Salud y belleza', p: 149000, k: .40, iva: .19, w: 8 },
    { n: 'Protector solar FPS 50',    c: 'Salud y belleza', p: 68000,  k: .42, iva: .19, w: 11 },
    { n: 'Tenis running',             c: 'Moda', p: 389000, k: .52, iva: .19, w: 7 },
    { n: 'Chaqueta impermeable',      c: 'Moda', p: 259000, k: .50, iva: .19, w: 5 },
  ];

  const hex = (n) => (n >>> 0).toString(16).toUpperCase().padStart(8, '0');

  // ---- Clientes (sin PII: solo seudónimo, segmento y ubicación) ----
  const CLIENTES = Array.from({ length: 900 }, (_, i) => {
    const d = elegirPeso(DEPARTAMENTOS);
    return {
      id: i + 1,
      seud: 'CLI-' + hex(Math.imul(i + 7919, 2654435761)).slice(0, 8),
      segmento: elegirPeso(SEGMENTOS).n,
      depto: d.nombre,
      ciudad: d.ciudades[entre(0, d.ciudades.length - 1)],
      // cada cliente tiene una "vida" activa: así existe churn real
      altaDia: entre(0, 900),
      vidaDias: entre(120, 1200),
    };
  });

  // ---- Pedidos de los últimos ~3 años ----
  const HOY = FormatoCO.hoyISO();
  const DIAS = 1100;
  const LINEAS = []; // nivel línea de pedido (la misma granularidad que la vista SQL)
  let pedidoSeq = 100000;
  for (let dia = DIAS; dia >= 0; dia--) {
    const fecha = FormatoCO.sumarDias(HOY, -dia);
    const mes = Number(fecha.slice(5, 7));
    const t = DIAS - dia;
    const estacional = (mes === 12 ? 1.7 : mes === 11 ? 1.3 : mes === 6 || mes === 7 ? 1.15 : mes === 1 ? .8 : 1);
    const tendencia = 1 + t / DIAS * .45;
    const n = Math.round((4 + rnd() * 5) * estacional * tendencia);
    const activos = CLIENTES.filter(c => t >= c.altaDia && t <= c.altaDia + c.vidaDias);
    if (!activos.length) continue;
    for (let k = 0; k < n; k++) {
      const cli = activos[entre(0, activos.length - 1)];
      const pedido = ++pedidoSeq;
      const metodo = elegirPeso(METODOS).n;
      const hora = `${String(entre(7, 21)).padStart(2, '0')}:${String(entre(0, 59)).padStart(2, '0')}:00-05:00`;
      const nl = entre(1, 3);
      for (let j = 0; j < nl; j++) {
        const pr = elegirPeso(PRODUCTOS);
        const cant = pr.p > 1000000 ? 1 : entre(1, cli.segmento === 'Persona natural' ? 3 : 12);
        LINEAS.push({
          pedido, fecha, fechaHora: `${fecha}T${hora}`, clienteId: cli.id, cliente: cli.seud,
          segmento: cli.segmento, departamento: cli.depto, ciudad: cli.ciudad,
          categoria: pr.c, producto: pr.n, metodoPago: metodo,
          cantidad: cant, precio: pr.p, costo: Math.round(pr.p * pr.k), tasaIva: pr.iva,
        });
      }
    }
  }

  // ---- Lógica idéntica a las consultas SQL del backend ----
  const coincide = (l, f, desde, hastaIncl) =>
    l.fecha >= desde && l.fecha <= hastaIncl &&
    (!f.categoria || l.categoria === f.categoria) &&
    (!f.departamento || l.departamento === f.departamento) &&
    (!f.ciudad || l.ciudad === f.ciudad) &&
    (!f.segmento || l.segmento === f.segmento);

  function kpis(f, desde, hasta) {
    const L = LINEAS.filter(l => coincide(l, f, desde, hasta));
    const pedidos = new Set(), clientes = new Set();
    let neta = 0, iva = 0, costo = 0;
    for (const l of L) {
      const sub = l.cantidad * l.precio;
      neta += sub; iva += sub * l.tasaIva; costo += l.cantidad * l.costo;
      pedidos.add(l.pedido); clientes.add(l.clienteId);
    }
    // Churn: clientes que compraron en la ventana anterior de igual duración y no en la actual
    const dur = FormatoCO.diasEntre(desde, hasta) + 1;
    const pDesde = FormatoCO.sumarDias(desde, -dur), pHasta = FormatoCO.sumarDias(desde, -1);
    const base = new Set(LINEAS.filter(l => coincide(l, f, pDesde, pHasta)).map(l => l.clienteId));
    let perdidos = 0;
    base.forEach(id => { if (!clientes.has(id)) perdidos++; });
    const conIva = neta + iva;
    return {
      ventaNeta: neta, iva, ventaConIva: conIva, costo, utilidadBruta: neta - costo,
      margen: neta ? (neta - costo) / neta : 0,
      pedidos: pedidos.size, ticketPromedio: pedidos.size ? conIva / pedidos.size : 0,
      clientesActivos: clientes.size, clientesBaseChurn: base.size, clientesPerdidos: perdidos,
      churnRate: base.size ? perdidos / base.size : 0,
    };
  }

  function agrupar(arr, clave, red) {
    const m = new Map();
    for (const x of arr) { const k = clave(x); m.set(k, red(m.get(k), x)); }
    return m;
  }

  function resumen(f) {
    const { desde, hasta } = f;
    const dur = FormatoCO.diasEntre(desde, hasta) + 1;
    const aDesde = FormatoCO.sumarDias(desde, -dur), aHasta = FormatoCO.sumarDias(desde, -1);
    const L = LINEAS.filter(l => coincide(l, f, desde, hasta));
    const per = f.granularidad === 'trimestre'
      ? (l) => `${l.fecha.slice(0, 4)}-T${Math.ceil(Number(l.fecha.slice(5, 7)) / 3)}`
      : (l) => l.fecha.slice(0, 7);

    const tend = agrupar(L, per, (a = { neta: 0, costo: 0, iva: 0, ped: new Set() }, l) => {
      const s = l.cantidad * l.precio; a.neta += s; a.costo += l.cantidad * l.costo; a.iva += s * l.tasaIva; a.ped.add(l.pedido); return a;
    });
    const prod = agrupar(L, l => l.producto, (a = { categoria: '', unidades: 0, venta: 0 }, l) => {
      a.categoria = l.categoria; a.unidades += l.cantidad; a.venta += l.cantidad * l.precio; return a;
    });
    const dep = agrupar(L, l => l.departamento, (a = { venta: 0, ped: new Set() }, l) => {
      a.venta += l.cantidad * l.precio; a.ped.add(l.pedido); return a;
    });
    const pago = agrupar(L, l => l.metodoPago, (a = { venta: 0, ped: new Set() }, l) => {
      a.venta += l.cantidad * l.precio * (1 + l.tasaIva); a.ped.add(l.pedido); return a;
    });
    const ordTop = f.topMetrica === 'unidades' ? (a, b) => b.unidades - a.unidades : (a, b) => b.ventaNeta - a.ventaNeta;

    return {
      periodo: { desde, hasta, anteriorDesde: aDesde, anteriorHasta: aHasta },
      kpis: kpis(f, desde, hasta),
      kpisAnterior: kpis(f, aDesde, aHasta),
      tendencia: [...tend].sort((a, b) => a[0].localeCompare(b[0]))
        .map(([periodo, a]) => ({ periodo, ventaNeta: a.neta, utilidadBruta: a.neta - a.costo, ventaConIva: a.neta + a.iva, pedidos: a.ped.size })),
      topProductos: [...prod].map(([producto, a]) => ({ producto, categoria: a.categoria, unidades: a.unidades, ventaNeta: a.venta }))
        .sort(ordTop).slice(0, 5),
      departamentos: [...dep].map(([departamento, a]) => ({ departamento, ventaNeta: a.venta, pedidos: a.ped.size }))
        .sort((a, b) => b.ventaNeta - a.ventaNeta),
      metodosPago: [...pago].map(([metodo, a]) => ({ metodo, ventaConIva: a.venta, pedidos: a.ped.size }))
        .sort((a, b) => b.ventaConIva - a.ventaConIva),
      generadoEn: new Date().toISOString(),
    };
  }

  function detalle(f) {
    const max = Math.min(Number(f.max) || 10000, 50000);
    const L = LINEAS.filter(l => coincide(l, f, f.desde, f.hasta)).sort((a, b) => b.fechaHora.localeCompare(a.fechaHora));
    return {
      total: L.length,
      truncado: L.length > max,
      filas: L.slice(0, max).map(l => {
        const sub = l.cantidad * l.precio, iva = Math.round(sub * l.tasaIva);
        return {
          pedido: l.pedido, fecha: l.fechaHora, cliente: l.cliente, segmento: l.segmento,
          departamento: l.departamento, ciudad: l.ciudad, categoria: l.categoria, producto: l.producto,
          metodoPago: l.metodoPago, cantidad: l.cantidad, subtotal: sub, iva, total: sub + iva,
        };
      }),
    };
  }

  function catalogos() {
    return {
      categorias: [...new Set(PRODUCTOS.map(p => p.c))].sort(),
      departamentos: DEPARTAMENTOS.map(d => ({ nombre: d.nombre, ciudades: [...d.ciudades].sort() }))
        .sort((a, b) => a.nombre.localeCompare(b.nombre, 'es')),
      segmentos: SEGMENTOS.map(s => s.n),
      metodosPago: METODOS.map(m => m.n),
    };
  }

  const RUTAS = {
    '/api/dashboard/catalogos': catalogos,
    '/api/dashboard/resumen': resumen,
    '/api/dashboard/detalle': detalle,
  };

  global.MockApi = {
    /** Simula latencia de red para que los estados de carga sean visibles. */
    get(ruta, params) {
      return new Promise((res, rej) => setTimeout(() => {
        const fn = RUTAS[ruta];
        fn ? res(JSON.parse(JSON.stringify(fn(params || {})))) : rej(new Error('Ruta no encontrada: ' + ruta));
      }, 250));
    },
  };
})(window);
