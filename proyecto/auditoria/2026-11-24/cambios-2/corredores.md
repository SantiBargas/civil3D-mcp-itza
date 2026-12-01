# Arreglos de la re-auditoría — corredores (2026-11-25)

Base: [`../reauditoria/corredores.md`](../reauditoria/corredores.md) y la nota de `region_edit` en
[`../pruebas-en-vivo.md`](../pruebas-en-vivo.md).

| Hallazgo | Arreglo | Archivo | En vivo |
|---|---|---|---|
| N1 (media): queda más de un borde exterior | `replaceBoundary` (default `true`) en `surface_edit` y en cada `corridorSurfaces[]` de `surface_add`/`create`: un borde nuevo borra los demás bordes exteriores y la respuesta los lista en `removedBoundaries`. `false` los conserva | `CorridorEditingCommands.cs`, `corridorDomain.ts` | ✅ Daylight → extents: `removedBoundaries: ["Boundary - Daylight"]`; con `false` quedan los 2 |
| N2 (media): `surface_add`/`surface_edit` rearman aunque venga `rebuild:false` | Con `rebuild:false` no se rearma nada; los códigos se validan contra el último armado y, si el corredor nunca se armó, error «rebuild first». `surface_add` ahora acepta `rebuild` y devuelve `rebuilt`/`state` | ídem | ✅ `rebuilt:false`, `state:out_of_date`, sin rearmar |
| Pruebas 11-25: `region_edit` lista en `unassignedTargets` los objetivos opcionales | Solo se informan los objetivos de **superficie** sin asignar (los de ancho/elevación son opcionales) | `CorridorEditingCommands.cs` | ✅ `unassignedTargets: []` (antes 8) |
| N5 (baja): `TargetIds` null | `?.Cast … ?? Empty` | ídem | — |
| N6 (baja): `targetHandle: ""` | `IsNullOrWhiteSpace` | ídem | — |
| Resp. N5/N8: listas sin tope y código de feature line inexistente | `FormatAvailable`; feature line inexistente → `OBJECT_NOT_FOUND` | ídem | — |

**Encontrado en vivo (preexistente):** `boundary: "extents"` fallaba siempre con «The boundary type of shrink-wrap boundary
should always be outside boundary and cannot be changed»: el setter de `BoundaryType` lanza en el borde de extensión. Ya no se
asigna si `IsCorridorExtents`.

**No hecho (bajo):** N3 (objetivo por nombre de subensamblaje con tipos mezclados), N4 (polilínea 2D como objetivo de elevación),
N7 (alias `region_add` sin `frequencyOptions`).
