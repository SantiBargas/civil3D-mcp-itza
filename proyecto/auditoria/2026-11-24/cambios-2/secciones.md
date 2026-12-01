# Arreglos de la re-auditoría — secciones (2026-11-25)

Base: [`../reauditoria/respuestas-errores.md`](../reauditoria/respuestas-errores.md) (N1, N2, N5, N12) y
[`../reauditoria/ensamblajes-secciones.md`](../reauditoria/ensamblajes-secciones.md) (#1, #2).

| Hallazgo | Arreglo | Archivo | En vivo |
|---|---|---|---|
| Resp. N1 (alta): `get_section_data` sin estaciones devuelve todo (~1 MB) | Sin `station`/`stations` ni `maxSections` devuelve solo el resumen: `sampleLineCount`, `stations` (hasta 200), `sources` y un `hint`. Con `maxSections` (1–100) + `startIndex` pagina y devuelve `totalSampleLines`/`nextStartIndex` | `SectionCommands.cs`, `sectionDomain.ts` | ✅ resumen; página 6–7 con `nextStartIndex: null` |
| Resp. N2 (media): `surfaces` mal escrito filtra en silencio | Nombre que no es fuente de ninguna sample line → `OBJECT_NOT_FOUND` con las fuentes disponibles | `SectionCommands.cs` | ✅ `TN`, `Tn`, `TNN` → error con las 8 fuentes |
| Resp. N5 (media): listas sin tope en errores | Estación sin sample line → «Nearest: 40; range 0 to 136.5 (8 stations)». Las listas de nombres usan `ResponseShapes.FormatAvailable` (tope 20) | `SectionCommands.cs`, `SectionMaterialCommands.cs`, `ResponseShapes.cs` (`FormatNearestStation`, `FormatNumber` invariante) | ✅ |
| Ens. #1 (media): `material_list_create` no valida fuentes muestreadas | Base y comparación tienen que ser fuentes muestreadas del grupo (por `SourceId` o por nombre): si no, `INVALID_INPUT` con las muestreadas | `SectionMaterialCommands.cs` | ✅ «Vol Calle 3» rechazada; TN vs «Calle 3 - Datum» (fuente «Calle 3 Calle 3 - Datum») creada |
| Resp. N12 (baja): `totalCut: 0` sin datos | `null` + `warning` | `SectionMaterialCommands.cs` | — |
| Ens. #2 (baja): `view_create` de una sola estación | `start > end + 1e-6` | `SectionCommands.cs` | — |

**Encontrado en vivo:** `group.GetSectionSources()` con el grupo abierto en lectura da un error interno fatal
(`!dbobji.cpp@8703: eNotOpenForWrite`) que tumba Civil 3D. Se abre el grupo para escritura antes de leer las fuentes.
