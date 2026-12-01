# Arreglos de la re-auditoría — alineamientos y perfiles (2026-11-25)

Base: [`../reauditoria/alineamientos-perfiles.md`](../reauditoria/alineamientos-perfiles.md) (N1–N3) y
[`../reauditoria/respuestas-errores.md`](../reauditoria/respuestas-errores.md) (N3, N5).

| Hallazgo | Arreglo | Archivo | En vivo |
|---|---|---|---|
| N2 (media): `create_layout`/`edit_pvi` no validan solape de curvas | `AlignmentProfileHelpers.EnsureCurvesFit`: con todos los PVIs, calcula L de las curvas por K (`K · |Δg|%`) y exige media curva + media curva ≤ separación de cada par de PVIs (y sin curva en el primero/último). `create_layout` lo corre antes de abrir la transacción (reemplaza el chequeo parcial de `ReadPvis`); `edit_pvi` lo corre con la posición/cota/L/K nuevas antes de tocar nada, y el setter de `RawStation` quedó dentro del `try` | `AlignmentProfileHelpers.cs`, `ProfileCommands.cs`, `ProfileEditCommands.cs` | ✅ `create_layout` 80 m + K 20 → «half-lengths add 127.736»; `edit_pvi` mover 110→75 y `k:10` rechazados |
| N3 (media): estaciones raw contra rango nominal | `EnsureStationOnAlignment`: rango raw = `StartingStation … StartingStation + Length` (la API recibe estaciones raw; `EndingStation` es nominal). Si hay ecuaciones, el mensaje lo aclara. Se usa en `station_to_point`, `get_elevation`, `set_station_equation`, `set_design_speed`, `offset_create`, `add_pvi`, `edit_pvi` y los PVIs de `create_layout` | ídem + `AlignmentCommands.cs`, `AlignmentEditCommands.cs` | ✅ 136,6 fuera de 0–136,5. ⏳ con una ecuación activa |
| Resp. N5: estaciones de PVI sin tope en el error | «Nearest …; range …» en vez de la lista entera | `AlignmentProfileHelpers.cs` | — |
| Resp. N3 (parcial): números con la cultura del hilo | Los mensajes nuevos/tocados usan `ResponseShapes.FormatNumber` (invariante). No se fijó la cultura global del plugin (afectaría a acad) | ídem | — |

**No hecho (bajo):** N4 (espirales asimétricas en `ValidateCurvesFit`), N5 (PIs mezclados con y sin radio), N6–N10, y borrar
las rutas C# muertas (`alignmentAddSpiral`, `profileSetGrade`, …).
