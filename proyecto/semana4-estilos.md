# Semana 4 — Estilos: qué se puede y qué no (2026-11-25)

Pedido de Joaco (reunión [2026-11-05](reuniones/2026-11-05/RESUMEN.md), punto 1): crear y editar estilos
(colores, grosores, etiquetas), guardarlos e importarlos entre dibujos. Plan: semana 4 de
[`plan-de-trabajo.md`](plan-de-trabajo.md).

Todo lo de abajo se verificó en la **metadata** de `C_References\AeccDbMgd.dll` y `AcDbMgd.dll` (Civil 3D
2026) con un lector `System.Reflection.Metadata`, no por prueba y error. **Nada de esto está probado en vivo
todavía** (ver la lista al final).

## 1. Lo que ya existía antes de esta tanda

| Acción (`civil3d_standards`) | Qué hace |
|---|---|
| `style_list` / `style_get` | Lista / lee estilos de objeto (9 tipos). `style_get` devolvía solo los componentes **visibles** con su capa. |
| `label_style_get` | Componentes de un estilo de etiqueta (contenido, altura, offsets, visibilidad). |
| `label_style_create` | Copia un estilo de etiqueta (`CopyAsSibling`) y edita sus textos. Solo 5 tipos: lote (área, lado, curva), caño, estructura. |
| `label_style_edit` | Edita un estilo de etiqueta en el lugar; las etiquetas existentes se actualizan solas. |

Faltaba: crear/editar **estilos de objeto** (superficie, eje, perfil, corredor…), color/grosor de
etiquetas, agregar/quitar componentes, capa y estilo de texto de la etiqueta, más tipos de etiqueta e
importar estilos desde otro dibujo.

## 2. Qué permite la API .NET (firmas verificadas)

### Copiar, crear, renombrar, borrar

| Firma | Uso |
|---|---|
| `ObjectId StyleBase.CopyAsSibling(String styleName)` | Duplica cualquier estilo (de objeto o de etiqueta) en la misma colección. **Usado.** |
| `ObjectId StyleCollectionBase.Add(String name)` | Estilo nuevo con valores por defecto (no se usa: copiar uno parecido da mejor resultado). |
| `StyleCollectionBase.Remove(String styleName)` / `Remove(StyleBase)` | Borrar estilos (no expuesto todavía). |
| `String DBObject.Name {get; set}`, `String DBObject.Description {get; set}`, `Boolean DBObject.IsUsed {get}` | Renombrar, descripción, si lo usa algún objeto. |

### Componentes de visualización (estilos de objeto)

`DisplayStyle` tiene `Color` (`Autodesk.AutoCAD.Colors.Color`), `Lineweight` (`LineWeight`), `Linetype`
(String), `LinetypeScale` (Double), `Layer` (String), `Visible` (Boolean), `PlotStyle` (String) — todos
get/set. Se obtiene por vista y componente:

| Estilo | Planta | Modelo | Perfil | Sección |
|---|---|---|---|---|
| `SurfaceStyle` | `GetDisplayStylePlan(SurfaceDisplayStyleType)` | `GetDisplayStyleModel(…)` | — | `GetDisplayStyleSection()` |
| `AlignmentStyle` | `GetDisplayStylePlan(AlignmentDisplayStyleType)` | `GetDisplayStyleModel(…)` | — | `GetDisplayStyleSection()` |
| `ProfileStyle` | — | `GetChain3DDisplayStyleModel()` | `GetDisplayStyleProfile(ProfileDisplayStyleProfileType)` | `GetProfileMarkerDisplayStyleSection()` |
| `CorridorStyle` | `GetDisplayStylePlan(CorridorDisplayStyleType)` | `GetDisplayStyleModel(…)` | — | — |
| `PipeStyle` | `GetDisplayStylePlan(PipeDisplayStylePlanType)` | `GetDisplayStyleModel()` | `GetDisplayStyleProfile(PipeDisplayStyleProfileType)` | `GetDisplayStyleSection(PipeDisplayStyleSectionType)` |
| `StructureStyle` | `…Plan(StructureDisplayStylePlanType)` | `GetDisplayStyleModel()` | `…Profile(StructureDisplayStyleProfileType)` | `…Section(StructureDisplayStyleSectionType)` |
| `PointStyle` | `…Plan(PointDisplayStyleType)` | `…Model(…)` | `GetDisplayStyleProfile()` | `GetDisplayStyleSection()` |
| `ParcelStyle` | `…Plan(ParcelDisplayStyleType)` | `…Model(…)` | — | `GetDisplayStyleSection()` |
| `SectionStyle` | — | — | — | `GetDisplayStyleSection(SectionDisplayStyleSectionType)` |
| `AssemblyStyle` | `…Plan(AssemblyDisplayStyleType)` | `…Model(…)` | — | — |
| `FeatureLineStyle` | `GetFeatureLineDisplayStylePlan()` | `GetFeatureLineDisplayStyleModel()` | `…Profile(FeatureLineDisplayStyleProfileType)` | `GetSectionMarkerDisplayStyleSection()` |
| `SampleLineStyle` | `…Plan(SampleLineDisplayStyleType)` | `…Model(…)` | — | — |
| `ProfileViewStyle` / `SectionViewStyle` | `…Plan(ProfileViewDisplayStyleType / SectionViewDisplayStyleType)` | — | — | — |

Componentes (valores de los enums), los más usados:

- Superficie: `Points Triangles Boundary MajorContour MinorContour UserContours Gridded Directions Elevations Slopes SlopeArrows Watersheds`.
- Eje: `Line Curve Spiral Arrow LineExtensions CurveExtensions TangentExtensions WarningSymbol`.
- Perfil: `Line Curve Arrow LineExtension SymmetricalParabola AsymmetricalParabola ParabolicCurveExtension WarningSymbol`.
- Corredor: `RegionBoundaries ParameterOverrideStations GeometricOverrideStations AssemblyInsertionStations`.
- Caño (planta): `Centerline InsideWalls OutsideWalls EndLine Hatch Solid`; estructura: `Structure StructureHatch Solid`.
- Lote: `Segments AreaFill`; punto: `Marker Label`.
- Vista de perfil: 36 componentes (ejes, títulos, grilla, `ProfileHatch`).

`LineWeight` (AcDbMgd): `LineWeight000=0 … LineWeight025=25 … LineWeight211=211`, `ByLayer=-1`,
`ByBlock=-2`, `ByLineWeightDefault=-3` (centésimas de mm). `Color.FromColorIndex(ColorMethod, Int16)`,
`Color.FromRgb(Byte, Byte, Byte)`.

### Estilos de etiqueta

- Colecciones (`LabelStylesRoot`): lotes, caños, estructuras, **superficie** (`ContourLabelStyles`,
  `SpotElevationLabelStyles`, `SlopeLabelStyles`, `WatershedLabelStyles`), **eje** (`MajorStationLabelStyles`,
  `MinorStationLabelStyles`, `GeometryPointLabelStyles`, `StationOffsetLabelStyles`, `LineLabelStyles`,
  `CurveLabelStyles` y otros 8), **perfil** (`Major/MinorStationLabelStyles`, `LineLabelStyles`,
  `CurveLabelStyles`, `GradeBreakLabelStyles`, …), puntos (`PointLabelStyles.LabelStyles`), generales
  (`GeneralNote/Line/Curve/Marker/Link/ShapeLabelStyles`), vistas de perfil/sección, líneas de muestreo,
  secciones, cuencas, intersecciones, líneas de corte.
- `LabelStyle`: `GetComponents(LabelStyleComponentType)`, `AddComponent(String name, LabelStyleComponentType)`,
  `AddReferenceTextComponent(…)`, `AddTextForEachComponent(…)`, `RemoveComponent(String name)`,
  `SetComponentsDrawOrder(ObjectId[])`, `AddChild(String)` (estilos hijos).
  Tipos de componente: `Text Line Block Tick ReferenceText DirectionArrow TextForEach`.
- Texto (`LabelStyleTextComponent.Text`): `Contents`, `Height`, `XOffset`, `YOffset`, `Angle`, `MaxWidth`,
  `Attachment`, **`Color`** (`PropertyColor.Value : Color`), **`Lineweight`** (`PropertyEnum<LineWeight>`).
  Borde (`.Border`): `Visible`, `BorderType`, `BackgroundMask`, `Gap`, color/grosor/tipo de línea.
  Línea (`LabelStyleLineComponent.Line`): `Color`, `Lineweight`, `Linetype`, largo, ángulo, offsets.
- Nivel estilo (`LabelStyle.Properties.Label`): **`Layer`**, **`TextStyle`**, `Visibility`, `DisplayMode`;
  también `Properties.Leader`, `Properties.Behavior`, `Properties.PlanReadability`,
  `Properties.DraggedStateComponents` («estado arrastrado» — pendiente de la etapa 6).

### Importar / exportar entre dibujos

| Firma | Uso |
|---|---|
| `void StyleBase.ExportTo(Database destinationDatabase, StyleConflictResolverType conflictResolution)` | Copia un estilo (con sus dependencias) a otra base de datos. |
| `static void StyleBase.ExportTo(ObjectIdCollection styleIds, Database destinationDatabase, StyleConflictResolverType)` | Lo mismo para varios. **Usado.** |
| `StyleConflictResolverType` | `Ignore Rename Override CancelRemaining`. |
| `static CivilDocument CivilDocument.GetCivilDocument(Database)` | Abre los estilos de un dibujo que no está abierto en pantalla. **Usado.** |
| `Database(Boolean buildDefaultDrawing, Boolean noDocument)`, `Database.ReadDwgFile(String, FileShare, Boolean, String)`, `Database.CloseInput(Boolean)` | Leer el `.dwg`/`.dwt` de origen como base lateral. **Usado.** |

No hay en la API .NET un equivalente directo del comando «Importar estilos y configuración»
(`ImportStylesAndSettings`); `ExportTo` desde una base lateral cumple lo mismo estilo por estilo. **No se
necesitó COM** para nada de esta tanda.

### Lo que no se puede (o no se hizo)

- **«Guardar» un estilo** = guardar el dibujo (`civil3d_drawing save`) o la plantilla. No hay archivo de
  estilo suelto: la biblioteca de estilos de ITZA es un `.dwt`/`.dwg`, y se importa con `style_import`.
- **Exportar a un archivo** (escribir estilos en otro `.dwg` sin abrirlo): la API lo permite
  (`ExportTo` + `Database.SaveAs`), pero no se implementó para no sobrescribir la plantilla de ITZA por
  error. Queda como siguiente paso si hace falta.
- Estilos de **banda** y **conjuntos de etiquetas** (`BandStyles`, `LabelSetStyles`) son jerarquías propias:
  no entran en `style_*` todavía (las bandas en inglés de la vista de perfil siguen abiertas). → Resuelto en la
  segunda tanda (sección 5).
- Componentes `ReferenceText`/`TextForEach` se editan pero no se agregan (necesitan
  `AddReferenceTextComponent`/`AddTextForEachComponent` con un tipo de objeto: siguiente tanda).
- Orden de dibujo, borde, líder y «estado arrastrado» de etiquetas: la API los expone, no están en las tools.

## 3. Acciones nuevas (primera tanda, compilada, sin probar en vivo)

Todas en `civil3d_standards`; las de escritura piden aprobación (`create`/`edit`/`import`).

- **`style_create`** — `objectType`, `baseStyle`, `newName`, `description?`, `display?[]`, `createLayers?`.
  Copia el estilo y aplica las ediciones de visualización en la misma transacción.
- **`style_edit`** — `objectType`, `styleName`, `display?[]`, `description?`, `createLayers?`. Edita en el
  lugar (afecta a todos los objetos que usan el estilo; la respuesta trae `isUsed`).
- Cada edición de `display`: `view` (`plan|model|profile|section`), `component` (uno, varios separados por
  coma o `*`; se omite en vistas de un solo componente), y al menos uno de `visible`, `color` (ACI 0–256,
  `ByLayer`, `ByBlock` o `"R,G,B"`), `lineweight` (centésimas de mm, −1 ByLayer, −2 ByBlock, −3 Default),
  `linetype` (debe estar cargado), `linetypeScale`, `layer` (debe existir, o `createLayers: true`).
  Se valida todo antes de escribir: un componente, capa o tipo de línea inexistente → error con la lista y
  **no se toca nada**.
- **`style_import`** — `sourcePath` (`.dwg`/`.dwt`, dentro de las carpetas permitidas de importación: Documentos, Escritorio o `CIVIL3D_IMPORT_ROOTS`),
  `objectType` **o** `kind` (estilos de etiqueta), `styleNames[]` (1–100), `conflict`
  (`skip` por defecto, `overwrite`, `rename`). Devuelve `added`, `alreadyExisted`, `overwritten`, `skipped`.
- `objectType` ahora acepta también `parcel`, `feature_line`, `sample_line`, `profile_view`, `section_view`
  (también en `style_list`/`style_get`).
- `style_get` devuelve además `display`: por vista, todos los componentes con `visible`, `layer`, `color`,
  `lineweight`, `linetype`, `linetypeScale` (para saber qué nombres usar en `style_edit`).
- **`label_style_create` / `label_style_edit`** ampliados: 18 tipos de etiqueta nuevos (`surface_contour`,
  `surface_spot_elevation`, `surface_slope`, `alignment_major_station`, `alignment_minor_station`,
  `alignment_geometry_point`, `alignment_station_offset`, `alignment_line`, `alignment_curve`,
  `profile_major_station`, `profile_minor_station`, `profile_line`, `profile_curve`, `profile_grade_break`,
  `point`, `general_note`, `general_line`, `general_curve`); componentes con `color` y `lineweight` (texto y
  línea); `addComponents[]` (`{name, type: text|line|block|tick|direction_arrow}`), `removeComponents[]`,
  `layer` y `textStyle` del estilo. `label_style_get` muestra color y grosor de los textos.

Ejemplo — estilo de curvas de nivel ITZA a partir de uno de la plantilla:

```json
{ "action": "style_create", "objectType": "surface", "baseStyle": "Contours 1m and 5m (Background)",
  "newName": "ITZA Curvas 1-5", "createLayers": true,
  "display": [
    { "view": "plan", "component": "MajorContour", "color": 1, "lineweight": 35, "layer": "C-TOPO-MAYR" },
    { "view": "plan", "component": "MinorContour", "color": 8, "lineweight": 13, "layer": "C-TOPO-MENR" },
    { "view": "plan", "component": "Points,Triangles,Boundary", "visible": false } ] }
```

## 4. Pruebas en vivo pendientes (Civil 3D 2026, dibujo métrico de prueba)

1. `style_get surface` de un estilo de la plantilla: que `display` traiga los 12 componentes × planta/modelo
   y la sección `Default`.
2. `style_create surface` (ejemplo de arriba) con `createLayers`: estilo nuevo, capas creadas, asignarlo
   a una superficie (`surface style_set`) y ver colores/grosores en pantalla.
3. Error sin escritura: componente inexistente (`MajorContours`), capa inexistente sin `createLayers`,
   tipo de línea no cargado, `newName` repetido → mensaje con disponibles y el estilo no aparece.
4. `style_edit alignment` (`Line`/`Curve` color y grosor) sobre un estilo usado: los ejes cambian al instante.
5. `style_edit profile` vista `profile`, `corridor` vista `plan` con `component: "*"` y `visible: false`.
6. `style_edit pipe`/`structure` (planta) y `profile_view` (grilla, `GridHorizontalMajor`).
7. `label_style_create surface_contour` + `addComponents` + `color`/`lineweight`, `layer`, `textStyle`;
   etiquetar curvas y verificar; `removeComponents` de un componente; nombre de componente repetido → error.
8. `label_style_edit alignment_major_station` con el estilo de texto de ITZA.
9. `style_import` desde un `.dwg` guardado con estilos ITZA hacia un dibujo nuevo: `skip` (ya existen),
   `overwrite` (cambia el existente), `rename` (ver qué nombre pone Civil 3D); estilos de etiqueta por
   `kind`. **Riesgo a mirar:** `ExportTo` corre con la transacción del dibujo activo abierta (como todas
   las escrituras); si falla o cuelga, pasar a exportar fuera de la transacción.
10. `style_import` con `sourcePath` = un dibujo abierto en otra ventana (¿lo lee con `FileShare.Read`?) y
    con un `.dwt` de plantilla.
11. Guardar, cerrar y reabrir: los estilos creados/importados persisten.

## 5. Segunda tanda (2026-11-25): bandas, conjuntos de etiquetas, estado arrastrado

Verificado en la metadata de `C_References\AeccDbMgd.dll` 2026 (lector `System.Reflection.Metadata`) y, para lo
que falta en .NET, en `Autodesk.AECC.Interop.Land.dll`. **Compilado y con tests de mapeo; sin probar en vivo.**

### 5.1 Qué permite la API

**Estilos de banda** (`StylesRoot.BandStyles` → 8 colecciones: `ProfileViewProfileDataBandStyles`,
`…VerticalGeometry…`, `…HorizontalGeometry…`, `…SuperElevation…`, `…SectionalData…`, `…PipeNetwork…`,
`SectionViewSectionDataBandStyles`, `SectionViewSegmentsBandStyles`).

| Miembro (`BandStyle`) | Uso |
|---|---|
| `BandHeight`, `Text` (título), `TextHeight`, `TextStyle`, `TextLocation` (`Left/Center/Right`), `TextBoxPosition` (`LeftOfBand/RightOfBand`), `TextBoxWidth`, `OffsetFromBand`, `WeedingFactor` — get/set | Alto de la banda y caja del título. **Usado** (menos `WeedingFactor`). |
| `TitleTextLabelStyleId` y, por subclase, `MajorIncrementLabelStyleId`, `VGPLabelStyleId`, `CurveLabelStyleId`, … — **solo get** | Cada banda trae sus estilos de etiqueta (`LabelStyle`): se editan en el lugar con el mismo código que `label_style_edit`. **No se puede** asignar otro estilo de etiqueta a una posición de la banda. |
| `GetDisplayStylePlan(<Subclase>DisplayStyleType)` | Componentes de la banda (`Border`, `TitleBox`, `TitleBoxText`, `MajorTicks`, `MajorStationLabel`, …). **Usado** vía `style_edit` con vista `plan`. |
| `…TickStyle : BandTickStyle` (tamaños de ticks) | No expuesto. |

**Castellano y coma decimal:** no hay una opción de idioma; el texto de una banda es (1) el título
(`BandStyle.Text`) y (2) el contenido de los componentes de sus estilos de etiqueta (literales + códigos de campo).
La coma decimal es el token `AC` (en vez de `AP`) dentro del formato del campo (`<[Station Value(Um|FS|P2|RN|AC|…)]>`),
el mismo que se probó en vivo el 10-13 en los estilos de lote. Los nombres de los campos (`<[Elevación…]>`) vienen de la
instalación y no se tocan.

**Conjuntos de bandas** (`StylesRoot.ProfileViewBandSetStyles` / `SectionViewBandSetStyles`, `Add(name)` y
`CopyAsSibling`): `Get/SetTopBandSetItems`, `Get/SetBottomBandSetItems` con una
`ProfileViewBandSetItemCollection(BandLocationType, ObjectId setId)` (`RemoveAll`, `Add(ObjectId bandStyleId)`,
`Swap`, indexador). Cada ítem: `BandStyleId`, `Gap`, `MajorInterval`, `MinorInterval`, `ShowLabels`, `Weeding`,
`StaggerLabel`, `StaggerLineHeight`, `LabelAtStartStation/EndStation` (sección: `…Offset`). El constructor sin `setId`
y `Add(Database, BandType, String)` están marcados obsoletos (el primero da error de compilación): se usa el par nuevo.
Qué perfiles muestra una banda de datos de perfil **no** es del conjunto sino de cada vista (`civil3d_profile
view_band_set` con `bandProfiles`, ya existente). Las opciones de puntos geométricos de las bandas de geometría
(`Get/SetHorizontalGeometryPointsOptions`) no se expusieron. Aplicar un conjunto a una vista de sección
(`SectionView.Bands.ImportBandSetStyle`) existe en la API pero no tiene acción todavía.

**Conjuntos de etiquetas** (`StylesRoot.LabelSetStyles.AlignmentLabelSetStyles` / `ProfileLabelSetStyles`;
`SectionLabelSetStyles` existe pero no se expuso):

| Firma | Uso |
|---|---|
| `BaseLabelSetStyle.Add(ObjectId labelStyleId)`, `Add(BaseLabelSetItem major, ObjectId minorStyleId)`, `RemoveAt(Int32)`, `Count`; `ProfileLabelSetStyle.AddCrestCurve/AddSagCurve(ObjectId)` | Armar el conjunto. **Usado.** |
| `AlignmentLabelSetItem`: `LabelStyleId` (get/set), `LabelStyleType`, `Increment`, `Set/GetLabeledAlignmentGeometryPoints`, `Set/GetLabeledProfileGeometryPoints` | Estilo por tipo, intervalo de progresivas, qué puntos geométricos se rotulan. **Usado.** |
| `ProfileLabelSetItem`: lo mismo + `Weeding`, `StaggerLabel`, `StaggerLineHeight1/2`, `DimensionAnchorOption/Value` | **Usado.** |
| `Alignment.ImportLabelSet(ObjectId)` | Aplicar a un eje (ya lo usaba `civil3d_alignment edit labelSet`). |
| Perfil: **no hay** `ImportLabelSet` ni en .NET ni en COM (`IAeccProfile` solo tiene `LabelGroups(ProfileView)` con `Remove`). | Se aplica creando los grupos de etiquetas del conjunto en una vista: `ProfileStationLabelGroup.CreateMajor`, `ProfileMinorStationLabelGroup.Create`, `ProfileHorizontalGeometryPointLabelGroup`, `ProfilePVILabelGroup`, `ProfileLineLabelGroup`, `ProfileCrest/SagCurveLabelGroup.Create`; los existentes se borran con `ProfileLabelGroup.GetAvailableLabelGroupIds(RXClass, viewId, profileId, true)`. Weeding/escalonado del conjunto no se trasladan (no hay API en los grupos). |

**Estado arrastrado, líder y borde:** `LabelStyle.Properties.DraggedStateComponents` (`DisplayType` compuesto/apilado,
`Color`, `Lineweight`, `Linetype`, `TextHeight`, `MaxTextWidth`, `Gap`, `UseBackgroundMask`, `BorderVisibility`,
`BorderType`, `LeaderAttachment`, `LeaderJustification`), `Properties.Leader` (`Visibility`, `Color`, `Lineweight`,
`Linetype`, `Shape` recto/spline, `ArrowheadStyle`, `ArrowheadSize`) y `LabelStyleTextComponent.Border` (`Visible`,
`BorderType`, `BackgroundMask`, `Gap`, `Color`, `Lineweight`). Todos `Property*.Value` get/set. **Usados.** Quedan sin
exponer `Properties.Behavior` y `PlanReadability`.

### 5.2 Acciones nuevas y ampliadas (`civil3d_standards`)

Las de escritura tienen capacidad `create`/`edit` → piden aprobación. Todo se valida antes de escribir; un nombre
inexistente devuelve el error con los disponibles y **no se toca nada**.

- **`band_style_get`** — `bandType` (`profile_data`, `vertical_geometry`, `horizontal_geometry`, `superelevation`,
  `sectional_data`, `pipe_network`, `section_data`, `section_segment`), `styleName`. Devuelve alto, título, texto,
  posición de la caja, `labels` (por posición: estilo de etiqueta y sus componentes) y `display`.
- **`band_style_create`** (`baseStyle`, `newName`) / **`band_style_edit`** (`styleName`) — `bandHeight`, `title`,
  `textHeight`, `textStyle`, `titleLocation` (`left|center|right`), `titleBoxPosition` (`left|right`), `titleBoxWidth`,
  `offsetFromBand`, `description`, `display[]` (como `style_edit`, vista `plan`), `createLayers`,
  `labels[]` (`{slot, components[], decimalSeparator}`; posiciones: `title` + las de cada tipo, p. ej.
  `major_station`, `minor_station`, `horizontal_geometry_point`, `vertical_geometry_point`, `station_equation`,
  `incremental_distance` en `profile_data`), `decimalSeparator` (`comma|period`, a todas las etiquetas de la banda),
  `detail`. En `create`, si la copia comparte los estilos de etiqueta con la base y se pidió editarlos, se aborta con
  `CONFLICT` (si no, se cambiaría también la banda de la plantilla); la respuesta trae `sharedLabelStylesWithBase`.
- **`band_set_get`** — `viewType` (`profile|section`), `name`: bandas de arriba y abajo con estilo e intervalos.
- **`band_set_create`** (`newName`, `baseSet?`) / **`band_set_edit`** (`name`) — `top[]`/`bottom[]` (reemplazan la
  lista: `{bandType, bandStyle, gap, majorInterval, minorInterval, showLabels, weeding, staggerLabels,
  staggerLineHeight, labelAtStart, labelAtEnd}`), `itemEdits[]` (`{location, index, bandStyle?, …}`, solo edit),
  `matchIncrementToGridIntervals`, `description`. Se rechaza una banda de sección en un conjunto de perfil (y al revés).
  Aplicarlo a una vista: `civil3d_profile view_band_set`.
- **`label_set_get`** — `setType` (`alignment|profile`), `name`.
- **`label_set_create`** (`newName`, `baseSet?`, `items?`) / **`label_set_edit`** (`name`, `items` **o** `itemEdits`,
  `description`) — ítem `{type, labelStyle, increment?, geometryPoints?[]}` y, solo perfil, `weeding`,
  `staggerLabels`, `staggerLineHeight1/2`, `dimensionAnchor`, `dimensionAnchorValue`. Tipos de eje: `major_station`,
  `minor_station` (va después de su `major_station`), `geometry_point`, `profile_geometry_point`, `station_equation`,
  `design_speed`, `superelevation_critical_points`. De perfil: `major_station`, `minor_station`,
  `horizontal_geometry_point`, `grade_break`, `line`, `curve`, `crest_curve`, `sag_curve`. `geometryPoints`: nombres
  de `AlignmentPointType` (`Begin End TanTan TanCurve CurveTan CurveMidPt …`) o de `ProfilePointType` para
  `profile_geometry_point`. `itemEdits`: `{index, labelStyle?, increment?, …}` (índices de `label_set_get`).
- **`label_set_apply`** — `setType`, `name`, `alignmentName`; perfil además `profileName`, `profileViewName`,
  `replaceExisting` (por defecto `true`: borra los grupos de etiquetas que ese perfil ya tiene en esa vista).
- **`label_style_create` / `label_style_edit`** — nuevos `draggedState{…}`, `leader{…}`, `decimalSeparator`
  (`comma|period`, reescribe `AP`↔`AC` en todos los códigos de campo; devuelve `decimalFieldsChanged`) y, por componente
  de texto, `border{visible, type, backgroundMask, gap, color, lineweight}`. `label_style_get` devuelve también
  `leader`, `draggedState` y el borde de cada texto.
- **`style_create` / `style_edit`** — ya no devuelven el `display` entero: `changes` + `summary`
  (`componentsChanged`, `views`); `detail: true` agrega el `display` de las vistas tocadas.
- **`style_list` / `style_get` / `style_create` / `style_edit` / `style_import`** aceptan además los `objectType`
  `band_<tipo>` (los 8 de arriba), `profile_view_band_set`, `section_view_band_set`, `alignment_label_set`,
  `profile_label_set` (listar, ver componentes, copiar y, sobre todo, **importar** bandas, conjuntos de bandas y de
  etiquetas desde la biblioteca ITZA con `style_import`).

Ejemplo — banda de cotas en castellano y con coma:

```json
{ "action": "band_style_create", "bandType": "profile_data", "baseStyle": "Elevations and Stations",
  "newName": "ITZA Cotas", "title": "COTA TERRENO", "bandHeight": 12, "decimalSeparator": "comma" }
```

### 5.3 Pruebas en vivo pendientes

1. `style_list band_profile_data` y `band_style_get` de un estilo de la plantilla: posiciones, estilos de etiqueta y
   componentes; ver qué es `title` (`BandStyle.Text`) frente al estilo de etiqueta `title`.
2. `band_style_create` con `title`, `bandHeight`, `decimalSeparator: comma`: ver si la copia trae sus propios estilos
   de etiqueta (`sharedLabelStylesWithBase` vacío) o comparte los de la base. Si los comparte, probar el `CONFLICT`.
3. `band_style_edit labels` con contenido en castellano (`components[].contents`) sobre la banda usada en L4; la vista
   de perfil cambia al instante y con coma.
4. Unidad de `bandHeight`/`textHeight`/`titleBoxWidth` (¿mm de papel o unidades de dibujo?).
5. `band_set_create profile` con `bottom` de 2 bandas y luego `band_set_get`: que los intervalos y `gap` queden (el
   ítem del indexador ¿escribe en la colección?). `band_set_edit itemEdits`. Aplicar con `profile view_band_set`.
6. Banda de sección en conjunto de perfil → error en TS; estilo de banda inexistente → error con disponibles.
7. `label_set_create alignment` con `major_station` + `minor_station` + `geometry_point` (`geometryPoints`):
   `label_set_get` muestra el orden real (¿la menor queda junto a su mayor?) e intervalos.
8. `label_set_apply alignment` sobre la Calle 3; `label_set_apply profile` sobre la rasante en su vista con
   `replaceExisting` true/false (¿`GetAvailableLabelGroupIds` devuelve los grupos existentes?).
9. `label_set_edit itemEdits` (cambiar `increment`) y re-aplicar.
10. `label_style_edit` con `draggedState` (texto apilado, borde), `leader` (spline, color) y `border` de un texto;
    arrastrar una etiqueta y verlo. `arrowheadStyle` con un nombre inválido → `API_ERROR` sin cambios.
11. `label_style_edit decimalSeparator: comma` sobre un estilo con varios campos: `decimalFieldsChanged`.
12. `style_import` de `band_profile_data`, `profile_view_band_set` y `alignment_label_set` desde un `.dwg` ITZA.
13. `style_edit` sin `detail` → respuesta corta; con `detail` → `display`.
