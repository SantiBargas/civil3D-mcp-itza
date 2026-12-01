import { z } from "zod";
import { withApplicationConnection } from "../../utils/ConnectionManager.js";
import type { DomainToolDefinition } from "../domainRuntime.js";
import {
  filterCatalog,
  findCatalogSubassembly,
  loadSubassemblyCatalog,
  suggestCatalogSubassemblies,
  type CatalogSubassembly,
  type SubassemblyCatalog,
} from "../subassemblyCatalog.js";

const GenericAssemblyResponseSchema = z.object({}).passthrough();

const AssemblyParameterValueSchema = z.union([z.number(), z.string(), z.boolean()]);

// passthrough: the plugin adds fields (type, handle...) that a strict schema would silently drop.
const AssemblySummarySchema = z.object({
  name: z.string(),
  handle: z.string(),
  subassemblyCount: z.number(),
  usedByCorridors: z.array(z.string()),
  layers: z.array(z.string()).optional(),
}).passthrough();

const AssemblyListResponseSchema = z.object({
  assemblies: z.array(AssemblySummarySchema),
}).passthrough();

const SubassemblySchema = z.object({
  name: z.string(),
  side: z.string(),
  className: z.string(),
  parameters: z.record(AssemblyParameterValueSchema),
  points: z.array(z.object({
    index: z.number(),
    offset: z.number(),
    elevation: z.number(),
    codes: z.array(z.string()),
  }).passthrough()).optional(),
}).passthrough();

const AssemblyDetailResponseSchema = z.object({
  name: z.string(),
  handle: z.string(),
  style: z.string().nullable(),
  subassemblies: z.array(SubassemblySchema),
  usedByCorridors: z.array(z.string()),
}).passthrough();

const SIDE_VALUES = ["Left", "Right", "Both", "None"] as const;
type SubassemblySide = typeof SIDE_VALUES[number];
const ASSEMBLY_TYPES = ["UndividedCrownedRoad", "UndividedPlanarRoad", "DividedCrownedRoad", "DividedPlanarRoad", "Other", "Railway"] as const;
const CATALOG_VERSIONS = ["2026", "2027"] as const;
const SkipCatalogValidationSchema = z.boolean().optional()
  .describe("create_subassembly: skip the stock metric catalog check (own DLLs, other catalog languages/versions). side is then required and parameter Keys are not checked.");

const canonicalAssemblyInputShape = {
  action: z.enum(["list", "get", "create", "create_subassembly", "edit", "delete", "catalog_list", "catalog_get"]),
  name: z.string().optional(),
  insertionPoint: z.object({
    x: z.number(),
    y: z.number(),
  }).optional(),
  description: z.string().optional(),
  assemblyType: z.enum(ASSEMBLY_TYPES).optional(),
  assemblyName: z.string().optional(),
  subassemblyType: z.string().optional(),
  side: z.enum(SIDE_VALUES).optional(),
  parameters: z.record(AssemblyParameterValueSchema).optional(),
  subassemblyName: z.string().optional(),
  attachTo: z.string().optional(),
  attachPointIndex: z.number().int().nonnegative().optional(),
  delete: z.boolean().optional(),
  query: z.string().optional(),
  catalog: z.string().optional(),
  version: z.enum(CATALOG_VERSIONS).optional(),
  skipCatalogValidation: SkipCatalogValidationSchema,
};

const AssemblyListArgsSchema = z.object({
  action: z.literal("list"),
});

const requireAssemblyName = (value: { name?: string; assemblyName?: string }, ctx: z.RefinementCtx): void => {
  if (!value.name && !value.assemblyName) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, message: "name (assembly name) is required.", path: ["name"] });
  }
};

// assemblyName is accepted as an alias of name: create_subassembly/edit use assemblyName for the same thing.
const AssemblyGetArgsSchema = z.object({
  action: z.literal("get"),
  name: z.string().optional(),
  assemblyName: z.string().optional(),
}).superRefine(requireAssemblyName);

const AssemblyCreateArgsSchema = z.object({
  action: z.literal("create"),
  name: z.string(),
  insertionPoint: z.object({
    x: z.number(),
    y: z.number(),
  }),
  assemblyType: z.enum(ASSEMBLY_TYPES),
  description: z.string().optional(),
});

const AssemblyCreateSubassemblyArgsSchema = z.object({
  action: z.literal("create_subassembly"),
  assemblyName: z.string(),
  subassemblyType: z.string(),
  // Omitted/None = centered subassembly without Side (Channel, TrenchPipe...). Both creates a "-Left" and a "-Right" copy.
  side: z.enum(SIDE_VALUES).optional(),
  parameters: z.record(AssemblyParameterValueSchema).optional(),
  name: z.string().optional(),
  // Alias of name: the canonical tool shares `name` with get/create, so callers reach for this one.
  subassemblyName: z.string().optional(),
  // Without attachTo the subassembly hooks to the assembly baseline point.
  attachTo: z.string().optional(),
  attachPointIndex: z.number().int().nonnegative().optional(),
  version: z.enum(CATALOG_VERSIONS).optional(),
  skipCatalogValidation: SkipCatalogValidationSchema,
});

const AssemblyDeleteArgsSchema = z.object({
  action: z.literal("delete"),
  name: z.string().optional(),
  assemblyName: z.string().optional(),
}).superRefine(requireAssemblyName);

const AssemblyEditArgsSchema = z.object({
  action: z.literal("edit"),
  assemblyName: z.string(),
  subassemblyName: z.string(),
  parameters: z.record(AssemblyParameterValueSchema).optional(),
  delete: z.boolean().optional(),
  // Declared only to reject it: in edit, `name` would be ambiguous (assembly or subassembly).
  name: z.string().optional(),
}).superRefine((value, ctx) => {
  if (value.name !== undefined) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      message: "edit does not take name: use assemblyName for the assembly and subassemblyName for the subassembly.",
      path: ["name"],
    });
  }
  const hasParameters = value.parameters !== undefined && Object.keys(value.parameters).length > 0;
  if (hasParameters === Boolean(value.delete)) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      message: "edit needs either parameters (to change) or delete: true, not both. Use action get to inspect.",
      path: ["parameters"],
    });
  }
});

const AssemblyCatalogListArgsSchema = z.object({
  action: z.literal("catalog_list"),
  query: z.string().optional(),
  catalog: z.string().optional(),
  version: z.enum(CATALOG_VERSIONS).optional(),
});

const AssemblyCatalogGetArgsSchema = z.object({
  action: z.literal("catalog_get"),
  subassemblyType: z.string(),
  version: z.enum(CATALOG_VERSIONS).optional(),
});

function domainError(code: string, message: string): Error {
  const error = new Error(message) as Error & { code: string };
  error.code = code;
  return error;
}

function tryLoadCatalog(version?: string): SubassemblyCatalog | null {
  try {
    return loadSubassemblyCatalog({ version });
  } catch {
    return null;
  }
}

export interface ValidatedSubassemblyRequest {
  subassemblyType: string;
  side: SubassemblySide;
}

// Without a readable catalog the request goes through unchanged: the plugin still validates against Civil 3D.
export function validateSubassemblyRequest(
  catalog: SubassemblyCatalog | null,
  subassemblyType: string,
  side: SubassemblySide | undefined,
  parameters: Record<string, unknown>,
): ValidatedSubassemblyRequest {
  const sideKey = Object.keys(parameters).find((key) => key.toLowerCase() === "side");
  if (sideKey) {
    throw domainError("CIVIL3D.INVALID_INPUT", `Do not pass '${sideKey}' inside parameters: use the side argument (Left, Right, Both or None).`);
  }
  if (!catalog) {
    if (!side) throw domainError("CIVIL3D.INVALID_INPUT", "side is required (Left, Right, Both, or None for centered subassemblies).");
    return { subassemblyType, side };
  }

  const entry = findCatalogSubassembly(catalog, subassemblyType);
  if (!entry) {
    const suggestions = suggestCatalogSubassemblies(catalog, subassemblyType);
    throw domainError(
      "CIVIL3D.INVALID_INPUT",
      `Subassembly class '${subassemblyType}' is not in the stock metric catalog (${catalog.directory}).` +
      (suggestions.length > 0 ? ` Did you mean: ${suggestions.join(", ")}?` : "") +
      " Use action catalog_list to see the available classes.",
    );
  }

  const validKeys = new Set(entry.parameters.map((parameter) => parameter.key.toLowerCase()));
  const unknown = Object.keys(parameters).filter((key) => !validKeys.has(key.toLowerCase()));
  if (unknown.length > 0) {
    throw domainError(
      "CIVIL3D.INVALID_INPUT",
      `Unknown parameter(s) for ${entry.className}: ${unknown.join(", ")}. ` +
      `Valid keys: ${entry.parameters.filter((p) => p.key.toLowerCase() !== "side").map((p) => p.key).join(", ")}.`,
    );
  }

  if (entry.hasSide) {
    if (!side || side === "None") {
      throw domainError("CIVIL3D.INVALID_INPUT", `${entry.className} has a Side: pass side Left, Right or Both.`);
    }
    return { subassemblyType: entry.className, side };
  }
  if (side === "Both") {
    throw domainError(
      "CIVIL3D.INVALID_INPUT",
      `${entry.className} is centered (no Side parameter): side Both would create two overlapping copies. Omit side or use None.`,
    );
  }
  return { subassemblyType: entry.className, side: "None" };
}

export function summarizeCatalog(catalog: SubassemblyCatalog, entries: CatalogSubassembly[]): Record<string, unknown> {
  const byCatalog = new Map<string, string[]>();
  for (const entry of entries) {
    const list = byCatalog.get(entry.catalog) ?? [];
    list.push(entry.className);
    byCatalog.set(entry.catalog, list);
  }
  return {
    directory: catalog.directory,
    version: catalog.version ?? null,
    count: entries.length,
    catalogs: [...byCatalog.entries()].map(([name, subassemblies]) => ({ name, subassemblies })),
    withoutSide: entries.filter((entry) => !entry.hasSide).map((entry) => entry.className),
  };
}

export const ASSEMBLY_DOMAIN_DEFINITION: DomainToolDefinition = {
  domain: "assembly",
  actions: {
    list: {
      action: "list",
      inputSchema: AssemblyListArgsSchema,
      responseSchema: AssemblyListResponseSchema,
      capabilities: ["query"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["listAssemblies"],
      execute: async () => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("listAssemblies", {}),
      ),
    },
    get: {
      action: "get",
      inputSchema: AssemblyGetArgsSchema,
      responseSchema: AssemblyDetailResponseSchema,
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getAssembly"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getAssembly", {
          name: args.name ?? args.assemblyName,
        }),
      ),
    },
    create: {
      action: "create",
      inputSchema: AssemblyCreateArgsSchema,
      responseSchema: GenericAssemblyResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createAssembly"],
      execute: async (args) => await withApplicationConnection(async (appClient) => {
        const insertionPoint = args.insertionPoint as { x: number; y: number };
        return await appClient.sendCommand("createAssembly", {
          name: args.name,
          insertX: insertionPoint.x,
          insertY: insertionPoint.y,
          assemblyType: args.assemblyType,
          description: args.description ?? "",
        });
      }),
    },
    create_subassembly: {
      action: "create_subassembly",
      inputSchema: AssemblyCreateSubassemblyArgsSchema,
      responseSchema: GenericAssemblyResponseSchema,
      capabilities: ["create", "edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createSubassembly"],
      execute: async (args) => {
        const parameters = (args.parameters ?? {}) as Record<string, unknown>;
        const validated = validateSubassemblyRequest(
          args.skipCatalogValidation === true ? null : tryLoadCatalog(args.version as string | undefined),
          args.subassemblyType as string,
          args.side as SubassemblySide | undefined,
          parameters,
        );
        return await withApplicationConnection(
          async (appClient) => await appClient.sendCommand("createSubassembly", {
            assemblyName: args.assemblyName,
            subassemblyType: validated.subassemblyType,
            side: validated.side,
            parameters,
            name: args.name ?? args.subassemblyName ?? null,
            attachTo: args.attachTo ?? null,
            attachPointIndex: args.attachPointIndex ?? null,
          }),
        );
      },
    },
    edit: {
      action: "edit",
      inputSchema: AssemblyEditArgsSchema,
      responseSchema: GenericAssemblyResponseSchema,
      capabilities: ["edit", "delete"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["editAssembly"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("editAssembly", {
          assemblyName: args.assemblyName,
          subassemblyName: args.subassemblyName,
          parameters: args.delete ? null : args.parameters ?? null,
          delete: args.delete ?? false,
        }),
      ),
    },
    delete: {
      action: "delete",
      inputSchema: AssemblyDeleteArgsSchema,
      responseSchema: GenericAssemblyResponseSchema,
      capabilities: ["delete"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["deleteAssembly"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("deleteAssembly", {
          name: args.name ?? args.assemblyName,
        }),
      ),
    },
    catalog_list: {
      action: "catalog_list",
      inputSchema: AssemblyCatalogListArgsSchema,
      responseSchema: GenericAssemblyResponseSchema,
      capabilities: ["query"],
      requiresActiveDrawing: false,
      safeForRetry: true,
      execute: async (args) => {
        const catalog = loadSubassemblyCatalog({ version: args.version as string | undefined });
        return summarizeCatalog(catalog, filterCatalog(catalog, args.query as string | undefined, args.catalog as string | undefined));
      },
    },
    catalog_get: {
      action: "catalog_get",
      inputSchema: AssemblyCatalogGetArgsSchema,
      responseSchema: GenericAssemblyResponseSchema,
      capabilities: ["query"],
      requiresActiveDrawing: false,
      safeForRetry: true,
      execute: async (args) => {
        const catalog = loadSubassemblyCatalog({ version: args.version as string | undefined });
        const subassemblyType = args.subassemblyType as string;
        const entry = findCatalogSubassembly(catalog, subassemblyType);
        if (!entry) {
          const suggestions = suggestCatalogSubassemblies(catalog, subassemblyType);
          throw domainError(
            "CIVIL3D.OBJECT_NOT_FOUND",
            `Subassembly class '${subassemblyType}' was not found in ${catalog.directory}.` +
            (suggestions.length > 0 ? ` Did you mean: ${suggestions.join(", ")}?` : ""),
          );
        }
        return { directory: catalog.directory, version: catalog.version ?? null, ...entry };
      },
    },
  },
  exposures: [
    {
      toolName: "civil3d_assembly",
      displayName: "Civil 3D Assembly",
      description: "Lists, inspects, creates, edits, and deletes Civil 3D assemblies and subassemblies through a single domain tool. catalog_list/catalog_get read the stock metric subassembly catalog (.NET class such as Subassembly.Channel, parameter Keys and defaults) without needing a drawing.",
      inputShape: canonicalAssemblyInputShape,
      supportedActions: ["list", "get", "create", "create_subassembly", "edit", "delete", "catalog_list", "catalog_get"],
      resolveAction: (rawArgs) => ({
        action: String(rawArgs.action ?? ""),
        args: rawArgs,
      }),
    },
    {
      toolName: "civil3d_assembly_create",
      displayName: "Civil 3D Assembly Create",
      description: "Creates a new Civil 3D assembly at a specified model-space location.",
      inputShape: {
        name: z.string(),
        insertionPoint: z.object({
          x: z.number(),
          y: z.number(),
        }),
        assemblyType: z.enum(ASSEMBLY_TYPES),
        description: z.string().optional(),
      },
      supportedActions: ["create"],
      resolveAction: (rawArgs) => ({
        action: "create",
        args: {
          action: "create",
          name: rawArgs.name,
          insertionPoint: rawArgs.insertionPoint,
          assemblyType: rawArgs.assemblyType,
          description: rawArgs.description,
        },
      }),
    },
    {
      toolName: "civil3d_subassembly_create",
      displayName: "Civil 3D Subassembly Create",
      description: "Adds a subassembly from the Civil 3D catalog to an existing assembly.",
      inputShape: {
        assemblyName: z.string(),
        subassemblyType: z.string(),
        side: z.enum(SIDE_VALUES).optional(),
        parameters: z.record(AssemblyParameterValueSchema).optional(),
        name: z.string().optional(),
        subassemblyName: z.string().optional(),
        attachTo: z.string().optional(),
        attachPointIndex: z.number().int().nonnegative().optional(),
        version: z.enum(CATALOG_VERSIONS).optional(),
        skipCatalogValidation: SkipCatalogValidationSchema,
      },
      supportedActions: ["create_subassembly"],
      resolveAction: (rawArgs) => ({
        action: "create_subassembly",
        args: {
          action: "create_subassembly",
          assemblyName: rawArgs.assemblyName,
          subassemblyType: rawArgs.subassemblyType,
          side: rawArgs.side,
          parameters: rawArgs.parameters,
          name: rawArgs.name,
          subassemblyName: rawArgs.subassemblyName,
          attachTo: rawArgs.attachTo,
          attachPointIndex: rawArgs.attachPointIndex,
          version: rawArgs.version,
          skipCatalogValidation: rawArgs.skipCatalogValidation,
        },
      }),
    },
    {
      toolName: "civil3d_assembly_edit",
      displayName: "Civil 3D Assembly Edit",
      description: "Modifies an existing Civil 3D assembly: subassembly parameter edits or subassembly deletion.",
      inputShape: {
        assemblyName: z.string(),
        subassemblyName: z.string(),
        parameters: z.record(AssemblyParameterValueSchema).optional(),
        delete: z.boolean().optional(),
      },
      supportedActions: ["edit"],
      resolveAction: (rawArgs) => ({
        action: "edit",
        args: {
          action: "edit",
          assemblyName: rawArgs.assemblyName,
          subassemblyName: rawArgs.subassemblyName,
          parameters: rawArgs.parameters,
          delete: rawArgs.delete,
        },
      }),
    },
  ],
};
