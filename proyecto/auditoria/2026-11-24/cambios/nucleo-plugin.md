# Núcleo del plugin: cambios de la auditoría 2026-11-24

Cubre los hallazgos #2, #8, #12 y #14 (la parte de estilos) de `respuestas-errores.md`. Hay que recompilar el plugin; del lado TS solo cambió el schema de `style_get`.

## Qué se cambió

| # | Qué | Archivos |
|---|---|---|
| 12 | Converter global de `double`/`float` en `JsonRpcProtocol.SerializerOptions`: redondea a 6 decimales (`MidpointRounding.AwayFromZero`) y escribe NaN/±∞ como `null`. Antes System.Text.Json lanzaba con NaN y el agente recibía el error genérico. Se aplica a todos los `double` y `double?` de las respuestas, incluidos los que van dentro de `Dictionary<string, object?>`. **No** se aplica a valores que ya vienen armados como `JsonNode`/`JsonValue`, ni a `decimal`. | `ResponseShapes.cs` (`RoundingDoubleConverter`, `RoundingSingleConverter`), `JsonRpcProtocol.cs` |
| 2 | Las excepciones que no son `JsonRpcDispatchException` ahora devuelven el tipo y el mensaje en una sola línea (máx. 400 caracteres), sin stack trace. Primero se desenvuelven `TargetInvocationException` y las `AggregateException` de un solo elemento. Mapeo: `Autodesk.AutoCAD.Runtime.Exception` → `API_ERROR` (incluye `ErrorStatus`); `COMException` → `API_ERROR` (incluye HRESULT); `ArgumentException`, `FormatException`, `InvalidCastException`, `KeyNotFoundException` y `JsonException` → `INVALID_INPUT`; `NullReferenceException` → `INTERNAL_ERROR` con la pista «falta un parámetro requerido o el objeto no existe»; cualquier otra → `INTERNAL_ERROR` con tipo y mensaje. Los errores de API e internos terminan con «See plugin.log». El log conserva el stack completo, igual que antes. Se agregó `INTERNAL_ERROR` → -32603 a `NumericErrorCode`. | `PluginRuntime.cs`, `ResponseShapes.cs` (`DescribeUnexpected`), `JsonRpcProtocol.cs` |
| 14 | Lookups de estilo, label set, band set y group plot style (`LookupUtils.Get*StyleId`, `Get*LabelSetId`, `Get*BandSetId`, `GetGroupPlotStyleId`): si se pasa un nombre que no existe, lanzan `CIVIL3D.OBJECT_NOT_FOUND` con la lista de disponibles, en lugar de caer en silencio al primer estilo. Las firmas públicas no cambiaron, así que los llamadores no se tocaron. No existe ningún lookup de code set en el plugin. | `LookupUtils.cs` |
| 8 | `standards style_get` devuelve un resumen en lugar de unas 90 props genéricas: `name`, `objectType`, `handle`, `description`, `isUsed`, `createdBy`, `modifiedBy`, `dateCreated` y `dateModified` (strings en la API), más `contours {majorInterval, minorInterval, baseElevation}` para superficies, `markerType` para puntos y `visibleComponents {plan/model/profile/section: [{component, layer}]}`, que trae solo los componentes visibles, para cualquier tipo. Se sacó `isDefault`, porque esa prop no existe en los estilos y siempre valía `false`. El not found ahora lista los estilos disponibles. Se borró `Civil3DCompatibility.GetReadableScalarProperties` y su cache, que habían quedado sin usos. | `StyleCommands.cs`, `ResponseShapes.cs` (`StyleSummary`), `Civil3DCompatibility.cs`, `src/tools/domains/standardsDomain.ts` |

Las props de `StyleBase` (`Name`, `CreateBy`, `ModifiedBy`, `DateCreated`, `DateModified`), las de `Civil.DBObject` (`Description`, `IsUsed`), las de `SurfaceContourStyle` y los métodos `GetDisplayStyle*` se verificaron en la metadata de `C_References\AeccDbMgd.dll`.

## Comportamiento por defecto sin nombre (sin cambios)

- `GetAlignmentStyleId`, `GetProfileStyleId`, `GetSurfaceStyleId`, `GetAlignmentLabelSetId`, `GetProfileLabelSetId`, `GetProfileViewStyleId`, `GetParcelStyleId`, `GetParcelAreaLabelStyleId` y `GetSectionViewStyleId` devuelven el **primer estilo de la colección**, no el estilo por defecto de los settings del dibujo. Si la colección está vacía, devuelven `ObjectId.Null`.
- `GetProfileViewBandSetId`, `GetSectionViewBandSetId` y `GetGroupPlotStyleId` devuelven `ObjectId.Null`.
- `GetProfileViewStyleId`/`GetProfileViewBandSetId` devuelven `ObjectId.Null` si la colección no se puede leer por reflexión.

## Helpers para los otros agentes (`Civil3D-MCP-Plugin/ResponseShapes.cs`)

```csharp
public static JsonRpcDispatchException ResponseShapes.NotFound(string kind, string name, IEnumerable<string?> available)
// uso: throw ResponseShapes.NotFound("Surface", name, surfaceNames);
// → OBJECT_NOT_FOUND "Surface 'X' was not found. Available: a, b, c."
//   (más de 20: "Available (57, first 20): a, ..., t, ..."; vacío: "Available: none in this drawing.")
public static string ResponseShapes.FormatAvailable(IEnumerable<string?> available)   // solo el texto
public const int ResponseShapes.MaxAvailableNames = 20;
public static (string Code, string Message) ResponseShapes.DescribeUnexpected(Exception ex, string operation)
public static Dictionary<string, object?> ResponseShapes.StyleSummary(StyleBase style, string objectType)
public static ObjectId LookupUtils.GetRequiredNamedStyleId(object collection, Transaction tr, string styleName, string styleKind) // ya existía; ahora usa NotFound
// Civil3DCompatibility (frontera de reflexión, la exige tests/reflection_boundary.test.ts):
IEnumerable<(string Member, object? Result)> InvokeForEachEnumMember(object target, string methodName)
Exception UnwrapInvocationException(Exception ex)
```

El texto va en inglés («Available: …»), igual que el resto de los mensajes del plugin, para no mezclar idiomas en un mismo mensaje.

## Riesgos

- **Nombre de estilo inexistente:** antes se aplicaba en silencio el primer estilo; ahora la acción falla con `OBJECT_NOT_FOUND`. Afecta a alignment/profile `create`/`edit`, `label` `label_set`, parcel style/label, `section` views y surface `create`. Es el comportamiento buscado, pero un workflow que dependía del fallback ahora falla.
- **Redondeo a 6 decimales:** un valor menor a 5e-7 sale como 0. En coordenadas (precisión de µm) y en pendientes no importa; habría que revisarlo si algún campo devuelve tolerancias del orden de 1e-8.
- `visibleComponents` llama a `GetDisplayStyle*` con cada miembro del enum. Un miembro que la API rechaza se saltea sin error.

## Verificación

- `dotnet build` en Release para 2026 (net8, `C_References`): compila, 0 errores y 0 warnings en mis archivos.
- 2027 (net10, `C_References\2027`): compiló en el primer intento. En el segundo falló por `SurfaceCommands.cs` (`EnsureSurfaceNameAvailable` y `FindSurfaceForWrite` no existen), que es una edición a medio terminar del agente de superficies y no es de este alcance.
- `npx tsc --noEmit`: sin errores. `npx vitest run`: `reflection_boundary` pasa. Las fallas que quedan son de otros agentes, que estaban editando en paralelo: `manifest_dispatcher_parity` (métodos nuevos de surface sin ruta en el dispatcher), `ts_cs_contract` (claves de corridor y section), `corridor_create` y, en una corrida, `http_bridge` (versión 1.2.1 vs. 1.2.2).

## Qué probar en vivo

1. `civil3d_standards style_get` con `objectType: surface` y un estilo con curvas de nivel. Debería traer un resumen corto con `contours` y `visibleComponents.plan`. Repetir con `alignment` y `point`.
2. `style_get` con un nombre inexistente → `OBJECT_NOT_FOUND` con la lista de disponibles.
3. `alignment create` con `style: "NoExiste"` → `OBJECT_NOT_FOUND` «Alignment style 'NoExiste' was not found. Available: …». Sin `style` debería seguir funcionando como antes.
4. Cualquier `get` con coordenadas (`alignment get`, `surface get`): los números deberían salir con 6 decimales como máximo.
5. Forzar una excepción de Autodesk, por ejemplo `alignment station_to_point` fuera de rango si el agente de alineamientos todavía no la valida. El mensaje tiene que traer `API_ERROR`, el `ErrorStatus` y el mensaje, en lugar de «unexpected error».
