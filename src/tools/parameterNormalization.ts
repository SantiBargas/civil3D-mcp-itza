import { z, type ZodRawShape, type ZodTypeAny } from "zod";
import { stableJson } from "./approvalPolicy.js";

type JsonObject = Record<string, unknown>;

export const CALL_META_KEYS: ReadonlySet<string> = new Set(["approvalToken", "idempotencyKey"]);

export interface NormalizableExposure {
  toolName: string;
  inputShape: ZodRawShape;
  resolveAction: (rawArgs: JsonObject) => { action: string; args: JsonObject };
}

export interface NormalizableAction {
  inputSchema: ZodTypeAny | z.ZodType<JsonObject>;
}

export interface NormalizedCall {
  action: string;
  parsedArgs: JsonObject;
  unknownKeys: string[];
  ignoredKeys: string[];
  warnings: string[];
}

export class UnknownParametersError extends Error {
  public readonly code = "CIVIL3D.INVALID_INPUT";
  public readonly rpcCode = -32602;
}

export function isStrictParamsMode(): boolean {
  return process.env.CIVIL3D_STRICT_PARAMS?.trim().toLowerCase() === "true";
}

function collectObjectKeys(schema: ZodTypeAny): Set<string> | undefined {
  if (schema instanceof z.ZodObject) return new Set(Object.keys(schema.shape as ZodRawShape));
  if (schema instanceof z.ZodEffects) return collectObjectKeys(schema.innerType() as ZodTypeAny);
  if (schema instanceof z.ZodOptional || schema instanceof z.ZodNullable) {
    return collectObjectKeys(schema.unwrap() as ZodTypeAny);
  }
  if (schema instanceof z.ZodDefault) return collectObjectKeys(schema.removeDefault() as ZodTypeAny);
  if (schema instanceof z.ZodPipeline) return collectObjectKeys(schema._def.in as ZodTypeAny);
  if (schema instanceof z.ZodLazy) return collectObjectKeys(schema.schema as ZodTypeAny);
  if (schema instanceof z.ZodIntersection) {
    const left = collectObjectKeys(schema._def.left as ZodTypeAny);
    const right = collectObjectKeys(schema._def.right as ZodTypeAny);
    return left && right ? new Set([...left, ...right]) : undefined;
  }
  if (schema instanceof z.ZodUnion || schema instanceof z.ZodDiscriminatedUnion) {
    const keys = new Set<string>();
    for (const option of schema.options as ZodTypeAny[]) {
      const optionKeys = collectObjectKeys(option);
      if (!optionKeys) return undefined;
      optionKeys.forEach((key) => keys.add(key));
    }
    return keys;
  }
  return undefined;
}

function toJsonObject(value: unknown): JsonObject {
  return value && typeof value === "object" && !Array.isArray(value)
    ? value as JsonObject
    : { value };
}

function isConsumedByAction(
  exposure: NormalizableExposure,
  action: NormalizableAction,
  canonicalArgs: JsonObject,
  key: string,
  actionName: string,
  parsedFingerprint: string,
): boolean {
  const withoutKey = { ...canonicalArgs };
  delete withoutKey[key];
  try {
    const resolved = exposure.resolveAction(withoutKey);
    if (resolved.action !== actionName) return true;
    return stableJson(action.inputSchema.parse(resolved.args)) !== parsedFingerprint;
  } catch {
    return true;
  }
}

// Shared by the real call and civil3d_request_approval so both hash identical parameters: the SDK
// strips keys outside the tool shape, but request_approval gets a free-form record and
// civil3d_orchestrate calls handlers without the SDK.
export function normalizeCallArguments(
  exposure: NormalizableExposure,
  rawArgs: JsonObject,
  findAction: (actionName: string) => NormalizableAction | undefined,
): NormalizedCall {
  const shapeKeys = new Set(Object.keys(exposure.inputShape));
  const canonicalArgs: JsonObject = {};
  const unknownKeys: string[] = [];
  for (const [key, value] of Object.entries(rawArgs)) {
    if (CALL_META_KEYS.has(key)) continue;
    if (shapeKeys.has(key)) canonicalArgs[key] = value;
    else if (value !== undefined) unknownKeys.push(key);
  }

  const resolved = exposure.resolveAction(canonicalArgs);
  const action = findAction(resolved.action);
  if (!action) {
    return { action: resolved.action, parsedArgs: resolved.args, unknownKeys, ignoredKeys: [], warnings: [] };
  }

  const parsedArgs = toJsonObject(action.inputSchema.parse(resolved.args));
  const parsedFingerprint = stableJson(parsedArgs);
  const actionKeys = collectObjectKeys(action.inputSchema as ZodTypeAny);
  const ignoredKeys = Object.keys(canonicalArgs).filter((key) => {
    if (key === "action" || canonicalArgs[key] === undefined) return false;
    if (actionKeys?.has(key) && Object.prototype.hasOwnProperty.call(resolved.args, key)) return false;
    return !isConsumedByAction(exposure, action, canonicalArgs, key, resolved.action, parsedFingerprint);
  });

  const discarded = [...unknownKeys, ...ignoredKeys];
  const warnings = discarded.length > 0
    ? [`Ignored unknown parameter(s) for action '${resolved.action}': ${discarded.join(", ")}.`]
    : [];
  return { action: resolved.action, parsedArgs, unknownKeys, ignoredKeys, warnings };
}

export function validKeysForAction(
  exposure: NormalizableExposure,
  action: NormalizableAction | undefined,
): string[] {
  const actionKeys = action ? collectObjectKeys(action.inputSchema as ZodTypeAny) : undefined;
  const declared = actionKeys
    ? [...actionKeys].filter((key) => key in exposure.inputShape)
    : [];
  return (declared.length > 0 ? declared : Object.keys(exposure.inputShape)).sort();
}

export function assertNoDiscardedParameters(
  exposure: NormalizableExposure,
  normalized: NormalizedCall,
  action: NormalizableAction | undefined,
): void {
  const discarded = [...normalized.unknownKeys, ...normalized.ignoredKeys];
  if (discarded.length === 0 || !isStrictParamsMode()) return;
  throw new UnknownParametersError(
    `Unknown parameter(s) for ${exposure.toolName} action '${normalized.action}': ${discarded.join(", ")}. ` +
    `Valid parameters: ${validKeysForAction(exposure, action).join(", ")}.`,
  );
}
