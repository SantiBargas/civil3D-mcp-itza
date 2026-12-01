import { readFileSync, readdirSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { beforeAll, describe, expect, it, vi } from "vitest";
import { z, type ZodTypeAny } from "zod";

const sentCommands = vi.hoisted(() => [] as { method: string; params: unknown }[]);

vi.mock("../src/utils/ConnectionManager.js", () => ({
  withApplicationConnection: async <T>(callback: (client: unknown) => Promise<T> | T): Promise<T> => callback({
    sendCommand: async (method: string, params: unknown): Promise<unknown> => {
      sentCommands.push({ method, params });
      return {};
    },
  }),
}));

import { MIGRATED_DOMAIN_DEFINITIONS } from "../src/tools/toolManifest.js";
import type { DomainToolDefinition } from "../src/tools/domainRuntime.js";

type JsonObject = Record<string, unknown>;

// Known gaps, keyed "<check>:<domain>.<action>:<method or tool>:<key>". Remove an entry when it is fixed;
// the stale-entry test fails until then so the list does not rot.
const KNOWN_GAPS: Record<string, string> = {
  "sent-not-read:grading.group_create:createGradingGroup:description": "handler stub (API_ERROR)",
  "sent-not-read:grading.group_create:createGradingGroup:useProjection": "handler stub (API_ERROR)",
  "sent-not-read:plan_production.sheet_set_create:createSheetSet:description": "TODO",
  "sent-not-read:plan_production.sheet_set_export:exportSheetSet:plotStyleTable": "TODO contrato #8",
  "sent-not-read:quantity_takeoff.surface_volume:qtySurfaceVolume:region": "TODO contrato #5",
  "sent-not-read:sight_distance.calculate:calculateSightDistance:standard": "TODO contrato #7: only AASHTO",
  "sent-not-read:sight_distance.stopping_distance_check:checkStoppingDistance:standard": "TODO contrato #7: only AASHTO",
  "sent-not-read:surface.watershed_add:addSurfaceWatershed:depthThreshold": "handler is NOT_SUPPORTED",
  "sent-not-read:surface.watershed_add:addSurfaceWatershed:mergeAdjacentWatersheds": "handler is NOT_SUPPORTED",
  "sent-not-read:survey.database_create:createSurveyDatabase:path": "handler stub",
  "sent-not-read:survey.network_adjust:adjustSurveyNetwork:method": "handler stub",
  "sent-not-read:survey.network_adjust:adjustSurveyNetwork:confidenceLevel": "handler stub",
  "sent-not-read:survey.network_adjust:adjustSurveyNetwork:applyAdjustment": "handler stub",
  "sent-not-read:survey.figure_create:createSurveyFigure:figureStyle": "handler stub",
  "sent-not-read:survey.figure_create:createSurveyFigure:closed": "handler stub",
  "sent-not-read:survey.figure_create:createSurveyFigure:layer": "handler stub",
  "sent-not-read:survey.landxml_import:importSurveyLandXml:importPoints": "handler stub",
  "sent-not-read:survey.landxml_import:importSurveyLandXml:importAlignments": "handler stub",
  "sent-not-read:survey.landxml_import:importSurveyLandXml:importSurfaces": "handler stub",
  "sent-not-read:survey.landxml_import:importSurveyLandXml:coordinateSystemOverride": "handler stub",
  "sent-not-read:survey.landxml_import:importSurveyLandXml:duplicatePolicy": "handler stub",
  "sent-not-read:workflow.survey_import_adjust_figures:importSurveyLandXml:importPoints": "handler stub",
  "sent-not-read:workflow.survey_import_adjust_figures:importSurveyLandXml:importAlignments": "handler stub",
  "sent-not-read:workflow.survey_import_adjust_figures:importSurveyLandXml:importSurfaces": "handler stub",
  "sent-not-read:workflow.survey_import_adjust_figures:importSurveyLandXml:coordinateSystemOverride": "handler stub",
  "sent-not-read:workflow.survey_import_adjust_figures:importSurveyLandXml:duplicatePolicy": "handler stub",
  "sent-not-read:workflow.survey_import_adjust_figures:adjustSurveyNetwork:method": "handler stub",
  "sent-not-read:workflow.survey_import_adjust_figures:adjustSurveyNetwork:confidenceLevel": "handler stub",
  "sent-not-read:workflow.survey_import_adjust_figures:adjustSurveyNetwork:applyAdjustment": "handler stub",
  "sent-not-read:workflow.survey_import_adjust_figures:createSurveyFigure:figureStyle": "handler stub",
  "sent-not-read:workflow.survey_import_adjust_figures:createSurveyFigure:closed": "handler stub",
  "sent-not-read:workflow.survey_import_adjust_figures:createSurveyFigure:layer": "handler stub",
  "optional-not-sent:hydrology.export_stm:exportStm:filePath": "filePath rejected on purpose in TS",
  "optional-not-sent:hydrology.import_stm:importStm:filePath": "filePath rejected on purpose in TS",
  "optional-not-sent:pipe.automate_profile_view:createProfileFromSurface:layer": "automate_profile_view does not expose it; the C# default is used",
  "optional-not-sent:pipe.automate_profile_view:createProfileFromSurface:style": "automate_profile_view does not expose it; the C# default is used",
  "optional-not-sent:pipe.automate_profile_view:createProfileFromSurface:labelSet": "automate_profile_view does not expose it; the C# default is used",
  "optional-not-sent:qc.generate_report:qcReportGenerate:includeDrawingStandards": "TODO contrato #19",
  "optional-not-sent:pipe.automate_profile_view:createProfileFromSurface:offset": "automate_profile_view does not expose it; the C# default is used",
  "optional-not-sent:pipe.automate_profile_view:profileViewCreate:bandProfiles": "automate_profile_view does not expose it; the C# default is used",
  "optional-not-sent:pipe.automate_profile_view:profileViewCreate:elevationMax": "automate_profile_view does not expose it; the C# default is used",
  "optional-not-sent:pipe.automate_profile_view:profileViewCreate:elevationMin": "automate_profile_view does not expose it; the C# default is used",
  "optional-not-sent:pipe.automate_profile_view:profileViewCreate:stationEnd": "automate_profile_view does not expose it; the C# default is used",
  "optional-not-sent:pipe.automate_profile_view:profileViewCreate:stationStart": "automate_profile_view does not expose it; the C# default is used",
};

// Actions whose synthetic sample fails before reaching sendCommand get a hand-written one, so they are checked too.
const MANUAL_SAMPLES: Record<string, JsonObject> = {
  "assembly.create_subassembly": {
    action: "create_subassembly",
    assemblyName: "A",
    subassemblyType: "Subassembly.BasicLane",
    side: "Right",
    parameters: {},
    name: "N",
    attachTo: "B",
    attachPointIndex: 0,
    skipCatalogValidation: true,
  },
  "quantity_takeoff.export_to_csv": { action: "export_to_csv", outputPath: "C:\\out\\qto.csv", includeSurfaceVolumes: true },
};

// Actions with pluginMethods that legitimately send nothing for their sample. Any other mute action fails.
const MUTE_ACTIONS: Record<string, string> = {};

function unwrapSchema(schema: ZodTypeAny): ZodTypeAny {
  let current = schema;
  for (let depth = 0; depth < 10; depth++) {
    if (current instanceof z.ZodOptional || current instanceof z.ZodNullable) current = current.unwrap() as ZodTypeAny;
    else if (current instanceof z.ZodDefault) current = current.removeDefault() as ZodTypeAny;
    else if (current instanceof z.ZodEffects) current = current.innerType() as ZodTypeAny;
    else if (current instanceof z.ZodLazy) current = current.schema as ZodTypeAny;
    else if (current instanceof z.ZodPipeline) current = current._def.in as ZodTypeAny;
    else if (current instanceof z.ZodCatch || current instanceof z.ZodReadonly) current = current._def.innerType as ZodTypeAny;
    else if (current instanceof z.ZodBranded) current = current.unwrap() as ZodTypeAny;
    else return current;
  }
  return current;
}

function hasDefault(schema: ZodTypeAny): boolean {
  let current = schema;
  for (let depth = 0; depth < 10; depth++) {
    if (current instanceof z.ZodDefault) return true;
    if (current instanceof z.ZodOptional || current instanceof z.ZodNullable) current = current.unwrap() as ZodTypeAny;
    else if (current instanceof z.ZodEffects) current = current.innerType() as ZodTypeAny;
    else return false;
  }
  return false;
}

function sampleValue(schema: ZodTypeAny, depth = 0): unknown {
  if (depth > 6) return undefined;
  const inner = unwrapSchema(schema);
  if (inner instanceof z.ZodString) return "X1";
  if (inner instanceof z.ZodNumber) {
    const min = inner._def.checks.find((check) => check.kind === "min");
    return min && "value" in min ? min.value + 1 : 1;
  }
  if (inner instanceof z.ZodBoolean) return true;
  if (inner instanceof z.ZodLiteral) return inner.value as unknown;
  if (inner instanceof z.ZodEnum) return (inner.options as unknown[])[0];
  if (inner instanceof z.ZodNativeEnum) return Object.values(inner.enum as JsonObject)[0];
  if (inner instanceof z.ZodArray) {
    const item = sampleValue(inner.element as ZodTypeAny, depth + 1);
    const length = inner._def.exactLength?.value ?? Math.max(inner._def.minLength?.value ?? 1, 1);
    return Array.from({ length }, () => item);
  }
  if (inner instanceof z.ZodTuple) return (inner.items as ZodTypeAny[]).map((item) => sampleValue(item, depth + 1));
  if (inner instanceof z.ZodObject) {
    const result: JsonObject = {};
    for (const [key, value] of Object.entries(inner.shape as Record<string, ZodTypeAny>)) {
      result[key] = sampleValue(value, depth + 1);
    }
    return result;
  }
  if (inner instanceof z.ZodUnion || inner instanceof z.ZodDiscriminatedUnion) {
    return sampleValue((inner.options as ZodTypeAny[])[0], depth);
  }
  if (inner instanceof z.ZodIntersection) {
    return {
      ...(sampleValue(inner._def.left as ZodTypeAny, depth) as JsonObject),
      ...(sampleValue(inner._def.right as ZodTypeAny, depth) as JsonObject),
    };
  }
  if (inner instanceof z.ZodRecord) return { k: sampleValue(inner.valueSchema as ZodTypeAny, depth + 1) };
  return "X1";
}

function objectKeys(schema: ZodTypeAny): string[] {
  const inner = unwrapSchema(schema);
  if (inner instanceof z.ZodObject) return Object.keys(inner.shape as JsonObject);
  if (inner instanceof z.ZodUnion || inner instanceof z.ZodDiscriminatedUnion) {
    return [...new Set((inner.options as ZodTypeAny[]).flatMap(objectKeys))];
  }
  if (inner instanceof z.ZodIntersection) {
    return [...objectKeys(inner._def.left as ZodTypeAny), ...objectKeys(inner._def.right as ZodTypeAny)];
  }
  return [];
}

const pluginDirectory = fileURLToPath(new URL("../Civil3D-MCP-Plugin/", import.meta.url));
const csSources = new Map<string, string>(
  (readdirSync(pluginDirectory, { recursive: true }) as string[])
    .filter((file) => file.endsWith(".cs") && !/^(?:obj|bin)[\\/]/.test(file))
    .map((file) => [path.basename(file), readFileSync(path.join(pluginDirectory, file), "utf8")]),
);

function buildDispatcherRoutes(): Map<string, { cls: string; method: string }> {
  const dispatcher = csSources.get("CommandDispatcher.cs") ?? "";
  const routes = new Map<string, { cls: string; method: string }>();
  for (const match of dispatcher.matchAll(/"(\w+)"\s*=>\s*(?:Task\.FromResult<object\?>\()?([A-Za-z0-9_]+)\.([A-Za-z0-9_]+)\(/g)) {
    routes.set(match[1], { cls: match[2], method: match[3] });
  }
  return routes;
}

interface CsMethodBody { signature: string; body: string }

const methodCache = new Map<string, CsMethodBody[]>();
function findCsMethod(cls: string, method: string): CsMethodBody[] {
  const cacheKey = `${cls}.${method}`;
  const cached = methodCache.get(cacheKey);
  if (cached) return cached;
  const found: CsMethodBody[] = [];
  for (const source of csSources.values()) {
    if (!new RegExp(`\\bclass\\s+${cls}\\b`).test(source)) continue;
    const pattern = new RegExp(`(?:static|private|public|internal)[^;{=()]*?\\b${method}\\s*(?:<[^>]*>)?\\(([^)]*)\\)\\s*(?:where[^{]*)?\\{`, "g");
    for (const match of source.matchAll(pattern)) {
      let index = (match.index ?? 0) + match[0].length;
      let depth = 1;
      const start = index;
      while (index < source.length && depth > 0) {
        if (source[index] === "{") depth++;
        else if (source[index] === "}") depth--;
        index++;
      }
      found.push({ signature: match[1], body: source.slice(start, index) });
    }
  }
  methodCache.set(cacheKey, found);
  return found;
}

function parameterVariable(signature: string): string | undefined {
  return signature.match(/JsonObject\??\s+(\w+)/)?.[1];
}

interface CsRead { key: string; required: boolean }

function csReads(cls: string, method: string, seen = new Set<string>(), depth = 0): CsRead[] {
  const cacheKey = `${cls}.${method}`;
  if (seen.has(cacheKey) || depth > 5) return [];
  seen.add(cacheKey);
  const reads: CsRead[] = [];
  for (const { signature, body } of findCsMethod(cls, method)) {
    const variable = parameterVariable(signature);
    if (!variable) continue;
    for (const match of body.matchAll(/PluginRuntime\.(Get\w*?)\s*(?:<[^>]*>)?\(\s*(\w+)\s*,\s*"(\w+)"/g)) {
      if (match[2] === variable) reads.push({ key: match[3], required: /Required/.test(match[1]) });
    }
    for (const match of body.matchAll(new RegExp(`\\b(\\w+)\\s*\\(\\s*${variable}\\s*,\\s*"(\\w+)"`, "g"))) {
      reads.push({ key: match[2], required: false });
    }
    for (const match of body.matchAll(new RegExp(`\\b${variable}\\??\\[\\s*"(\\w+)"`, "g"))) {
      reads.push({ key: match[1], required: false });
    }
    for (const match of body.matchAll(new RegExp(`\\b${variable}\\??\\.(?:TryGetPropertyValue|ContainsKey)\\(\\s*"(\\w+)"`, "g"))) {
      reads.push({ key: match[1], required: false });
    }
    for (const match of body.matchAll(new RegExp(`(?:\\b([A-Z]\\w+)\\.)?\\b([A-Z]\\w*)\\s*(?:<[^>]*>)?\\(([^()]*\\b${variable}\\b[^()]*)\\)`, "g"))) {
      if (match[1] === "PluginRuntime") continue;
      reads.push(...csReads(match[1] ?? cls, match[2], seen, depth + 1));
    }
  }
  return reads;
}

function iteratesParameters(cls: string, method: string): boolean {
  const first = findCsMethod(cls, method)[0];
  const variable = first ? parameterVariable(first.signature) : undefined;
  if (!first || !variable) return true;
  return new RegExp(`Deserialize|\\b${variable}\\??\\.(AsObject|ToJsonString|Select|Where|Keys|Count)\\b|in\\s+${variable}\\b|\\(${variable}\\)|=\\s*${variable}\\s*;`).test(first.body);
}

interface ActionContract {
  domain: string;
  action: string;
  pluginMethods: string[];
  schemaKeys: string[];
  sent: { method: string; keys: string[] }[];
}

async function executeWithMock(execute: (args: JsonObject) => Promise<unknown>, args: JsonObject) {
  sentCommands.length = 0;
  let timer: NodeJS.Timeout | undefined;
  try {
    await Promise.race([
      execute(args),
      new Promise((_, reject) => { timer = setTimeout(() => reject(new Error("timeout")), 2000); }),
    ]);
  } catch {
    // Sample arguments are synthetic; only the commands sent before a failure matter here.
  } finally {
    if (timer) clearTimeout(timer);
  }
  return sentCommands.map(({ method, params }) => ({
    method,
    keys: params && typeof params === "object"
      ? Object.keys(params).filter((key) => (params as JsonObject)[key] !== undefined)
      : [],
  }));
}

const definitions = MIGRATED_DOMAIN_DEFINITIONS as DomainToolDefinition[];
const contracts: ActionContract[] = [];
const findings = {
  unreachable: [] as string[],
  sentNotRead: [] as string[],
  requiredNotSent: [] as string[],
  optionalNotSent: [] as string[],
};

beforeAll(async () => {
  const routes = buildDispatcherRoutes();
  for (const definition of definitions) {
    const canonical = definition.exposures[0];
    for (const [actionName, action] of Object.entries(definition.actions)) {
      const schema = action.inputSchema as unknown as ZodTypeAny;
      const schemaKeys = objectKeys(schema);
      const sampled = (MANUAL_SAMPLES[`${definition.domain}.${actionName}`] ?? sampleValue(schema)) as JsonObject;
      const parsed = schema.safeParse(sampled);
      const sent = await executeWithMock(action.execute, (parsed.success ? parsed.data : sampled) as JsonObject);
      contracts.push({ domain: definition.domain, action: actionName, pluginMethods: action.pluginMethods ?? [], schemaKeys, sent });

      if (canonical?.supportedActions.includes(actionName)) {
        const full: JsonObject = {};
        for (const [key, value] of Object.entries(canonical.inputShape)) full[key] = sampleValue(value as ZodTypeAny);
        if ("action" in canonical.inputShape) full.action = actionName;
        let reachable = new Set<string>();
        try {
          const resolved = canonical.resolveAction(full);
          reachable = new Set(Object.keys(resolved.args).filter((key) => resolved.args[key] !== undefined));
        } catch {
          reachable = new Set();
        }
        for (const key of schemaKeys) {
          if (key !== "action" && !reachable.has(key)) {
            findings.unreachable.push(`unreachable:${definition.domain}.${actionName}:${canonical.toolName}:${key}`);
          }
        }
      }

      const reportedMethods = new Set<string>();
      for (const { method } of sent) {
        if (reportedMethods.has(method)) continue;
        reportedMethods.add(method);
        const route = routes.get(method);
        if (!route) continue;
        const reads = csReads(route.cls, route.method);
        const readKeys = new Set(reads.map((read) => read.key));
        const sentKeys = new Set(sent.filter((entry) => entry.method === method).flatMap((entry) => entry.keys));
        if (!iteratesParameters(route.cls, route.method)) {
          for (const key of sentKeys) {
            if (!readKeys.has(key)) findings.sentNotRead.push(`sent-not-read:${definition.domain}.${actionName}:${method}:${key}`);
          }
        }
        for (const key of new Set(reads.map((read) => read.key))) {
          if (sentKeys.has(key)) continue;
          const entry = `${definition.domain}.${actionName}:${method}:${key}`;
          if (reads.some((read) => read.key === key && read.required)) findings.requiredNotSent.push(`required-not-sent:${entry}`);
          else findings.optionalNotSent.push(`optional-not-sent:${entry}`);
        }
      }
    }
  }
}, 120_000);

function unexpected(found: string[]): string[] {
  return [...new Set(found)].filter((entry) => !(entry in KNOWN_GAPS)).sort();
}

describe("TS <-> C# parameter contract", () => {
  it("executes every domain action with a mocked plugin connection", () => {
    expect(contracts.length).toBeGreaterThan(200);
    expect(contracts.filter((contract) => contract.sent.length > 0).length).toBeGreaterThan(150);
  });

  it("every action that declares plugin methods sends at least one command with its sample", () => {
    const mute = contracts
      .filter((contract) => contract.pluginMethods.length > 0 && contract.sent.length === 0)
      .map((contract) => `${contract.domain}.${contract.action}`)
      .filter((name) => !(name in MUTE_ACTIONS))
      .sort();
    expect(mute).toEqual([]);
  });

  it("every action-schema key is reachable through the canonical tool shape and resolveAction", () => {
    expect(unexpected(findings.unreachable)).toEqual([]);
  });

  it("every key sent to the plugin is read by the C# handler", () => {
    expect(unexpected(findings.sentNotRead)).toEqual([]);
  });

  it("every key the C# handler requires is sent by TS (no exceptions: the call would always fail)", () => {
    expect([...new Set(findings.requiredNotSent)].sort()).toEqual([]);
  });

  it("every optional key the C# handler reads is sent by TS", () => {
    expect(unexpected(findings.optionalNotSent)).toEqual([]);
  });

  it("canonical tool shapes declare no defaults (they would desync the approval fingerprint)", () => {
    const withDefaults = definitions.flatMap((definition) => {
      const canonical = definition.exposures[0];
      return canonical
        ? Object.entries(canonical.inputShape)
          .filter(([, value]) => hasDefault(value as ZodTypeAny))
          .map(([key]) => `${canonical.toolName}.${key}`)
        : [];
    });
    expect(withDefaults).toEqual([]);
  });

  it("has no stale known-gap entries", () => {
    const found = new Set([...findings.unreachable, ...findings.sentNotRead, ...findings.optionalNotSent]);
    expect(Object.keys(KNOWN_GAPS).filter((entry) => !found.has(entry)).sort()).toEqual([]);
  });
});
