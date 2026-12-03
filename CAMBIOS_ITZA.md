# Cambios ITZA sobre Sacred-G/Civil3D-mcp

Registro de todo lo que ITZA cambia respecto del upstream
([Sacred-G/Civil3D-mcp](https://github.com/Sacred-G/Civil3D-mcp), base: commit `9e437a3`).
Este fork es **civil3D-mcp-itza** (repo privado
[SantiBargas/civil3D-mcp-itza](https://github.com/SantiBargas/civil3D-mcp-itza)); se llamó **sacred-g-itza** del 10-07 al 10-13
y las entradas de esas fechas conservan el nombre de entonces.

Formato: una sección por día (MM-DD), lo más nuevo arriba. Cada cambio dice **qué**, **por qué** y
**estado de verificación** (compila / tests / probado en vivo en Civil 3D).

---

## 11-27 tarde (2026) — arreglos de la prueba en Claude Desktop (v1.2.8)

Santi probó en Desktop 4 prompts encadenados (estilos; parcelas; alineamiento + perfil + secciones; QC + lámina). Todo
funcionó; Desktop reportó fallas de uso, arregladas así:

- **`civil3d_drawing open`** (`filePath`, `readOnly`): no había forma de abrir un `.dwg` existente. Plugin
  `openDrawing` (`DocumentCollection.Open`; si ya está abierto lo activa, `alreadyOpen`). Rutas: las de importación
  (Documentos, Escritorio, `CIVIL3D_*_ROOTS`). **`civil3d_orchestrate` sin dibujo** ya no corta con `NO_DRAWING`:
  `getProjectContext` devuelve contexto vacío y planifica (p. ej. «abrí tal dibujo»).
- **`plan_production layout_list`** (plugin `listLayouts`: página, dispositivo, cantidad de ventanas). Antes los nombres
  salían de un mensaje de error.
- **`layout_create paperSize`** (`A4`…`A0`, apaisado) — antes se ignoraba. **`scale`** documentado como denominador N de 1:N.
- **Escala automática de ventanas:** en plantillas métricas la escala «1:1000» es 1 mm = 1 m (relación 1), así que
  `AvailableScaleDenominators` la leía como 1:1 y el máximo era «1:5»; ahora toma N del nombre «1:N». En vivo: Terreno
  Natural en 380 × 257 mm → eligió 1:750 solo.
- **`qc generate_report`:** usa el mismo chequeo de superficie que `check_surface` (helper `CheckSurface`; antes decía
  0 problemas con la superficie «Diseño» plana), suma sección de perfiles (por defecto activada), devuelve `findings`,
  `outputPath` opcional (sin él devuelve `reportText`) y acepta `.json`.
- **Alias de parámetros** (`src/tools/paramAliases.ts`): `name` → `siteName` (`create_site`/`delete_site`), `name` →
  `newName` (`style_create`, `label_style_create`, `band_style_create`), `alignmentName`/`surfaceName` → `name`
  (`check_alignment`/`check_surface`). Nunca pisan el parámetro canónico.
- **`request_approval`/`preview_action`:** si `parameters` no trae `action`, se completa con la acción pedida (mismo
  fingerprint que la llamada real, como ya hacía `batch`); el error queda solo si se contradicen, con mensaje claro.
- **Handles devueltos:** `create_from_surface` (perfil), `create_sample_lines` (grupo + cada línea), vistas de sección
  (nombre + handle de cada una).
- **Estilos nuevos:** `CreateBy` = usuario de Windows (antes «Autodesk, Inc.» copiado del estilo base).
- **Límites de API (verificados en la metadata de `AeccDbMgd.dll`):** `StyleBase.ModifiedBy`, `DateCreated` y
  `DateModified` son de solo lectura (quedan las del estilo base); `SectionViewGroup.Name` no tiene setter (el grupo
  de vistas queda con el nombre genérico de Civil 3D). No se ofrecen parámetros para eso.
- **Sin cambio:** vistas de sección debajo del punto de inserción con `placement: "draft"` es el comportamiento de
  Civil 3D en colocación borrador.
- **Estado:** compila, 591 tests OK (test nuevo `tests/desktop_feedback_2026_11_27.test.ts`), probado en vivo en
  Civil 3D 2026 por JSON-RPC directo (open, listLayouts, QC sin archivo y `.json`, perfil/líneas/vistas con handles,
  estilo con autor, lámina A3 por `paperSize`, ventana con escala automática). Kit 1.2.8 armado. Falta: probarlo
  desde Claude Desktop.

## 11-27 (2026) — primera prueba en Claude Desktop: 3 tools no cargaban (v1.2.7)

- **Bug:** al instalar el `.mcpb` 1.2.6 en Claude Desktop, `civil3d_parcel`, `civil3d_section` y
  `civil3d_plan_production` no se cargaban («error en su definición»). Causa: son las únicas que usaban
  `z.tuple([x, y])`, que genera `items: [ {...}, {...} ]` (tuplas de draft-07); Claude Desktop valida con JSON
  Schema 2020-12 y descarta la tool. Claude Code la tolera, por eso nunca se vio. **Fix:** `src/tools/xyPoint.ts`
  (`XyPointSchema = z.array(z.number()).length(2)`), usado en los tres dominios; la entrada sigue siendo `[x, y]`.
  Test nuevo `tests/tool_schema_compat.test.ts` (falla si algún schema vuelve a tener `items` como array); el
  generador de muestras de `ts_cs_contract.test.ts` ahora respeta `.length(n)`.
- **Nombre con versión:** `package-claude-extension.mjs` pone `display_name` = «Civil 3D MCP (ITZA) <versión>», para ver
  en Desktop qué versión hay instalada.
- **LEEME del kit:** el doble clic en el `.mcpb` no lo abre Claude Desktop; se instala desde Configuración → Aplicación de
  escritorio → Extensiones (arrastrar el archivo o Configuración avanzada → Instalar extensión…) y después hay que
  **habilitarla** con su interruptor. «Subir plugin» (pantalla Plugins) no sirve: solo acepta `.zip/.plugin/.skill/.md`.
- **Estado:** compila, 587 tests OK, kit 1.2.7 armado (DLL 1.2.7.0 en 2026 y 2027, `.mcpb` sin tuplas). Falta: Santi
  reinstala bundle + `.mcpb` 1.2.7 y repite los prompts en Desktop.

## 11-26 tarde (2026) — cierre de todos los pendientes de código (v1.2.6)

Todo probado en vivo en Civil 3D 2026 sobre `pruebas/tuberias/loteo-tuberias-pruebas-2.dwg` (copia) y barrido en 2027
(17 pasos en un `civil3d_batch` + guardar).
- **`validate_pressure_network`** (era un error fijo): puertos libres de accesorios/válvulas y piezas sueltas = error;
  puntas de caño libres = aviso; tapada solo si se pasa `minCoverDepth`/`maxCoverDepth` (sin criterio no hay «válido»
  falso). ✅ detecta la derivación libre de la T, la válvula suelta y el caño 2 con 0,871 < 0,9.
- **`check_interference clearance`** (estaba fijo en 0). ✅ 0 → 10 conflictos, 5 m → 31.
- **`qc check_pipe_network`**: `minSlope`/`maxSlope` en % (como `hydraulic_analysis`). ✅ 1,5 % marca los caños al 1 %.
- **Comandos inexistentes (nombres verificados en `c3d.cuix`):** `data_shortcut_sync` mandaba `SynchronizeReferences`
  → `AeccSynchronizeReferences`, y ahora espera el fin (`RunCommandAsync`) y vuelve a listar lo desactualizado;
  `data_shortcut_reference` lanzaba `CreateSurfaceReference` y similares → reescrito por API (`DataShortcutManager`:
  acceso publicado + `CreateReference`); SSA: `ExportSSA`/`ImportSSA`/`AnalyzeGravityNetwork` →
  `AeccExportStormSewerData`/`AeccImportStormSewerData`/`AeccAnalyzeNetwork` (siguen sin esperar: abren diálogo).
  ✅ publicar → referenciar en un dibujo nuevo → sincronizar (`completed`, nada desactualizado).
- **`civil3d_parcel delete` / `delete_site`** (nuevas): la parcela no se puede borrar (eNotApplicable) → se borran por COM
  sus lados exclusivos (si todos son compartidos, error); el sitio, por `Document.Sites.Remove` con la transacción del
  plugin cerrada (`Site.Erase` y `AeccSite.Delete` dan «no aplicable»); con parcelas o ejes pide `force`. ✅ 2026 y 2027.
- **`civil3d_standards label_move`** (nueva): `moves[{handle, x/y | dx/dy, rotation°, reset}]`, valida todo antes de mover.
  ✅ relativo, absoluto y `reset`; las etiquetas de estructura no aceptan giro → error claro.
- **Huella del dibujo:** `drawing info` suma `handSeed` y `modelSpaceEntities` → una aprobación ya no sirve después de
  crear bloques, etiquetas o entidades de AutoCAD. ✅ cambia con una polilínea sola.
- **`extract_contours`** dibujaba sin aprobación (capacidad solo `generate`) → `create`. ✅ pide aprobación
  (`APPROVAL_REQUIRED`).
- **Menores:** `hydraulic_analysis` con tolerancia 1e-4 en pendiente/tapada; cabezales (`StructInletOutlet`) con
  `sumpElevation: null` (daba −0,88) y estructuras nulas sin cotas. ✅
- **Probados sin cambios:** desempate de puertos de la T (elige 0 y 1), job `surface_las_import`, `selected_objects_info`
  con 2 cuencas seleccionadas, ensamblaje de cero (2 carriles + cordón), `sample_line_group_delete` (5 líneas y 5 vistas).
- **Corrección de lo anotado a la mañana:** el `.asc` sí importa (50×50); Civil 3D rechaza solo grillas muy chicas.
- **Pendientes** (al final de este archivo): limpiados; quedan solo límites sin API.
- **Estado:** `tsc` limpio, vitest 586/586, plugin 2026/2027 sin advertencias.

## 11-26 (2026) — pendientes del 11-25 noche (sin versión nueva todavía)

- **`drawing save` → `info` seguía en `unsavedChanges: true`:** el `DBMOD` se limpiaba dentro del lock del documento y al
  soltarlo Civil 3D lo volvía a marcar. Ahora se limpia después, en contexto de aplicación (`DrawingCommands.cs`).
  ✅ en vivo: `save` y `save` con `saveAs`, con el dibujo modificado antes → `info` en `false`.
- **Manifiesto del `.mcpb` con 4 tools:** `package-claude-extension.mjs` arma `tools` levantando el servidor compilado en
  memoria (`InMemoryTransport` + `listTools`): 35 tools, primera oración de cada descripción. ✅ probado el listado
  (falta armar un kit para verlo en Claude Desktop).
- **`resize_pressure_pipe`** era un error fijo («no expone resize»): la API sí tiene `PressurePart.SwapPartSize`.
  ✅ en vivo: Ø150 → Ø250 mm, devuelve `before`/`pipe`, tapada recalculada.
- **Redes a presión, conectar y nombrar** (`civil3d_pipe`): `connect_pressure_parts` (`partName` caño/accesorio/válvula,
  `pipeName`, `partPort`/`pipePort` opcionales: si faltan, el puerto libre más cercano), `disconnect_pressure_part`
  (`port` opcional = todos), `rename_pressure_part` (nombre único en la red; el setter es `Entity.Name` porque
  `PressurePart` redeclara `Name` de solo lectura). `get_pressure_pipe/fitting_properties` devuelven `connections`
  (puerto, posición, a qué y a qué puerto). ✅ en vivo: T conectada a los dos caños por los puertos de paso (0 y 1),
  Civil 3D reorienta la pieza sola; desconectar todos los puertos; renombrar la válvula a «VE-01». Arreglado en vivo: un
  puerto de caño libre da una posición sin sentido (`gapBefore` 11 km) → para caños se usan las puntas (0 inicio, 1 fin);
  con puertos casi empatados (T: 0,1250 vs 0,1275 m) gana el de menor número, así el paso le gana a la derivación
  (este desempate, sin reprobar). En una T conviene pasar `partPort`.
- **Etiquetas de perfil por acción** (`civil3d_standards profile_label_add`): un grupo de etiquetas por tipo
  (`major_station`/`minor_station` con `increment`, `horizontal_geometry_point`, `grade_break`, `line`, `curve`,
  `crest_curve`, `sag_curve`) en una vista, sin conjunto. `label_add objectType profile labelType label_set` (fallaba
  con «does not expose a writable label set») ahora aplica el conjunto en la vista con `profileViewName`. ✅ en vivo: `grade_break`, `major_station` (20 m) +
  `minor_station` (5 m), `minor_station` sin principal → error claro; `label_add` con «Complete Label Set» → 4 grupos.
- **Cuencas** (`civil3d_hydrology`): `create_catchment` (`Catchment.Create` con borde `{x,y}[]`, grupo que se crea si
  falta, superficie, estilo opcional, `runoffCoefficient`, `timeOfConcentration`, descarga en `networkName` +
  `structureName` vía `ReferenceDischargeObjectId`); `accumulate_flows` (método racional con una intensidad: C·A de las
  cuencas por estructura de descarga, acumulado aguas abajo en orden topológico — sentido de cada caño de la punta alta
  a la baja; error si hay lazos —, caudal por caño en m³/s o cfs y `perPipeDesignFlows` listo para `size_network`).
  ✅ en vivo en la cloaca (CU-1 0,3 ha C 0,6 → BC-1; CU-2 0,156 ha C 0,4 → BC-2b; i = 100 mm/h): CL-1 0,050, CL-2b
  0,01733, CL-2 y CL-3 0,06733 m³/s con C ponderado 0,532 — igual a la cuenta a mano. Arreglado en vivo: la API pide el
  borde cerrado (se repite el primer vértice) y **bug viejo**: `list_catchments`/`get_catchment_group` daban siempre
  vacío porque se pedía `GetCatchmentIds`, que no existe (el método es `CatchmentGroup.GetAllCatchmentIds`).
- **Verificado en vivo sin cambios de código:** `style_edit` devuelve solo `changes` + `summary`; `title` de
  `band_style_edit` cambia la etiqueta del título (`band_style_get` → «Cotas y progresivas»); `automate_profile_view`
  agrega caños y estructuras a la vista y su rango llega a 96,35 (fondo de la cloaca).
- **Arreglo de paso:** `CommandDispatcher.cs` tenía 3 rutas de perfil duplicadas (`profileViewList`,
  `profileViewDelete`, `profileEditPvi`) que no dejaban compilar el plugin.
- **Barrido de las filas 🟡 de `proyecto/manual/comandos-minimos.md` con datos ficticios (11-26):** quiebre desde una
  polilínea 3D, eje con R 80 + clotoides 20/20, eje desde polilínea, eje desplazado (−10 = izquierda: en curva a la
  izquierda sale más corto), `add_curve`/`edit_pvi` (mover; K 10 → L 40 con A 4 %)/`add_pvi`/`delete_pvi` (un error
  deshace todo), `catalog_list`, `assembly edit`, `view_group_create` (5 vistas), `earthwork_summary`, `export_to_csv`
  (128 filas), `size_network` (D requerido = Manning a sección llena), `delete_pipe`/`delete_structure`, DEM: todo ✅.
  Arreglado en vivo:
  - `add_contours` fallaba siempre sin parámetros: Civil 3D exige `maximumDistance > weedingDistance` y los dos
    valían 0 → default 100 (el del diálogo) y validación con mensaje claro (`SurfaceItzaCommands.cs`).
  - `create_polyline` descartaba la cota (schema TS 2D y C# con `Point2d`): ahora `elevation`, o la misma `z` en todos
    los puntos; `z` distintas → error que manda a `create_3dpolyline` (`geometryDomain.ts`, `AcadCommands.cs`).
    ✅ las dos formas → `add_contours` da 100–101 m sin curvas en cota 0.
  - `size_network` con `applyChanges` fallaba («not valid due to the current state»): el plugin cambiaba la pieza y
    después intentaba un resize exacto al nominal del nombre, que no coincide con el diámetro interior. Si viene
    `newPartName`, ya no redimensiona (`PipeNetworkCommands.cs`). ✅ CL-1 → Ø250, CL-2/CL-3 → Ø300.
  - `create_from_dem`: el ESRI ASCII `.asc` lo rechaza Civil 3D («The DEM file is invalid», 3 variantes); GeoTIFF float32
    ficticio ✅ (121 puntos, cotas exactas, cada valor en la esquina inferior izquierda de su celda).
- **No hecho:** unificar formatos de unidades (sigue diferido: riesgo alto, beneficio cosmético).
- **Estado:** `tsc` limpio, vitest 586/586, plugin compilado (0 advertencias) en el bundle, todo lo de arriba probado
  en vivo salvo el manifiesto en Claude Desktop y el desempate de puertos; pruebas en
  `proyecto/pruebas/tuberias/loteo-tuberias-pruebas-2.dwg` (copia; borrar al terminar).

## 11-25 noche (2026) — segunda tanda de agentes: semanas 4 y 5 + bugs (v1.2.4)

- **Qué:** 4 agentes, integrados y probados en vivo en 2026 (tabla «Integración de la segunda tanda» al final de
  `proyecto/auditoria/2026-11-24/pruebas-en-vivo.md`):
  - **Láminas** (`civil3d_plan_production`): `plan_profile_sheets_create` (serie planta + perfil por tramos, planta
    girada al eje, rótulo con marcadores, `.dwt`), `layout_viewport_add`, `layout_title_block`, `layout_get`;
    `sheet_publish_pdf` respeta `paperSize`/`plotStyleTable`; sin API para view frames / Create Sheets / sheet sets.
    Detalle: [`proyecto/semana4-laminas.md`](proyecto/semana4-laminas.md).
  - **Estilos 2** (`civil3d_standards`): `band_style_*`, `band_set_*`, `label_set_*` (en perfil emulado: la API no aplica
    conjuntos), estado arrastrado/líder/borde, `decimalSeparator` (`AP`↔`AC`); `style_create/edit` devuelven solo cambios.
    Detalle: sección 5 de [`proyecto/semana4-estilos.md`](proyecto/semana4-estilos.md).
  - **Bugs:** `get_section_data` descarta puntos fuera de la superficie (`noData`, `pointsOutsideSource`); `civil3d.ps1`
    cierra «Recuperación del dibujo» y no dice «listo» si queda un diálogo; `health` con `hostIdle`/`modalDialogs`;
    `assembly get` espejado (`Subassembly.Run`); `civil3d_batch` completa `action`; códigos `APPROVAL_REQUIRED/INVALID`;
    undo de operaciones del plugin solo experimental (`CIVIL3D_MCP_UNDO_GROUPS=true`). Detalle:
    `proyecto/auditoria/2026-11-24/cambios-2/bugs-en-vivo.md`.
  - **Agente Civil 2** (ya en la entrada 11-24/25): red de tuberías simulada, etiquetado de un dibujo de HMK con estilos
    ITZA, ensayo general de una calle ficticia; arreglos de tuberías e hidrología.
- **Al integrar:** `size_network` tomaba la pendiente (fracción) como % (elegía 450 mm en vez de ~200);
  `automate_profile_view` ahora agrega los caños a la vista (`addPipeNetworkToProfileView`). En vivo salieron 3 más:
  `get_section_data` leía `CorridorSurfaceId` en secciones que no son de corredor (excepción), `sheet_publish_pdf` a
  una carpeta inexistente daba `ePageCancelled` (ahora la crea), y `title` de banda no cambiaba el título visible
  (ahora también edita la etiqueta del título; sin reprobar). Todos arreglados.
- **Estado:** `tsc` limpio, vitest 586/586 (también strict), plugin 2026/2027 en el bundle, kit **1.2.4**
  ([`proyecto/kit/VERSIONES.md`](proyecto/kit/VERSIONES.md)). `build-kit.ps1` frena si el zip de la versión ya existe.
- **Kit 1.2.4 probado desde el zip (sin la interfaz de Claude Desktop):** zip en carpeta limpia → bundle del kit en
  `%APPDATA%\Autodesk\ApplicationPlugins` (Civil 3D carga 1.2.4.0) → servidor del `.mcpb` arrancado solo con un cliente
  MCP (35 tools, lecturas y una escritura por `civil3d_batch` con una aprobación). Quedó instalado el bundle del kit (la
  próxima `civil3d.ps1 -Compilar` lo pisa). Detalle en `proyecto/kit/VERSIONES.md`.
- **Pendiente:** `unsavedChanges` en `drawing info` tras guardar (cosmético); manifiesto del `.mcpb` lista solo 4 tools; crear cuencas y acumular caudales; conectar
  y nombrar piezas de redes a presión; etiquetas de perfil por acción; probar el kit desde cero y los permisos en Claude
  Desktop; plantilla de lámina y casos reales de ITZA (los prueba Joaquín).

## 11-25 (2026) — Semana 4: crear, editar e importar estilos (primera tanda)

- **Qué:** `civil3d_standards` suma `style_create` (copia un estilo de objeto con `CopyAsSibling` y le aplica
  ediciones de visualización), `style_edit` (color, grosor, tipo y escala de línea, capa y visibilidad por vista y
  componente; `createLayers` opcional) y `style_import` (estilos de objeto o de etiqueta desde otro `.dwg`/`.dwt`
  con `StyleBase.ExportTo` desde una base lateral; `conflict` skip/overwrite/rename). `style_get` trae `display`
  completo; `objectType` suma `parcel`, `feature_line`, `sample_line`, `profile_view`, `section_view`.
  `label_style_create/edit`: 18 tipos de etiqueta más (superficie, eje, perfil, punto, generales), `color`/`lineweight`
  en textos y líneas, `addComponents`/`removeComponents`, `layer` y `textStyle` del estilo. Archivo nuevo
  `StyleEditCommands.cs`; cambios en `LabelStyleCommands.cs`, `LabelBatchCommands.cs`, `StyleCommands.cs`,
  `CommandDispatcher.cs`, `standardsDomain.ts`; tests `tests/style_editing.test.ts`.
- **Por qué:** pedido principal de Joaco el 11-05 («horas y horas solo en etiquetas»). Qué permite la API y qué no,
  con firmas verificadas en la metadata: [`proyecto/semana4-estilos.md`](proyecto/semana4-estilos.md).
- **Estado:** compila (0 errores), `tsc` limpio, vitest 50 archivos / 549 tests. **Sin probar en vivo** (lista de
  pruebas en la sección 4 de `semana4-estilos.md`).

---

## 11-24/25 (2026) — auditoría de cierre de semanas 1 y 2 + 4 tandas de arreglos (v1.2.2)

- **Qué:** 7 agentes auditaron el código (165+ hallazgos), otros 7 implementaron las 4 tandas (A solo TS, B robustez del
  plugin, C build/versiones, D funcionalidad) y 7 re-auditaron. Detalle por dominio, sin duplicarlo acá:
  plan [`proyecto/auditoria/2026-11-24/README.md`](proyecto/auditoria/2026-11-24/README.md), registros en `cambios/`,
  re-auditoría en `reauditoria/`, pruebas en vivo en `pruebas-en-vivo.md`.
- **Lo principal:** huella de aprobación sobre parámetros normalizados + aviso de claves desconocidas (`CIVIL3D_STRICT_PARAMS`
  existe; desde el 11-25 ya no rompe las rutas de `orchestrate`); JSON compacto; estilo inexistente → error con
  disponibles; redondeo global a 6 decimales; errores con tipo; ~30 acciones nuevas (superficies: límites/quiebres desde
  entidades, superficie de volumen con factores, pegar/subir/renombrar; perfiles: curva vertical por PVI, eje con radios
  por PI, bandas; corredores: bordes/quiebres/voladizo en superficies, `style_set`, `baseline_add/delete`,
  `feature_lines_export`, `rebuild:false`; secciones: catálogo de subensamblajes, material lists y volúmenes);
  `civil3d.ps1 -Version 2026|2027` compila las dos DLL antes de cerrar Civil 3D.
- **Arreglado en las pruebas en vivo (11-25):** `material_list_create` (CutFill no acepta superficies Base/Compare → default
  `Earthwork`) y `extract_contours` (la API arrancaba en la cota mínima y nunca había maestras → `ExtractContours(low, high, interval)`).
- **Estado:** `tsc` limpio, vitest 556/556, plugin 2026 y 2027 compilan y están en el bundle. Probado en vivo en 2026: ver
  `pruebas-en-vivo.md` (todo ✅ salvo los dos arreglados). Sin probar en 2027.
- **Cierre limpio de Civil 3D (11-25, probado en vivo):** cerrar la ventana preguntaba «¿Guardar cambios?» aunque el
  dibujo estuviera guardado (la pestaña queda con `*` recién abierta), el script forzaba a los 45 s y al reabrir salía
  «Recuperación del dibujo» (los dos había que cerrarlos a mano). Ahora el plugin tiene `quitApplication` (cierra los
  dibujos sin guardar y llama `Application.Quit()`) y `civil3d.ps1` lo manda primero por TCP; después de Quit la ventana
  se va en segundos pero `acad.exe` queda vivo sin ventana varios minutos, así que el script lo mata en ese punto (eso
  ya no dispara el aviso de recuperación). Cierre en ~6 s, sin cuadros. Si el plugin no responde, sigue el camino viejo.
- **Arreglos de la re-auditoría (11-25, probados en vivo en 2026):** los medios/altos y varios bajos baratos; registro por
  dominio en `proyecto/auditoria/2026-11-24/cambios-2/`, pruebas al final de `pruebas-en-vivo.md`. TS: `create_3dpolyline`
  conserva la Z (orden del `z.union`), orchestrate filtra las claves que la acción no acepta (`pickArgsForTool`: strict ya no
  rompe rutas), `workflow grading_surface_volume` solo `tin_volume` + factores, contrato separa `required-not-sent` de
  `optional-not-sent`, `alignment_editing.test.ts` sobre los schemas reales, `docs:generate` + limpieza de `docs/tools.md` y
  README. C#: `get_section_data` sin estaciones da solo el resumen (`maxSections`/`startIndex` para paginar) y `surfaces`
  inexistente da error; `material_list_create` exige fuentes muestreadas; corredores: `replaceBoundary` (default true,
  `removedBoundaries`), `rebuild:false` respetado en `surface_add/edit`, `unassignedTargets` solo de superficie; superficies:
  `delete`/`style_set`/`analysis_generate` permitidos sobre accesos directos, tope de muestras en `get_elevation_along`;
  perfiles: `EnsureCurvesFit` (solape de curvas, también por K) en `create_layout`/`edit_pvi`, rango de estaciones raw
  (`StartingStation + Length`); errores con listas acotadas («Nearest …; range …», `FormatAvailable`).
  **Encontrados en vivo:** `GetSectionSources()` con el grupo en lectura tumba Civil 3D (`eNotOpenForWrite`) y el borde
  `extents` de superficie de corredor nunca anduvo (el setter de `BoundaryType` lanza). Ambos arreglados.
  `tsc` limpio, vitest 543/543 (también con strict).
- **Accesos directos por API (11-25, agente Civil, probado en vivo en 2026):** `data_shortcut_create` y
  `data_shortcut_create_reference` solo abrían el diálogo / devolvían `manual_step_required`. Ahora usan
  `Autodesk.Civil.DataShortcuts.DataShortcuts` (`AeccDataShortcutMgd.dll`, por reflexión porque no está en `C_References`):
  publicar = `SetWorkingFolder` + `CreateProjectFolder`/`SetCurrentProjectFolder` + `DataShortcutManager`
  (`SetSelectItemAtIndex` + `SaveDataShortcutManager`); referencia = `CreateReference(host, dwg fuente, nombre, tipo)`.
  `projectFolder` pasa por `FileBoundary` (export), `sourceFilePath` por import. Solo C# (`DataShortcutCommands.cs`), sin
  cambio de `src/`. Pruebas al final de `pruebas-en-vivo.md`. Al integrar, la reflexión se movió a
  `Civil3DCompatibility` (`InvokeDataShortcuts`, `GetDataShortcutsType`) para respetar `reflection_boundary.test.ts`.
- **Bajos de la re-auditoría (11-25, agente, sin probar en vivo):** 40 arreglos chicos en TS, C#, scripts y tests; tabla
  y lista de no hechos en [`cambios-2/bajos.md`](proyecto/auditoria/2026-11-24/cambios-2/bajos.md). Cambios visibles:
  `alignment get` da `angleDegrees` + `azimuthDegrees` (ya no `bearing`); `point list` sin `limit` devuelve 500 y pagina;
  `feature_line_get` tope de 1000 vértices; errores «… failed [CIVIL3D.X]: …» y código nuevo `FILE_IO_ERROR`; superficie
  de volumen como entrada de volúmenes → `INVALID_INPUT`.
- **Semana 3: `civil3d_batch` (11-25, agente, sin probar en vivo):** una aprobación para una lista de pasos (token atado a
  la lista entera y a la huella del dibujo al aprobar; los pasos del propio paquete pueden cambiar el dibujo; frena en el
  primer fallo y no deshace). Diseño en [`proyecto/semana3-aprobacion-por-paquete.md`](proyecto/semana3-aprobacion-por-paquete.md).
  `.claude/settings.json` del repo: todas las tools por nombre salvo `civil3d_request_approval` (pendiente: la config
  global con `"mcp__civil3d-mcp"` le gana; probar desde Claude Desktop).
- **Probado en vivo tras integrar (11-25 tarde):** estilos (`style_create`/`edit`/`import`, `label_style_edit`),
  `civil3d_batch` (3 pasos con 1 aprobación; corte en el medio bien reportado) y una muestra de los bajos: todo ✅
  (tabla al final de `pruebas-en-vivo.md`). **Kit 1.2.3** armado (versión subida desde 1.2.2; registro nuevo en
  [`proyecto/kit/VERSIONES.md`](proyecto/kit/VERSIONES.md)).
- **Tuberías, etiquetado y ensayo general (11-25 noche, agente Civil 2, probado en vivo en 2026; solo C#):**
  `check_interference` era un stub que siempre daba 0 → cálculo real (caños como cilindros por diámetro exterior,
  estructuras como cilindros verticales fondo–tapa; caño-caño, caño-estructura y contra superficie, con `gap` y punto);
  `add_many` serializa las estructuras después de los caños (`connectedPipes` y fondo reales); `get`/`get_pipe` dan
  `invertIn`/`invertOut` (antes `null` + nota); `pipe_network_lengths` y `pressure_network_lengths` rotulan Ø en mm/in
  (antes «Ø0mm»); `runoff_pipe_workflow` pasaba cfs como m³/s y mínimos imperiales en dibujos métricos; red a presión:
  `get` sin duplicados, `length`/`coverDepth`/material reales, errores con listas y piezas disponibles;
  `label_list_styles` con tipo desconocido da error con los tipos (antes `[]`); `create_sample_lines` con `interval`
  fallaba si el largo del eje no era redondo (`PointNotOnEntity`, clamp de la última progresiva). Nuevo
  `addPipeNetworkToProfileView` (sin ruta TS, sin probar). Archivos: `PipeNetworkCommands.cs`, `QuantityCommands.cs`,
  `HydrologyCommands.cs`, `PressureNetworkCommands.cs`, `LabelCommands.cs`, `SectionCommands.cs`, `ProfileEditCommands.cs`
  (`FindProfileViewByName` internal), `CommandDispatcher.cs`. Pruebas, pendientes de TS (`size_network` con pendiente en
  fracción como %) y huecos al final de `proyecto/auditoria/2026-11-24/pruebas-en-vivo.md`.
- **Pendiente:** mejoras chicas vistas en vivo (cada paso de `civil3d_batch` exige repetir `action` dentro de `parameters`;
  token inválido sale como `INTERNAL_ERROR`; `style_create/edit` devuelven el `display` entero); bugs del agente Civil (`get_section_data` inventa
  cotas fuera de la superficie, cuadro de «Recuperación del dibujo» que bloquea tras reabrir, `assembly get` sin espejar,
  `unsavedChanges` tras guardar); K mínimos DNV con Joaco. Diferido: unificar formatos de unidades (42 sitios).
- **Aprendido:** los subagentes en paralelo cortan por el límite de 5 h de uso (pasó 2 veces); se reanudan con
  SendMessage, pero para los arreglos que siguen conviene trabajar en una sola sesión.

## 11-20 (2026) — semana 2 del plan: corredores (EN CURSO)

Dibujo `proyecto/pruebas/corredores/calle3-semana2.dwg` (copia de la etapa 3 del loteo). Se armó **de
cero** una segunda calle «Calle 3B» (X=5160, 136,5 m, paralela a la Calle 3) sin tocar la original.

| Paso | Resultado |
|---|---|
| `alignment create` (2 puntos) | ✅ |
| `profile create_from_surface` (TN) | ✅ pendiente −1,2 % de 98,72 a 97,08 |
| `profile create_layout` con estación/cota/pendiente | ❌ crea el perfil **vacío** (ignora los parámetros); hubo que usar `add_pvi` ×2 → ✅ rasante 98,82 → 97,182 |
| `assembly create` + 8× `create_subassembly` del catálogo (BasicLane, BasicCurbAndGutter, BasicSidewalk, DaylightStandard; izquierda y derecha) | ✅ **modo 1 (elegir del catálogo)**; encadenado con `attachTo` (nombre autogenerado) + `attachPointIndex` |
| `corridor create` (Terreno Natural como objetivo) | ✅ 14 feature lines, 195 puntos / 336 triángulos (igual que la Calle 3) |
| `corridor surface_add` Top + Datum, `compute_volumes` | ✅ corte 242,1 / relleno 64,8 m³ |
| `corridor create` con el ensamblaje ya existente «Calle 15 m» | ✅ **modo 2 (usar uno del dibujo)** |

Fallas / límites vistos:
- ✅ 11-24: `create_subassembly` ignoraba `subassemblyName` (la acción solo leía `name` y zod lo descartaba; salía `Subassembly.<Clase>-<Lado>-<guid>`). Ahora `subassemblyName` es alias de `name` (`assemblyDomain.ts`); probado en vivo: `Carril` + `Both` → `Carril-Left`/`Carril-Right`. Pasar siempre `attachTo`: con dos carriles, `attachPointIndex` solo es ambiguo.
- 11-24, solo prueba (sin cambios de código): `corridor region_edit`/`region_add` (con `targetSurface`)/`region_delete`
  ✅ en vivo. Estilos del corredor: solo lectura (`standards style_list`/`style_get`); `style_get` vuelca propiedades
  .NET genéricas; no hay asignación de estilo ni estilos de código → pendiente (Semana 4).
- ✅ 11-24: `assembly get` volcaba en `parameters` ~90 propiedades .NET genéricas (`IsWriteEnabled`, `ColorIndex`…)
  y ningún parámetro real. Ahora devuelve solo `ParamsDouble/Long/Bool/String` (mismas claves que `create_subassembly`
  y `edit`) — `AssemblyCreationCommands.cs`. Probado en vivo: BasicLane → `Depth`, `Slope`, `Width`, `Side`, `Version`.
- ✅ 11-24: `create_layout` creaba el perfil vacío (no aceptaba geometría; lo que se mandaba se descartaba). Nuevo
  `pvis: [{station, elevation}]` opcional (`profileDomain.ts` + `ProfileCommands.cs`): se cargan con `AddPVI` en la
  misma transacción; una estación fuera del alineamiento aborta sin crear nada. Probado en vivo: 3 PVI → `pviCount` 3,
  cota 101 / −1 % en 150; estación 250 en eje de 0–200 → error y sin perfil.
- `assembly get` vuelca ~60 propiedades de .NET por subensamblaje (miles de tokens); falta un modo resumido (solo nombre, lado y puntos).
- `profile add_pvi` pide `station` (el schema de `request_approval` rechaza `pviStation`).
- **Modo 3 (diseñar uno nuevo): sin probar** — no hay acción para listar el catálogo ni para importar un `.pkt` de Subassembly Composer; solo se parametrizan los del catálogo por `Key`.
- Falta: estilos de código/etiquetas del corredor y una calle real de ITZA.

### Arreglos de secciones y `target_mapping` (11-20, compilado; los de secciones probados en vivo)
- `section get_section_data`: ahora lee `Section.SectionPoints` de cada superficie muestreada
  (`surfaceName`, `offsets`, `elevations`) y acepta `surfaces` para filtrar. ✅ Estación 60 de la Calle 3B:
  terreno 98,12 / 98,00 / 97,88 a −15 / 0 / +15 (= plano a mano); corona del corredor 98,10 (= rasante 98,82 − 0,012·60).
  El nombre de la superficie del corredor sale como «Calle 3B Calle 3B - Top» (lo arma Civil 3D).
- `section create_sample_lines`: con `interval` ahora **incluye la estación final** (0…120 y 136,5). ✅
- `create_sample_lines`: el nombre de cada línea pasó de `SL-<est>` a `<grupo> <est>` porque Civil 3D exige
  nombres únicos en todo el dibujo: con `SL-<est>` un segundo grupo fallaba («Sample line name should not duplicate»). ✅
- `corridor target_mapping_set`: nuevo campo opcional `subassemblyName` en cada target (coincide por
  texto, p. ej. `"Left"` o `"Daylight*-Right"`); sin él sigue aplicando a todos.
  11-20: `target_mapping_get` ya devuelve `subassemblyName` (plugin OK), pero el set falla con «Approval token
  does not match»: el schema de `targets` en `corridorDomain.ts` (~línea 267, tool `civil3d_corridor`) y el del
  tool suelto (~línea 670) **no declaran `subassemblyName`**, zod lo descarta y la huella del token cambia
  (solo el schema de ~línea 155 lo tiene, pero no es el que valida). 11-24: agregado en los dos schemas;
  probado en vivo en `calle3-semana2.dwg`: `Talud-Left` → `Calle 3 - Top` aplicó solo a ese lado
  (`Talud-Right` siguió en `Terreno Natural`) y se revirtió. ✅
- `scripts/civil3d.ps1 -Compilar`: la primera vez que se cierra Civil 3D con ventana el script dice
  «acad.exe sigue vivo» y aborta, aunque el proceso muere unos segundos después; basta repetir el comando. 11-24: el cierre forzado
  ahora sondea `Get-Process acad` cada 2 s (hasta 600 s) y mata cualquier `acad` que siga vivo, en vez de esperar
  solo a los procesos del principio. Probado 1 vez con dibujo sin guardar: cerró a la primera (47 s). ✅ (confirmar)

### Secciones y `target_mapping` (mismo día, dibujo de arriba)

| Acción | Resultado |
|---|---|
| `section create_sample_lines` (cada 20 m, ±15 m, grupo «SL Calle 3B») | ✅ 7 líneas (0–120). ⚠️ **falta la de la estación final** (136,5): el bucle `station <= EndingStation` en `SectionCommands.cs` solo suma `interval`, nunca agrega el final. Hay que pasar `stations` a mano |
| `section list_sample_lines`, `view_list` | ✅ |
| `section get_section_data` | ❌ devuelve `surfaces: []` fijo (`SectionCommands.cs:158` no lee nada); `includeElevations` y `surfaces` ignorados |
| `section view_create` | ✅ 7 vistas, estilo «Land Desktop Sections» (el estilo por defecto; no se miró el dibujo, solo se listó) |
| `corridor target_mapping_get` | ✅ lista `TargetDTM` de cada talud con superficie asignada |
| `corridor target_mapping_set` (`Terreno Natural` → `Calle 3 - Top` y vuelta) | ✅ reconstruye solo; el corte pasó de 242,1 a 753,0 m³ y al revertir volvió a 242,1 exacto. ⚠️ aplica a **ambos lados** (mismo `parameterName` en los dos taludes): no se puede apuntar uno solo |
| `section` sobre superficie del corredor | ⚠️ las líneas muestrean solo `Terreno Natural` + `Calle 3B - Top`; no hay forma de pedir secciones del ensamblaje (código por código) |

---

## 11-16 (2026) — semana 1 del plan: superficies + ciclo de Civil 3D automatizado

### `civil3d_drawing new` ya no cuelga el plugin sin dibujo abierto
- **Problema:** con Civil 3D en la pestaña «Inicio», `NewDrawingAsync` usaba
  `ExecuteInCommandContextAsync`, cuyo callback nunca corre sin documento: la operación quedaba «en
  curso» para siempre, bloqueaba la cola (todo lo siguiente daba timeout) y hubo que matar Civil 3D.
- **Fix:** nueva `CivilExecution.RunInApplicationContextAsync` (serializada + `Application.Idle`);
  `NewDrawingAsync` crea el documento ahí. Se borró `ExecuteInCommandContextAsync` (era su único uso).
- **Estado:** probado en vivo con un dibujo abierto ✅ y desde «Inicio» sin dibujo ✅ (crea
  `Dibujo1.dwg` métrico, el plugin sigue respondiendo). ⚠️ En el dibujo nuevo sin guardar, `info` y
  `new` devuelven como `filePath` la ruta de la **plantilla** `.dwt` (`Database.Filename`): un
  `save` sin `saveAs` podría escribir sobre la plantilla. Sin probar; usar siempre `saveAs`.

### `scripts/civil3d.ps1`: abrir, cerrar y recompilar sin pasos a mano
- `-Abrir [-Dibujo x.dwg]` abre Civil 3D 2026 métrico en español (dibujo nuevo con la plantilla
  métrica, o el `.dwg` dado) y espera a que el plugin escuche en 8080; `-Cerrar` mata `acad.exe`;
  `-Compilar [-Ts] [-Abrir]` cierra, compila, copia la DLL al bundle de autocarga y reabre.
- El plugin carga solo desde `%APPDATA%\Autodesk\ApplicationPlugins\CivilMcpItza.bundle` (instalado
  por el kit del 10-19): ya no hace falta `NETLOAD`. El script agrega la carpeta del bundle a
  `TRUSTEDPATHS` de los perfiles C3D (con Civil 3D cerrado) para que la DLL recompilada, sin firma,
  no dispare el diálogo «Archivo ejecutable no firmado».
- `-Cerrar` primero pide cierre normal (`CloseMainWindow`, espera 45 s) y solo si no cierra lo mata
  (espera hasta 600 s): matar `acad.exe` tardaba 1–4 min (volcado de error) y al reabrir sale el
  aviso «Recuperación del dibujo» (cerrarlo; el dibujo ya estaba guardado).
- **Estado:** `-Compilar -Ts -Abrir -Dibujo` probado ✅; `TRUSTEDPATHS` escrito en los dos perfiles ✅
  (sin diálogo de DLL sin firma en la reapertura siguiente).

### Prueba de superficies (dibujo `proyecto/pruebas/superficies/superficies-semana1.dwg`)
Datos: los 35 puntos de `pruebas/loteo/puntos-relevamiento.csv` (un plano: z = 100 − 0,008·ΔE − 0,012·ΔN)
y una superficie «Diseño» (plataforma a 98,00 en E 5040–5200 / N 10040–10120). Resultados verificables
a mano porque el terreno es un plano.

| Acción | Resultado |
|---|---|
| `point import` (PNEZD, grupo) | ✅ 35 puntos, E/N bien |
| `surface create` + `add_points` | ✅ TIN 48 triángulos, 38.400 m² (igual que etapa 1). ⚠️ queda en capa `0` |
| `get`, `get_statistics`, `get_elevation` | ✅ cota (5100; 10100) = 98,00 exacta |
| `get_elevation_along` | ⚠️ solo devuelve los vértices dados; ignora `stepDistance` |
| `sample_elevations` | ❌ inutilizable: pide `method` = grid/points/transect pero el schema público solo acepta los métodos de volumen |
| `extract_contours`, `contour_interval_set` | ✅ 8 curvas cada 0,5 m. `extract_contours` escribe sin pedir aprobación |
| `add_breakline`, `add_boundary` (outer) | ✅ «Diseño»: 2 triángulos, 12.800 m² |
| `compute_volume` / `volume_calculate` | ✅ desmonte 2.976, terraplén 1.952, neto −1.024 m³ = cálculo a mano (convención base = TN OK) |
| `volume_by_region` | ✅ 2.671 / 111 m³ = cálculo a mano |
| `volume_report` | ⚠️ cifras bien, texto mal: «Fill exceeds cut» cuando sobra desmonte (en inglés, como todo el plugin) |
| `comparison_workflow` | ✅ (`elevationDeltaMin`/`Max` = diferencia de mínimos / de máximos; no es un error) |
| `drainage_workflow` | ✅ caudal racional 0,427 m³/s correcto; el recorrido llega al punto bajo (pasos angulares discretos) |
| `analyze_slope` / `_elevation` / `_directions` | ❌ solo leen un análisis existente; no lo generan |
| `watershed_add` | ❌ no crea cuencas («may require manual configuration») |
| Etiquetas de superficie | ❌ no hay (`label_add` no tiene `kind` de superficie) |
| Cambiar estilo de una superficie existente | ❌ no hay acción (solo `style` al crear) |
| Agregar **grupo de puntos** a la superficie | ❌ no hay (solo coordenadas: la superficie no queda vinculada a los puntos) |
| Nube de puntos (`.las`, ReCap) | ❌ no hay ninguna acción |
| `create_from_dem` | sin probar (falta un DEM de prueba) |

`contour_interval_set` cambia el **estilo** de la superficie, que es compartido: afecta a todas las
superficies con ese estilo.

### Tanda de arreglos de superficies (mismo día; probada en vivo sobre el dibujo de arriba)
Métodos verificados antes en la metadata de `AeccDbMgd.dll` 2026. Código nuevo en
`SurfaceItzaCommands.cs` (partial de `SurfaceCommands`) y `LasReader.cs`.

| Acción | Qué hace | Prueba |
|---|---|---|
| `add_point_group` (nueva) | `PointGroupsDefinition.AddPointGroup`: la superficie queda vinculada al grupo | ✅ «TN grupo» + «Relevamiento»: 35 puntos, 48 triángulos (= TN) |
| `style_set` (nueva) | cambia el estilo; si no existe, error con la lista de estilos (sin caer a otro) | ✅ ambos casos. No pide aprobación |
| `analysis_generate` (nueva) | genera rangos de cotas (m), pendientes (entrada en %) u orientaciones (entrada en grados); rampa verde→rojo | ✅ los tres. Pendiente del plano 0,01442 = √(0,008²+0,012²): Civil 3D la guarda como relación; 1 % → 0,01 ✅. Los rangos se devuelven en unidades guardadas (relación / radianes) |
| `label_add` (nueva) | etiquetas de superficie: `spot_elevation`, `slope`, `slope_two_point` (pares), `contour` (línea, o varias con `interval`); `labelStyle` opcional estricto | ✅ 2 cotas, 1 pendiente, 1 de 2 puntos, 1 línea de curvas, 16 líneas con `interval` 50 |
| `create_from_las` (nueva) + job `surface_las_import` | lee el `.las` directo (no hay API de nube de puntos en .NET ni COM), filtra clases (por defecto 2 = suelo), raleo en grilla (media o mínimo) y crea la TIN. Sin LAZ | ✅ `sintetico.las` (14.072 pts: suelo/vegetación/edificio): solo clase 2, 2.501 vértices a 4 m, cota bajo el edificio 98,222 vs 98,22 del plano. Job sin probar |
| `get_elevation_along` | `stepDistance` densifica; devuelve progresiva y cota (nula fuera de la superficie) | ✅ cada 25 m: 98,8 → 98,0 |
| `sample_elevations` | el schema público acepta grid/points/transect | ✅ transecta 100 → 98,08 |
| `create` / `create_from_dem` | capa por defecto = la de «TinSurface» en la configuración del dibujo | ✅ `C-TOPO` (antes `0`) |
| `volume_report` | signo del balance | ✅ «Cut exceeds fill by 1024» |
| `watershed_add` | ahora error `NOT_SUPPORTED` (la API no calcula cuencas) con la cantidad de cuencas existentes; sin aprobación | ✅ |

Además: `npx vitest run` falla en los 40 archivos («Cannot read properties of undefined (reading
'config')», también en tests no tocados; pasaban el 10-13; probablemente Node 24). `tsc --noEmit` limpio.

## 10-26 (2026) — multiversión Civil 3D 2026 + 2027 (EN CURSO, sin código todavía)

- **Estado 11-20:** Civil 3D 2027 instalado en esta PC (`C:\Program Files\Autodesk\AutoCAD 2027\`,
  lado a lado con la 2026, que sigue intacta). El instalador web de Autodesk no arrancaba solo antes;
  lanzado desde Claude funcionó. Sigue sin .NET 10 SDK (solo 8.0.425) y sin `C_References\2027\`.
  Dos caminos: (1) **una sola DLL .NET 8** para ambas, ampliando `SeriesMax` del bundle a R26.0 (lo
  más barato; solo falla si Autodesk cambió algo que usa el plugin); (2) **dos DLL** (net8 + net10,
  cada una contra sus referencias; lo más seguro, pero con SDK .NET 10 y dos compilaciones).
  Recomendación: probar primero el 1 en el 2027 de esta PC y pasar al 2 solo si falla.

- **Segundo barrido en 2027 (11-20, DLL con los fixes):** OK `check_surface`/`check_alignment` (4 triángulos, largos 60/62,83/60), `qc generate_report` (5 chequeos; `outputPath` debe estar dentro de las raíces permitidas, no sirve el scratchpad), `label_add_many` (áreas de parcela), `label_style_create`, layout + `layout_add_entities` + `sheet_publish_pdf` (PDF válido), superelevación `get`/`report`, `sight_distance calculate`, `slope_analysis`, detención `basin_size_calculate`, `cost_estimation`. No soportado en ninguna versión (no es regresión): `grading group_create` (la API .NET no expone `GradingGroup`, solo el tipo interno), `sheet_set_create` y `detention stage_storage` (el plugin lo declara sin API gestionada). Sin probar: `create_from_dem` (falta un archivo DEM), `label_add` suelto (pide `objectType`/`objectName`/`labelType`) y grading por criterios.
- **Decisión 11-20: una DLL por versión** (2026 = .NET 8 contra `C_References`; 2027 = .NET 10 contra `C_References\2027`, copiada de `AutoCAD 2027\`, `ACA\`, `C3D\`; fuera de git). SDK .NET 10.0.404 instalado. Hecho y verificado en vivo: `.csproj` con propiedad `PluginTfm` (default `net8.0-windows`) y `Compile Remove="obj/**"`; el build de 2027 usa `-p:PluginTfm=net10.0-windows -p:Civil3DReferencesPath=../C_References/2027 -p:BaseIntermediateOutputPath=../obj-net10/` (`obj-*/` en `.gitignore`); `PackageContents.xml` con un bloque por versión (`Contents\2026\`, `Contents\2027\`, R25.1 / R26.0); `build-kit.ps1` compila las dos; `civil3d.ps1` copia a `Contents\2026`. Civil 3D 2027 corre sobre .NET 10.0.15 y carga `Contents\2027\Civil3DMcpPlugin.dll`. `TRUSTEDPATHS` de 2027 (`HKCU\...\R26.0\ACAD-A100:40A\Profiles\<<C3D_Metric>>` e `<<C3D_Imperial>>`) con las dos carpetas del bundle: así no sale el cartel «Archivo ejecutable no firmado» tras cada compilación. Otros carteles de Autodesk (asociación DWG → «No asociar»; «Profile MFE» → completar y Guardar) se cierran una vez. Cerrar 2027 a la fuerza evita el «¿Guardar cambios?».
- **Fix en 2027:** `civil3d_pipe get/list` fallaban con «Retrieve attribute failed»: en 2027 `Network.StyleName`, `ReferenceSurfaceId`, `ReferenceAlignmentId` y `PartsListId` lanzan `CivilException` si el atributo no está asignado. Ahora `PipeNetworkCommands` los lee con `SafeStyleName`/`SafeObjectId` (devuelven null). Verificado en vivo en 2027. **Probado en 2026 (11-20, `civil3d.ps1 -Compilar -Abrir`):** el fix de redes funciona igual (`get`/`list` OK) y `check_surface` (0 triángulos con 4 reales) y `check_alignment` (longitud 0 en las entidades; `alignment get` también) fallan idéntico → son bugs previos del código, no de 2027 (lecturas por reflexión de `NumberOfTriangles` en `GetGeneralProperties` y de `Length` en la entidad). **Arreglados el 11-20:** `CivilObjectUtils.GetSurfaceTriangleCount` (triángulos desde `GetTinProperties()`, no `GetGeneralProperties()`) para `check_surface` y el QC consolidado, y `CivilObjectUtils.GetEntityLength` (si `Length` viene vacío usa `EndStation - StartStation`) para `check_alignment`, el QC consolidado y `alignment get`. Verificado en 2026: 4 triángulos, 0 hallazgos, entidades 60 / 62,83 / 60 m; la DLL de 2027 se recompiló y copió al bundle y al kit, sin probar en vivo en 2027. **Kit 11-20:** `build-kit.ps1` genera `dist\kit\civil3D-mcp-itza-kit-1.2.1.zip` con `Contents\2026\` (net8) y `Contents\2027\` (net10) + el `.mcpb`; textos del manifiesto y README de Claude Desktop dicen «2026 o 2027». Correrlo desde bash (`powershell.exe -File scripts/build-kit.ps1`): en la consola de PowerShell 5.1 el `npm warn` se toma como error. Pendiente: probar el kit instalado en una PC limpia (la de Joaquín) (`docs/DEPLOYMENT.md` ya está al día con 2026/2027; corregido en la auditoría 11-24).
- **`detention stage_storage` implementado (11-20):** antes daba error («la API .NET no expone el área inundada a una cota»). Ahora `DetentionCommands.CalculateDetentionStageStorageAsync` lee los triángulos del TIN (`TinSurface.Triangles`, `Vertex1..3.Location`, `IsVisible`) y, por cada cota, recorta cada triángulo contra el plano z = cota: área exacta; el volumen acumulado integra el área exacta (A(z) es cuadrática por tramo → Simpson exacto), no promedia extremos. Respuesta: `table` con `elevation`/`area`/`incrementalVolume`/`cumulativeVolume`, `totalStorage`, `connectivity`, `notes`. **Zonas no conectadas:** sin `seedPoint` cuenta todo lo que esté bajo la cota (incluye bolsones aparte; queda avisado en `notes`); con `seedPoint {x, y}` (nuevo, en `detentionDomain.ts`) cuenta solo la región conectada a ese punto por aristas inundadas (arista con algún tramo bajo la cota). Si el punto está más alto que la cota, área 0. **Descarga (SI, m y m³/s, g = 9,81):** si se pasa `outletDiameter` (m, orificio: Q = Cd·A·√(2gH), H sobre el centro = fondo + D/2, Cd 0,6) o `weirLength` con `outletType: weir` (m, vertedero: Q = C·L·H^1,5, cresta en `bottomElevation`, C 1,84; antes el default era 3,33 imperial), cada fila suma `discharge`; `riser` y sin diámetro/largo → sin columna y una nota lo avisa. Verificado en 2027 contra cálculo a mano (orificio D=0,2 m a cota 10: 0,2627; vertedero L=2 m: 116,372); falta repetir en 2026 (misma DLL de código, se despliega en la tarea 2). Verificado en **2026 y 2027**: pozo piramidal 20×20 m, esquinas z=10, centro z=0 → área 25/100/225/400 m² y volumen 20,833/166,667/562,5/1333,333 m³ (analítico 4h² y 4h³/3, exacto); `compute_volume` contra un plano a z=10 da 1333,333 m³; superficie de dos pozos separados por una cresta → con `seedPoint` 100 m² a cota 5 y 1333,333 m³ a cota 10, sin él 200 m² y 2666,667 m³.
- **Grading (11-20): `group_create` NO es viable por COM ni .NET.** Metadata verificada (no prueba y error) en `AeccDbMgd.dll` y `Autodesk.AECC.Interop.{Land,Roadway,Pipe,Survey,UiLand}.dll` de 2026 y 2027: no hay tipo `GradingGroup` gestionado ni COM (`IAeccSite` solo tiene Parcels/ParcelSegments/Alignments/FeatureLines; `Interop.Land` solo trae `IAeccGradingStyle(s)` y `IAeccSettings*Grading*`, que son configuración de comandos). Existe `Grading` en .NET pero sin constructor público ni fábrica; el grupo nativo (`AeccDbGradingGroup`) solo se crea con el comando interactivo `AeccCreateGradingGroup` (también hay `AeccCreateGrading`, `AeccCreateGradingCriteriaSet`; son diálogos). Por eso todo el dominio por grupo (`group_list/get/delete/volume/surface_create`, `list/get/create/delete` de gradings) estaba construido sobre una propiedad `Site.GradingGroups` que no existe: nunca pudo funcionar. Cambios: `group_create` ahora responde un error explícito (antes «Add method not found»), `group_list` agrega una `note` (puede venir vacío aunque haya grupos). Sin inventar: crear gradings con criterio queda **pendiente**; solo sería posible manejando los diálogos de `AeccCreateGradingGroup`/`AeccCreateGrading` por línea de comandos, **Probado el 11-20 en 2026** (automatización COM externa: `Document.SendCommand("_AeccCreateGradingGroup ")` con un dibujo métrico nuevo, con y sin un site creado antes): el comando se acepta pero no abre ningún diálogo (revisadas todas las ventanas de `acad.exe`, visibles y ocultas), no pide nada en la línea de comandos y deja a Civil 3D rechazando las llamadas COM (`RPC_E_CALL_REJECTED`) hasta cerrarlo a la fuerza. Probablemente solo funciona desde la barra «Grading Creation Tools». Descartado como vía automatizable.
  **`criteria_list` arreglado:** buscaba `civilDoc.GradingCriteriaSets` (no existe). Los criterios están en `civilDoc.Styles.GradingCriteriaSets` (`StylesRoot`), y cada `GradingCriteriaSet` los lista con `GradingCriteriaIds()` (nuevo helper `EnumerateGradingCriteria`; también lo usa `FindGradingCriteriaId`). La plantilla métrica trae un set «Basic Set» con 4 criterios: Grade to Distance / Elevation / Relative Elevation / Surface. Crear sets/criterios es viable por .NET (`GradingCriteriaSetCollection.Add`, `GradingCriteriaSet.AddCriteria`), no implementado. Verificado en 2026 y 2027 (`criteria_list` 4 criterios; `group_create` error nuevo solo probado en 2026, en 2027 es el mismo código). Kit reconstruido el 11-20 con estas DLL (`dist\kit\civil3D-mcp-itza-kit-1.2.1.zip`).
- **Vitest arreglado (11-20):** `npx vitest run` fallaba en los 40 archivos con `Cannot read properties of undefined (reading 'config')` (hasta un test trivial). Causa: el directorio de trabajo con la unidad en minúscula (`c:\Users\...`, como lo abre VS Code / Git Bash) hace que vitest cargue dos copias de `@vitest/runner` y el runner queda sin inicializar. **Correr desde un shell con `cd C:\Users\santi\Documents\GitHub\civil3D-mcp-itza` (C mayúscula):** pasan 472 de 473. El que falla es `security_boundary.test.ts > keeps generated artifact writes behind FileBoundary`: marca `LasReader.cs:40` (`new FileStream` de lectura; viene del trabajo de LAS en `SurfaceItzaCommands`/`LasReader`, no de esta tarea). Pendiente: leer el LAS por `FileBoundary` o ajustar el patrón del test a solo escrituras.
- **Por qué:** Joaquín avisó que en ITZA usan **Civil 3D 2027**. El kit 1.2.1 (10-19) solo sirve para
  2026 (DLL compilada contra 2026 y bundle con `SeriesMin/Max="R25.1"`): en 2027 el bundle se ignora.
  Objetivo: **un solo kit que funcione en 2026 y 2027**.
- **Datos de 2027** (fuentes: blog.autodesk.io «AutoCAD 2027 SDK: what every plugin developer needs to
  know» y aps.autodesk.com «AutoCAD 2027 engine released»; sin verificar en la metadata todavía):
  serie **R26.0**, **.NET 10** → el plugin tiene que compilarse para `net10.0-windows` contra las DLL de
  2027 (2025/2026 son .NET 8). Autodesk avisa que cambiaron algunas clases/métodos → puede haber que
  adaptar código; se ve recién al compilar. Aparte, Autodesk actualiza 2025/2026 a .NET 10 en el lugar
  (fin de soporte de .NET 8: 10-11-2026); el plugin .NET 8 se cargó bien en el 2026 de Santi el 10-19.
- **Plan:**
  1. Santi instala Civil 3D 2027 en su PC (10-26, en descarga) → sacar las 6 DLL de referencia de
     `C:\Program Files\Autodesk\AutoCAD 2027\` (raíz, `ACA\`, `C3D\`; mismos nombres que para 2026) a
     `C_References\2027\` (fuera de git). Verificar en la metadata los métodos que usa el plugin.
  2. Instalar el **.NET 10 SDK** (hoy solo está el 8.0.425).
  3. Compilar el plugin dos veces: `net8.0-windows` + `C_References` (2026) y `net10.0-windows` +
     `C_References\2027` (el `.csproj` ya acepta `/p:Civil3DReferencesPath=`; falta el target net10).
  4. Bundle con `Contents\2026\` y `Contents\2027\`; `PackageContents.xml` con un bloque `Components`
     por versión (`R25.1` → 2026, `R26.0` → 2027). `build-kit.ps1` arma todo. El `.mcpb` es el mismo
     para las dos versiones (no depende de Civil 3D).
  5. Probar en vivo en los dos Civil 3D de Santi; recién ahí mandarle a Joaquín el kit nuevo y actualizar
     la guía (hoy dice «Civil 3D 2026»).
- **Ojo:** con 2026 y 2027 instalados en la misma PC, no abrir los dos a la vez con el plugin cargado
  (los dos querrían el puerto 8080).
- **Prueba 11-20 (camino 1) OK:** con `SeriesMax="R26.0"` en el `PackageContents.xml` del bundle instalado,
  la DLL .NET 8 (sin recompilar) cargó en Civil 3D 2027 y `civil3d_drawing info` respondió. En 2027 aparece un
  diálogo de seguridad «Archivo ejecutable no firmado» (elegir «Cargar siempre») y, la primera vez, otro de
  asociación DWG (omitir). Pruebas en vivo en 2027 (dibujo nuevo, sin guardar): `health`, superficie (create, add_points, estadísticas, elevación), alineamiento (create con curva, get: 182,83 m) y parcelas por COM (create_site, create_many: 2 × 600 m²) — todo OK. **Barrido completo 11-20 en 2027** (dibujo nuevo, sin guardar), lectura y escritura: OK perfil (EG desde superficie + layout), ensamblaje + 2 BasicLane, corredor (build, rebuild por job, superficie del corredor 94 triángulos, QC), líneas de muestreo (10) + vistas de sección (10), red de tuberías (add_many, HGL, hidráulica, QC, interferencias, QTO), red a presión (create/get), puntos COGO, polilínea, feature line, breakline, curvas de nivel, layout, hidrología (Tc, runoff, flow path, watershed, hidrograma), COGO, estilos, data shortcuts. **Fallas en 2027:** (1) `civil3d_pipe get`/`list` → `CivilException: Retrieve attribute failed` en `Network.StyleName` (`PipeNetworkCommands.ToPipeNetworkDetail`), incluso con red vacía; probable regresión de 2027, falta confirmar en 2026 y envolver en try. (2) `check_surface` informa 0 triángulos (con 4 reales). (3) `check_alignment` informa longitud 0 de las entidades (`Length` por reflexión; `alignment get` también da 0). `section get_section_data` es un stub del upstream (lista vacía), no es de 2027. Sin probar: sheet sets/PDF, etiquetas (`label_add`), grading groups, superelevación, DEM. Falta llevar
  `SeriesMax="R26.0"` al `build-kit.ps1`/bundle del repo. `scripts\civil3d.ps1` sigue fijo a 2026.

---

## 10-19 (2026) — kit de instalación (doble clic, sin compilar)

- **Por qué:** para que Joaquín (y otros de ITZA sin perfil de programador) instalen el MCP sin Git,
  .NET SDK, `C_References`, terminal ni acceso al repo (que sigue privado).
- **`packaging/civil3d-bundle/PackageContents.xml`** (nuevo): manifiesto de bundle de Autodesk
  (`Platform="Civil3D"`, `R25.1` = 2026, `LoadOnAutoCADStartup`). Copiado a
  `%APPDATA%\Autodesk\ApplicationPlugins\CivilMcpItza.bundle\`, Civil 3D carga el plugin solo al abrir
  (sin `NETLOAD`).
- **`scripts/build-kit.ps1` + `npm run kit`** (nuevo): compila el plugin directo a una carpeta temporal
  (`-o`, así no choca con el lock de `bin\` y Civil 3D puede quedar abierto), arma el bundle (frena si
  aparece alguna DLL que no sea la del plugin: las de Autodesk no se redistribuyen), corre `npm run build`
  + `npm run package:claude` y deja `dist\kit\civil3D-mcp-itza-kit-<versión>.zip` con
  `CivilMcpItza.bundle\` + `civil3d-mcp-itza-<versión>.mcpb`.
- **`packaging/claude-desktop/manifest.json`**: `display_name` → «Civil 3D MCP (ITZA)».
- `package-lock.json` regenerado con `npm install`: estaba desincronizado (`@emnapi/*`) y el `npm ci` del
  empaquetado del `.mcpb` fallaba.
- **Estado:** `npm run kit` OK (zip de 5,6 MB: `.mcpb` + bundle con solo la DLL del plugin). ✅ **Probado en
  vivo** (máquina de Santi): bundle copiado a `%APPDATA%\Autodesk\ApplicationPlugins`, Civil 3D abierto con
  el acceso directo «Civil 3D 2026 - Español Métrico» → **SECURELOAD pregunta** («Archivo ejecutable no
  firmado» → «Cargar siempre»); después el plugin se carga solo (`plugin.log`, puerto 8080, `drawing info`
  OK en metros). El servidor extraído del `.mcpb` arranca, lista 34 tools y `civil3d_health` da
  `connected: true`. ✅ **`.mcpb` instalado en Claude Desktop** (Santi, 10-19): no pide Node.js (Claude
  Desktop trae uno integrado); la ventana «Configurar» deja «Guardar» gris hasta cambiar algo (se cambió
  el puerto HTTP a `3001`, que además evita chocar con el MCP de Claude Code en el 3000); después hubo que
  **prender el interruptor** de la extensión. Pregunta en chat nuevo → respondió `Dibujo1.dwg`, métrico,
  vacío. Guía para usuarios: `proyecto/informes/GuiaInstalacion.pdf`.
- Ojo en la máquina de desarrollo: con el bundle instalado, **no** hacer además `NETLOAD` de la DLL de
  `bin\` (las dos pelean por el puerto 8080). Sacar el bundle de `ApplicationPlugins` para volver al flujo
  con `NETLOAD`.

---

## 10-13 (2026) — renombre a civil3D-mcp-itza

- Repo de GitHub renombrado por Santi: `SantiBargas/sacred-g-itza` → `SantiBargas/civil3D-mcp-itza`
  (GitHub redirige la URL vieja).
- `package.json` / `package-lock.json`: `name` y `bin` → `civil3d-mcp-itza` (npm no admite mayúsculas);
  `repository`/`bugs`/`homepage` → `SantiBargas/civil3D-mcp-itza`. `scripts/inspect-package.mjs` valida el
  `bin` nuevo (pasa). El servidor MCP sigue llamándose `civil3d-mcp` → las tools no cambian de nombre.
- ✅ **Hecho por Santi con la sesión de Claude Code cerrada** (el MCP corre desde la carpeta y la
  bloquea): carpeta local `Documents\GitHub\sacred-g-itza` → `Documents\GitHub\civil3D-mcp-itza`,
  `git remote set-url origin https://github.com/SantiBargas/civil3D-mcp-itza.git` y MCP re-registrado
  (scope user) con `...\civil3D-mcp-itza\scripts\claude-bootstrap-and-run.ps1`. **Verificado** en la
  sesión siguiente: la carpeta vieja no existe, `origin` apunta a la URL nueva y `claude mcp get
  civil3d-mcp` da «Connected» con la ruta nueva. `NETLOAD` desde ahora:
  `C:\Users\santi\Documents\GitHub\civil3D-mcp-itza\Civil3D-MCP-Plugin\bin\Release\net8.0-windows\Civil3DMcpPlugin.dll`.
  Los `obj\` con la ruta vieja se regeneran en la próxima compilación.

---

## 10-13 (2026) — etapa 6 (entregables: etiquetas y láminas)

Etapa nueva (pedido de Fabián, 10-09; HMK no la hizo): 4 láminas A3 del loteo con etiquetas nativas de
Civil 3D, rótulo genérico y PDF. Antes de programar se verificó todo en la metadata
(`AeccDbMgd`/`AcDbMgd`/`accoremgd` + `Autodesk.AECC.Interop.Land.dll`).

- **`civil3d_standards label_add_many` (nueva, `LabelBatchCommands.cs`):** etiquetas en lote con 1
  aprobación y 1 transacción, API tipada: `parcel_area` (`ParcelAreaLabel.Create`; si la parcela ya
  tiene etiqueta de área se le cambia el estilo en vez de apilar otra), `parcel_segment`
  (`ParcelSegmentLabel.Create(segmento, ratio, estiloLínea, estiloCurva)`; los segmentos se recorren
  por COM `AeccSite.ParcelSegments` porque .NET no los expone; una etiqueta por elemento, ratio al
  medio del elemento según largos acumulados), `pipe` (`PipeLabel.Create(caño, ratio, estilo)`),
  `structure` (`StructureLabel.Create(id, estilo, posición + offset)`). `layer` opcional para congelar
  por ventana gráfica.
- **`label_list_styles` arreglado para `pipe` y `structure`** (devolvía `[]`: nombres de colección
  adivinados) y nuevos `parcel_area`, `parcel_line`, `parcel_curve`: colecciones tipadas
  `Styles.LabelStyles.{Parcel,Pipe,Structure}LabelStyles`. También corrige el estilo que usaba
  `label_add` para caños/estructuras.
- **`civil3d_plan_production` (`LayoutCommands.cs`):** `layout_create` (lámina con
  `PlotSettingsValidator`: dispositivo, papel más cercano a ancho × alto en mm, escala 1:1; borra la
  ventana por defecto y crea ventanas gráficas a escala `1:N` — `CustomScale` = mm por unidad del
  dibujo / N — con capas congeladas por ventana), `layout_add_entities` (líneas, polilíneas, textos
  con alineación y tablas dibujadas como líneas + textos, en una lámina o en `Model`, 1 transacción),
  `layer_list`. **`sheet_publish_pdf` implementado** (antes devolvía error a propósito): `PlotEngine`
  en primer plano (`BACKGROUNDPLOT` 0 mientras dura), varias láminas en un solo PDF, y falla si el
  archivo no quedó escrito.
- **Estado:** compila (0 errores, 0 advertencias), 468/468 tests TS (`tests/sheets_labels.test.ts`,
  4 nuevos), `npm run build` OK.
- **Primera prueba en vivo (sobre `etapa6.dwg`):** ✅ `label_list_styles` (parcelas, caños, estructuras
  con nombre), ✅ `layer_list`, ✅ `label_add_many parcel_area` (85 en 1 llamada) y `pipe` (35 en 1
  llamada). Fallaron 3 cosas:
  1. `layout_create`: `SetClosestMediaName(420, 297, mm)` tira `eInvalidInput` en «DWG To PDF.pc3».
     **Fix:** el papel se elige por nombre canónico (lleva el tamaño: `…_(420.00_x_297.00_MM)`, se
     prefiere `full_bleed`; si solo existe girado se rota 90°) o por `media` explícito.
  2. `label_add_many parcel_segment`: `ParcelSegmentLabel.Create` rechazó el ratio («The ratio should be
     in the range [0, 0]») — el rango no es 0–1 a lo largo del segmento como se suponía. **Fix:** por COM,
     `AeccParcelSegment.SegmentLabels.Add(estiloLínea, estiloCurva, punto)` con el punto medio de cada
     elemento.
  3. `sheet_publish_pdf` sobre el `Layout1` de la plantilla: `eNonePlotDevice` (sin impresora). **Fix:**
     si la lámina no tiene dispositivo, se imprime con «DWG To PDF.pc3» en A3.
  - Agregados: `label_delete_many` (borra etiquetas por handle; valida todo antes de borrar) y
    `namePattern` (regex) en `label_add_many` — las 22 conexiones de sumidero (PS-xx, 3,5 m) quedaron
    etiquetadas y amontonadas, y para las estructuras hay que separar cámaras de sumideros.
  - Visto: después de crear las etiquetas de área, un segundo `parcel_area` sobre la misma parcela la
    restiliza (`restyled: 1`) — o sea que antes las parcelas no tenían etiqueta de área como objeto; el
    número que mostraban viene de otro lado (a confirmar en el PDF).
  - Segunda tanda compilada (0 errores), 469/469 tests, `npm run build` OK; **sin probar en vivo**.
- **Estilos de etiqueta propios (`LabelStyleCommands.cs`):** captura de Santi del espacio modelo tras
  la primera tanda: con los estilos de la plantilla (inglés, acres, «56.00m of 400 mm Concrete Pipe @
  2.00%») las etiquetas son ilegibles a 1:1000 — es el problema de etiquetas que marcó Fabián. Nuevas
  `civil3d_standards label_style_get` (componentes de un estilo con contenido/códigos de campo, altura,
  offsets, visibilidad) y `label_style_create` (`StyleBase.CopyAsSibling` + edición de los componentes
  de texto por nombre: `Text.Contents/Height/XOffset/YOffset/Angle/MaxWidth`, `General.Visible`; si un
  componente no existe, error con la lista y no se crea nada). Compilado (0 errores, 0 advertencias),
  470/470 tests, `npm run build` OK.
- **Segunda prueba en vivo — ✅ todo lo de la tanda 2:** `label_style_get` (los códigos de campo vienen
  localizados: `<[Área de parcela(Usq_m|P2|RN|AP|Sn|OF)]>`, `<[Talud de tubería(FP|…)]>`; alturas en
  unidades del dibujo = metros de papel, 0,0035 = 3,5 mm); `label_style_create` × 4 («ITZA Lote» vertical
  1,8 mm, «ITZA Superficie» 2,5 mm, «ITZA Caño» `P-n Ø L= i=`, «ITZA Cámara» nombre + tapa + fondo sin
  los caños conectados); `label_delete_many` (120 borradas en 1 llamada); `namePattern`; `layout_create`
  (A3 por nombre canónico, 1:1000, 31 capas congeladas en la ventana); `layout_add_entities` (77
  entidades: marco, norte, escala gráfica, notas, cuadro de balance y rótulo como tablas, 1 llamada);
  `sheet_publish_pdf` (PDF escrito y verificado). El nombre del campo de diámetro («Diámetro interior o
  anchura de tubería») se sacó de `C3D\Dynamo\es-ES\Civil3DNodes.xml`, no se adivinó.
- **Bug visto en el PDF de control:** las etiquetas no aparecían en la lámina — la ventana gráfica nueva
  queda con escala de anotación 1:1 y Civil 3D dibuja las etiquetas con esa escala (1,8 mm en el
  modelo). **Fix:** `layout_create` asigna la escala de anotación «1:N» (o `annotationScale` explícita;
  si no existe, una de razón 1/N; si tampoco, la crea) y nueva acción `layout_viewport_scale` para
  reescalar ventanas existentes. **TS:** el `kind` de la exposición no aceptaba `parcel_line`/
  `parcel_curve` (`label_style_*`) → unión de ambos. Compilado (0 errores), 471/471 tests, `npm run
  build` OK.
- **Tercera prueba en vivo:** ✅ `layout_viewport_scale` (la L1 pasó a escala de anotación 1:1000) y
  una lámina de prueba nueva con la escala desde `layout_create` → **las etiquetas aparecen**. ✅
  `label_add_many parcel_segment` por COM: 420 etiquetas en 1 llamada, todas en el punto medio exacto;
  ✅ estilo «ITZA Lado» (solo distancia, 1,5 mm, rumbo e indicador ocultos). Aprendido:
  - En la L1 seguían sin verse porque se congeló `C-PROP-TEXT`: **Civil 3D dibuja el texto de la
    etiqueta en la capa que fija el estilo**, no en la capa de la etiqueta (`ETIQ-*`). Para ocultar
    etiquetas por lámina hay que congelar las capas de texto de Civil 3D (`C-PROP-TEXT`, `C-STRM-*`).
  - Campo de diámetro: ni «Diámetro interior o anchura de tubería» (de Dynamo) ni 5 variantes se
    resuelven (sale el texto crudo). Falta el nombre real.
  - Cada lado compartido entre dos lotes existe dos veces (un polígono por lote en la etapa 2) → 192
    etiquetas duplicadas, borradas con `label_delete_many`.
  - La etiqueta de fondo (28,50, a mitad del lado) choca con la del lote (centrada). Un `yOffset` en el
    estilo del lote se aplica en el sistema del texto girado y empeora el choque (probado y revertido).
- **Cuarta tanda (compilada, 0 errores, 472/472 tests, `npm run build` OK; sin probar en vivo):**
  `parcel_segment` con `position` (0–1 a lo largo del lado; `positionMinLength` para aplicarlo solo a
  lados largos) y **descarte de lados duplicados** (mismo punto medio y largo → `duplicates`); la
  respuesta de `label_add_many` trae como máximo 50 ítems (`itemsOmitted`) — 420 ítems pasaban el
  límite de la respuesta MCP; `label_style_get` lee también componentes `TextForEach`/`ReferenceText`
  (para sacar de «Incoming Pipes» el nombre del campo de diámetro); `civil3d_plan_production
  layout_delete`.
- **Cuarta prueba en vivo:** ✅ `TextForEach` → el campo del caño conectado es «Anchura o diámetro
  interior de tubería conectada», y para el caño **«Anchura o diámetro interior de tubería»** (estilo
  «ITZA Colector», 13 etiquetas); ✅ `position`/`positionMinLength` + descarte de duplicados (228
  creadas, 192 duplicadas descartadas, 1 llamada); ✅ `itemsOmitted`; ✅ `layout_delete` (×2); ✅ L1, L2 y
  L3 creadas. **❌ Civil 3D se cerró solo** al crear la L4 con escala 1:1250 (sin excepción en el log):
  la escala de anotación «1:1250» no existía y `SetAnnotationScale` la creaba con
  `ObjectContextCollection.AddContext` dentro de la transacción. Se perdió lo hecho desde el último
  guardado (16:54). **Fix:** ya no se crean escalas; si falta, error con la lista de escalas disponibles
  y no se toca nada.
- **Quinta prueba en vivo — cierre de la etapa 6:** rehecho lo perdido sin problemas (guardando después
  de cada paso). **Segundo cierre de Civil 3D**, esta vez al *guardar* después de crear la L4 a 1:1250 —
  y ahí «1:1250» ya existía (no se creó nada), así que **la causa no es `AddContext`**: los dos cierres
  coinciden con una ventana a escala de anotación 1:1250 que muestra la vista de perfil. Causa de fondo
  sin aislar; a 1:1000 la L4 se creó, se exportó y se guardó sin problemas. Se deja el fix de no crear
  escalas (evita un camino riesgoso igual). Resultado: 4 láminas A3 (`L1 Loteo`, `L2 Pluvial`,
  `L3 Alumbrado y arbolado`, `L4 Perfil Calle 3`) y `loteo-prueba-sacredgitza-etapa6.pdf` (4 páginas).
- **Sexta tanda (pulido del PDF) — compilada y ✅ probada en vivo:** `civil3d_standards
  label_style_edit` (edita un estilo existente; **todas sus etiquetas se actualizan al instante**, sin
  recrearlas — es la operación que más ahorra en la práctica), `civil3d_plan_production
  layout_viewport_freeze` (congela/descongela capas en una lámina existente) y `assembly list` con
  `layers`. Con eso: **coma decimal** en los 5 estilos (`AC` en vez de `AP` en el formato del campo;
  verificado en el PDF: «3840,00 m²»), texto de lote a 1,4 mm, estilo «ITZA Descarga» (sin «F ??»),
  etiquetas de las cámaras del borde este reubicadas a la izquierda (`offsetX` −16, `offsetY` 3/9,5;
  quedan en «estado arrastrado», con línea de referencia y texto más grande — lo define el estilo). El
  ensamblaje está en la capa `0`, igual que la vista de perfil: congelar `0` vacía la L4 → se dejó
  visible y se rotuló «Sección tipo». Archivos movidos a `pruebas/loteo/mcpitza-loteo/` y
  `pruebas/loteo/hmk-loteo/`.
- **Siguen abiertos:** las bandas de la vista de perfil usan el estilo de la plantilla (inglés, punto
  decimal); falta una acción para mover una etiqueta existente; el «estado arrastrado» de las etiquetas
  no se configura desde las tools. Causa de los cierres de Civil 3D a 1:1250 sin aislar.
- **Pendientes vistos en el PDF de la primera versión (antes del pulido):** en L2 las etiquetas de las cámaras del borde este (x = 5241,5)
  quedan cortadas por la ventana y el cabezal D-1 muestra «F ??» (sin fondo); en L1 algunos «28,50»
  todavía rozan el texto del lote; en L4 se ve el ensamblaje (su capa no está entre las congeladas); no
  hay acción para mover una etiqueta ni para editar un estilo existente (hay que copiarlo).

---

## 10-13 (2026) — bloques (preparación de la etapa 5)

- **`civil3d_geometry`: acciones nuevas `block_define`, `block_insert_many`, `block_list`**
  (`BlockCommands.cs`). Motivo: el fork no tenía forma de insertar bloques (faltante vs. HMK anotado
  en Pendientes) y la etapa 5 del loteo (alumbrado y arbolado) los necesita. Se programó **solo lo
  genérico, sin decisiones de diseño**: la propuesta de la etapa 5 la hace una sesión nueva, sin el
  contexto de HMK.
  - `block_define`: crea la definición con círculos (`x`, `y`, `radius`) y líneas (`x1..y2`) alrededor
    del origen; la geometría va en la capa 0 (toma la capa de cada inserción). Se niega si el bloque
    ya existe (no lo pisa).
  - `block_insert_many`: inserta hasta 1000 referencias (`x`, `y`, `z?`, `rotation` en grados,
    `scale?`) en una capa (se crea si no existe) con **una aprobación y una transacción**; si un ítem
    falla se aborta todo y el error dice cuál.
  - `block_list`: definiciones con cantidad de inserciones por capa y, opcional, posiciones (para
    verificar vanos y distancias después de insertar).
  - API verificada en la metadata de `AcDbMgd.dll` (`BlockReference(Point3d, ObjectId)`, `Rotation`,
    `ScaleFactors`, `BlockTableRecord.GetBlockReferenceIds`, `Circle(Point3d, Vector3d, double)`).
- **Estado:** compila (0 errores), 464/464 tests TS (`tests/geometry_blocks.test.ts`). ✅ **Probado en
  vivo (10-13, etapa 5 del loteo, `loteo-prueba-sacredgitza-etapa5.dwg`):** no hizo falta recompilar
  (el plugin cargado ya las tenía). `block_define` de `COLUMNA-AP` y `ARBOL`; `block_insert_many` de 20
  columnas (con rotación) y 128 árboles, **1 aprobación y 1 llamada por tanda**; `block_list` devolvió
  20/128 por capa y las posiciones exactas.
- **Visto en vivo:** la huella del dibujo (`drawingFingerprint`) **no cambió** después de definir los
  bloques ni de insertar 148 referencias → un token pedido antes de esas escrituras seguiría válido
  después. Ver Pendientes.

---

## 10-13 (2026) — etapa 4 (red pluvial)

Sesión de la **etapa 4 del loteo** sobre `loteo-prueba-sacredgitza-etapa4.dwg` (copia de la 3). Primer uso
en vivo del dominio `civil3d_pipe`.

### `civil3d_pipe catalog_list` / `create`: listas de piezas sin nombre ni piezas

- **Bug (visto en vivo):** `catalog_list` devolvía 6 listas (3 repetidas), todas con `name: null` y
  `parts: []` → `create` nunca encontraba la lista de piezas por nombre.
- **Causas (verificadas en la metadata de `AeccDbMgd.dll`):** (1) `StyleBase` sobrescribe solo
  `set_Name`; el getter está en `Autodesk.Civil.DatabaseServices.DBObject`, así que por reflexión
  `GetProperty("Name")` encuentra la propiedad sin getter y `CivilObjectUtils.GetName` daba `null` en
  **todo estilo** (probable causa también del bug abierto de `civil3d_standards`); (2) se probaban 4
  nombres de colección adivinados y dos apuntaban a la misma (`PartsListSet`); (3) las piezas se
  buscaban en miembros que no existen (`PartFamilies`, `PipeFamilies`…).
- **Fix:** `GetName` lee `.Name` tipado si el objeto es un `Civil.DatabaseServices.DBObject`;
  `EnumeratePartsLists` recorre `CivilDocument.Styles.PartsListSet`; las piezas salen de
  `PartsList.GetPartFamilyIdsByDomain(Pipe|Structure)` + `PartFamily[i]`. `catalog_list` agrega
  `pipeParts` y `structureParts` (`parts` queda igual). **TS:** `size_network` elige solo entre
  `pipeParts` (antes podía elegir una cámara por el número del nombre) + 2 tests
  (`tests/pipe_size_network.test.ts`).
- **Estado:** compila (0 errores), 446/446 tests TS. **Probado en vivo ✅:** 3 listas (Storm Sewer,
  Sanitary Sewer, Estándar) con nombre, piezas separadas, sin duplicados; `create` de la red "Pluvial"
  con "Storm Sewer" funcionó.

### Primer armado de la red en vivo (13 cámaras + 12 caños con `add_structure`/`add_pipe`) — OK

- `add_structure` y `add_pipe` (con `startPoint`/`endPoint` = cota del **eje** del caño + estructuras)
  funcionaron a la primera; pendientes y elevaciones respetadas.

### Segunda tanda (compilada, 451/451 tests TS) — probada en vivo ✅ (13-10, salvo `size_network` y `get_structure_properties`)

- En vivo: cabezal "D-1 Descarga" creado con `name`; caño "P-13 Descarga" con `name`;
  `hydraulic_analysis` en métrico con caudal por tramo (capacidades 0,19–1,01 m³/s, velocidades
  1,4–2,8 m/s, cámaras con sus caños); `calculate_hgl` encontró la descarga y recorrió los 13 caños
  (0 sin alcanzar, 0 en carga). Detalle menor visto: en el cabezal informa `sumpElevation` −0,69 y
  `rimElevation` 95,506 (Civil 3D lo acomoda al caño; el sump no aplica a cabezales → debería ir `null`).

- **`add_structure` con cabezal (headwall):** fallaba con "The structure's type should be junction":
  se aplicaba siempre `RimToSumpHeight`, que solo admiten las cámaras. **Fix:** solo si
  `PartType == StructJunction`.
- **`add_structure` / `add_pipe`:** parámetro opcional `name` (antes quedaban "Structure - (n)").
- **`hydraulic_analysis` / `calculate_hgl` / `get_structure_properties` reescritos con la API tipada**
  (`Network.GetPipeIds/GetStructureIds`, `Pipe.StartPoint/EndPoint/InnerDiameterOrWidth/MinimumCover/
  Start-EndStructureId`, `Structure.ConnectedPipe(i)/PipeInvertDepth(i)/GetConnectedPipeNames`,
  verificado en la metadata). Bugs que tenían (vistos en vivo): tomaban `Pipe.Slope` (fracción) como
  % → capacidad ~10 veces menor y todo "FAIL"; informaban como invert la cota del eje; cámaras sin
  caños conectados; unidades y mínimos imperiales fijos (2 ft/s, 0,5 %, cfs) aunque el dibujo sea
  métrico; el HGL ordenaba los caños por cota en vez de recorrer la red.
  Ahora: invert = eje − D/2; pendiente en % desde los inverts; unidades según `INSUNITS` (métrico:
  m³/s, m/s, mínimos por defecto 0,3 %, 0,9 m/s, 5 m/s, tapada 1,0 m — los manda el plugin, TS ya no
  fija defaults imperiales); velocidad a tirante normal (sección circular parcial); control de tapada
  (`Pipe.MinimumCover`); pendiente inversa; `perPipeDesignFlows` (caudal por tramo, también reenviado
  por el workflow `pipe_network_design`). HGL: recorre desde las descargas aguas arriba por
  `EndStructureId`→`StartStructureId`, tirante normal por tramo + pérdida por fricción a sección llena;
  **ignora pérdidas en cámaras** (simplificación, se informa en `method`).
- **Tercera tanda — bajas de `civil3d_pipe` (compilada, 457/457 tests TS; `delete` probado en vivo ✅
  13-10: borró 13 caños + 14 estructuras + la red; `delete_pipe`/`delete_structure` sin probar en vivo):**
  `delete` (red entera: caños, estructuras y la red), `delete_pipe` (desconecta ambos extremos con
  `Pipe.Disconnect` y borra), `delete_structure` (se niega si todavía tiene caños conectados). La API
  no trae `Network.Remove*` (verificado en la metadata) → `Erase()` de AutoCAD. Las tres exigen
  aprobación (`capabilities: ["delete"]`); tests en `tests/pipe_delete.test.ts`. Motivo: rehacer la
  red pluvial de la etapa 4 con tapada medida al extradós (la primera versión quedó con 0,89–0,93 m
  por no contar el espesor de pared) y con nombres legibles. Cierra parte de "Altas/bajas pendientes".
- **Cuarta tanda — `civil3d_pipe add_many` (compilada, 460/460 tests TS; probada en vivo ✅ 13-10:
  22 sumideros + 22 conexiones Ø400 en 1 aprobación y 1 llamada, nombres y cotas respetados).** Detalles
  menores vistos: en la respuesta las estructuras salen con `connectedPipes: []` (se serializan antes de
  crear los caños); `hydraulic_analysis` marca FAIL una tapada de 0,5999 contra mínimo 0,6 (comparar con
  tolerancia, p. ej. 1 mm). Alta
  en lote de estructuras y caños de una red con **una sola aprobación** y **una transacción** (si un
  ítem falla se aborta todo y el error dice cuál: `structures[i]`/`pipes[i]`). Primero las
  estructuras, después los caños; los caños pueden referenciar estructuras creadas en el mismo lote o
  ya existentes. Mismos campos que `add_structure`/`add_pipe` (incluye `name`); máx. 200 por lista.
  Plugin: `addPartsToNetwork`. Tests en `tests/pipe_add_many.test.ts`. Motivo: los ~20 sumideros de
  la etapa 4 eran ~80 llamadas; precedente `civil3d_parcel create_many`. Es la versión acotada (un solo
  dominio) del `civil3d_batch` genérico que sigue en Pendientes.
- **`size_network`:** `parsePartDiameter` leía "1,050 mm Concrete Pipe" como 1 y sin pasar a metros
  → ahora separador de miles, mm/cm → m, y descarta secciones no circulares ("1,000 x 500 mm"). Tests
  nuevos en `tests/pipe_size_network.test.ts`.

---

## 10-13 (2026)

Sesión de la **etapa 3 del loteo** (obra lineal de la Calle 3). Todo verificado en la metadata de
`C_References\AeccDbMgd.dll` antes de programar (lector `System.Reflection.Metadata` en una consola
temporal) y **probado en vivo** sobre `loteo-prueba-sacredgitza-etapa3.dwg` salvo donde se aclara.

### Ejecución del plugin: lecturas/escrituras por `Application.Idle` (cambio de fondo)

- **Problema:** toda operación que dispara un armado diferido de Civil 3D (TIN de una superficie de
  corredor al hacer `Commit` o al leerla, geometría del ensamblaje al leer `Subassembly.Points`) deja
  el contexto de comando de AutoCAD abierto para siempre. Con `ExecuteInCommandContextAsync` el
  plugin esperaba ese cierre con el semáforo tomado → **todas las tools quedaban colgadas** hasta
  cerrar Civil 3D. Diagnóstico: log paso a paso (callback, `Commit` y unlock terminaban en 65 ms) +
  `dotnet-stack report` (ningún hilo .NET en código del plugin, hilo principal libre). Un primer
  arreglo (dar la operación por terminada cuando termina el callback) no alcanzó: AutoCAD no ejecuta
  el siguiente callback de contexto de comando mientras el anterior siga abierto.
- **Fix (`CivilExecution.cs`):** `ReadAsync`/`WriteAsync` corren en el hilo principal desde
  `Application.Idle` (contexto de aplicación), con lock del documento, transacción y control de dibujo
  esperado igual que antes. Timeout de 90 s solo si Civil 3D nunca queda ocioso (libera el semáforo
  sin ejecutar). El dibujo esperado (`AsyncLocal`) se captura antes porque no fluye al evento.
  `drawing new` sigue en contexto de comando.
- **Consecuencia:** en contexto de aplicación `Corridor.Rebuild()` **no** construye las TIN de las
  superficies del corredor (quedaban "sin puntos ni triángulos" — HMK tuvo el mismo síntoma).
  **Fix:** `RebuildCorridorAndSurfaces` rearma el corredor y llama `Surface.Rebuild()` en cada
  superficie del corredor; se usa en todas las escrituras de corredor y en el job de `rebuild`.

### `civil3d_drawing undo` / `redo`

- **Bug:** mandaban `_.UNDO n` con `SendStringToExecute`, que solo encola el comando → respondían OK
  antes de que se ejecutara (un undo de prueba no deshizo el corredor). **Fix:**
  `CivilExecution.RunCommandAsync` encola el comando y espera `CommandEnded`/`CommandCancelled`/
  `CommandFailed` (timeout 60 s); devuelve `completed`. **Probado en vivo: espera bien, pero no
  deshace la última operación del plugin** — las escrituras del plugin no quedan como un paso propio
  en el undo de AutoCAD (ya pasaba antes de este cambio). Ver Pendientes.

### `civil3d_corridor`: acciones nuevas y arreglos

- **`create` (nueva):** eje + rasante + ensamblaje + tramo, frecuencia, `targetSurface` (asigna la
  superficie a todos los objetivos de tipo `Surface`, p. ej. el `TargetDTM` de los taludes) y
  `corridorSurfaces` (`[{name, linkCodes}]`, default `["Top"]`). API:
  `CorridorCollection.Add(name, baseline, alignmentId, profileId)` + `BaselineRegions.Add(name,
  assemblyId, inicio, fin)`; frecuencia en `AppliedAssemblySetting`. Los códigos de enlace recién
  existen tras el primer rebuild → arma, valida los códigos contra `GetLinkCodes()` (error con los
  disponibles) y agrega las superficies.
- **`delete`** (`corridor.Erase()`; `CorridorCollection` no tiene `Remove`), **`surface_add`**,
  **`surface_delete`** (`CorridorSurfaces.Remove`), **`region_edit`** (progresivas, ensamblaje,
  frecuencia). **Todos probados en vivo** (copia de pruebas del dibujo de la etapa 3).
- **Bugs arreglados:** `region_add` buscaba `Baseline.AddRegion` (no existe → `BaselineRegions.Add`);
  `region_delete` adivinaba `RemoveRegion`/`DeleteRegion` (→ `BaselineRegions.RemoveAt`);
  `target_mapping_get` leía `ParameterName`/`TargetId` (devolvía todo `null` → ahora
  `SubassemblyTargetInfo.LogicalName`/`DisplayName`/`SubassemblyName`/`TargetIds`);
  `target_mapping_set` adivinaba `SetTarget`/`AssignTarget` (→ `GetTargets` + `TargetIds` +
  `SetTargets`; falla con la lista de objetivos si el nombre no coincide). **Todos probados en
  vivo.**

### `civil3d_assembly`

- **`create_subassembly` encadenado:** `name` (legible, con `-Left`/`-Right` si `side: Both`),
  `attachTo` y `attachPointIndex`. Antes usaba siempre `AddSubassembly(id)`, que arranca un grupo
  nuevo en el punto base → todo quedaba encimado en el eje. Ahora `AddSubassembly(id, punto)`. Sin
  `attachPointIndex` usa el punto más exterior (y el más alto si empatan). ⚠️ **Esa regla falla con
  `UrbanCurbGutterGeneral`:** el pie trasero inferior (punto 8, a 0,90 m) sobresale más que el borde
  superior trasero (punto 3 `Back_Curb`, a 0,60 m) → pasar siempre `attachPointIndex` en cordones.
- **Parámetros de subensamblaje:** se asignaban como propiedades .NET y se **ignoraban en silencio**
  (los valores viven en `ParamsDouble/Long/Bool/String`, por `Key`). Ahora se escriben ahí con el
  tipo correcto (los `JsonElement` se desenvuelven); si algún parámetro no existe, la transacción se
  aborta con la lista (antes solo lo hacía `edit`).
- **`subassemblyType`** tiene que ser la clase .NET completa del catálogo (`Subassembly.BasicLane`,
  no `BasicLane`): ver `DotNetClass` en los `.atc` de `C:\ProgramData\Autodesk\C3D 2026\esp\Tool
  Catalogs\Road Catalog`, donde también están las `Key` de los parámetros. `LaneOutsideSuper` no
  está en el catálogo .NET métrico (es VBA).
- **`get` / `edit` devuelven `points`** de cada subensamblaje (índice, desplazamiento, cota,
  códigos). `get` fallaba con ensamblajes sin estilo (`style: null` contra un esquema `string`) →
  nullable.
- **`delete` (nueva):** se niega si algún corredor usa el ensamblaje. **Probada en vivo** (borra y se
  niega con el ensamblaje del corredor).

### Segunda tanda (cierre de la etapa 3)

- **`civil3d_profile view_create`:** probaba por reflexión firmas de `ProfileView.Create` que no
  existen → fallaba siempre ("returned null"). Firmas reales en la metadata 2026:
  `Create(alignmentId, insertPosition)` y `Create(alignmentId, insertPosition, name, bandSetId,
  styleId)`. **Fix:** llamada tipada (la de 5 argumentos si hay estilo y banda; si no, la de 2 + se
  le pone nombre y estilo). Probado en vivo (vista "Calle 3 - Perfil longitudinal").
- **`civil3d_corridor compute_volumes`:** invertía desmonte y terraplén (pasaba el corredor como
  superficie base y el TN como comparación). **Fix:** base = TN, comparación = corredor (convención
  de Civil 3D). Probado en vivo: Datum vs. TN → desmonte 596 / terraplén 18 m³.
- **Menores de corredor, todos probados en vivo:** `surface_delete` devolvía el nombre vacío (se leía
  después de borrar); `region_add` acepta `targetSurface` (asigna el TN a los taludes de la región
  nueva); `corridor get` informaba `frequency: 0` (ahora `AppliedAssemblySetting.FrequencyAlongTangents`);
  `region_edit` renombra la región si tenía el nombre automático del plugin (`<ensamblaje> <inicio>-<fin>`).

### Vista de perfil: ubicación automática y `view_move` (probado en vivo 10-13)

- **Problema:** `view_create` en (5000; 9900) dejó la vista y sus bandas encima del loteo.
- **Hecho:** `view_create` acepta omitir `insertX`/`insertY` → ubica la vista a la derecha de todo
  lo dibujado (+20 m); respuesta con `extents`, `overlapsExisting`, `overlappingCount/Types`.
  Acción nueva `view_move` (a un punto o automática). TS + 3 tests (`tests/profile_view_placement.test.ts`).
- **1er intento fallido en vivo:** mover con `TransformBy` no hace nada en una `ProfileView`, y sus
  bandas son entidades aparte (`ProfileDataBandLabelGroup`). **2º intento (compilado, SIN probar en
  vivo):** mover con `Graph.Location`; límites totales = vista + bandas del mismo ancho; el control de
  superposición excluye sus bandas y los `Profile`.
- **2º intento probado en vivo (10-13): falló a medias.** La vista se movió (X bien: minX 5517,9, a la
  derecha del loteo) pero quedó en Y −31…89, lejos del loteo (10000–10160), y con `overlapsExisting:
  true` (1 `ProfileDataBandLabelGroup`). Causa: las bandas se reconocían como propias por tener el mismo
  ancho que la grilla, y las que tienen título (Superelevation, Vertical/Horizontal Geometry)
  sobresalen a la izquierda → se contaban como "dibujo existente". **3er intento (compilado, SIN
  probar):** la banda es propia si es `ProfileBandLabelGroup` con `ViewId` = la vista (`LabelBase.ViewId`,
  verificado en la metadata). Log `[ProfileView]` con límites de grilla, total, destino y dibujo.
- **3er intento probado en vivo: falló.** Log: dibujo sin la vista = (0; 0)–(5323; 10166) → algo del
  dibujo reporta límites hasta el origen (de ahí la Y = 0); total de la vista = (0; −31)–(5498; 239)
  con la grilla en (5343; 0)–(5480; 120) → una banda propia también llega a X = 0, y la vista se corrió
  a X ≈ 10686. **4º intento (compilado, SIN probar):** `TryGetReliableExtents` descarta los límites
  que llegan al origen y miden más de 1 km (regla defensiva; la causa de fondo sigue sin saberse) y
  loguea tipo, handle, límites y `SubEntityCount` de esas entidades y de cada banda propia, para
  saber si hay que filtrar por tipo.
- **4º intento probado en vivo: el log dio la causa.** Los límites falsos son de tamaño nulo en el
  origen: el `Site` "Loteo" (0; 0)–(0; 0) (bajaba la Y del dibujo a 0) y la banda
  `SuperElevationBandLabelGroup` vacía (0; 0)–(1; 0), `SubEntityCount = 0` (corría la vista en X). La
  regla de 1 km no los atrapaba. **5º intento — probado en vivo ✅:** `TryGetReliableExtents` ignora
  los `Site` y los `LabelGroup` con `SubEntityCount == 0`; se sacó la regla de 1 km.
  `view_move` sin punto dejó la vista en (5343; 9994)–(5498; 10264): 20 m a la derecha del ensamblaje,
  base a la altura del loteo, `overlapsExisting: false`. `etapa3.dwg` guardado.
- **`civil3d_drawing selected_objects_info`:** fallaba con objetos sin nombre ni descripción (el plugin
  manda `null` y el esquema TS pedía `string`) → nullable + test. Compilado, sin probar en vivo.

### Estado

- Compila (0 errores, 0 advertencias), 444/444 tests TS (`tests/corridor_create.test.ts`, 14
  nuevos).
- `dotnet-stack` instalado como tool global para diagnosticar cuelgues
  (`dotnet-stack report -p <pid>`).

---

## 10-08 (2026)

### `civil3d_parcel report`: unidades de área y vértices

- **Bug 1 — unidades:** `ConvertArea` suponía que el dibujo siempre está en pies (`sqm` = área ×
  0,092903) → en un dibujo métrico, 871 m² salían como 80,92 «sqm». Y el TS mandaba `units: "sqft"`
  por defecto, así que sin pedir nada devolvía m² rotulados como sqft.
  **Fix:** `SquareMetersPerDrawingUnit` lee `INSUNITS` (m, ft, US survey ft, mm, cm, km, in) → el
  área se pasa a m² y de ahí a la unidad pedida (`sqm`, `ha`, `sqft`, `acres`, factores exactos).
  Sin `units`, devuelve la unidad nativa del dibujo (`sqm` en métrico, `sqft` en pies); si el dibujo
  tiene unidades no convertibles y se pidió una, `CIVIL3D.INVALID_INPUT` en vez de un número falso.
  TS: `units: args.units ?? null` (el default lo decide el plugin).
- **Bug 2 — `includeCoordinates` devolvía `vertices: []`:** leía `GetBoundary`/`GetVertices` por
  reflexión, que no existen. **Verificado en metadata:** el `Parcel` .NET no expone ningún contorno
  (ni `Parcel` ni `ParcelSegment` tienen métodos de geometría); el interop COM
  (`Autodesk.AECC.Interop.Land.dll`) sí: `IAeccParcel.ParcelLoops` → `IAeccParcelLoop` →
  `IAeccParcelSegmentElement` con `StartX/StartY/EndX/EndY`. **Fix:** `GetParcelVertices` por COM;
  cada vértice trae `loop`, `x`, `y` (los arcos, solo por su punto inicial). Si COM falla →
  `CIVIL3D.API_ERROR` con el mensaje real.
- **Estado bugs 1 y 2:** compila (0 errores, 0 advertencias), 426/426 tests TS, ✅ **probado en vivo**
  sobre `loteo-prueba-sacredgitza-etapa2.dwg`: `sqm` → Calle 3 S 871,00 y EV 3.840; `ha` → EV 0,384;
  sin `units` → `sqm` nativo; vértices por COM correctos (M1-10: 5 con la ochava
  (5109,6716; 10000)→(5112,5; 10002,8284); EV: 4; Calle 3 S: 10, porque Civil 3D parte sus segmentos
  donde llegan los linderos de los lotes vecinos).
- **Bug 3 — CSV de `report` (`outputPath`):** ignoraba `includeCoordinates` y escribía los números
  con la cultura del sistema (coma decimal en Windows en español → columnas corridas, el mismo bug que
  tenía el export de puntos), sin escapar comas en nombres. **Fix:** números con
  `InvariantCulture`, campos con comillas cuando hace falta, columna `Vertices` (`x y;x y;…`) si se
  pide `includeCoordinates`.
- **Bug 4 — `lot_line_adjust` nunca funcionó:** probaba por reflexión `AdjustLotLine` y `SlideAngle`,
  que **no existen** en Civil 3D 2026 (ni en `AeccDbMgd.dll` ni en `Autodesk.AECC.Interop.Land.dll`;
  los nombres no aparecen en ninguna de las dos) → no hacía nada y devolvía «Lot line adjustment
  attempted». Además suponía el dibujo en pies. **Fix:** `targetAreaSqFt` se convierte a unidades del
  dibujo con `SquareMetersPerDrawingUnit`; si ningún método se pudo invocar → `CIVIL3D.NOT_SUPPORTED`
  explícito. Ajustar linderos de verdad (mover el segmento iterando hasta el área) queda como
  pendiente.
- **Estado bugs 3 y 4:** compila (0 errores, 0 advertencias), ✅ **probado en vivo** sobre
  `loteo-prueba-sacredgitza-etapa2.dwg`: CSV de las 85 parcelas con punto decimal, 5 columnas en
  todas las filas y suma 38.400,000 m²; con `includeCoordinates`, columna `Vertices` correcta (M1-10,
  Calle 3 S, EV); `lot_line_adjust` → `CIVIL3D.NOT_SUPPORTED` y el dibujo sin cambios
  (`unsavedChanges: false`, 85 parcelas). CSV de prueba borrados.

### Trampa de `create_many`: región ya cerrada por segmentos de otras parcelas

- **Qué pasó (etapa 2 del loteo, rehecha desde cero):** lote de 85 parcelas (80 lotes + EV + 4
  calles) → falló la última, `parcels[84] 'Calle 3 N' was not created (84 created before it; the
  batch is not committed)`. El rollback funcionó (`list` → 0 parcelas).
- **Causa:** Civil 3D forma una parcela por **cada región cerrada** de la red de segmentos del Site,
  no por polilínea. La región de Calle 3 N ya estaba rodeada por los lotes de M3/M4 + Calle 1; al
  agregar Calle 2 (anterior en la lista) se cerraron **dos regiones a la vez** (Calle 2 y Calle 3 N).
  Después, el polígono de Calle 3 N solo agregó segmentos superpuestos → ninguna parcela nueva →
  error. El mensaje ("Check that the boundary is closed") confunde: el contorno estaba bien.
  Riesgo adicional: cuando un `AddFromEntity` forma más de una parcela, hoy no está garantizado cuál
  recibe el nombre.
- **Workaround usado:** reordenar para que cada polígono sea el que cierra su propia región (Calle 3 N
  antes que Calle 2) → 85/85 creadas, nombres y áreas correctos.
- **Fix (`ParcelEditingCommands.cs`):** las parcelas que forma cada `AddFromEntity` (0, 1 o varias)
  van a una lista `unclaimed`; cada ítem reclama la que coincide con **su** polígono
  (`MatchParcelToPolygon`: área igual, tolerancia `max(1e-3, área·1e-6)`, **y** caja envolvente
  `GeometricExtents` igual a la del polígono, tolerancia `max(1e-3, lado·1e-6)`; si no hay extents,
  acepta una única coincidencia por área). Antes de cada match se descartan ids que ya no existen
  (una región puede partirse con segmentos posteriores). Lo que sobra al final se devuelve en
  `unassignedParcels` en vez de ignorarse. El error ahora dice el área esperada y lista las
  candidatas sin reclamar (handle, área, extents). `create` (una parcela, por puntos) usa el mismo
  match. Refactor: `ParsePolygon` / `AddPolygonSegments` / `PolygonArea` / `DescribeParcels`; la
  polilínea temporal se borra siempre (antes quedaba en el dibujo si no se formaba parcela).
- **Trampa de la API:** `Parcel.Centroid` devuelve **(0, 0)** en parcelas formadas dentro de la
  transacción todavía abierta (visto con el diagnóstico: `731D area=870.9997 centroid=(0.000,
  0.000)`). El primer intento del fix usaba el centroide y fallaba al empatar Calle 3 S / Calle 3 N
  (misma área) → se cambió a extents.
- **Estado:** compila (0 errores, 0 advertencias), 426/426 tests TS, ✅ **probado en vivo** (dibujo
  métrico nuevo sin guardar, Site "Prueba"): el lote de 85 con el orden que fallaba → `createdCount:
  85`, `totalArea: 38400`, `unassignedParcels: []`; Calle 3 N reclamó la región `731D` formada al
  agregar Calle 2, Calle 3 S la suya (`7321`).

### Configuración compartida para Claude Code

- **`.mcp.json`** (nuevo, raíz del repo): declara el servidor `civil3d-mcp` apuntando a
  `scripts/claude-bootstrap-and-run.ps1` (ruta relativa; el script ya resuelve todo desde
  `$PSScriptRoot`). Quien abra Claude Code en este repo tiene el MCP sin configurar nada (Claude Code
  pide aprobar el `.mcp.json` la primera vez).
- **`.gitignore`**: `.claude` → `.claude/*` + `!.claude/settings.json`, para poder versionar los
  permisos compartidos.
- **`.claude/settings.json`** (nuevo): `{"permissions":{"allow":["mcp__civil3d-mcp"]}}` — lo creó
  Santi a mano porque el clasificador de permisos de Claude Code bloqueó la escritura. Sin esa regla, en modo
  auto se bloquea `civil3d_request_approval` y no se puede modificar el dibujo (pasó en la etapa 2).
  Solo aplica a Claude Code; otros clientes (Claude Desktop, etc.) tienen su propio esquema.
- **Estado:** archivos creados; sin probar todavía abriendo Claude Code en este repo.

### Nueva acción `civil3d_parcel` → `create_many` (parcelas en lote)

- **Archivos:** `ParcelEditingCommands.cs` (`CreateParcelsAsync` + helper `SignedArea`),
  `CommandDispatcher.cs` (método `createParcels`), `src/tools/domains/parcelDomain.ts` (acción
  `create_many`), tests en `tests/parcel_create_many.test.ts` + `domain_manifest.test.ts`.
- **Por qué:** en la etapa 2 del loteo (primera corrida, descartada), 78 parcelas = 156 llamadas (~14 min), porque cada aprobación
  queda atada al fingerprint del dibujo y este cambia con cada parcela. Única desventaja vs. HMK en
  esa etapa.
- **Cómo:** `{ siteName, parcels: [{ name?, points, style?, areaLabelStyle? }] }`, de 1 a 300 por
  llamada; **una sola aprobación** (el hash cubre la lista entera). Antes de crear nada valida todo
  (≥ 3 vértices, área no nula, nombres sin repetir en el lote ni en el Site) → un error de entrada
  nunca deja un lote a medias. Crea en el orden recibido, dentro de una sola transacción, con el mismo
  mecanismo COM que `create`. Si Civil 3D falla a mitad de camino, tira error con índice + nombre y
  la transacción no se confirma. Devuelve `createdCount`, `totalArea` y, por parcela, nombre, handle,
  área y perímetro.
- **Rollback verificado en vivo:** lote de 3 donde la 3.ª repite la geometría de la 1.ª (pasa la
  validación, Civil 3D no puede formar parcela) → error `parcels[2] 'T-FALLA' was not created (2
  created before it; the batch is not committed)` en 246 ms, y `list` devuelve **0 parcelas**: lo
  creado por COM se deshace con la transacción.
- **Caso real verificado en vivo (primera corrida de la etapa 2, descartada — sus dibujos se borraron; la
  corrida válida es la de la sesión limpia, ver «Trampa de `create_many`» arriba):** las 78 parcelas en **una sola llamada**
  (`createdCount: 78`, `totalArea: 38400`, áreas idénticas a la etapa 2 hecha de a una). Etapa 2b
  completa (Site + 78 parcelas + 3 ejes + guardar) en ~2 min y 14 llamadas, contra ~14 min y ~166
  llamadas antes. Dibujo: `loteo-prueba-sacredgitza-etapa2-lote.dwg`.
- **Detalle:** el schema de la tool que ve Claude Code queda cacheado hasta reiniciar la sesión
  (después de `/mcp` reconnect seguía sin `create_many`), pero el servidor ya la acepta.
- **Estado:** compila (0 errores, 0 advertencias), `npm run build` OK, **426/426 tests OK** (4
  nuevos), ✅ **probado en vivo** (Civil 3D 2026, 10-08).

### Prueba del loteo, etapa 2 — primera corrida (descartada)

> Corrida invalidada para repetirla en una sesión limpia (sin contexto del diseño previo ni del de
> HMK). Se deja como historia; el resultado válido de la etapa 2 (80 lotes, 85 parcelas con
> `create_many`, `loteo-prueba-sacredgitza-etapa2.dwg`) está en la sección 9 de
> `investigacion.md`.

Etapa 2b completa sin código y **sin bugs**: Site + 78 parcelas + ejes, áreas exactas (38.400,00 m²).
Detalle en la sección 9 de `investigacion.md` (app-itza2026). Limitación encontrada:
**no hay creación en lote** — el token de aprobación está atado al fingerprint del dibujo, que cambia
con cada objeto creado, así que 78 parcelas = 156 llamadas (~14 min). Ver pendientes.

---

## 10-07 (2026)

### Renombre a sacred-g-itza

- Carpeta local `Documents\GitHub\Civil3D-mcp` → `Documents\GitHub\sacred-g-itza`.
- `package.json` / `package-lock.json`: `name` y `bin` → `sacred-g-itza`; `repository`/`bugs`/
  `homepage` → `SantiBargas/sacred-g-itza`. `scripts/inspect-package.mjs` valida el `bin` nuevo.
- Se mantiene el nombre del servidor MCP `civil3d-mcp` (`src/index.ts` y registro en Claude Code)
  para que las tools sigan llamándose `mcp__civil3d-mcp__*`.
- Git: `origin` = [SantiBargas/sacred-g-itza](https://github.com/SantiBargas/sacred-g-itza)
  (**privado**, no fork de GitHub — un fork de repo público no puede ser privado y este repo tiene
  contexto interno de ITZA); `upstream` = Sacred-G. Se pusheó el historial de `main` hasta
  `9e437a3`; los cambios ITZA quedan sin commitear hasta que los commitee el usuario.
- MCP re-registrado (scope user) con la ruta nueva del bootstrap script.
- **Gotcha del renombre:** la carpeta quedaba bloqueada por instancias viejas del servidor MCP,
  otras sesiones de Claude y un proceso auxiliar de VS Code (vigilante/Git del repo). Se encontró
  con `resmon` → CPU → Identificadores asociados.

### Parcelas: creación por COM en vez de reflexión .NET

- **Archivo:** `Civil3D-MCP-Plugin/ParcelEditingCommands.cs` → `CreateParcelFromEntity`.
- **Problema:** `civil3d_parcel create` siempre fallaba con *"Parcel was not created. Check that the
  boundary is closed..."*, aun con polígonos válidos.
- **Causa (confirmada con log de diagnóstico + lectura de metadata de `AeccDbMgd.dll`):** la API
  .NET de Civil 3D 2026 **no tiene ningún método para crear parcelas**. `Site` solo expone
  `GetParcelIds()` (lectura); `site.Parcels` no existe; `Parcel` y `ParcelSegment` no tienen
  métodos estáticos de creación. Las 3 vías que probaba el upstream por reflexión
  (`site.CreateParcelFromEntity`, `site.Parcels.Add`, `Parcel.Create`) devolvían `null` en silencio.
- **Fix:** ruta COM — `site.AcadObject.ParcelSegments.AddFromEntity(entity.AcadObject, false)`;
  Civil 3D forma la parcela solo a partir de los segmentos. La parcela nueva se detecta comparando
  `site.GetParcelIds()` antes/después. Si COM tira excepción, se devuelve el mensaje real
  (`CIVIL3D.API_ERROR`) en vez de tragarlo. Mismo mecanismo que usa HMK CAD Pilot (observado en la
  auditoría de comportamiento del 09-25, no copiado).
- Se borró el log de diagnóstico temporal (`%TEMP%\parcel-diag.log`) y el helper `FindType` que
  quedó sin uso.
- **Estado:** ✅ **probado en vivo** (Civil 3D 2026, dibujo métrico): "Lote 1" 20×30 → 600 m²;
  "Lote 2" adyacente compartiendo lado → 450 m², las dos en el Site "Loteo".

### Nueva acción `civil3d_parcel` → `create_site`

- **Archivos:** `ParcelEditingCommands.cs` (`CreateSiteAsync`), `CommandDispatcher.cs`
  (método `createSite`), `src/tools/domains/parcelDomain.ts` (acción `create_site`).
- **Por qué:** el upstream no tenía forma de crear un Site, y sin Site no se puede crear ninguna
  parcela → había que crearlo a mano desde Prospector.
- **Cómo:** `Site.Create(civilDoc, siteName)` (sí existe en la API .NET — verificado en la metadata
  del DLL). Devuelve `CIVIL3D.CONFLICT` si ya existe un Site con ese nombre (sin distinguir
  mayúsculas). Capability `create` → pide aprobación (`civil3d_request_approval`) como el resto.
- **Estado:** compila, `npm run build` OK, 422/422 tests OK, ✅ **probado en vivo** (Site "Loteo"
  creado, handle `712C`).

### Parcelas: `perimeter` y `style` en `null`

- `civil3d_parcel create/get/list/report` devuelven `perimeter: null` y `style: null`; en `list`
  rompe la validación zod del lado TS (espera `number`/`string`) → `list` falla entero.
- **Causa (metadata de `AeccDbMgd.dll`):** `Parcel` no tiene propiedad `Perimeter` en .NET (solo
  `StyleId, Address, TaxId, IsAreaSelectionLabelPinned, Centroid, AreaLocation,
  AreaSelectionLabelLocation, AreaSelectionLabelStyleId, Number` + las de `Entity`). El nombre del
  estilo (`StyleBase.Name`) sí existe, pero la lectura genérica por reflexión devuelve `null`.
- **Fix:** `GetParcelPerimeter` lee `parcel.AcadObject.Statistics.Perimeter` (COM) en vez de
  reflexión + vértices; nuevo helper `GetParcelStyleName` castea el estilo a `StyleBase` y lee
  `Name` tipado (reemplaza las 3 lecturas por reflexión en `get`/`list`/`report`).
- **Estado:** ✅ **probado en vivo** — Lote 1: 600 m² / 100 m; Lote 2: 450 m² / 90 m; `list`
  devuelve ambos con `style: "Property"`.

---

### Fix de los 4 bugs de la etapa 1

1. **Import de puntos** (`PointCommands.cs`, `ParsePointImport`): `pnezd` → X = Este
   (`tokens[2]`), Y = Norte (`tokens[1]`); `penz` → X, Y, Z en orden. Ahora además: respeta el
   número de punto `P` del archivo (si ya existe en el dibujo → `CIVIL3D.CONFLICT` y no importa
   nada, la transacción se descarta entera); saltea una primera línea de encabezado no numérica (el
   crash `'Northing' was not in a correct format` del 09-22); parsea con `InvariantCulture` (punto
   decimal) y da error claro si un número no parsea; la descripción conserva espacios.
   `xyzd` acepta líneas sin descripción.
2. **`groupName` en import**: faltaba en el schema zod (`pointDomain.ts`, se descartaba antes de
   llegar al plugin) y el plugin no lo usaba. Ahora se agregan los números importados al
   `IncludeNumbers` del grupo, creándolo si no existe (`PointGroupCommands.AddPointNumbersToGroup`).
3. **Capas** (`LookupUtils.GetLayerId`): si la capa pedida no existe, se crea (validando el nombre)
   en vez de caer en la capa actual en silencio. Aplica a todas las tools que reciben `layer`
   (polilíneas, textos, líneas, alineamientos, perfiles).
4. **Carpetas permitidas** (`FileBoundary.LoadRoots`): raíces por defecto siempre presentes —
   Documents + Escritorio (lectura y escritura) y `%LOCALAPPDATA%\Autodesk` (solo lectura, ahí
   están las plantillas `.dwt` de Civil 3D). Las variables `CIVIL3D_FILE_ROOTS` /
   `_IMPORT_ROOTS` / `_EXPORT_ROOTS` ahora **suman** carpetas, ya no reemplazan las de por defecto
   (antes, setear una variable dejaba sin acceso a Documents). Tablas de variables actualizadas en
  `README.md` y `docs/DEPLOYMENT.md`.
- Extra: el `export` de puntos escribe `pnezd` en orden N,E (antes E,N) y con
  `FormattableString.Invariant` (antes, en Windows en español salían comas decimales que rompían
  el CSV).
- **Corrección en la prueba en vivo:** reasignarle a un punto su mismo número tira
  `ArgumentException: PointNumber is existing` (y el `catch` original esperaba
  `Autodesk.AutoCAD.Runtime.Exception`) → ahora solo se reasigna si difiere del autoasignado, y se
  atrapa `ArgumentException`.
- **Estado:** compila; `npm run build` OK; 422/422 tests; `FileBoundaryHarness` OK; ✅ **probado en
  vivo** repitiendo la etapa 1 en limpio: `drawing new` con la plantilla métrica de
  `%LOCALAPPDATA%\Autodesk` (bug 4, import); `import pnezd` con encabezado `P,N,E,Z,D` + `groupName`
  → 35 puntos con números 1–35, punto 35 en E 5240 / N 10160, grupo "Relevamiento" con 35 (bugs
  1 y 2); polilínea en capa nueva `TERRENO-PERIMETRO` (bug 3); `save` directo al Escritorio
  (bug 4, export).
- Mejora menor pendiente: el grupo guarda `IncludeNumbers` como lista completa
  (`1,2,3,…,35`) en vez de rangos (`1-35`).

### Prueba del loteo, etapa 1 (comparación con HMK) — bugs encontrados

Etapa 1 completa con tools propias (35 puntos, grupo, TIN de 48 triángulos, 38.400 m², borde
exterior), idéntica a HMK. En el camino aparecieron:

1. **`civil3d_point import` formato `pnezd` invierte N y E** (`PointCommands.cs`,
   `ParsePointImport`): toma `tokens[1]` (Norte) como X y `tokens[2]` (Este) como Y. `penz`
   también está mal (`tokens[3]` como Y, que es la Z). El `export` `pnezd`
   (`PointGroupCommands.cs`) escribe X,Y en vez de N,E. Fix propuesto: pnezd → X=`tokens[2]`,
   Y=`tokens[1]`; penz → X=`tokens[1]`, Y=`tokens[2]`, Z=`tokens[3]`; export pnezd → Y antes que X.
   Además usar `CultureInfo.InvariantCulture` en los `double.Parse`.
2. **`import` ignora `groupName`**: el TS lo acepta pero el plugin no crea ni llena el grupo.
3. **`civil3d_geometry create_polyline` ignora `layer`**: la polilínea queda en capa `0`.
4. **Abrir plantilla / guardar fuera de `Documents` bloqueado** por `FileBoundary`
   (`CIVIL3D_FILE_ROOTS` / `_IMPORT_ROOTS` / `_EXPORT_ROOTS`; si no están, la única raíz es
   `Documents`). Bloquea `drawing new` con la plantilla de `AppData\...\Template` y `save` a otras
   carpetas. Opción: setear `CIVIL3D_FILE_ROOTS` (requiere reiniciar Civil 3D) o sumar la carpeta
   de plantillas como raíz por defecto.

---

## 09-22 (2026)

### Reflexión: búsqueda de propiedades/métodos en interfaces

- **Archivo:** `Civil3D-MCP-Plugin/Civil3DCompatibility.cs` (`ResolveProperty`, métodos cacheados).
- **Qué:** si `GetProperty`/`GetMethods` no encuentra el miembro en el tipo concreto, busca también
  en las interfaces implementadas.
- **Por qué:** se hizo como hipótesis para el bug de parcelas — **resultó no ser la causa** (ver
  10-07: los métodos directamente no existen). Se deja porque es inocuo y podría explicar el bug de
  `civil3d_standards` (nombres de estilo en `null`), todavía sin verificar.
- **Estado:** compila. Sin prueba en vivo que demuestre que arregle algo.

---

## Pendientes

Revisada y limpiada el 11-26: todo lo que figuraba acá está hecho y probado en vivo (entradas 10-13 a 11-26) o pasó a
**Límites conocidos**. No queda trabajo de código abierto.

### Límites conocidos (sin solución por el lado del fork)

- **Sin API en Civil 3D:** deshacer operaciones del plugin (`drawing undo`; hay un modo experimental
  `CIVIL3D_MCP_UNDO_GROUPS=true`), crear intersecciones, ajustar un lote a un área (`lot_line_adjust`), grupos de
  explanación (`grading group_create`), marcos de vista y sheet sets, girar etiquetas cuyo estilo fija la orientación
  (p. ej. etiquetas de estructuras: `label_move` lo informa).
- **DEM:** Civil 3D rechaza grillas ESRI ASCII muy chicas (11×11: «The DEM file is invalid»); 50×50 y GeoTIFF importan.
  Cada valor queda en la esquina de su celda (medio pixel corrido).
- **Borrar una parcela** borra sus lados exclusivos; si todos los lados son compartidos (lote interior) se rechaza,
  porque cambiaría a los vecinos.
- **Comandos con diálogo** (`export_stm`, `import_stm`, `open_storm_sanitary_analysis`): abren el diálogo y devuelven
  `initiated`; esperarlos bloquearía el plugin hasta que el usuario lo cierre.
- **Cierres de Civil 3D con ventana a escala 1:1250 sobre la vista de perfil (10-13):** no se volvió a ver; si
  reaparece, guardar antes de publicar (`drawing save`).
- **Ejecutor de C# en caliente (como `execute_civil_code` de HMK):** descartado a propósito (riesgo).
- **Distribución:** cada versión sale como kit (`scripts\build-kit.ps1`) y se manda a mano; registro en
  `proyecto/kit/VERSIONES.md`.

## 2026-12-03 — Puerto HTTP 3011 en la máquina de desarrollo

- `scripts/claude-bootstrap-and-run.ps1` fija `MCP_HTTP_PORT=3011` (si no viene definido): en el 3000 chocaba con el
  servidor local de app-itza. El valor por defecto del código y del `.mcpb` no cambió.
