# Re-auditoría — dominio Superficies (2026-11-25)

Base: [`../superficies.md`](../superficies.md) y [`../cambios/superficies.md`](../cambios/superficies.md), con
[`../cambios/nucleo-ts.md`](../cambios/nucleo-ts.md) y [`../cambios/nucleo-plugin.md`](../cambios/nucleo-plugin.md) como cambios transversales.
Solo lectura: no se probó nada en vivo. La metadata de `C_References\AeccDbMgd.dll` se leyó con el lector de consola del scratch:
`SurfaceBuildOptions` es una **clase** con `.ctor(Surface)` (vista viva, así que escribir sus propiedades sin reasignar es válido),
`Surface.BuildOptions` es solo get, `SurfaceOperationAddBoundary.Name` tiene get/set y `BoundaryType`/`MidOrdinateDistance` solo get,
`TinVolumeSurface.CutFactor/FillFactor` tienen get/set, y existe `Surface.GetBoundedVolumes(Point3dCollection[, datum])`. Las 8 rutas nuevas
están en `CommandDispatcher.cs:95-102`, y las claves TS↔C# coinciden en todas las acciones nuevas.

## Verificación por hallazgo

| # | Estado declarado | Verificado | Nota |
|---|---|---|---|
| 1 | Fuera de alcance (núcleo TS) | OK | `normalizeCallArguments` desarma `ZodEffects` (`.refine`), así que las claves de los schemas nuevos cuentan como propias. Un `create` con `points` ahora tira un warning. No lo rechaza salvo con `CIVIL3D_STRICT_PARAMS`. |
| 2 | Hecho | OK | `.nullable()` en `get`/`statistics_get`/`comparison_workflow` y `nullableDelta`. `MapSurfaceType` chequea `GridVolumeSurface` antes que `GridSurface`. |
| 3 | Hecho | OK | Hace una sola extracción. Clasifica las curvas por `StartPoint.Z` con `IsMultipleOf`. Detalle: si `TrySetLayer` falla, se lo traga y la respuesta igual informa la capa. |
| 4 | Hecho | **Incompleto** | Queda abierto por `workflow grading_surface_volume`: ver bug N1. |
| 5 | Hecho | OK | Se sacaron del schema de la acción, de los alias y del C#. En el shape canónico siguen (los usa `analysis_generate`) y la normalización los avisa como ignorados. |
| 6 | Parcial | OK (parcial) | Un estilo inexistente da `OBJECT_NOT_FOUND` (`LookupUtils.GetStyleId`). Sin estilo sigue tomando el primero de la colección, como está declarado. |
| 7 | Hecho | OK | En `create_from_las` el chequeo corre **después** de leer el LAS entero: ver N5. |
| 8 | Hecho | OK (a verificar en vivo) | Usa `GetBoundedVolumes` sobre la superficie de volumen temporal y cierra el polígono. `cutArea`/`fillArea` dan `null`, lo cual es coherente. |
| 9 | Hecho | OK | Exige `profileName`/`surfaceName` en zod y en C#. Sin `alignmentName` toma el primer alineamiento (está declarado). Un `alignmentName` inexistente sí falla, porque `FindAlignmentByName` lanza. |
| 10 | Hecho | OK | `/2.0`, `.describe` y `benchHeightInterval` obligatorio en zod (`.refine`) y en C#. |
| 11 | Hecho | OK | Hay exactamente una fuente (`.refine` + C#) y `description` va a la operación. Detalle: el comentario dice que proximity no necesita z, pero el schema y el C# la exigen igual. |
| 12 | Hecho | OK | `boundaryIndex = Count-1`. `boundary_remove` rechaza nombres ambiguos con `CONFLICT` y lista los índices. |
| 13 | Hecho | OK | La metadata confirma `ExecludeMinimumElevation` y `MinimumElevation`. Un `null` llega como nodo JSON null, así que `ContainsKey` lo distingue de un parámetro ausente. Detalle: `above > below` solo se valida si los dos vienen en la misma llamada. |
| 14 | Hecho | OK (a verificar en vivo) | Persiste nombre, estilo y factores. Diferencias: la capa usa `TrySetLayer` y no la configuración de capa del dibujo (N6), y no se rechazan superficies de volumen como entrada (N4). |
| 15 | No hecho | — | Es una decisión de producto. |
| 16 | Hecho | OK | No queda ningún consumidor TS de esos campos (el `dependentCorridors` de `alignmentDomain` es otro). |
| 17 | Hecho | OK | Tope de 5.000 en `grid`/`points`/`transect`, y `points` devuelve `null`. Detalle: `transect` todavía descarta en silencio las muestras que caen fuera (`SurfaceCommands.cs:994-997`). |
| 18 | Hecho | OK | |
| 19 | Hecho | OK | Se valida en zod y en C# (`ValidateContourIntervals`). |
| 20 | Hecho | OK | `buildDrainageElevationProfile` tiene test y ya no hace un segundo muestreo. |
| 21 | Hecho | **Mal en parte** | La apertura `ForRead` + `UpgradeOpen` está bien, pero el rechazo de las referencias se aplica también a operaciones válidas sobre un acceso directo: ver N2. |
| 22 | No hecho | — | |
| 23 | Hecho (parcial) | OK | `coordinateSystem` desapareció del TS y del C#. |
| 24 | Hecho | OK | El recorte se hace antes del raleo y queda como límite `outer`. Hay un tema de rendimiento: ver N3. |
| 25 | Hecho | OK | Sigue en el alias y en `ToolCatalog` (inofensivo). |
| 26 | Hecho | OK | |
| 27 | Parcial | OK | `paste_surface`, `raise_lower` (TIN y Grid) y `rename` (con exclusión de sí misma). |
| 28 | Fuera de alcance | — | |

## Bugs nuevos

| # | Severidad | Archivo:línea | Qué pasa | Arreglo | ¿Recompilar? |
|---|---|---|---|---|---|
| N1 | Media | `workflowDomain.ts:8,170,345-349` | `workflow grading_surface_volume` acepta todavía `method: average_end_area/prismoidal`. Llama a `volume_calculate.execute` sin pasar por zod, y ese `execute` manda siempre `"tin_volume"`. Resultado: el agente pide prismoidal y recibe TIN sin ningún aviso (es el #4 por otra puerta). | Dejar `SurfaceVolumeMethodSchema = z.literal("tin_volume")` (o sacar `method`) y ya que se toca, exponer `cutFactor`/`fillFactor`; eso también cierra el `KNOWN_GAPS` del contrato. | No |
| N2 | Media | `SurfaceCommands.cs:233,1312-1324`; `SurfaceItzaCommands.cs:66,100` | `FindSurfaceForWrite` rechaza toda superficie de acceso directo, y también lo usan `delete` (borrar la referencia en el dibujo consumidor es lo normal), `style_set` y `analysis_generate` (estilo y análisis son locales y Civil 3D los permite sobre una DREF). Regresión: antes andaban. | Parámetro `allowReference` en `FindSurfaceForWrite`, en `true` para `delete`/`style_set`/`analysis_generate`/`label_add`. El rechazo queda solo para las ediciones de la definición (puntos, quiebres, límites, curvas, opciones de construcción, pegar, subir/bajar, renombrar). | Sí |
| N3 | Baja | `SurfaceItzaCommands.cs:309`; `SurfaceCommands.cs:1070` | El recorte del LAS llama a `IsPointInPolygon` sobre un `Point2dCollection` (objeto de AcGe, indexador lento) por **cada** punto que coincide con las clases, dentro de `Task.Run` (otro hilo). Con decenas de millones de puntos puede tardar minutos. | Copiar el polígono a un `(double X, double Y)[]` antes del `Task.Run` y prefiltrar por caja envolvente. | Sí |
| N4 | Baja | `SurfaceItzaCommands.cs:680-689`; `surfaceDomain.ts:1180` | `volume_surface_create`, `volume_calculate` y `comparison_workflow` aceptan una superficie de volumen como base o comparación. Civil 3D no lo admite, así que termina en un `API_ERROR` críptico (la prueba en vivo 12 espera que `comparison_workflow` con «Vol TN-Rasante» «no falle»). | Rechazar `TinVolumeSurface`/`GridVolumeSurface` como entrada con `INVALID_INPUT`, y corregir la prueba 12 para que espere ese error. | Sí |
| N5 | Baja | `SurfaceItzaCommands.cs:310-330` | `create_from_las` con un nombre duplicado lee y ralea el LAS entero (que puede tardar minutos) antes de devolver `CONFLICT`. | Hacer un chequeo previo con `ReadAsync` + `EnsureSurfaceNameAvailable` antes del `Task.Run` y dejar el de adentro. | Sí |
| N6 | Baja | `SurfaceItzaCommands.cs:691-694` | `volume_surface_create` sin `layer` queda en la capa actual. Las otras creaciones usan `ApplySurfaceLayer` (configuración de capa del dibujo). | Usar `ApplySurfaceLayer` con `SettingsObjectLayerType.TinVolumeSurface` (verificar que el miembro exista). | Sí |
| N7 | Baja | `surfaceDomain.ts` (`rename`, `safeForRetry: true`) | `rename` con `newName` no es idempotente: el reintento falla con `OBJECT_NOT_FOUND`, porque `name` ya no existe. | `safeForRetry: false`, o que el C# devuelva ok si `name` no existe pero `newName` sí. | No / Sí |
| N8 | Baja | `surfaceDomain.ts:1396-1411` | El alias `civil3d_surface_edit` no trae `midOrdinateDistance`, `boundaryName`, `nonDestructive`, `layer`, `majorLayer` ni `includeHandles`, así que esas claves se descartan. El alias está oculto por defecto. | Agregarlas al `inputShape` o retirar el alias. | No |

No se encontraron rutas faltantes en el dispatcher, campos que zod descarte en las respuestas (las acciones nuevas usan `passthrough`) ni
respuestas verbosas nuevas. Las búsquedas siguen dando `Surface 'X' was not found.` sin la lista de disponibles: `ResponseShapes.NotFound`
existe pero `FindSurfaceByName` no lo usa (es una mejora, no una regresión).

## Pruebas en vivo: qué falta en el registro

Las 21 del registro cubren bien el camino feliz con puntos. Faltan estas:

1. **`add_boundary` con `entityHandles`** (polilínea cerrada por handle; es el caso real de ITZA) y `boundary_list` sobre ese límite (`vertexCount`). Hoy solo se prueba con `points`.
2. **`add_breakline` `proximity` y `non_destructive`**, y con una feature line por handle (no solo con una polilínea 3D).
3. **Acceso directo (N2):** en un dibujo con una DREF de superficie, probar `style_set`, `delete` y `analysis_generate` (hoy fallan) y `add_points` (que tiene que fallar).
4. **`workflow grading_surface_volume {method:"prismoidal"}`** (N1): hoy devuelve TIN sin avisar; después del arreglo tiene que dar error de validación.
5. **Prueba 12 corregida (N4):** `comparison_workflow` contra una superficie de volumen tiene que dar `INVALID_INPUT` claro, no «no falla».
6. **`volume_surface_create` con `boundary`** (`boundaryAdded:true` y volúmenes menores que sin límite) y `get` de esa superficie (`type:"TINVolume"`, `numberOfTriangles` > 0).
7. **`build_options_set` con `excludeElevationsBelow`/`Above`** (no solo `maximumTriangleLength`) y `{excludeElevationsBelow:null}` para apagarla.
8. **`volume_by_region` contra `volume_calculate`** con un polígono que cubra solo la mitad: el volumen tiene que dar aproximadamente la mitad (confirma que `GetBoundedVolumes` recorta y no devuelve el total).
9. **`extract_contours` sobre una superficie Grid** (`ExtractContours` de `GridSurface`) y con `majorLayer` sin `layer`.
10. **`create_from_las` con `boundary` sobre un LAS grande** (N3): medir el tiempo y probar el `CONFLICT` por nombre duplicado (N5).
11. **`sample_elevations` `transect`** que salga de la superficie: verificar que `sampleCount` sea menor que `numSamples` (el detalle del #17).
