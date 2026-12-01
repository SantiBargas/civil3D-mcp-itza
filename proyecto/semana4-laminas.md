# Semana 4 — Láminas (layouts): qué se puede y qué no (2026-11-25)

Pedido de Joaco (reunión [2026-11-05](reuniones/2026-11-05/RESUMEN.md), punto 1: «presentación /
layouts»). Plan: semana 4 de [`plan-de-trabajo.md`](plan-de-trabajo.md). Objetivo: que un ingeniero pida
«armá las láminas de la calle X» y obtenga láminas usables.

Todo lo de abajo se verificó en la **metadata** de `C_References\AcDbMgd.dll`, `AeccDbMgd.dll` y
`C:\Program Files\Autodesk\AutoCAD 2026\C3D\Autodesk.AECC.Interop.Land.dll` (lector
`System.Reflection.Metadata`) y, para los comandos, en las cadenas de `C3D\AeccUiPlanProd.arx`. **Nada de
esto está probado en vivo todavía** (lista al final).

## 1. Lo que ya existía

| Acción (`civil3d_plan_production`) | Estado antes de esta tanda |
|---|---|
| `layout_create` | Lámina con dispositivo/papel (nombre canónico), ventanas a 1:N con escala de anotación y capas congeladas. Sin plantilla, sin estilo de trazado, sin giro. |
| `layout_add_entities` | Marco, textos y tablas dibujados como líneas + textos (así se hizo el rótulo del 10-13). |
| `layout_viewport_scale` / `_freeze` / `layout_delete` / `layer_list` | OK (probadas en vivo el 10-13). |
| `sheet_publish_pdf` | PlotEngine en primer plano, varias láminas en un PDF. **`paperSize` y `plotStyleTable` se ignoraban** (KNOWN_GAPS del contrato). Una lámina con impresora física se «imprimía» con ese driver a un archivo `.pdf` que no era PDF. |
| `plan_profile_sheet_create` (oculta) | Stub: siempre error. |
| `sheet_set_*`, `sheet_add`, `sheet_view_*` | Reflexión sobre nombres adivinados; `sheet_set_create` y `sheet_set_export` devuelven error a propósito. |
| `civil3d_workflow plan_production_publish` | **Llamaba al stub viejo `PlanProductionCommands.PublishSheetPdfAsync`, que siempre fallaba**, en vez del publicador real. |

## 2. Qué permite la API

### Civil 3D: view frames, sheets, sheet sets → no hay API de creación

- `Autodesk.Civil.DatabaseServices.ViewFrameGroup`: solo estilos/etiquetas por defecto y
  `GetViewFrameIds()`, `GetMatchLineIds()`, `GetAvailable…LabelGroupIds()`. **No hay `Create`.**
- `ViewFrame`: `StartStation`, `EndStation`, `AlignmentId`, `Sheet`, `SheetSet` (solo lectura),
  etiqueta. `MatchLine`: `Station`, `Number`, etiquetas. `Sheet`: solo el constructor interno.
- `CivilDocument.GetViewFrameGroupIds()`: se pueden **leer** grupos hechos a mano.
- `Settings.SettingsCmdCreateViewFrames` / `SettingsCmdCreateSheets` (y sus pares COM
  `IAeccSettingsCreateViewFrames` / `IAeccSettingsCreateSheets`): solo valores por defecto del asistente
  (orientación, tipo de lámina, líneas de calce, layouts por dibujo, sheet set existente).
- Comandos `AeccCreateViewFrames` / `AeccCreateSheets`: son **asistentes** (`AeccUiPsCreateViewFrames`,
  `AeccUiPsCreateSheets`); no hay variante de línea de comandos (`-CREATEVIEWFRAMES` no existe en el
  `.arx`), así que `RunCommandAsync` no los puede manejar sin diálogo.
- COM (`Interop.Land`): `IAeccViewFrame` / `IAeccSheet` son entidades genéricas (nombre, capa,
  descripción); tampoco crean.
- Sheet Set Manager (`.dst`): API COM `AcSmComponents` aparte, no referenciada en el plugin; no se intentó.

**Conclusión:** las láminas planta-perfil se arman con la API de AutoCAD (layouts + ventanas giradas),
no con view frames. Los grupos de view frames existentes se podrían leer más adelante.

### AutoCAD: layouts, ventanas, rótulo, PDF → todo lo necesario existe

| Necesidad | Miembro verificado |
|---|---|
| Crear / copiar / borrar lámina | `LayoutManager.CreateLayout(string) : ObjectId`, `CloneLayout(string, string, int)`, `CopyLayout(string, string)`, `DeleteLayout`, `LayoutExists`, `CurrentLayout` |
| Lámina desde plantilla | `Database.ReadDwgFile(string, FileShare, bool, string)`, `CloseInput(bool)`, `Database.WblockCloneObjects(ObjectIdCollection, ObjectId owner, IdMapping, DuplicateRecordCloning, bool)`; config. de página por `PlotSettings.CopyFrom` |
| Página | `PlotSettingsValidator.SetPlotConfigurationName`, `SetCanonicalMediaName`, `GetCanonicalMediaNameList`, `SetPlotRotation`, `SetStdScaleType`, **`SetCurrentStyleSheet(PlotSettings, string)`**, **`GetPlotStyleSheetList()`** |
| Ventana a escala, girada | `Viewport.CustomScale`, `ViewTarget`, `ViewCenter`, `ViewDirection`, **`TwistAngle`**, `Locked`, `AnnotationScale`, `FreezeLayersInViewport`, `GetFrozenLayers()` |
| Tramo de eje | `Alignment.PointLocation(station, offset, ref e, ref n)`, `StartingStation`, `EndingStation`, `GetProfileViewIds()` |
| Vista de perfil | `ProfileView.FindXYAtStationAndElevation(station, elev, ref x, ref y) : bool`, `StationStart/End`, `ElevationMin/Max`, `GeometricExtents` |
| Rótulo con atributos | `BlockReference(Point3d, ObjectId)`, `AttributeReference.SetAttributeFromBlock(AttributeDefinition, Matrix3d)`, `AttributeCollection.AppendAttribute`, `AttributeDefinition.Tag/Constant`, `Database.Insert(string, Database, bool) : ObjectId` (un `.dwg` entero como bloque) |
| PDF | `PlotFactory.CreatePublishEngine()`, `PlotInfo`, `PlotInfoValidator`, `PlotSettings` (ya usado) |

## 3. Qué se hizo (2026-11-25)

Archivos: `Civil3D-MCP-Plugin/SheetCommands.cs` (nuevo), `LayoutCommands.cs`, `PlanProductionCommands.cs`,
`WorkflowCommands.cs`, `CommandDispatcher.cs`, `src/tools/domains/planProductionDomain.ts`,
`workflowDomain.ts`, `tests/plan_profile_sheets.test.ts` (nuevo), `tests/ts_cs_contract.test.ts`.

### Acciones nuevas (`civil3d_plan_production`)

- **`plan_profile_sheets_create`** — la acción para «armá las láminas de la calle X». Parámetros:
  `alignmentName`, `scale` (N de 1:N; obligatorios), `profileViewName` (si el eje tiene una sola vista de
  perfil se usa esa), `includeProfile` (false = solo planta), `startStation`/`endStation`, `overlap` (m
  repetidos entre láminas), `margin` (fracción por lado, 0,03), `layoutPrefix` (por defecto «‹eje› PP» →
  «Calle 3 PP 01»…), `maxSheets` (30, máx. 100), página (`device`, `paperWidth`/`paperHeight`, `media`,
  `plotStyleTable`, `templatePath`/`templateLayout`), `planViewport`/`profileViewport` {x, y, width,
  height en mm} (por defecto en A3: planta arriba 55 %, perfil abajo 45 %, franja de 55 mm abajo para el
  rótulo; se calculan con `paperWidth`/`paperHeight`, A3 si faltan, también con plantilla: con una plantilla
  que no es A3 pasar el papel o los rectángulos), `planFrozenLayers`/`profileFrozenLayers`, `annotationScale`, `frameLayer` (dibuja en el modelo
  el contorno de cada ventana de planta, como «view frame» visual) y `titleBlock` {`blockName`,
  `sourcePath`?, `x`, `y`, `scale`, `rotation`, `layer`, `attributes`}.
  - Divide el tramo en láminas: largo por lámina = ancho de la ventana × N / (mm por unidad) × (1 − 2·margin).
  - Cada ventana de planta se **gira a la cuerda del tramo** (las progresivas crecen a la derecha, igual que
    en el perfil) y se centra en la caja del eje muestreado (64 puntos); avisa si la curva se sale.
  - La ventana de perfil muestra las mismas progresivas a la misma escala horizontal; vertical: la vista
    entera (grilla + bandas) si entra, si no solo la grilla (con aviso).
  - Atributos del rótulo con marcadores: `{alignment}`, `{sheet}`, `{sheets}`, `{startStation}`,
    `{endStation}` (formato «1+234,50», coma decimal ITZA), `{scale}`, `{layout}`.
  - Valida todo **antes** de crear la primera lámina: eje y progresivas, vista de perfil, escala de anotación
    existente (no la crea: eso cerró Civil 3D el 10-13), nombres de lámina libres y válidos, bloque y
    atributos del rótulo, estilo de trazado, cantidad de láminas ≤ `maxSheets`. Errores con la lista de
    disponibles.
- **`layout_viewport_add`** — una ventana en una lámina existente (`layoutName`, `x`, `y`, `width`,
  `height` en mm) con **un** objetivo: `handle` (extensión del objeto), `window` {minX, minY, maxX, maxY},
  `alignmentName` (+ progresivas, `rotate` true por defecto) o `profileViewName` (+ progresivas). Sin
  `scale` elige la **menor escala de anotación 1:N que ya existe en el dibujo** y entra; con `scale`
  devuelve `fits`/`requiredScale`. `twistDegrees` (giro explícito, no con eje), `margin`, `frozenLayers`,
  `locked` (true), `annotationScale`.
- **`layout_title_block`** — inserta el rótulo en la lámina o, si ya está (p. ej. vino de la plantilla),
  completa sus atributos. `blockName`, `sourcePath` (si el bloque no está en el dibujo: se trae el bloque
  de ese nombre del `.dwg`, o el `.dwg` entero como bloque), `x`, `y`, `scale`, `rotation`, `layer`,
  `attributes` {TAG: valor}. Atributo inexistente → error con las etiquetas disponibles, sin cambios.
- **`layout_get`** (lectura, sin aprobación) — página (dispositivo, medio, tamaño, estilo de trazado),
  ventanas (escala, escala de anotación, giro, centro en el modelo, bloqueo, capas congeladas) y bloques
  con sus atributos. Sirve para ver qué etiquetas tiene el rótulo de una plantilla.

### Arreglos

- **`layout_create`**: `templatePath` (+ `templateLayout` si la plantilla tiene varias láminas) copia la
  configuración de página y todo el contenido de papel menos las ventanas (marco, rótulo, notas);
  `device`/`paperWidth`/`paperHeight`/`media` explícitos pisan la de la plantilla. `plotStyleTable` (valida
  contra los instalados). Ventanas con `twistDegrees`.
- **`sheet_publish_pdf`**: `paperSize` (`A0`…`A4`, `ancho x alto` en mm o nombre canónico del medio;
  imprime ajustado a ese papel, solo para esta publicación) y `plotStyleTable` ahora se aplican (fuera de
  KNOWN_GAPS). Una lámina con impresora física o sin dispositivo se publica con «DWG To PDF.pc3»
  conservando tamaño y orientación. Las páginas se preparan todas antes de empezar a trazar (un medio
  inválido falla sin escribir nada). La respuesta trae dispositivo/medio/estilo por lámina.
- **`civil3d_workflow plan_production_publish`**: ahora usa el publicador real (antes fallaba siempre) y
  acepta `overwrite`.
- Se borró la acción oculta `plan_profile_sheet_create` (stub) y los stubs C# muertos
  `CreatePlanProfileSheetAsync`, `PublishSheetPdfAsync` y `BuildDsdContent`.

### Verificación

- `npx tsc --noEmit` limpio; `npx vitest run` **53 archivos / 576 tests** (8 nuevos en
  `plan_profile_sheets.test.ts`), incluido `ts_cs_contract` sin los 7 KNOWN_GAPS sacados.
- `dotnet build` a carpeta temporal: 0 errores, 0 advertencias.

## 4. Qué no se hizo / pendientes

- **Sheet sets (`.dst`)** y `sheet_set_export`: siguen sin soporte (no hay API en AeccDbMgd; el Sheet Set
  Manager tiene una API COM propia que no se exploró).
- **Líneas de calce** con etiqueta: `frameLayer` dibuja solo el contorno de cada ventana.
- **Leer view frames existentes** (`GetViewFrameGroupIds` + `ViewFrame.StartStation/EndStation`) para
  armar las láminas con los tramos que el ingeniero ya definió: posible y barato, para una próxima tanda.
- Escala vertical del perfil: la define el estilo de la vista de perfil (la ventana solo usa 1:N horizontal).
- Plantilla de lámina ITZA (`.dwt` con rótulo y atributos): no hay una para probar; pedirla a Joaco.

## 5. Pruebas en vivo pendientes (Civil 3D 2026, dibujo métrico)

Sobre una copia `…-pruebas.dwg` del loteo de la etapa 6 (tiene la Calle 3 con vista de perfil):

1. `layout_create` con `plotStyleTable: "monochrome.ctb"` → `layout_get` muestra el estilo.
2. **Signo del giro:** `layout_viewport_add` con `alignmentName: "Calle 3"` y un tramo en diagonal → el eje
   debe quedar horizontal con las progresivas creciendo a la derecha (si queda al revés o en espejo, invertir
   el signo en `SheetCommands`: `-frame.TwistRadians`). Mirar `twistDegrees` y `modelCenter` en la
   respuesta.
3. `layout_viewport_add` sin `scale` sobre un `handle` (una parcela) → elige una escala existente y `fits`.
4. `plan_profile_sheets_create` `alignmentName: "Calle 3"`, `scale: 1000` (no 1:1250: cierres del 10-13),
   `frameLayer: "VF-CALLE3"` → láminas «Calle 3 PP 01…», perfil alineado en progresivas con la planta,
   contornos en el modelo coherentes con lo que muestra cada ventana.
5. Lo mismo con `scale: 500` y `overlap: 10` → más láminas, tramos solapados 10 m.
6. Rótulo: un `.dwg` con un bloque con atributos → `layout_title_block` con `sourcePath` (importa e
   inserta), y `plan_profile_sheets_create` con `titleBlock` y `{sheet}/{sheets}`, `{startStation}`.
7. Plantilla: `.dwt` con una lámina A3 con marco + rótulo → `layout_create` con `templatePath` → marco y
   rótulo copiados, configuración de página de la plantilla; después `layout_title_block` solo con
   `attributes` completa el rótulo copiado.
8. `sheet_publish_pdf` de las láminas PP con `plotStyleTable: "monochrome.ctb"`; otra vez con
   `paperSize: "A4"` (impresión reducida); una lámina con una impresora física como dispositivo → sale PDF.
9. `civil3d_workflow plan_production_publish` con `layoutNames` y `overwrite: true`.
10. Guardar y reabrir el dibujo: las láminas nuevas siguen bien (ventanas bloqueadas, escala de anotación).
