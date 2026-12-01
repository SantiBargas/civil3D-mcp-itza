# Versiones del kit de instalación

Registro de cada kit armado con `scripts\build-kit.ps1` (`dist\kit\civil3D-mcp-itza-kit-<versión>.zip`).
**Regla:** cada kit que sale lleva una versión nueva (`npm version <x.y.z> --no-git-tag-version` + `npm run version:sync`)
y una entrada acá. Nunca se rearma un kit con el mismo número y otro contenido.

## Cómo saber qué versión tiene instalada alguien

- Pedirle a Claude: «¿qué versión del plugin de Civil 3D tenés?» → `civil3d_health` devuelve `pluginVersion` (p. ej. `1.2.3.0`).
- O abrir `%APPDATA%\Autodesk\ApplicationPlugins\CivilMcpItza.bundle\PackageContents.xml` y mirar `AppVersion`.
- En Claude Desktop: Configuración → Aplicación de escritorio → Extensiones → «Civil 3D MCP (ITZA) <versión>» (desde 1.2.7
  la versión va en el nombre).

Si es menor que la primera entrada de abajo, tiene una versión vieja: mandarle el último zip.

---

## 1.2.8 — 2026-11-27 (armado: `civil3D-mcp-itza-kit-1.2.8.zip`, 4,8 MB el `.mcpb`) — **la que hay que entregar**

- **Civil 3D:** 2026 y 2027.
- **Nuevo respecto de 1.2.7** (lo que reportó Claude Desktop en la prueba del 11-27):
  - Abrir un dibujo existente (`civil3d_drawing open`); `orchestrate` funciona sin dibujo abierto.
  - Listar láminas (`layout_list`), lámina por tamaño (`paperSize: "A3"`), escala automática de ventanas que funciona
    en dibujos métricos.
  - Reporte de QC coherente con los chequeos sueltos, con perfiles, en `.txt` o `.json` o sin archivo.
  - Acepta `name` donde antes exigía `siteName`/`newName`; aprobaciones sin repetir `action`.
  - Devuelve handles de perfiles, líneas de muestreo y vistas de sección; estilos nuevos con el autor real.
- **Probado en:** tests (591 OK) y en vivo en Civil 3D 2026 contra el plugin. Falta probar desde Claude Desktop.
- **Entregado a:** Joaquín, 2026-11-27 (zip por WhatsApp).

## 1.2.7 — 2026-11-27 (armado: `civil3D-mcp-itza-kit-1.2.7.zip`) — no entregado: lo reemplaza 1.2.8

- **Civil 3D:** 2026 y 2027.
- **Nuevo respecto de 1.2.6:**
  - Claude Desktop ya carga `civil3d_parcel`, `civil3d_section` y `civil3d_plan_production` (en 1.2.6 las descartaba
    por el formato de los pares `[x, y]` en el schema).
  - La extensión se ve en Desktop como «Civil 3D MCP (ITZA) 1.2.7».
  - LEEME: cómo instalar el `.mcpb` (el doble clic no funciona) y que hay que habilitar la extensión.
- **Probado en:** tests (587 OK). Falta probar en Claude Desktop con Civil 3D abierto.
- **Entregado a:** —

## 1.2.6 — 2026-11-26 (armado: `civil3D-mcp-itza-kit-1.2.6.zip`, 5,4 MB) — no entregado: lo reemplaza 1.2.7

- **Civil 3D:** 2026 y 2027.
- **Nuevo respecto de 1.2.5:**
  - Validar redes a presión (puertos libres, piezas sueltas, tapada mín./máx.).
  - Interferencias con distancia mínima (`clearance`); QC de redes con pendientes en %.
  - Accesos directos: referenciar un acceso publicado y sincronizar funcionan de verdad (antes mandaban comandos
    inexistentes); SSA exportar/importar/analizar abren el diálogo correcto.
  - Borrar parcelas y sitios; mover etiquetas existentes (`label_move`).
  - Seguridad: la aprobación vence si se agrega cualquier objeto al dibujo; `extract_contours` pide aprobación.
  - Menores: cabezales sin cota de fondo falsa, tolerancia en `hydraulic_analysis`.
- **Probado en:** Civil 3D 2026 (11-26, todo lo de arriba con datos ficticios) y Civil 3D 2027 (barrido de 17 pasos de lo
  nuevo + guardar).
- **Sin probar todavía:** instalar el `.mcpb` en Claude Desktop (doble clic) y los carteles de permisos.
- **Conocido:** solo límites sin API (lista en «Pendientes → Límites conocidos» de `CAMBIOS_ITZA.md`).
- **Entregado a:** —

## 1.2.5 — 2026-11-26 (armado: `civil3D-mcp-itza-kit-1.2.5.zip`, 7,3 MB) — no entregado: lo reemplaza 1.2.6

- **Civil 3D:** 2026 y 2027.
- **Nuevo respecto de 1.2.4:**
  - Hidrología: crear cuencas (`create_catchment`) y acumular caudales por la red con el método racional
    (`accumulate_flows`, salida lista para `size_network`); el listado de cuencas ya no sale vacío.
  - Redes a presión: conectar, desconectar, renombrar y cambiar de diámetro las piezas; los `get` muestran las conexiones.
  - Etiquetas de perfil por acción (`profile_label_add`) y conjuntos de perfil desde `label_add`.
  - Arreglos: `size_network` aplica los diámetros, `add_contours` anda sin parámetros, `create_polyline` con cota,
    `drawing info` ya no dice «cambios sin guardar» después de guardar.
  - El manifiesto del `.mcpb` lista las 35 tools.
- **Probado en:** Civil 3D 2026 (11-26: todo lo de arriba y las 11 filas que quedaban de `manual/comandos-minimos.md`, con
  datos ficticios). Civil 3D 2027: compila; sin repetir las pruebas de esta versión.
- **Sin probar todavía:** instalar el `.mcpb` en Claude Desktop (doble clic) y los carteles de permisos.
- **Conocido:** ~~DEM solo en GeoTIFF~~ corregido el 11-26: el `.asc` importa; Civil 3D solo rechaza grillas muy chicas.
- **Entregado a:** —

## 1.2.4 — 2026-11-25 (armado: `civil3D-mcp-itza-kit-1.2.4.zip`, 4,7 MB) — no entregado: lo reemplaza 1.2.5

- **Civil 3D:** 2026 y 2027.
- **Nuevo respecto de 1.2.3:**
  - Láminas: serie de láminas planta + perfil a lo largo de un eje (`plan_profile_sheets_create`), ventanas a escala
    giradas al eje, rótulo con atributos, plantilla `.dwt`, PDF con tamaño de papel y tabla de plumillas.
  - Estilos (segunda tanda): estilos de banda del perfil en castellano y con coma decimal, conjuntos de bandas, conjuntos
    de etiquetas de eje y perfil, estado arrastrado/líder/borde de las etiquetas.
  - Tuberías: interferencias reales (antes daba siempre 0), dimensionado correcto (`size_network`), caños dibujados en
    la vista de perfil, cómputo y redes a presión corregidos, caudal en unidades métricas.
  - Secciones sin cotas inventadas fuera de la superficie.
  - Una aprobación por orden sin repetir `action`; errores de aprobación claros.
  - Civil 3D: detecta y cierra el cuadro «Recuperación del dibujo» al reabrir; `health` avisa si hay un diálogo abierto.
- **Probado en:** Civil 3D 2026 (11-25 noche: láminas con giro y PDF, bandas, conjuntos de etiquetas, tuberías, secciones,
  aprobaciones; además el ensayo general de una calle ficticia de punta a punta y el etiquetado de un dibujo hecho por
  HMK). Civil 3D 2027: compila; sin repetir las pruebas de esta versión.
- **Instalación desde el zip (11-25, automatizada):** ✅ zip descomprimido en una carpeta limpia; bundle del kit copiado a
  `%APPDATA%\Autodesk\ApplicationPlugins` → Civil 3D 2026 carga el plugin 1.2.4.0; el servidor del `.mcpb` arrancado
  solo, como lo hace Claude Desktop (sin el repo), con un cliente MCP: 35 tools, `health`, lecturas y una escritura por
  `civil3d_batch` con una aprobación. En esta PC no apareció el aviso de «ejecutable no firmado» porque el bundle ya está
  en `TRUSTEDPATHS`; en una PC nueva sí (el LEEME lo explica).
- **Sin probar todavía:** la interfaz de Claude Desktop (instalar el `.mcpb` con doble clic y los carteles de permisos).
  Detalle menor: el manifiesto del `.mcpb` lista solo 4 tools de muestra (la extensión expone las 35).
- **Conocido:** `drawing info` puede seguir diciendo `unsavedChanges: true` después de guardar (el archivo sí se guarda).
- **Entregado a:** —

## 1.2.3 — 2026-11-25 (armado, no entregado: lo reemplaza 1.2.4)

- **Civil 3D:** 2026 y 2027.
- **Nuevo respecto de 1.2.1:**
  - Auditoría de las semanas 1 y 2: más de 165 arreglos (errores claros con opciones disponibles, respuestas acotadas, sin fallas silenciosas).
  - Superficies: límites y quiebres desde objetos del dibujo, superficie de volumen con factores, pegar/subir/renombrar, superficie desde DEM probada.
  - Perfiles y ejes: curvas verticales por PVI con control de solape, eje con radios y clotoides por PI, bandas.
  - Corredores: bordes y quiebres en las superficies (un borde nuevo reemplaza al anterior), estilos, baselines, exportar líneas características, encadenar cambios sin rearmar.
  - Secciones: catálogo de subensamblajes, ensamblajes nuevos desde el catálogo, listas de materiales y volúmenes por sección.
  - Accesos directos (data shortcuts) por API: publicar y referenciar.
  - Estilos (Semana 4, primera tanda): crear, editar e importar estilos de objeto y de etiqueta.
  - Una sola aprobación por orden de varios pasos (`civil3d_batch`).
  - Civil 3D cierra limpio (sin carteles de guardar ni de recuperación).
- **Probado en:** Civil 3D 2026 (11-25: estilos, `civil3d_batch`, accesos directos, DEM, ensamblaje nuevo, muestra de
  los arreglos bajos; ver `proyecto/auditoria/2026-11-24/pruebas-en-vivo.md`). Civil 3D 2027: barrido completo con el
  código intermedio de 1.2.2, sin diferencias con 2026; estilos y `civil3d_batch` sin probar en 2027.
- **Sin probar todavía:** instalación desde cero con el zip en una PC limpia y los permisos en Claude Desktop (ver
  «Semana 3» en `proyecto/tareas.md`).
- **Entregado a:** —

## 1.2.2 — 2026-11-25 (armado, no entregado)

- Kit intermedio armado durante las pruebas del 11-25, antes de estilos, `civil3d_batch`, accesos directos y los arreglos
  bajos. **No usar:** lo reemplaza 1.2.3.
- **Entregado a:** nadie.

## 1.2.1 — 2026-10-19

- Primer kit: plugin para Civil 3D 2026 (bundle de autocarga, sin `NETLOAD`) + extensión de Claude Desktop (`.mcpb`).
  Detalle en `CAMBIOS_ITZA.md` (10-19).
- **Civil 3D:** solo 2026.
- **Entregado a:** Joaquín (10-19).
