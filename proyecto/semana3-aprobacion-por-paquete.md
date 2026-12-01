# Semana 3 — «una orden = una sola autorización» (diseño)

Pedido de Joaco (reunión 2026-11-05, punto 2): HMK recibe una orden y la resuelve sin preguntar;
este fork pide una autorización por cada micro-paso.

## 1. Flujo actual (relevado)

- `approvalPolicy.ts`: una acción necesita aprobación si es `delete`/`import`/`export`, si su nombre
  matchea `delete|remove|save|new|undo|…`, o si muta (`create`/`edit`/`manage`…) y no es
  `safeForRetry`. `CIVIL3D_APPROVAL_MODE=disabled` apaga todo (ya existe, global).
- `civil3d_request_approval` (`approvalTool.ts`) normaliza los parámetros igual que la llamada real
  (`parameterNormalization.ts`) y emite un token: UUID, **un solo uso**, TTL 5 min (30–600 s),
  atado a `toolName` + `action` + hash SHA-256 de los parámetros + **huella del dibujo**
  (hash de `getDrawingInfo`).
- `domainRuntime.ts` → `approvalPolicy.enforce` antes de ejecutar: consume el token y verifica todo.
- Consecuencia: en una cadena de N pasos, cada paso cambia la huella, así que hacen falta N tokens
  pedidos justo antes de cada llamada (2N llamadas MCP, y cada `request_approval` es un
  prompt potencial de Claude Code).

## 2. Opciones

| | Opción | A favor | En contra |
|---|---|---|---|
| A | **Token de plan multiuso**: se aprueba una lista de N llamadas → un token que se consume paso a paso, en orden, en llamadas MCP separadas; tolera la huella cambiada por pasos previos. | El modelo puede mirar cada resultado entre pasos. | Ventana abierta entre llamadas (otro cliente/usuario puede tocar el dibujo, o una llamada intercalada); estado de «cursor» en el server; si el modelo abandona a la mitad el token queda vivo hasta vencer. Sigue siendo N llamadas. |
| B | **Tool `civil3d_batch`**: se aprueba `{ steps }` una vez y una sola llamada ejecuta todos los pasos en orden, cortando en el primero que falla. | 2 llamadas MCP en total (aprobar + ejecutar), 1 prompt. Orden y parámetros garantizados por el hash del paquete. Sin ventana entre pasos. Informe único de qué se hizo. | Los parámetros de cada paso se fijan al aprobar: si el paso 3 depende de un dato que devuelve el paso 2 (un handle, una cota calculada), hay que partir en dos paquetes. |
| C | **Modo sesión por variable de entorno** (`CIVIL3D_APPROVAL_MODE=disabled` o un `session` con TTL). | Cero fricción, ya existe `disabled`. | No queda ningún control: cualquier acción, incluso `delete`/`save` sobre el dwg real, corre sin compromiso previo. Global para todo el proceso MCP. Solo para dibujos de prueba descartables. |

## 3. Riesgos de seguridad (y cómo los cubre B)

- **Alcance del token**: un token de paquete no debe autorizar nada fuera del paquete. → El hash
  cubre la lista completa normalizada (tool, acción, parámetros, orden). Cambiar, quitar, agregar o
  reordenar un paso invalida el token antes de ejecutar nada.
- **Huella del dibujo**: se verifica una sola vez, al arrancar el paquete, contra la huella del
  momento de aprobar. Entre pasos no se verifica (los propios pasos la cambian). Riesgo residual:
  una edición manual en Civil 3D *durante* la ejecución no se detecta (la ventana es la duración del
  paquete, no minutos entre llamadas del modelo).
- **Autorización por paso**: cada paso corre dentro de un contexto `AsyncLocalStorage` que autoriza
  **una** llamada protegida que coincida exacto con ese paso; una segunda llamada protegida dentro del
  mismo paso (o una que no coincide) es rechazada. El contexto existe solo en el proceso, lo crea
  `civil3d_batch` después de validar el token: no se puede falsificar desde afuera.
- **Pasos excluidos**: `civil3d_orchestrate` (despacha a otras tools por su cuenta) y pasos que traen
  su propio `approvalToken`. Máximo 50 pasos.
- **Reuso / vencimiento**: el token de paquete sigue siendo de un solo uso con TTL; el TTL se mira al
  arrancar, no limita la duración del paquete.
- **Fallos a mitad**: no hay rollback (el plugin no deshace; `drawing undo` no revierte operaciones
  del plugin). El informe dice qué pasos se hicieron, cuál falló y cuáles no corrieron →
  recomendación de uso: `civil3d_drawing save` antes de un paquete largo (o como paso 1, `saveAs`).
- **La aprobación hoy es del modelo, no del humano**: el token solo prueba que el modelo se comprometió
  con parámetros exactos antes de ejecutar. El humano interviene solo si Claude Code le pregunta
  antes de `civil3d_request_approval` (ver §5).

## 4. Recomendación e implementación: opción B

Implementado (TS, compatible con el flujo de token único, que no cambia):

1. `civil3d_request_approval` con `toolName: "civil3d_batch"`, `action: "run"`,
   `parameters: { steps: [{ toolName, action, parameters }, …] }` → un token.
2. `civil3d_batch { steps (idénticos), approvalToken }` → ejecuta en orden por los handlers
   registrados (misma validación, normalización y envío al plugin que una llamada directa) y
   devuelve `{ status: completed|failed, totalSteps, completed[], failed?, notExecuted[] }`.
   Si falla un paso: `isError: true` con el informe en el texto. Un paquete sin pasos protegidos
   corre sin token.

Archivos: `src/tools/batchPlan.ts` (resolución/validación del paquete, compartida por aprobación y
ejecución), `src/tools/batchTool.ts` (tool), `src/tools/approvalPolicy.ts`
(`runPreauthorizedStep`, `approvalRisk`), `src/tools/approvalTool.ts` (caso `civil3d_batch`),
`src/tools/register.ts`, tests en `tests/batch_approval.test.ts`.

La opción A queda como evolución si aparece el caso «el paso N necesita el resultado del N-1»; la C
solo para dibujos descartables.

## 5. La otra mitad: permisos de Claude Code por tool MCP (propuesta, no activada)

Claude Code pregunta por cada tool MCP nueva salvo que esté en `permissions.allow`. Los permisos son
**por tool, no por acción**: `civil3d_surface` tiene `get` y `create` en la misma tool, así que no se
puede permitir «solo lectura» de una tool de dominio. Hallazgo: el `.claude/settings.json` del repo
ya tiene `"allow": ["mcp__civil3d-mcp"]` (todas las tools del server) → en este repo no hay prompts y
la aprobación es 100 % del modelo.

Propuesta para que haya **un** prompt humano por orden (ni cero ni N):

```json
{
  "permissions": {
    "allow": ["mcp__civil3d-mcp"],
    "ask": ["mcp__civil3d-mcp__civil3d_request_approval"]
  }
}
```

- Las tools de dominio y `civil3d_batch` quedan permitidas: sus acciones protegidas igual exigen
  token, así que sin pasar por `request_approval` no mutan nada.
- `civil3d_request_approval` pregunta siempre: el humano ve la lista de pasos del paquete y aprueba
  una vez. Con token único sigue preguntando por cada paso (incentiva usar `civil3d_batch`).
- Si Joaco prefiere cero prompts (como HMK), dejar el settings actual: el control queda en el token
  (compromiso del modelo) + guardar antes del paquete.
- Va en `.claude/settings.json` del repo (no en `~/.claude/settings.json`) para no afectar otros
  proyectos. Verificar en vivo que `ask` gana sobre el `allow` del server entero.

## 6. Pendiente de probar en vivo (Civil 3D)

- Paquete real de la etapa de superficies o loteo: aprobar una vez y correr 3–5 pasos
  (`create` + `edit` + `get`) sobre una copia `…-pruebas.dwg`.
- Que la huella al arrancar coincida con la de la aprobación cuando no se tocó el dibujo (si
  `getDrawingInfo` incluye algo volátil, el paquete fallaría al arrancar igual que hoy el token único).
- Paso que falla a mitad (ej. nombre de superficie inexistente): informe correcto y dibujo con los
  pasos previos aplicados.
- Paquete largo (corredor + rebuild) más allá del TTL: confirmar que no corta.
- La regla `ask` del §5 en Claude Code, y `/mcp` → Reconnect para que aparezca `civil3d_batch`.
