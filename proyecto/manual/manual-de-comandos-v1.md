# Manual de comandos v1 — Claude + Civil 3D (ITZA)

2026-11-25 · versión del MCP 1.2.2 · Civil 3D 2026 (2027 compilado, la 1.2.2 todavía sin probar ahí).
Para ingenieros de ITZA: qué se le puede pedir a Claude dentro de Civil 3D, cómo pedirlo y dónde tener cuidado.
La lista corta de lo imprescindible, con el estado de cada comando, está en
[`comandos-minimos.md`](comandos-minimos.md).

## 1. Cómo funciona, en dos líneas

Un complemento (plugin) cargado en Civil 3D recibe órdenes de Claude. Claude traduce tu pedido en lenguaje natural a
**herramientas** (`civil3d_surface`, `civil3d_corridor`…), cada una con varias **acciones** (`create`, `get`…), y
trabaja sobre el **dibujo abierto**, con objetos nativos de Civil 3D (no dibuja polilíneas «de mentira»).

## 2. Antes de empezar

1. Civil 3D abierto con el dibujo. El plugin carga solo; si Claude no conecta, que corra `civil3d_health`.
2. **Dibujo en metros** (plantilla `_Autodesk Civil 3D (Metric) NCS.dwt`). La plantilla por defecto es en pies.
3. **Trabajá sobre una copia** (`…-pruebas.dwg`): deshacer no revierte lo que hace Claude (ver §7).
4. Pedile que **guarde después de cada paso importante**. Civil 3D se cerró solo un par de veces en las pruebas.

## 3. Cómo pedirle cosas

**Reglas que dan buen resultado:**

- **Dar datos, no solo intenciones:** nombres de objetos, progresivas, cotas, anchos, pendientes, estilos. Si falta
  algo, Claude pregunta; si inventa un valor, lo tiene que avisar.
- **Nombrar los objetos como están en el dibujo** («Terreno Natural», «Calle 3»). Si no sabés el nombre, pedile
  primero que liste («¿qué superficies hay?»).
- **Pedir primero la propuesta en texto** cuando hay diseño de por medio (trazado de colectores, subdivisión, sección
  tipo). En el loteo de prueba así se detectaron ambigüedades de la normativa antes de dibujar.
- **Pedir el control al final:** «después medí el volumen y comparalo con…», «listá lo que creaste».
- **Una cosa por vez en lo nuevo**; en lo ya probado se puede encadenar («hacé la calle completa»).

**Ejemplos de pedidos, por flujo de trabajo:**

| Flujo | Pedido de ejemplo |
|---|---|
| Terreno | «Importá `relevamiento.csv` (PNEZD, separado por comas) al grupo Relevamiento, creá la superficie Terreno Natural con ese grupo y el límite exterior desde la polilínea del perímetro. Curvas cada 0,25 m con maestras cada 1 m.» |
| Terreno | «Dame la cota en (5100; 10100), las cotas mín./máx. y un análisis de pendientes en 5 rangos.» |
| Nube de puntos | «Creá una superficie desde `drone.las` solo con la clase suelo, grilla de 2 m.» |
| Eje | «Creá el eje Calle 1 desde la polilínea rosa (handle 2A4F), en la capa EJES, con progresiva inicial 0.» |
| Rasante | «Perfil de terreno de Calle 1 sobre Terreno Natural. Rasante con PVI en 0 (98,80), 80 (98,20) con curva de 40 m y 136,5 (97,18). Controlá los K para 40 km/h.» |
| Sección tipo | «Armá el ensamblaje Calle 15 m: carril de 3,5 m al 2 %, cordón cuneta, vereda de 4 m y talud al terreno 1:2, a ambos lados.» |
| Corredor | «Corredor Calle 1 con ese eje, la rasante y el ensamblaje, cada 10 m, taludes a Terreno Natural, superficies Top y Datum con borde en Daylight. Después, desmonte y terraplén contra el terreno.» |
| Secciones | «Líneas de muestreo cada 20 m, ±20 m, vistas de sección y volúmenes por áreas medias entre TN y Datum.» |
| Etiquetas | «Copiá el estilo de área de parcela de la plantilla como "ITZA Lote": número y m² con coma decimal, 1,8 mm. Etiquetá todas las parcelas del Site Loteo con ese estilo.» |
| Láminas | «Lámina A3 "L1 Loteo" a 1:1000 centrada en el loteo, congelá las capas de la red pluvial, agregá marco y rótulo, y exportá a PDF.» |
| Tuberías | «Red Pluvial con la lista Storm Sewer sobre Terreno Natural. Cámaras en (x; y) con tapa a la cota del terreno, caños de hormigón Ø 500 entre ellas, pendiente mínima 0,3 %. Después análisis hidráulico con n = 0,013.» |
| Loteo / mensura | «Creá el Site Loteo y las 80 parcelas de esta tabla de vértices en una sola operación; después el reporte de áreas en m² a CSV.» |
| Canales | «Cota–área–volumen del bajo entre 95,0 y 97,0 cada 0,25 m sobre Terreno Natural.» |

## 4. Aprobaciones: por qué Claude pide permiso

Toda acción que **crea, modifica, borra, importa, exporta o guarda** necesita una aprobación previa
(`civil3d_request_approval`); las de solo lectura (listar, consultar, medir) no. Es una protección del dibujo:

- El permiso vale para **esa acción con esos parámetros exactos** y para **el dibujo en ese estado**. Si entre el
  permiso y la ejecución cambia el dibujo o un parámetro, se rechaza («The active drawing changed after approval») y
  Claude pide uno nuevo. Es normal, no es un error tuyo.
- Es de **un solo uso** y vence a los 5 minutos.
- Algunas ediciones livianas no piden aprobación: `surface style_set`, `surface build_options_set`,
  `surface analysis_generate`, `surface extract_contours`.
- **Para pedir menos permisos** se usan las acciones «en lote», que hacen muchas cosas con una sola aprobación:
  `parcel create_many`, `pipe add_many`, `standards label_add_many` / `label_delete_many`,
  `geometry block_insert_many`, `profile create_layout` con `pvis`, `corridor create` con `corridorSurfaces`.
  Agrupar el resto en paquetes es la tarea de la Semana 3 del plan (ver `comandos-minimos.md`).
- Aparte, Claude Code puede preguntar si permitís usar la herramienta: eso es la configuración de Claude Code, no el
  MCP (el repo trae la regla `mcp__civil3d-mcp` ya permitida).

## 5. Herramientas por dominio

Unidades: las del dibujo (en dibujo métrico, **metros** y cotas en m). Pendientes y otras unidades se aclaran donde
cambian. Se listan las acciones útiles para ITZA; el listado completo está en `docs/tools.generated.md`.

### Dibujo y control — `civil3d_drawing`, `civil3d_health`
- `info` (dibujo activo, unidades), `new` (`templatePath`), `save` (`saveAs`, `overwrite`), `settings`,
  `selected_objects_info` (lo que tenés seleccionado en pantalla), `undo`/`redo` (ver §7).

### Puntos — `civil3d_point`
- `import`: `format` = `pnezd` | `penz` | `xyzd` | `xyz`, `data` (el texto del archivo; Claude lo lee), `groupName`,
  `targetSurface` opcional.
- `list`, `get`, `create`, `delete`, `list_groups`, `group_create` / `group_update` (`includeNumbers`,
  `includeDescriptions`), `export`, `transform` (traslado, rotación en radianes, escala).

### Superficies — `civil3d_surface`
- Crear: `create` (`name`, `style`, `layer`), `create_from_las` (`filePath`, `classifications` — 2 = suelo por defecto,
  `gridSpacing` en m, `thinning` = `mean` | `min`), `create_from_dem`, `volume_surface_create` (`baseSurface`,
  `comparisonSurface`, `cutFactor`, `fillFactor`).
- Datos: `add_points`, `add_point_group`, `add_breakline` (`points` o `entityHandles`), `add_boundary` (`boundaryType`
  = `outer` | `hide` | `show` | `data_clip`; `points` o `entityHandles`), `add_contours` (polilíneas con cota),
  `boundary_list`, `boundary_remove`, `build_options_set` (`maximumTriangleLength` en m), `paste_surface`,
  `raise_lower` (`deltaElevation` en m), `rename`, `delete`.
- Consultar: `list`, `get`, `get_elevation` (x, y), `get_elevation_along` (`stepDistance` en m), `sample_elevations`
  (`grid` | `points` | `transect`), `get_statistics`.
- Presentación: `extract_contours` (`minorInterval`, `majorInterval` en m, `layer`, `majorLayer`),
  `contour_interval_set`, `style_set`, `analysis_generate` (`elevations` en m, `slopes` con rangos **en %**,
  `directions` en grados), `label_add` (`labelKind` = `spot_elevation` | `slope` | `slope_two_point` | `contour`).
- Volúmenes (**base = terreno existente, comparación = diseño**): `compute_volume`, `volume_calculate` (con factores),
  `volume_by_region` (`boundary` = polígono), `volume_report`, `comparison_workflow`.
- Drenaje: `drainage_workflow` (recorrido del agua desde x, y + caudal racional; `areaUnits` = `hectares`,
  `intensityUnits` = `mm_per_hr`).

### Ejes — `civil3d_alignment`
- `create`: `points` [{x, y, `radius`?, `spiralIn`?, `spiralOut`? (largos de clotoide en m)}] o `polylineHandle`;
  `addCurvesBetweenTangents`, `style`, `layer`, `site`.
- `get`, `list`, `station_to_point` (`station`, `offset`), `point_to_station`, `report` (muestreo cada `interval` m).
- Editar: `edit` (`newName`, `style`, `layer`, `startStation`), `offset_create` (`offset` en m; negativo = izquierda),
  `add_tangent`, `delete_entity`, `set_station_equation` / `delete_station_equation`, `set_design_speed` (km/h por
  progresiva), `delete`.
- Relacionadas: `civil3d_superelevation` (`get`, `set` con `designSpeed` y `normalCrownSlope`, `report`),
  `civil3d_sight_distance` (`calculate`, `stopping_distance_check`, `speedUnits` = `kmh`), `civil3d_intersection`
  (solo `list`/`get`).

### Perfiles — `civil3d_profile`
- `create_from_surface` (`alignmentName`, `profileName`, `surfaceName`, `offset` opcional).
- `create_layout` con `pvis` [{`station`, `elevation`, `curveLength`? o `k`?}]: la rasante entera en una llamada.
  Rechaza curvas que se pisan.
- Editar: `add_pvi`, `edit_pvi` (`newStation`, `elevation`, `curveLength`, `k`), `delete_pvi`, `add_curve`, `delete`.
- Control: `check_k_values` (`designSpeed` en km/h o `kCrestMin`/`kSagMin`), `get` (PVI con pendientes **en %**),
  `get_elevation`, `sample_elevations`, `report`.
- Vistas: `view_create` (sin `insertX`/`insertY` se ubica sola a la derecha del dibujo; `stationStart/End`,
  `elevationMin/Max`, `bandSet`), `view_move`, `view_band_set`, `view_list`, `view_delete`.

### Ensamblajes — `civil3d_assembly`
- `catalog_list` (`query`, p. ej. «curb»), `catalog_get` (`subassemblyType`): parámetros reales del subensamblaje.
- `create` (`name`, `insertionPoint`, `assemblyType`), `create_subassembly` (`subassemblyType` = clase completa,
  p. ej. `Subassembly.BasicLane`; `side` = `Left` | `Right` | `Both`; `parameters` por clave (`Width`, `Slope`… tal como los devuelve `catalog_get`); `name`, `attachTo`, `attachPointIndex`).
- `get` (puntos y parámetros), `edit`, `delete` (se niega si un corredor lo usa), `list`.

### Corredores — `civil3d_corridor`
- `create`: `alignmentName`, `profileName`, `assemblyName`, `startStation`/`endStation`, `frequency` (m),
  `targetSurface` (TN para los taludes), `corridorSurfaces` [{`name`, `linkCodes` (p. ej. `Top`, `Datum`),
  `boundary` (`"Daylight"` o `"extents"`), `overhangCorrection`}], `style`, `codeSetStyle`.
- Editar: `surface_add` / `surface_edit` / `surface_delete`, `region_add` / `region_edit` / `region_delete`,
  `baseline_add` / `baseline_delete`, `target_mapping_get` / `target_mapping_set` (por lado con `subassemblyName`),
  `style_set`, `rebuild`, `delete`. Con `rebuild: false` se encadenan cambios y se reconstruye una vez al final.
- Resultados: `compute_volumes` (`corridorSurface`, `referenceSurface`), `summary`, `get_surfaces`,
  `get_feature_lines`, `feature_lines_export` (`codes`, p. ej. `["Daylight"]`).

### Secciones — `civil3d_section`
- `create_sample_lines` (`groupName`, `interval` o `stations`, `leftWidth`/`rightWidth` en m).
- `view_create` / `view_group_create` (`insertionPoint`, `style`), `view_update_style`, `view_list`, `view_export`.
- `get_section_data` (sin progresiva da un resumen; con `station`/`stations` o `maxSections` da cotas y offsets).
- `material_list_create` (`baseSurface` = TN, `compareSurface` = Datum, tipo `Earthwork` por defecto) y
  `material_volumes`: volumen por áreas medias.

### Etiquetas y estilos — `civil3d_standards`
- Ver: `style_list` / `style_get` (`objectType` = surface, alignment, profile, corridor, pipe, structure, point,
  section, assembly), `label_list_styles`, `label_style_get`, `label_list`, `lookup`.
- Estilos de etiqueta: `label_style_create` (copia un estilo existente y cambia componentes: `contents`, `height`,
  `xOffset`, `yOffset`, `angle`, `visible`) y `label_style_edit` (cambia un estilo; **todas sus etiquetas se
  actualizan al instante**). Solo para `kind` = `parcel_area` | `parcel_line` | `parcel_curve` | `pipe` | `structure`.
  Alturas en unidades del dibujo = metros de papel: `0.0035` = 3,5 mm.
- Etiquetar: `label_add_many` (`kind` = `parcel_area` | `parcel_segment` | `pipe` | `structure`; `namePattern`,
  `position` 0–1 a lo largo del lado, descarta lados duplicados), `label_delete_many` (por handles), `label_add`
  (eje/perfil, sin probar).
- Control: `check_labels`, `check_drawing_standards`, `fix_drawing_standards` (`dryRun` primero).

### Láminas — `civil3d_plan_production`
- `layout_create` (`layoutName`, `device`, `media` o `paperWidth`/`paperHeight` en mm, `viewports` [{centro, tamaño,
  `scale` = N de 1:N, `frozenLayers`, `annotationScale`}]).
- `layout_add_entities` (líneas, polilíneas, textos y tablas en la lámina, para marco y rótulo),
  `layout_viewport_scale`, `layout_viewport_freeze` (`thaw` para descongelar), `layout_delete`, `layer_list`.
- `layout_create` acepta también `templatePath` (+ `templateLayout`): copia la configuración de página y el
  contenido de papel (marco, rótulo) de una lámina de un `.dwt`/`.dwg`; `plotStyleTable` (p. ej. `monochrome.ctb`).
- `layout_title_block` (`blockName`, `sourcePath`?, `x`/`y`, `attributes` {TAG: valor}): inserta el rótulo o
  completa sus atributos si ya está en la lámina.
- `layout_viewport_add`: ventana a escala centrada en un objeto (`handle`), una ventana del modelo (`window`), un
  tramo de eje (`alignmentName` + progresivas, girada al eje) o una vista de perfil; sin `scale` elige la menor
  escala de anotación del dibujo que entra.
- `plan_profile_sheets_create` (`alignmentName`, `scale`): serie de láminas planta + perfil a lo largo del eje, una
  por tramo, con rótulo y marcadores `{sheet}`, `{sheets}`, `{startStation}`, `{endStation}`, `{scale}`.
- `layout_get`: página, ventanas (escala, giro, centro) y bloques con atributos de una lámina.
- `sheet_publish_pdf` (`layoutNames`, `outputPath`, `paperSize`? `A3`/`420x297`/medio, `plotStyleTable`?): varias
  láminas en un PDF. *(Probado en vivo el 2026-11-25: serie de láminas, giro de la planta y PDF A3.)*

### Tuberías — `civil3d_pipe`
- Gravedad: `catalog_list`, `create` (`partsList`, `referenceSurface`), `add_structure` (x, y, `partName`,
  `rimElevation`, `sumpDepth`, `name`), `add_pipe` (entre estructuras o puntos con z del **eje** del caño; `diameter`
  en m), `add_many` (hasta 200 estructuras y 200 caños con una aprobación), `get`, `get_pipe`, `get_structure`,
  `delete`, `delete_pipe`, `delete_structure`.
- Cálculo: `hydraulic_analysis` (`designFlow` o `perPipeDesignFlows` en m³/s, `manningsN`, mínimos de tapada en m,
  velocidad en m/s y pendiente en %), `calculate_hgl`, `size_network` (`applyChanges: false` para ver sin cambiar),
  `check_interference`, `automate_profile_view`.
- Presión: `create_pressure_network`, `add_pressure_pipe`, `add_pressure_fitting`, `add_pressure_appurtenance`,
  `set_pressure_cover`, `validate_pressure_network` y afines (casi todo sin probar).
- Relacionadas: `civil3d_hydrology` (`estimate_runoff`, `trace_flow_path`, `find_low_point`, `delineate_watershed`,
  `runoff_pipe_workflow`), `civil3d_detention` (`stage_storage`, `basin_size_calculate`), `civil3d_qc check_pipe_network`.

### Parcelas y geometría — `civil3d_parcel`, `civil3d_geometry`
- Parcelas: `create_site`, `create` / `create_many` (vértices o `sourceHandle`), `list`, `get`, `edit`, `report`
  (`units` = `sqm` | `ha`, `outputPath` para CSV), `list_sites`.
- Geometría: COGO (`cogo_inverse`, `cogo_direction_distance` y `cogo_traverse` con rumbo en grados, `cogo_curve_solve`),
  `create_polyline`, `create_3dpolyline`, `create_line_segment`, `create_text`, `create_mtext`, `block_define`
  (círculos y líneas), `block_insert_many` (hasta 1000, rotación en grados), `block_list`.

### Cantidades, control y otros
- `civil3d_quantity_takeoff`: `surface_volume`, `earthwork_summary`, `pipe_network_lengths`, `parcel_areas`,
  `alignment_lengths`, `export_to_csv`.
- `civil3d_qc`: `check_alignment`, `check_profile`, `check_corridor`, `check_pipe_network`, `check_surface`,
  `generate_report`.
- `civil3d_cost_estimation` (cómputo con ítems y precios unitarios), `civil3d_slope_analysis`, `civil3d_survey`
  (solo lectura de bases de relevamiento), `civil3d_project` (accesos directos de datos), `civil3d_coordinate_system`.
- `civil3d_workflow`: recetas armadas (`corridor_qc_report`, `surface_comparison_report`, `pipe_network_design`,
  `plan_production_publish`, `drawing_readiness_audit`…).
- Ayuda: `civil3d_help` (busca en la ayuda de Autodesk), `civil3d_docs list_tool_capabilities`,
  `civil3d_orchestrate` (pedido en texto → herramienta), `civil3d_preview_action` (dice si algo pide aprobación, sin
  ejecutarlo).

## 6. Unidades y convenciones

| Qué | Cómo |
|---|---|
| Distancias, cotas, anchos | Metros (dibujo métrico) |
| Pendientes de perfil | `get` y PVI en %; algunos resultados en fracción (`gradeUnits: fraction`) |
| Parámetros de subensamblaje | Claves y valores por defecto de `catalog_get`; confirmar ahí si una pendiente va en % o en fracción |
| Análisis de pendientes de superficie | Rangos de entrada en %; Civil 3D los devuelve como relación |
| Volúmenes | m³; base = terreno, comparación = diseño (desmonte/terraplén en ese sentido) |
| Altura de texto de etiquetas | Metros de papel (0,0035 = 3,5 mm) |
| Escalas de lámina | `scale` = N de 1:N; papel en mm |
| Caudal / velocidad | m³/s y m/s en dibujo métrico |
| Lluvia (racional) | `intensityUnits: mm_per_hr`, `areaUnits: hectares` |

## 7. Limitaciones conocidas y trampas

| Trampa | Qué hacer |
|---|---|
| **Deshacer no revierte lo que hizo Claude** (`drawing undo` deshace otra cosa o nada) | Trabajar en copia y guardar antes de cada paso grande |
| Civil 3D se cerró solo (2 veces, con una ventana de lámina a escala de anotación 1:1250 sobre una vista de perfil) | Guardar después de cada paso; preferir 1:1000 hasta aislar la causa |
| Tras reabrir Civil 3D puede quedar abierto otro dibujo | Pedir `drawing info` antes de la primera escritura (una vez se abrió el de HMK por error) |
| Dibujo nuevo sin guardar: `save` sin `saveAs` podría escribir sobre la plantilla | Siempre «guardá como …» |
| `drawing info` sigue diciendo «cambios sin guardar» después de guardar | El archivo sí se guardó; es un aviso equivocado |
| Plantilla imperial por defecto | Pedir dibujo nuevo con la plantilla métrica |
| Ensamblaje: con cordones, el punto de enganche automático elige mal | Indicar «enganchá la vereda al borde trasero del cordón»; Claude usa `attachTo` + `attachPointIndex` leyendo los puntos con `get` |
| Región nueva de corredor sin superficie objetivo deja los taludes sin terreno | Pedir siempre «con taludes a Terreno Natural» (`targetSurface`) |
| Cambiar un ensamblaje ya usado y reconstruir no siempre actualiza el corredor | Borrar y recrear el corredor |
| `contour_interval_set` cambia el **estilo**, compartido con otras superficies | Usar un estilo propio por superficie si el intervalo difiere |
| Etiquetas: Civil 3D dibuja el texto en la capa que fija el **estilo** (`C-PROP-TEXT`, `C-STRM-*`), no en la de la etiqueta | Para ocultarlas en una lámina, congelar esas capas |
| La escala de anotación tiene que existir en el dibujo (no se crean, por los cierres) | Si falta, Claude devuelve la lista de las disponibles |
| Textos de reportes y bandas del perfil en inglés y con punto decimal | Estilos de etiqueta propios con coma (`label_style_edit`); bandas: `band_style_create` con `title` y `decimalSeparator: "comma"` (probado 11-25) |
| Control de K con tabla AASHTO, no DNV | Pasar `kCrestMin`/`kSagMin` a mano hasta cargar la tabla DNV |
| `hydraulic_analysis` marca FAIL una tapada de 0,5999 contra 0,60 | Revisar los FAIL en el límite |
| Tiempo de concentración (`calculate_tc`) e hidrograma piden unidades **imperiales** (ft, in, mi²) | Pedir a Claude la conversión explícita y revisarla |
| En secciones, la superficie del corredor se llama «Corredor + superficie» («Calle 3 Calle 3 - Datum») | Normal; Claude lo resuelve con la lista de fuentes |
| Las verificaciones de normativa las hace Claude razonando, no una herramienta | La revisión de un ingeniero sigue siendo necesaria |

## 8. Qué no se puede todavía

| Tema | Estado |
|---|---|
| Crear/editar **estilos de objeto** (superficie, eje, perfil, corredor: colores, grosores) | Solo se listan, se leen y se asignan. Semana 4 del plan |
| Estilos de etiqueta de superficie, eje, perfil y sección | Solo parcelas, caños y cámaras |
| Mover una etiqueta existente, «estado arrastrado», bandas del perfil | Falta |
| Importar estilos de otro dibujo o de la plantilla de ITZA | Falta (no hay plantilla de ITZA para probar) |
| **Explanaciones** (grading groups) | No viable: la API de Civil 3D no los expone |
| **Cuencas** de Civil 3D (crear catchments) | La API no las calcula; hay una cuenca aproximada por muestreo (`delineate_watershed`) |
| **Intersecciones** de calles | Solo listar y leer |
| Sheet sets, view frames y «Create Sheets» nativos de Civil 3D | No viable: solo existen como asistentes, sin API; las láminas planta-perfil se arman con `plan_profile_sheets_create` |
| Ajustar lote a un área (`lot_line_adjust`), borrar parcelas o sites | Falta |
| Diseñar subensamblajes nuevos (Subassembly Composer `.pkt`) | Falta; se usan los del catálogo con parámetros |
| Secciones del ensamblaje código por código | Falta |
| Nube de puntos LAZ / ReCap | Solo `.las` |
| Volumen por prismoide/áreas medias entre superficies | Solo TIN; áreas medias por secciones sí |
| **Tuberías sobre un caso real** de ITZA, redes a presión, SSA/STM | Gravedad probada en el loteo; el resto sin probar |
| Ejecutar código C# libre (lo que hace HMK cuando le falta una herramienta) | No existe; cada hueco es una acción nueva |
| Una sola aprobación para una orden completa (`civil3d_batch`) | Diseñada, sin implementar (Semana 3) |
