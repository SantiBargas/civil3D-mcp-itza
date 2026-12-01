# Re-auditoría 2026-11-25 — Alineamientos y perfiles

Solo lectura. Base: [`../alineamientos-perfiles.md`](../alineamientos-perfiles.md) y [`../cambios/alineamientos-perfiles.md`](../cambios/alineamientos-perfiles.md).
Firmas de la API revisadas en la metadata de `C_References\AeccDbMgd.dll` (`CreateOffsetAlignment`, `CreateFromSurface` con offset,
`AddFreeCurve`/`AddFreeSCS`, `StationEquationCollection`, `DesignSpeedCollection`, `ProfilePVICollection.RemoveAt(station, elevation)`,
`ProfileView.Create` de 5 argumentos, `ProfileViewBandItem.Profile1Id/Profile2Id` (get/set), `Get/SetTopBandItems`): **todas coinciden en
orden y tipo**. Corrí `vitest` sobre `ts_cs_contract`, `alignment_profile_params` y `domain_manifest`: 45/45 OK.

## Verificación de lo hecho

| # | Estado declarado | Verificado | Nota |
|---|---|---|---|
| 1 | Hecho | OK | `.positive()` en acción y canónico; en C#, `interval > 0`, finito y tope de 2000. |
| 2 | Hecho | OK | K = L / (\|Δg\|·100) en `KFromCurve`, curvas tipadas. |
| 3 | Hecho (a verificar) | OK | La tabla coincide con AASHTO 2011 métrica (3-34 cresta / 3-36 cóncava). DNV sigue pendiente con Joaco. |
| 4, 5 | Hecho | OK | `RequirePviAt` con tolerancia; `add_curve` revisa PVI extremo, curva existente y espacio (`EnsureCurveFits`). |
| 6 | (núcleo) | OK | `GetRequiredNamedStyleId` → `OBJECT_NOT_FOUND` con la lista. |
| 7 | No | Abierto | Sin nombre de estilo se sigue usando el primero de la colección. |
| 8 | Hecho | Parcial | Firmas correctas. El cálculo del espacio de tangente promedia las espirales: ver bug N4. |
| 9 | Hecho | OK | Bug menor N8: acepta cualquier `Curve`. |
| 10 | Hecho | OK | Llamada tipada correcta. El signo (izquierda = negativo) sigue **a verificar en vivo**. |
| 11 | Hecho | Parcial | Fuera del enum y sin uso en orchestration, workflows, IntentRouter, ToolCatalog ni helpMetadata. **Quedan** en `docs/tools.generated.md` (rompe CI: N1), `docs/tools.md`, `README.md:490-511` y `tests/alignment_editing.test.ts` (copias locales de schemas). Las rutas C# muertas siguen en `CommandDispatcher.cs:232-238,246`. |
| 12 | Hecho | OK | — |
| 13 | Hecho | Parcial | `direction` está bien. El rango se valida contra estaciones nominales: ver N3. |
| 14, 19 | Hecho | OK | `CorridorsUsing` por `Baseline.AlignmentId` / `ProfileId`. |
| 15, 16 | Hecho | OK | Bug menor N7: `bearing` es el ángulo matemático, no un rumbo ni un azimut. |
| 17, 18 | Hecho | OK | `ReferencePointStation`, `ImportLabelSet`, `DesignSpeeds.Add/Remove(int)`. |
| 20 | Hecho | OK | Afecta lo mismo que N3 cuando hay ecuaciones. |
| 21–24 | Hecho | OK | — |
| 25 | Hecho | Parcial | La validación previa no cubre curvas vecinas ni curvas por K: ver N2. |
| 26 | Hecho | OK | `pvis[]` en `get`, `create_layout` y `edit_pvi`. |
| 27 | Hecho | Parcial | `edit_pvi` no valida que la curva entre: ver N2. |
| 28 | Parcial | Parcial | Perfil: las entidades y las muestras salen en fracción y los PVIs/K en %, en la misma respuesta de `get` (los campos tienen sufijo `Percent`, aceptable). El peralte sigue en % sin decirlo. |
| 29 | No | Abierto | `civil3d_superelevation` sigue con `set` (siempre falla) y sin `design_check`. |
| 30 | Hecho (a verificar) | OK en código | `ApplyRanges` amplía el rango antes de achicarlo; las bandas usan las firmas reales. |
| 31–34, contrato #4 | Hecho | OK | — |

**`tests/ts_cs_contract.test.ts`:** es idéntico a la reconstrucción (`scratchpad/meta-perfiles/recover/final.ts`). Contra la base del
agente núcleo solo cambia `KNOWN_GAPS`. Las 6 comprobaciones de `nucleo-ts.md` §5 están todas: alcanzable, enviado-no-leído, leído-no-enviado,
sin `.default()` en el canónico, entradas viejas y conteo de acciones. Las entradas que se sacaron no vuelven a aparecer y el test de
entradas viejas lo garantiza. **No perdió cobertura.** Sí tiene un hueco de diseño que viene de antes: no revisa las claves anidadas
(`points[i].radius/spiralIn/spiralOut`, `pvis[i].curveLength/k`, `bandProfiles.profile1/2`, `designSpeeds[i].speed`), porque el C# las lee con
otra variable (`point`, `pvi`, `node`, `o`).

## Bugs nuevos

| # | Severidad | Archivo:línea | Qué pasa | Arreglo | ¿Recompilar? |
|---|---|---|---|---|---|
| N1 | Media | `docs/tools.generated.md:133,140` (+ `.github/workflows/ci.yml:21`) | Sigue listando `set_grade`, `add_spiral`, `get_station_offset` y `widen_transition`, y le faltan las acciones nuevas. `generate-tool-docs.mjs --check` da «stale» → el CI falla. | `npm run docs:generate`. Limpiar a mano `docs/tools.md` (2275, 2446, 3025, 3030) y `README.md:490-511`. | No |
| N2 | Media | `ProfileCommands.cs:276` y `:214`; `ProfileEditCommands.cs:193,210` | `create_layout` solo controla que L/2 sea menor que la distancia al PVI vecino. No descuenta la media curva del vecino ni valida las curvas por `k`, cuyo L sale de las pendientes. `edit_pvi` (mover el PVI, `curveLength` o `k`) no usa ninguna validación. En los tres casos se depende de que Civil 3D tire excepción, y solo se atrapa `Runtime.Exception` (el setter de `RawStation` ni siquiera está en el try). Si Civil 3D acepta el solape, queda una rasante con curvas superpuestas sin aviso. Además es inconsistente con `add_curve`. | En `create_layout`, después de los `AddPVI`, correr `EnsureCurveFits` por PVI con `L = k·A%` y contando las curvas ya agregadas. En `edit_pvi`, el mismo chequeo con el L o el K nuevo y con la posición nueva. | Sí |
| N3 | Media | `AlignmentEditCommands.cs:137`; `AlignmentCommands.cs:155,197`; `ProfileEditCommands.cs:30,190` | Las estaciones «raw» (ecuaciones, `RawStation` de los PVIs) se validan contra `StartingStation`/`EndingStation`, que son nominales. Con una ecuación que salta, se rechaza una estación válida o se acepta una inválida. Encima `DescribePvis` devuelve `RawStation` y el usuario pasa nominales. | Rango raw = `StartingStation` … `StartingStation + Length`, y decidir una sola convención (nominal en la entrada, convertida con `alignment.GetRawStation`/`ProfilePVI.Station`) documentada en `.describe()`. | Sí |
| N4 | Baja | `AlignmentCommands.cs:371-372` | `ValidateCurvesFit` usa el promedio (Ls_in + Ls_out)/2 en las dos tangentes. Con `spiralIn:0, spiralOut:40` subestima en 10 m la tangente de salida. Tampoco controla que θs_in + θs_out < Δ, con lo que Civil 3D rechaza el SCS y el mensaje no explica por qué. | Atrás `R·tan(Δ/2) + Ls_in/2`, adelante `R·tan(Δ/2) + Ls_out/2`, y validar `(Ls_in + Ls_out)/(2R) < Δ`. | Sí |
| N5 | Baja | `AlignmentCommands.cs:285-292` | Si se mezclan PIs con y sin radio, los que no tienen radio quedan como quiebre sin curva. Sin ningún radio, en cambio, Civil 3D pone el radio por defecto. No está documentado. | Aclararlo en el `.describe()` de `points`, o exigir radio en todos los PIs interiores cuando hay alguno. | No / Sí |
| N6 | Baja | `ProfileEditCommands.cs:284` | El mensaje de `SetGradeAsync` dice que no hay forma de fijar la pendiente, pero `ProfilePVI.GradeIn/GradeOut` tienen **set** (metadata). Hoy es código muerto, pero la acción se puede implementar. Lo mismo pasa con `AddFreeAsymmetricParabolaByPVIAndLengths`, que existe para la curva asimétrica que se sacó. | Backlog: `edit_pvi {gradeOut}` y `add_curve` asimétrica. Borrar los handlers muertos. | Sí |
| N7 | Baja | `AlignmentCommands.cs:90` | `bearing` es `atan2` desde +X y en sentido antihorario. No es rumbo ni azimut, y en Argentina se espera azimut desde el norte en sentido horario. | Renombrar a `angleDegrees` o devolver `azimuthDegrees = (90 − θ) mod 360`. | Sí |
| N8 | Baja | `AlignmentCommands.cs:274` | `polylineHandle` acepta cualquier `Curve` (línea, spline, círculo), pero el mensaje y `PolylineOptions` esperan una polilínea. | `is not Polyline and not Polyline2d` → `INVALID_INPUT`. | Sí |
| N9 | Baja | `AlignmentEditCommands.cs:155-187` | `delete_station_equation` devuelve la `rawStation` pedida y no la real. Con `tolerance` amplia puede no coincidir. | Devolver `equations[index].RawStationBack` leído antes de `Remove`. | Sí |
| N10 | Baja | `ProfileEditCommands.cs:799-822` | `bandsUpdated` cuenta toda banda `ProfileData`/`VerticalGeometry`, aunque no se le haya asignado nada (p. ej. solo `profile2` en geometría vertical → sí asigna). Puede dar > 0 sin cambios reales en casos borde. | Contar solo las bandas a las que se les asignó algo. | Sí |

Sin rutas faltantes: las 6 nuevas están en `CommandDispatcher.cs:239-241,252-254` y ninguna está duplicada. Las acciones nuevas tienen
capacidades que exigen aprobación (`edit`/`delete`). Ningún campo se descarta entre TS y C# en el primer nivel.

## Pruebas en vivo que faltan (además de las 17 de `cambios/`)

Las 17 cubren bien lo nuevo. Agregaría:

1. **No regresión sobre el loteo real:** `alignment get`/`report` y `profile get`/`report` sobre «Calle 3» en el dwg de `mcpitza-loteo`. Esperado: `dependentCorridors` no vacío, sin error de zod en `report` (entidades nuevas, `spiral_curve`) y `delete` sin `force` que falla.
2. **Civil 3D 2027:** `alignment get` con largos y estaciones ≠ 0 por entidad (era el motivo del #15).
3. **N2:** `create_layout` con dos PVIs vecinos con L = 80 separados 60 m, y otro caso con `k` grande. Después `edit_pvi` con `curveLength` que solape, y mover un PVI con curva encima de la curva vecina. Ver si Civil 3D tira excepción o deja curvas superpuestas.
4. **N3:** con `set_station_equation` activa, probar `station_to_point`, `get_elevation`, `add_pvi` y `set_design_speed` en estaciones a ambos lados de la ecuación.
5. **N4:** PI con `spiralIn:0, spiralOut:40` en una tangente justa, y un PI con Δ chico y espirales largas → leer el mensaje de error.
6. `create` con PIs mezclados (con y sin radio) → confirmar que el PI sin radio queda como quiebre.
7. `polylineHandle` de una polilínea **con bulges** (arcos) → que se conserven las curvas.
8. `view_band_set` solo con `bandProfiles` sobre una vista existente, y `view_create` con `bandSet` sin `style`.
9. `alignment delete` de un eje con vista de perfil (no corredor) → qué pasa con la vista.
10. `set_design_speed` → que en Propiedades del eje se vea en km/h y que lo tome el peralte.
11. El flujo `civil3d_orchestrate` «create layout profile» (sin `pvis`) sigue andando.
12. Aprobación de `edit`, `set_design_speed`, `edit_pvi` y `view_delete` con la huella normalizada (núcleo TS).
