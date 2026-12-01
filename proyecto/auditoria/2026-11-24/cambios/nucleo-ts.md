# Núcleo TS — cambios (2026-11-24/25)

Solo TS: **no requiere recompilar el plugin**. Requiere `npm run build` + `/mcp` → Reconnect.

## 1. Huella de aprobación sobre parámetros normalizados (contrato #1)

- Nuevo `src/tools/parameterNormalization.ts` → `normalizeCallArguments(exposure, rawArgs, findAction)`:
  1. saca `approvalToken`/`idempotencyKey`;
  2. se queda con las claves del `inputShape` de la tool (igual que el strip del SDK) y anota las de afuera (`unknownKeys`);
  3. `resolveAction` + `inputSchema.parse` de la acción → `parsedArgs`;
  4. `ignoredKeys` = claves del shape que la acción no usa (no están en su schema y sacarlas no cambia `parsedArgs`; así los renombres de los alias, p. ej. `alignmentName`→`name`, no se marcan).
- La misma función la usan la llamada real (`domainRuntime.executeExposure`) y `civil3d_request_approval` / `civil3d_preview_action` (`approvalTool.resolveApprovalTarget`). La huella se calcula sobre `parsedArgs` en los dos lados → una clave ajena o ignorada ya no produce «Approval token does not match».
- `approvalPolicy.hashParameters` también descarta `idempotencyKey` (antes entraba en la huella de la llamada y no en la de la aprobación). `stableJson` quedó exportado.

## 2. Claves desconocidas: advertencia y modo estricto

- Por defecto: la respuesta trae `structuredContent.warnings: ["Ignored unknown parameter(s) for action 'X': a, b."]` y un bloque de texto extra `Warning: …`. `preview_action` y `request_approval` devuelven el mismo `warnings`. `outputSchema` de las tools y de aprobación aceptan `warnings` opcional.
- Modo estricto: variable de entorno `CIVIL3D_STRICT_PARAMS=true` (mismo estilo que `CIVIL3D_APPROVAL_MODE`). Rechaza con `CIVIL3D.INVALID_INPUT` (`-32602`): `Unknown parameter(s) for <tool> action '<acción>': a, b. Valid parameters: …`. Además registra el input de cada tool con `z.object(...).strict()`, así el SDK rechaza las claves fuera del shape en las llamadas directas (mensaje del SDK: «Unrecognized key(s)»).
- Límite conocido (modo por defecto): en una llamada MCP directa, las claves **fuera del shape canónico** las descarta el SDK antes del handler → no se pueden advertir (sí se advierten en `request_approval` y en `civil3d_orchestrate`/HTTP bridge, que no pasan por el SDK). Las claves del shape que la acción no declara (el caso de `surface create` con `points`) sí se advierten siempre. No se usó `.passthrough()` para no publicar `additionalProperties: true` en el schema.
- Riesgo de `strict`: `civil3d_orchestrate` arma argumentos a mano (`buildToolArgs`); activarlo recién después de probar en vivo con el modo de advertencia.

## 3. JSON compacto

`domainRuntime.ts` y `approvalTool.ts`: `JSON.stringify(x)` sin indentación. `structuredContent` sin cambios.

## 4. Test `security_boundary`

Regex excluye `new FileStream(... FileAccess.Read, ...)` (lectura; `LasReader.cs:40`). `FileAccess.ReadWrite` sigue contando como escritura.

## 5. Test de contrato TS↔C# por parámetros

`tests/ts_cs_contract.test.ts` (base: scripts del auditor). Ejecuta cada acción con conexión simulada y cruza con los handlers C# ruteados por `CommandDispatcher.cs`:
- claves del schema de la acción alcanzables por el shape canónico + `resolveAction`;
- claves enviadas a `sendCommand` leídas por C# (salvo handlers que iteran/deserializan `parameters`);
- claves que lee C# enviadas por TS;
- ningún `.default()` en los shapes canónicos (desincronizaría la huella: el SDK lo aplica en la llamada y no en la aprobación);
- la allowlist `KNOWN_GAPS` no tiene entradas viejas (si algo se arregla, el test obliga a sacarlo).

`KNOWN_GAPS` tiene las filas de `contrato-ts-cs.md` con `TODO contrato #N` y un bloque `TODO 2026-11-24: in progress by the domain agents` con lo que estaba a medio camino mientras los otros agentes editaban. **Al cerrar la tanda hay que correr `npx vitest run tests/ts_cs_contract.test.ts` y ajustar la allowlist** (el fallo lista exactamente qué agregar o sacar). A la última corrida aparecían, además, gaps nuevos de corridor `surface_edit`, section `view_create`/`view_group_create`/`get_section_data`/`view_update_style` y workflow `grading_surface_volume` (cutFactor/fillFactor): decidir si son reales o falta el otro lado.

## Archivos

- `src/tools/parameterNormalization.ts` (nuevo)
- `src/tools/domainRuntime.ts`, `src/tools/approvalTool.ts`, `src/tools/approvalPolicy.ts`
- `tests/parameter_normalization.test.ts` (nuevo), `tests/ts_cs_contract.test.ts` (nuevo), `tests/security_boundary.test.ts`

## Verificación

- `npx tsc --noEmit`: sin errores propios (también los tests nuevos con un tsconfig temporal).
- `npx vitest run`: los tests nuevos + `approval_policy` + `security_boundary` en verde. Fallos ajenos en curso a la última corrida: `corridor_create` (corredor/ensamblaje), `manifest_dispatcher_parity` (métodos nuevos sin ruta en C#), `reflection_boundary` (`ResponseShapes.cs`), y `ts_cs_contract` por los gaps a medio camino.

## Qué probar en vivo

1. `civil3d_request_approval` con una clave de más en `parameters` → token aprobado + `warnings`; la llamada real sin esa clave ejecuta (antes: «token does not match»).
2. `civil3d_surface create` con `points` → la respuesta trae `warnings` con `points`.
3. Respuestas grandes (`profile sample_elevations`, `alignment report`) salen en una línea.
4. Con `CIVIL3D_STRICT_PARAMS=true` en la config del MCP: una clave ignorada da `CIVIL3D.INVALID_INPUT` con la lista de válidas; correr un flujo con `civil3d_orchestrate` antes de dejarlo activado.
