# Arreglos de la re-auditoría — superficies (2026-11-25)

Base: [`../reauditoria/superficies.md`](../reauditoria/superficies.md) y
[`../reauditoria/respuestas-errores.md`](../reauditoria/respuestas-errores.md) (N6).

| Hallazgo | Arreglo | Archivo | En vivo |
|---|---|---|---|
| N1 (media): `workflow grading_surface_volume` con métodos que no usa | Ver [`nucleo-ts.md`](nucleo-ts.md) | `workflowDomain.ts` | ✅ |
| N2 (media): el bloqueo de accesos directos frena `delete`/`style_set`/`analysis_generate` | `FindSurfaceForWrite(..., allowReference)`: `true` para esas tres; las ediciones de la definición (puntos, quiebres, límites, curvas, opciones, pegar, subir/bajar, renombrar) siguen rechazando la DREF. `label_add` no pasaba por ahí | `SurfaceCommands.cs`, `SurfaceItzaCommands.cs` | ⏳ el dibujo de prueba no tiene DREF |
| Resp. N6 (media): `get_elevation_along` sin tope | Estima las muestras (largo / `stepDistance` + vértices) antes de muestrear; más de 5000 → error con el `stepDistance` mínimo | `SurfaceCommands.cs` | ✅ 0,01 m sobre 5 km → «Use stepDistance >= 1.001» |
| N7 (baja): `rename` reintentable | `safeForRetry: false` | `surfaceDomain.ts` | — |

**No hecho (bajo):** N3 (rendimiento del recorte de LAS), N4 (superficie de volumen como entrada), N5 (`CONFLICT` antes de leer
el LAS), N6 (capa de `volume_surface_create`), N8 (alias `civil3d_surface_edit`).
