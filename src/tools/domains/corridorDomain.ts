import { z } from "zod";
import { withApplicationConnection } from "../../utils/ConnectionManager.js";
import type { DomainToolDefinition } from "../domainRuntime.js";
import { JobLaunchResponseSchema } from "./sharedSchemas.js";

// ─── Shared schemas ───────────────────────────────────────────────────────────

const GenericCorridorResponseSchema = z.object({}).passthrough();

const CorridorStateSchema = z.enum(["built", "out_of_date", "error"]);

const CorridorSummarySchema = z.object({
  name: z.string(),
  handle: z.string(),
  baselineCount: z.number(),
  regionCount: z.number(),
  surfaceCount: z.number(),
  state: CorridorStateSchema,
});

const CorridorListResponseSchema = z.object({
  corridors: z.array(CorridorSummarySchema),
});

const CorridorRegionSchema = z.object({
  name: z.string(),
  assemblyName: z.string(),
  startStation: z.number(),
  endStation: z.number(),
  frequency: z.number(),
  frequencyAtCurves: z.number().optional(),
});

const CorridorBaselineSchema = z.object({
  name: z.string(),
  baselineType: z.enum(["alignment", "feature_line"]).optional(),
  alignmentName: z.string().nullable(),
  profileName: z.string().nullable(),
  regions: z.array(CorridorRegionSchema),
});

const CorridorSurfaceSchema = z.object({
  name: z.string(),
  boundaries: z.array(z.string()),
  linkCodes: z.array(z.string()).optional(),
  featureLineCodes: z.array(z.string()).optional(),
  overhangCorrection: z.string().optional(),
});

const CorridorDetailResponseSchema = z.object({
  name: z.string(),
  handle: z.string(),
  style: z.string(),
  layer: z.string(),
  baselines: z.array(CorridorBaselineSchema),
  surfaces: z.array(CorridorSurfaceSchema),
  featureLineCount: z.number(),
  state: CorridorStateSchema,
});

const CorridorSurfacesResponseSchema = z.object({
  corridorName: z.string().optional(),
  surfaces: z.array(CorridorSurfaceSchema),
});

const CorridorFeatureLineSchema = z.record(z.unknown());

const CorridorFeatureLinesResponseSchema = z.object({
  corridorName: z.string().optional(),
  featureLines: z.array(CorridorFeatureLineSchema),
});

// The plugin now returns {jobId, state:"running", message} and completes the
// rebuild on a background task. Use the shared job-launch envelope so the
// contract is explicit.
const CorridorRebuildResponseSchema = JobLaunchResponseSchema;

const CorridorVolumesResponseSchema = z.object({
  cutVolume: z.number(),
  fillVolume: z.number(),
  netVolume: z.number(),
  units: z.object({
    volume: z.string(),
    area: z.string().optional(),
  }),
});

const CorridorFullSummaryResponseSchema = z.object({
  corridor: CorridorDetailResponseSchema,
  surfaceInventory: CorridorSurfacesResponseSchema,
  volumeAnalysis: CorridorVolumesResponseSchema.nullable(),
  summary: z.object({
    baselineCount: z.number(),
    regionCount: z.number(),
    corridorSurfaceCount: z.number(),
    featureLineCount: z.number(),
    state: CorridorStateSchema,
    totalRegionLength: z.number(),
    selectedCorridorSurface: z.string().nullable(),
    referenceSurface: z.string().nullable(),
    volumeComputationStatus: z.enum(["computed", "skipped"]),
  }),
});

// ─── Per-action input schemas ─────────────────────────────────────────────────

const CorridorListArgsSchema = z.object({
  action: z.literal("list"),
});

const CorridorGetArgsSchema = z.object({
  action: z.literal("get"),
  name: z.string(),
});

const CorridorRebuildArgsSchema = z.object({
  action: z.literal("rebuild"),
  name: z.string(),
});

const CorridorGetSurfacesArgsSchema = z.object({
  action: z.literal("get_surfaces"),
  name: z.string(),
});

const CorridorGetFeatureLinesArgsSchema = z.object({
  action: z.literal("get_feature_lines"),
  name: z.string(),
});

const CorridorComputeVolumesArgsSchema = z.object({
  action: z.literal("compute_volumes"),
  name: z.string(),
  corridorSurface: z.string(),
  referenceSurface: z.string(),
});

const CorridorSummaryArgsSchema = z.object({
  action: z.literal("summary"),
  name: z.string(),
  corridorSurface: z.string().optional(),
  referenceSurface: z.string().optional(),
});

const CorridorTargetMappingGetArgsSchema = z.object({
  action: z.literal("target_mapping_get"),
  name: z.string(),
  regionIndex: z.number().int().nonnegative().optional(),
  baselineIndex: z.number().int().nonnegative().optional(),
});

const RebuildFlagSchema = z.boolean().optional()
  .describe("Default true. false skips the rebuild so several edits can be chained; finish with action 'rebuild' (runs as a job).");

const CorridorTargetSchema = z.object({
  parameterName: z.string(),
  targetType: z.enum(["surface", "alignment", "profile", "polyline", "featureline"]),
  targetName: z.string().optional().describe("Object name. Polylines have no name: pass targetHandle (or the handle here)."),
  targetHandle: z.string().optional().describe("Object handle (hex); required for polylines, optional for the rest."),
  alignmentName: z.string().optional().describe("For profile targets: the alignment that owns the profile (required when the name repeats)."),
  subassemblyName: z.string().optional().describe("Only subassemblies whose name contains this text (e.g. \"Left\"); omit to apply to all."),
}).refine(
  (target) => target.targetName !== undefined || target.targetHandle !== undefined,
  { message: "Each target needs targetName or targetHandle." },
);

const FrequencyOptionsSchema = z.object({
  atHorizontalGeometryPoints: z.boolean().optional(),
  atSuperelevationCriticalPoints: z.boolean().optional(),
  atProfileGeometryPoints: z.boolean().optional(),
  atProfileHighLowPoints: z.boolean().optional(),
  atOffsetTargetGeometryPoints: z.boolean().optional(),
  adjacentToOffsetTargetStartEnd: z.boolean().optional(),
}).describe("Extra sections at geometry points (AppliedAssemblySetting flags).");

const CorridorTargetMappingSetArgsSchema = z.object({
  action: z.literal("target_mapping_set"),
  name: z.string(),
  regionIndex: z.number().int().nonnegative().optional(),
  allRegions: z.boolean().optional().describe("Apply the targets to every region of the baseline (regionIndex is ignored)."),
  baselineIndex: z.number().int().nonnegative().optional(),
  targets: z.array(CorridorTargetSchema),
  rebuild: RebuildFlagSchema,
});

const CorridorSurfaceRequestSchema = z.object({
  name: z.string(),
  // Defaults to ["Top"] in the plugin when omitted or empty.
  linkCodes: z.array(z.string()).optional(),
  featureLineCodes: z.array(z.string()).optional().describe("Corridor feature line codes added as breaklines (e.g. [\"ETW\", \"Back_Curb\"])."),
  boundary: z.string().optional().describe("Outer boundary: \"extents\" (corridor extents) or a feature line code such as \"Daylight\". Recommended for volumes on curved streets."),
  overhangCorrection: z.enum(["none", "top_links", "bottom_links"]).optional(),
  style: z.string().optional().describe("Surface style name; error if it does not exist."),
  replaceBoundary: z.boolean().optional().describe("Default true: a new boundary removes the surface's other outside boundaries (reported in removedBoundaries). false keeps them."),
});

const CorridorCreateArgsSchema = z.object({
  action: z.literal("create"),
  name: z.string(),
  alignmentName: z.string(),
  profileName: z.string(),
  assemblyName: z.string(),
  startStation: z.number().optional(),
  endStation: z.number().optional(),
  frequency: z.number().positive().optional(),
  frequencyAtCurves: z.number().positive().optional(),
  frequencyOptions: FrequencyOptionsSchema.optional(),
  targetSurface: z.string().optional(),
  corridorSurfaces: z.array(CorridorSurfaceRequestSchema).optional(),
  style: z.string().optional().describe("Corridor style name; error if it does not exist."),
  codeSetStyle: z.string().optional().describe("Code set style name; error if it does not exist."),
  rebuild: RebuildFlagSchema,
}).refine(
  (args) => args.rebuild !== false || (args.corridorSurfaces ?? []).length === 0,
  { message: "corridorSurfaces need a rebuilt corridor: omit rebuild:false or add them later with surface_add." },
);

const CorridorDeleteArgsSchema = z.object({
  action: z.literal("delete"),
  name: z.string(),
});

const CorridorSurfaceAddArgsSchema = z.object({
  action: z.literal("surface_add"),
  name: z.string(),
  corridorSurfaces: z.array(CorridorSurfaceRequestSchema).min(1),
  rebuild: RebuildFlagSchema,
});

const CorridorSurfaceDeleteArgsSchema = z.object({
  action: z.literal("surface_delete"),
  name: z.string(),
  corridorSurface: z.string(),
});

const CorridorSurfaceEditArgsSchema = z.object({
  action: z.literal("surface_edit"),
  name: z.string(),
  corridorSurface: z.string(),
  linkCodes: z.array(z.string()).optional().describe("Link codes to add (existing ones are kept)."),
  featureLineCodes: CorridorSurfaceRequestSchema.shape.featureLineCodes,
  boundary: CorridorSurfaceRequestSchema.shape.boundary,
  overhangCorrection: CorridorSurfaceRequestSchema.shape.overhangCorrection,
  style: CorridorSurfaceRequestSchema.shape.style,
  replaceBoundary: CorridorSurfaceRequestSchema.shape.replaceBoundary,
  rebuild: RebuildFlagSchema,
}).refine(
  (args) => args.linkCodes !== undefined || args.featureLineCodes !== undefined || args.boundary !== undefined
    || args.overhangCorrection !== undefined || args.style !== undefined,
  { message: "Pass at least one of linkCodes, featureLineCodes, boundary, overhangCorrection or style." },
);

const CorridorStyleSetArgsSchema = z.object({
  action: z.literal("style_set"),
  name: z.string(),
  style: z.string().optional().describe("Corridor style name; error if it does not exist."),
  codeSetStyle: z.string().optional().describe("Code set style name; error if it does not exist."),
}).refine(
  (args) => args.style !== undefined || args.codeSetStyle !== undefined,
  { message: "Pass style, codeSetStyle or both." },
);

const CorridorBaselineAddArgsSchema = z.object({
  action: z.literal("baseline_add"),
  name: z.string(),
  alignmentName: z.string(),
  profileName: z.string(),
  baselineName: z.string().optional(),
  assemblyName: z.string().optional().describe("If given, also adds one region (startStation/endStation default to the whole alignment)."),
  startStation: z.number().optional(),
  endStation: z.number().optional(),
  frequency: z.number().positive().optional(),
  frequencyAtCurves: z.number().positive().optional(),
  frequencyOptions: FrequencyOptionsSchema.optional(),
  targetSurface: z.string().optional(),
  rebuild: RebuildFlagSchema,
});

const CorridorBaselineDeleteArgsSchema = z.object({
  action: z.literal("baseline_delete"),
  name: z.string(),
  baselineIndex: z.number().int().nonnegative(),
  rebuild: RebuildFlagSchema,
});

const CorridorFeatureLinesExportArgsSchema = z.object({
  action: z.literal("feature_lines_export"),
  name: z.string(),
  codes: z.array(z.string()).min(1).describe("Feature line codes from get_feature_lines (e.g. [\"Back_Curb\", \"Daylight\"])."),
  baselineIndex: z.number().int().nonnegative().optional(),
  exportAs: z.enum(["polyline3d", "feature_line"]).optional().describe("Default polyline3d."),
  siteName: z.string().optional().describe("Site for exported feature lines (exportAs feature_line)."),
  dynamic: z.boolean().optional().describe("Feature lines stay linked to the corridor (default true)."),
  layer: z.string().optional().describe("Existing layer for the exported objects."),
});

const CorridorRegionEditArgsSchema = z.object({
  action: z.literal("region_edit"),
  name: z.string(),
  baselineIndex: z.number().int().nonnegative().optional(),
  regionIndex: z.number().int().nonnegative(),
  startStation: z.number().optional(),
  endStation: z.number().optional(),
  assemblyName: z.string().optional(),
  frequency: z.number().positive().optional(),
  frequencyAtCurves: z.number().positive().optional(),
  frequencyOptions: FrequencyOptionsSchema.optional(),
  targetSurface: z.string().optional().describe("Assigns this surface to every surface target of the region (pass it when changing assemblyName)."),
  rebuild: RebuildFlagSchema,
}).refine(
  (args) => args.startStation !== undefined || args.endStation !== undefined || args.assemblyName !== undefined
    || args.frequency !== undefined || args.frequencyAtCurves !== undefined
    || args.frequencyOptions !== undefined || args.targetSurface !== undefined,
  { message: "Pass at least one of startStation, endStation, assemblyName, frequency, frequencyAtCurves, frequencyOptions or targetSurface." },
);

const KneePointsSchema = z.number().positive().optional()
  .describe("Not supported by Civil 3D 2026: accepted and ignored (the response carries a warning).");

const CorridorRegionAddArgsSchema = z.object({
  action: z.literal("region_add"),
  name: z.string(),
  baselineIndex: z.number().int().nonnegative().optional(),
  assemblyName: z.string(),
  startStation: z.number(),
  endStation: z.number(),
  frequency: z.number().positive().optional(),
  frequencyAtCurves: z.number().positive().optional(),
  frequencyAtKneePoints: KneePointsSchema,
  frequencyOptions: FrequencyOptionsSchema.optional(),
  targetSurface: z.string().optional(),
  rebuild: RebuildFlagSchema,
});

const CorridorRegionDeleteArgsSchema = z.object({
  action: z.literal("region_delete"),
  name: z.string(),
  baselineIndex: z.number().int().nonnegative().optional(),
  regionIndex: z.number().int().nonnegative(),
  rebuild: RebuildFlagSchema,
});

// ─── Canonical input shape ────────────────────────────────────────────────────

const canonicalCorridorInputShape = {
  action: z.enum([
    "list",
    "get",
    "rebuild",
    "get_surfaces",
    "get_feature_lines",
    "compute_volumes",
    "summary",
    "target_mapping_get",
    "target_mapping_set",
    "create",
    "delete",
    "surface_add",
    "surface_delete",
    "region_add",
    "region_edit",
    "region_delete",
    "surface_edit",
    "style_set",
    "baseline_add",
    "baseline_delete",
    "feature_lines_export",
  ]),
  name: z.string().optional(),
  alignmentName: z.string().optional(),
  profileName: z.string().optional(),
  targetSurface: z.string().optional(),
  corridorSurfaces: z.array(CorridorSurfaceRequestSchema).optional(),
  corridorSurface: z.string().optional(),
  referenceSurface: z.string().optional(),
  regionIndex: z.number().int().nonnegative().optional(),
  allRegions: z.boolean().optional(),
  baselineIndex: z.number().int().nonnegative().optional(),
  targets: z.array(CorridorTargetSchema).optional(),
  assemblyName: z.string().optional(),
  startStation: z.number().optional(),
  endStation: z.number().optional(),
  frequency: z.number().positive().optional(),
  frequencyAtCurves: z.number().positive().optional(),
  frequencyAtKneePoints: KneePointsSchema,
  frequencyOptions: FrequencyOptionsSchema.optional(),
  rebuild: RebuildFlagSchema,
  style: z.string().optional().describe("style_set/create: corridor style. surface_edit: surface style."),
  codeSetStyle: z.string().optional(),
  linkCodes: z.array(z.string()).optional(),
  featureLineCodes: z.array(z.string()).optional(),
  boundary: z.string().optional(),
  replaceBoundary: z.boolean().optional(),
  overhangCorrection: z.enum(["none", "top_links", "bottom_links"]).optional(),
  baselineName: z.string().optional(),
  codes: z.array(z.string()).optional(),
  exportAs: z.enum(["polyline3d", "feature_line"]).optional(),
  siteName: z.string().optional(),
  dynamic: z.boolean().optional(),
  layer: z.string().optional(),
};

// ─── Domain definition ────────────────────────────────────────────────────────

export const CORRIDOR_DOMAIN_DEFINITION: DomainToolDefinition = {
  domain: "corridor",
  actions: {
    list: {
      action: "list",
      inputSchema: CorridorListArgsSchema,
      responseSchema: CorridorListResponseSchema,
      capabilities: ["query"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["listCorridors"],
      execute: async () => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("listCorridors", {}),
      ),
    },
    get: {
      action: "get",
      inputSchema: CorridorGetArgsSchema,
      responseSchema: CorridorDetailResponseSchema,
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getCorridor"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getCorridor", {
          name: args.name,
        }),
      ),
    },
    rebuild: {
      action: "rebuild",
      inputSchema: CorridorRebuildArgsSchema,
      responseSchema: CorridorRebuildResponseSchema,
      capabilities: ["manage"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["rebuildCorridor"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("rebuildCorridor", {
          name: args.name,
        }),
      ),
    },
    get_surfaces: {
      action: "get_surfaces",
      inputSchema: CorridorGetSurfacesArgsSchema,
      responseSchema: CorridorSurfacesResponseSchema,
      capabilities: ["query"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getCorridorSurfaces"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getCorridorSurfaces", {
          name: args.name,
        }),
      ),
    },
    get_feature_lines: {
      action: "get_feature_lines",
      inputSchema: CorridorGetFeatureLinesArgsSchema,
      responseSchema: CorridorFeatureLinesResponseSchema,
      capabilities: ["query"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getCorridorFeatureLines"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getCorridorFeatureLines", {
          name: args.name,
        }),
      ),
    },
    compute_volumes: {
      action: "compute_volumes",
      inputSchema: CorridorComputeVolumesArgsSchema,
      responseSchema: CorridorVolumesResponseSchema,
      capabilities: ["analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["computeCorridorVolumes"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("computeCorridorVolumes", {
          name: args.name,
          corridorSurface: args.corridorSurface,
          referenceSurface: args.referenceSurface,
        }),
      ),
    },
    summary: {
      action: "summary",
      inputSchema: CorridorSummaryArgsSchema,
      responseSchema: CorridorFullSummaryResponseSchema,
      capabilities: ["query", "analyze", "generate"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getCorridor", "getCorridorSurfaces", "computeCorridorVolumes"],
      execute: async (args) => await withApplicationConnection(async (appClient) => {
        const corridor = CorridorDetailResponseSchema.parse(
          await appClient.sendCommand("getCorridor", { name: args.name }),
        );

        const surfaceInventory = CorridorSurfacesResponseSchema.parse(
          await appClient.sendCommand("getCorridorSurfaces", { name: args.name }),
        );

        const selectedCorridorSurface = (args.corridorSurface as string | undefined)
          ?? (surfaceInventory.surfaces.length === 1 ? surfaceInventory.surfaces[0].name : null);
        const referenceSurface = (args.referenceSurface as string | undefined) ?? null;

        let volumeAnalysis: z.infer<typeof CorridorVolumesResponseSchema> | null = null;
        if (selectedCorridorSurface && referenceSurface) {
          volumeAnalysis = CorridorVolumesResponseSchema.parse(
            await appClient.sendCommand("computeCorridorVolumes", {
              name: args.name,
              corridorSurface: selectedCorridorSurface,
              referenceSurface,
            }),
          );
        }

        const regionCount = corridor.baselines.reduce(
          (total, baseline) => total + baseline.regions.length,
          0,
        );

        const totalRegionLength = corridor.baselines.reduce(
          (baselineTotal, baseline) =>
            baselineTotal + baseline.regions.reduce(
              (regionTotal, region) => regionTotal + (region.endStation - region.startStation),
              0,
            ),
          0,
        );

        return CorridorFullSummaryResponseSchema.parse({
          corridor,
          surfaceInventory,
          volumeAnalysis,
          summary: {
            baselineCount: corridor.baselines.length,
            regionCount,
            corridorSurfaceCount: surfaceInventory.surfaces.length,
            featureLineCount: corridor.featureLineCount,
            state: corridor.state,
            totalRegionLength,
            selectedCorridorSurface,
            referenceSurface,
            volumeComputationStatus: volumeAnalysis ? "computed" : "skipped",
          },
        });
      }),
    },
    target_mapping_get: {
      action: "target_mapping_get",
      inputSchema: CorridorTargetMappingGetArgsSchema,
      responseSchema: GenericCorridorResponseSchema,
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getCorridorTargetMappings"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getCorridorTargetMappings", {
          corridorName: args.name,
          regionIndex: args.regionIndex ?? null,
          baselineIndex: args.baselineIndex ?? 0,
        }),
      ),
    },
    target_mapping_set: {
      action: "target_mapping_set",
      inputSchema: CorridorTargetMappingSetArgsSchema,
      responseSchema: GenericCorridorResponseSchema,
      capabilities: ["edit", "manage"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["setCorridorTargetMappings"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("setCorridorTargetMappings", {
          corridorName: args.name,
          regionIndex: args.regionIndex ?? 0,
          allRegions: args.allRegions ?? false,
          baselineIndex: args.baselineIndex ?? 0,
          targets: args.targets,
          rebuild: args.rebuild ?? true,
        }),
      ),
    },
    create: {
      action: "create",
      inputSchema: CorridorCreateArgsSchema,
      responseSchema: GenericCorridorResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createCorridor"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createCorridor", {
          corridorName: args.name,
          alignmentName: args.alignmentName,
          profileName: args.profileName,
          assemblyName: args.assemblyName,
          startStation: args.startStation ?? null,
          endStation: args.endStation ?? null,
          frequency: args.frequency ?? 10,
          frequencyAtCurves: args.frequencyAtCurves ?? null,
          frequencyOptions: args.frequencyOptions ?? null,
          targetSurface: args.targetSurface ?? null,
          corridorSurfaces: args.corridorSurfaces ?? [],
          style: args.style ?? null,
          codeSetStyle: args.codeSetStyle ?? null,
          rebuild: args.rebuild ?? true,
        }),
      ),
    },
    delete: {
      action: "delete",
      inputSchema: CorridorDeleteArgsSchema,
      responseSchema: GenericCorridorResponseSchema,
      capabilities: ["delete"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["deleteCorridor"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("deleteCorridor", {
          corridorName: args.name,
        }),
      ),
    },
    surface_add: {
      action: "surface_add",
      inputSchema: CorridorSurfaceAddArgsSchema,
      responseSchema: GenericCorridorResponseSchema,
      capabilities: ["create", "edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["addCorridorSurfaces"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("addCorridorSurfaces", {
          corridorName: args.name,
          corridorSurfaces: args.corridorSurfaces,
          rebuild: args.rebuild ?? true,
        }),
      ),
    },
    surface_delete: {
      action: "surface_delete",
      inputSchema: CorridorSurfaceDeleteArgsSchema,
      responseSchema: GenericCorridorResponseSchema,
      capabilities: ["delete", "edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["deleteCorridorSurface"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("deleteCorridorSurface", {
          corridorName: args.name,
          corridorSurface: args.corridorSurface,
        }),
      ),
    },
    region_edit: {
      action: "region_edit",
      inputSchema: CorridorRegionEditArgsSchema,
      responseSchema: GenericCorridorResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["editCorridorRegion"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("editCorridorRegion", {
          corridorName: args.name,
          baselineIndex: args.baselineIndex ?? 0,
          regionIndex: args.regionIndex,
          startStation: args.startStation ?? null,
          endStation: args.endStation ?? null,
          assemblyName: args.assemblyName ?? null,
          frequency: args.frequency ?? null,
          frequencyAtCurves: args.frequencyAtCurves ?? null,
          frequencyOptions: args.frequencyOptions ?? null,
          targetSurface: args.targetSurface ?? null,
          rebuild: args.rebuild ?? true,
        }),
      ),
    },
    region_add: {
      action: "region_add",
      inputSchema: CorridorRegionAddArgsSchema,
      responseSchema: GenericCorridorResponseSchema,
      capabilities: ["create", "edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["addCorridorRegion"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("addCorridorRegion", {
          corridorName: args.name,
          baselineIndex: args.baselineIndex ?? 0,
          assemblyName: args.assemblyName,
          startStation: args.startStation,
          endStation: args.endStation,
          frequency: args.frequency ?? 10,
          frequencyAtCurves: args.frequencyAtCurves ?? null,
          frequencyAtKneePoints: args.frequencyAtKneePoints ?? null,
          frequencyOptions: args.frequencyOptions ?? null,
          targetSurface: args.targetSurface ?? null,
          rebuild: args.rebuild ?? true,
        }),
      ),
    },
    region_delete: {
      action: "region_delete",
      inputSchema: CorridorRegionDeleteArgsSchema,
      responseSchema: GenericCorridorResponseSchema,
      capabilities: ["delete", "edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["deleteCorridorRegion"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("deleteCorridorRegion", {
          corridorName: args.name,
          baselineIndex: args.baselineIndex ?? 0,
          regionIndex: args.regionIndex,
          rebuild: args.rebuild ?? true,
        }),
      ),
    },
    surface_edit: {
      action: "surface_edit",
      inputSchema: CorridorSurfaceEditArgsSchema,
      responseSchema: GenericCorridorResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["editCorridorSurface"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("editCorridorSurface", {
          corridorName: args.name,
          corridorSurface: args.corridorSurface,
          linkCodes: args.linkCodes ?? null,
          featureLineCodes: args.featureLineCodes ?? null,
          boundary: args.boundary ?? null,
          overhangCorrection: args.overhangCorrection ?? null,
          style: args.style ?? null,
          replaceBoundary: args.replaceBoundary ?? null,
          rebuild: args.rebuild ?? true,
        }),
      ),
    },
    style_set: {
      action: "style_set",
      inputSchema: CorridorStyleSetArgsSchema,
      responseSchema: GenericCorridorResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["setCorridorStyle"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("setCorridorStyle", {
          corridorName: args.name,
          style: args.style ?? null,
          codeSetStyle: args.codeSetStyle ?? null,
        }),
      ),
    },
    baseline_add: {
      action: "baseline_add",
      inputSchema: CorridorBaselineAddArgsSchema,
      responseSchema: GenericCorridorResponseSchema,
      capabilities: ["create", "edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["addCorridorBaseline"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("addCorridorBaseline", {
          corridorName: args.name,
          alignmentName: args.alignmentName,
          profileName: args.profileName,
          baselineName: args.baselineName ?? null,
          assemblyName: args.assemblyName ?? null,
          startStation: args.startStation ?? null,
          endStation: args.endStation ?? null,
          frequency: args.frequency ?? 10,
          frequencyAtCurves: args.frequencyAtCurves ?? null,
          frequencyOptions: args.frequencyOptions ?? null,
          targetSurface: args.targetSurface ?? null,
          rebuild: args.rebuild ?? true,
        }),
      ),
    },
    baseline_delete: {
      action: "baseline_delete",
      inputSchema: CorridorBaselineDeleteArgsSchema,
      responseSchema: GenericCorridorResponseSchema,
      capabilities: ["delete", "edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["deleteCorridorBaseline"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("deleteCorridorBaseline", {
          corridorName: args.name,
          baselineIndex: args.baselineIndex,
          rebuild: args.rebuild ?? true,
        }),
      ),
    },
    feature_lines_export: {
      action: "feature_lines_export",
      inputSchema: CorridorFeatureLinesExportArgsSchema,
      responseSchema: GenericCorridorResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["exportCorridorFeatureLines"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("exportCorridorFeatureLines", {
          corridorName: args.name,
          codes: args.codes,
          baselineIndex: args.baselineIndex ?? 0,
          exportAs: args.exportAs ?? "polyline3d",
          siteName: args.siteName ?? null,
          dynamic: args.dynamic ?? true,
          layer: args.layer ?? null,
        }),
      ),
    },
  },
  exposures: [
    {
      toolName: "civil3d_corridor",
      displayName: "Civil 3D Corridor",
      description: "Reads Civil 3D corridor data, creates and deletes corridors, baselines and corridor surfaces (with boundaries and breaklines), sets corridor and code set styles, exports feature lines, controls rebuild, computes volumes, and manages regions and target mappings through a single domain tool.",
      inputShape: canonicalCorridorInputShape,
      supportedActions: [
        "surface_edit",
        "style_set",
        "baseline_add",
        "baseline_delete",
        "feature_lines_export",
        "list",
        "get",
        "rebuild",
        "get_surfaces",
        "get_feature_lines",
        "compute_volumes",
        "summary",
        "target_mapping_get",
        "target_mapping_set",
        "create",
        "delete",
        "surface_add",
        "surface_delete",
        "region_add",
        "region_edit",
        "region_delete",
      ],
      resolveAction: (rawArgs) => ({
        action: String(rawArgs.action ?? ""),
        args: rawArgs,
      }),
    },
    {
      toolName: "civil3d_corridor_summary",
      displayName: "Civil 3D Corridor Summary",
      description: "Builds a corridor summary by fetching corridor details, corridor surfaces, and optional volume analysis against a reference surface.",
      inputShape: {
        name: z.string(),
        corridorSurface: z.string().optional(),
        referenceSurface: z.string().optional(),
      },
      supportedActions: ["summary"],
      resolveAction: (rawArgs) => ({
        action: "summary",
        args: {
          action: "summary",
          name: rawArgs.name,
          corridorSurface: rawArgs.corridorSurface,
          referenceSurface: rawArgs.referenceSurface,
        },
      }),
    },
    {
      toolName: "civil3d_corridor_target_mapping_get",
      displayName: "Civil 3D Corridor Target Mapping Get",
      description: "Retrieve the current subassembly target mappings for a Civil 3D corridor. Returns all target parameters for each baseline region.",
      inputShape: {
        corridorName: z.string(),
        regionIndex: z.number().int().nonnegative().optional(),
        baselineIndex: z.number().int().nonnegative().optional(),
      },
      supportedActions: ["target_mapping_get"],
      resolveAction: (rawArgs) => ({
        action: "target_mapping_get",
        args: {
          action: "target_mapping_get",
          name: rawArgs.corridorName,
          regionIndex: rawArgs.regionIndex,
          baselineIndex: rawArgs.baselineIndex,
        },
      }),
    },
    {
      toolName: "civil3d_corridor_target_mapping_set",
      displayName: "Civil 3D Corridor Target Mapping Set",
      description: "Set or update subassembly target mappings on a Civil 3D corridor region. Assigns surfaces, alignments, profiles, or polylines as targets for subassembly parameters.",
      inputShape: {
        corridorName: z.string(),
        regionIndex: z.number().int().nonnegative().optional(),
        allRegions: z.boolean().optional(),
        baselineIndex: z.number().int().nonnegative().optional(),
        targets: z.array(CorridorTargetSchema),
        rebuild: RebuildFlagSchema,
      },
      supportedActions: ["target_mapping_set"],
      resolveAction: (rawArgs) => ({
        action: "target_mapping_set",
        args: {
          action: "target_mapping_set",
          name: rawArgs.corridorName,
          regionIndex: rawArgs.regionIndex,
          allRegions: rawArgs.allRegions,
          baselineIndex: rawArgs.baselineIndex,
          targets: rawArgs.targets,
          rebuild: rawArgs.rebuild,
        },
      }),
    },
    {
      toolName: "civil3d_corridor_region_add",
      displayName: "Civil 3D Corridor Region Add",
      description: "Add a new region to a Civil 3D corridor baseline, defining which assembly applies over a station range and at what sampling frequency.",
      inputShape: {
        corridorName: z.string(),
        baselineIndex: z.number().int().nonnegative().optional(),
        assemblyName: z.string(),
        startStation: z.number(),
        endStation: z.number(),
        frequency: z.number().positive().optional(),
        frequencyAtCurves: z.number().positive().optional(),
        frequencyAtKneePoints: KneePointsSchema,
        frequencyOptions: FrequencyOptionsSchema.optional(),
        targetSurface: z.string().optional(),
        rebuild: RebuildFlagSchema,
      },
      supportedActions: ["region_add"],
      resolveAction: (rawArgs) => ({
        action: "region_add",
        args: {
          action: "region_add",
          name: rawArgs.corridorName,
          baselineIndex: rawArgs.baselineIndex,
          assemblyName: rawArgs.assemblyName,
          startStation: rawArgs.startStation,
          endStation: rawArgs.endStation,
          frequency: rawArgs.frequency,
          frequencyAtCurves: rawArgs.frequencyAtCurves,
          frequencyAtKneePoints: rawArgs.frequencyAtKneePoints,
          frequencyOptions: rawArgs.frequencyOptions,
          targetSurface: rawArgs.targetSurface,
          rebuild: rawArgs.rebuild,
        },
      }),
    },
    {
      toolName: "civil3d_corridor_region_delete",
      displayName: "Civil 3D Corridor Region Delete",
      description: "Delete a region from a Civil 3D corridor baseline by its zero-based index. Rebuilds the corridor after deletion.",
      inputShape: {
        corridorName: z.string(),
        baselineIndex: z.number().int().nonnegative().optional(),
        regionIndex: z.number().int().nonnegative(),
        rebuild: RebuildFlagSchema,
      },
      supportedActions: ["region_delete"],
      resolveAction: (rawArgs) => ({
        action: "region_delete",
        args: {
          action: "region_delete",
          name: rawArgs.corridorName,
          baselineIndex: rawArgs.baselineIndex,
          regionIndex: rawArgs.regionIndex,
          rebuild: rawArgs.rebuild,
        },
      }),
    },
  ],
};
