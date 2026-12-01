import { z } from "zod";
import { withApplicationConnection } from "../../utils/ConnectionManager.js";
import type { DomainToolDefinition } from "../domainRuntime.js";
import { XyPointSchema } from "../xyPoint.js";

// ─── Shared schemas ───────────────────────────────────────────────────────────

const GenericSectionResponseSchema = z.object({}).passthrough();

const SampleLineGroupSchema = z.object({
  name: z.string(),
  handle: z.string(),
  sampleLineCount: z.number(),
  stations: z.array(z.number()),
}).passthrough();

const SectionListSampleLinesResponseSchema = z.object({
  sampleLineGroups: z.array(SampleLineGroupSchema),
}).passthrough();

const MATERIAL_QUANTITY_TYPES = ["CutFill", "Cut", "Fill", "Earthwork", "Structure"] as const;

// ─── Per-action input schemas ─────────────────────────────────────────────────

const SectionListSampleLinesArgsSchema = z.object({
  action: z.literal("list_sample_lines"),
  alignmentName: z.string(),
});

const SectionGetDataArgsSchema = z.object({
  action: z.literal("get_section_data"),
  alignmentName: z.string(),
  sampleLineGroupName: z.string(),
  station: z.number().optional(),
  stations: z.array(z.number()).min(1).optional(),
  tolerance: z.number().positive().optional(),
  surfaces: z.array(z.string()).optional().describe("Section source names to return; an unknown name is an error listing the available sources."),
  maxSections: z.number().int().positive().max(100).optional().describe("Without station/stations: return up to this many sections from startIndex (with nextStartIndex). Omit both to get only a summary (stations and sources)."),
  startIndex: z.number().int().min(0).optional(),
});

const SectionCreateSampleLinesArgsSchema = z.object({
  action: z.literal("create_sample_lines"),
  alignmentName: z.string(),
  groupName: z.string(),
  stations: z.array(z.number()).min(1).optional(),
  interval: z.number().positive().optional(),
  leftWidth: z.number().positive(),
  rightWidth: z.number().positive(),
  // Omitted = sample every available source (surfaces, corridor, pipe networks).
  surfaces: z.array(z.string()).optional(),
}).superRefine((value, ctx) => {
  if (!value.stations && value.interval === undefined) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      message: "Either stations or interval is required.",
      path: ["stations"],
    });
  }
});

// Offsets are distances from the alignment (sign ignored): 20/20 = section view from -20 to +20.
const sectionViewOptionsShape = {
  alignmentName: z.string(),
  sampleLineGroupName: z.string(),
  insertionPoint: XyPointSchema,
  style: z.string().optional(),
  bandSetStyle: z.string().optional(),
  plotStyle: z.string().optional(),
  leftOffset: z.number().optional(),
  rightOffset: z.number().optional(),
  stationStart: z.number().optional(),
  stationEnd: z.number().optional(),
  sheetTemplate: z.string().optional(),
  layoutName: z.string().optional(),
};

const checkViewOptions = (value: { leftOffset?: number; rightOffset?: number; sheetTemplate?: string; layoutName?: string }, ctx: z.RefinementCtx): void => {
  if ((value.leftOffset === undefined) !== (value.rightOffset === undefined)) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, message: "leftOffset and rightOffset must be supplied together.", path: ["leftOffset"] });
  }
  if (value.leftOffset !== undefined && value.rightOffset !== undefined && Math.abs(value.leftOffset) + Math.abs(value.rightOffset) === 0) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, message: "leftOffset/rightOffset define an empty range.", path: ["leftOffset"] });
  }
  if ((value.sheetTemplate === undefined) !== (value.layoutName === undefined)) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, message: "sheetTemplate and layoutName must be supplied together (production placement).", path: ["sheetTemplate"] });
  }
};

const SectionViewCreateArgsSchema = z.object({
  action: z.literal("view_create"),
  ...sectionViewOptionsShape,
}).superRefine(checkViewOptions);

const SectionViewListArgsSchema = z.object({
  action: z.literal("view_list"),
  alignmentName: z.string().optional(),
  sampleLineGroupName: z.string().optional(),
});

const SectionViewUpdateStyleArgsSchema = z.object({
  action: z.literal("view_update_style"),
  alignmentName: z.string(),
  sampleLineGroupName: z.string(),
  style: z.string().optional(),
  bandSetStyle: z.string().optional(),
  // Only the views of these stations; omitted = every view of the group.
  stations: z.array(z.number()).min(1).optional(),
}).superRefine((value, ctx) => {
  if (value.style === undefined && value.bandSetStyle === undefined) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, message: "view_update_style requires style or bandSetStyle.", path: ["style"] });
  }
});

// Alias of view_create kept for compatibility: same options, same plugin implementation.
const SectionViewGroupCreateArgsSchema = z.object({
  action: z.literal("view_group_create"),
  ...sectionViewOptionsShape,
}).superRefine(checkViewOptions);

const SectionViewExportArgsSchema = z.object({
  action: z.literal("view_export"),
  alignmentName: z.string(),
  sampleLineGroupName: z.string(),
  outputPath: z.string(),
  overwrite: z.boolean().optional(),
  includeElevations: z.boolean().optional(),
  stationStart: z.number().optional(),
  stationEnd: z.number().optional(),
});

const SectionSampleLineGroupDeleteArgsSchema = z.object({
  action: z.literal("sample_line_group_delete"),
  alignmentName: z.string(),
  sampleLineGroupName: z.string(),
});

const SectionMaterialListCreateArgsSchema = z.object({
  action: z.literal("material_list_create"),
  alignmentName: z.string(),
  sampleLineGroupName: z.string(),
  listName: z.string().optional(),
  materialName: z.string().optional(),
  // Existing ground (base) vs design/datum surface (compare): cut = base above compare.
  baseSurface: z.string(),
  compareSurface: z.string(),
  quantityType: z.enum(MATERIAL_QUANTITY_TYPES).optional(),
});

const SectionMaterialVolumesArgsSchema = z.object({
  action: z.literal("material_volumes"),
  alignmentName: z.string(),
  sampleLineGroupName: z.string(),
  listName: z.string().optional(),
});

// ─── Canonical input shape ────────────────────────────────────────────────────

const SECTION_ACTIONS = [
  "list_sample_lines",
  "get_section_data",
  "create_sample_lines",
  "view_create",
  "view_list",
  "view_update_style",
  "view_group_create",
  "view_export",
  "sample_line_group_delete",
  "material_list_create",
  "material_volumes",
] as const;

const canonicalSectionInputShape = {
  action: z.enum(SECTION_ACTIONS),
  alignmentName: z.string().optional(),
  sampleLineGroupName: z.string().optional(),
  station: z.number().optional(),
  tolerance: z.number().optional(),
  maxSections: z.number().optional(),
  startIndex: z.number().optional(),
  groupName: z.string().optional(),
  stations: z.array(z.number()).optional(),
  interval: z.number().optional(),
  leftWidth: z.number().optional(),
  rightWidth: z.number().optional(),
  surfaces: z.array(z.string()).optional(),
  insertionPoint: XyPointSchema.optional(),
  style: z.string().optional(),
  bandSetStyle: z.string().optional(),
  leftOffset: z.number().optional(),
  rightOffset: z.number().optional(),
  stationStart: z.number().optional(),
  stationEnd: z.number().optional(),
  plotStyle: z.string().optional(),
  sheetTemplate: z.string().optional(),
  layoutName: z.string().optional(),
  outputPath: z.string().optional(),
  overwrite: z.boolean().optional(),
  includeElevations: z.boolean().optional(),
  listName: z.string().optional(),
  materialName: z.string().optional(),
  baseSurface: z.string().optional(),
  compareSurface: z.string().optional(),
  quantityType: z.enum(MATERIAL_QUANTITY_TYPES).optional(),
};

function buildSectionViewPayload(args: Record<string, unknown>): Record<string, unknown> {
  const pt = args.insertionPoint as [number, number];
  return {
    alignmentName: args.alignmentName,
    sampleLineGroupName: args.sampleLineGroupName,
    insertionX: pt[0],
    insertionY: pt[1],
    style: args.style ?? null,
    bandSetStyle: args.bandSetStyle ?? null,
    plotStyle: args.plotStyle ?? null,
    leftOffset: args.leftOffset ?? null,
    rightOffset: args.rightOffset ?? null,
    stationStart: args.stationStart ?? null,
    stationEnd: args.stationEnd ?? null,
    sheetTemplate: args.sheetTemplate ?? null,
    layoutName: args.layoutName ?? null,
  };
}

// ─── Domain definition ────────────────────────────────────────────────────────

export const SECTION_DOMAIN_DEFINITION: DomainToolDefinition = {
  domain: "section",
  actions: {
    list_sample_lines: {
      action: "list_sample_lines",
      inputSchema: SectionListSampleLinesArgsSchema,
      responseSchema: SectionListSampleLinesResponseSchema,
      capabilities: ["query"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["listSampleLineGroups"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("listSampleLineGroups", {
          alignmentName: args.alignmentName,
        }),
      ),
    },
    get_section_data: {
      action: "get_section_data",
      inputSchema: SectionGetDataArgsSchema,
      responseSchema: GenericSectionResponseSchema,
      capabilities: ["query", "analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getSectionData"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getSectionData", {
          alignmentName: args.alignmentName,
          sampleLineGroupName: args.sampleLineGroupName,
          station: args.station ?? null,
          stations: args.stations ?? null,
          tolerance: args.tolerance ?? null,
          surfaces: args.surfaces ?? null,
          maxSections: args.maxSections ?? null,
          startIndex: args.startIndex ?? null,
        }),
      ),
    },
    create_sample_lines: {
      action: "create_sample_lines",
      inputSchema: SectionCreateSampleLinesArgsSchema,
      responseSchema: GenericSectionResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createSampleLines"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createSampleLines", {
          alignmentName: args.alignmentName,
          groupName: args.groupName,
          stations: args.stations,
          interval: args.interval,
          leftWidth: args.leftWidth,
          rightWidth: args.rightWidth,
          surfaces: args.surfaces ?? null,
        }),
      ),
    },
    view_create: {
      action: "view_create",
      inputSchema: SectionViewCreateArgsSchema,
      responseSchema: GenericSectionResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createSectionViews"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createSectionViews", buildSectionViewPayload(args)),
      ),
    },
    view_list: {
      action: "view_list",
      inputSchema: SectionViewListArgsSchema,
      responseSchema: GenericSectionResponseSchema,
      capabilities: ["query"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["listSectionViews"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("listSectionViews", {
          alignmentName: args.alignmentName ?? null,
          sampleLineGroupName: args.sampleLineGroupName ?? null,
        }),
      ),
    },
    view_update_style: {
      action: "view_update_style",
      inputSchema: SectionViewUpdateStyleArgsSchema,
      responseSchema: GenericSectionResponseSchema,
      capabilities: ["edit", "manage"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["updateSectionViewStyles"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("updateSectionViewStyles", {
          alignmentName: args.alignmentName,
          sampleLineGroupName: args.sampleLineGroupName,
          style: args.style ?? null,
          bandSetStyle: args.bandSetStyle ?? null,
          stations: args.stations ?? null,
        }),
      ),
    },
    view_group_create: {
      action: "view_group_create",
      inputSchema: SectionViewGroupCreateArgsSchema,
      responseSchema: GenericSectionResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createSectionViewGroup"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createSectionViewGroup", buildSectionViewPayload(args)),
      ),
    },
    view_export: {
      action: "view_export",
      inputSchema: SectionViewExportArgsSchema,
      responseSchema: GenericSectionResponseSchema,
      capabilities: ["export"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["exportSectionData"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("exportSectionData", {
          alignmentName: args.alignmentName,
          sampleLineGroupName: args.sampleLineGroupName,
          outputPath: args.outputPath,
          overwrite: args.overwrite ?? false,
          includeElevations: args.includeElevations ?? true,
          stationStart: args.stationStart ?? null,
          stationEnd: args.stationEnd ?? null,
        }),
      ),
    },
    sample_line_group_delete: {
      action: "sample_line_group_delete",
      inputSchema: SectionSampleLineGroupDeleteArgsSchema,
      responseSchema: GenericSectionResponseSchema,
      capabilities: ["delete"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["deleteSampleLineGroup"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("deleteSampleLineGroup", {
          alignmentName: args.alignmentName,
          sampleLineGroupName: args.sampleLineGroupName,
        }),
      ),
    },
    material_list_create: {
      action: "material_list_create",
      inputSchema: SectionMaterialListCreateArgsSchema,
      responseSchema: GenericSectionResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createSectionMaterialList"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createSectionMaterialList", {
          alignmentName: args.alignmentName,
          sampleLineGroupName: args.sampleLineGroupName,
          listName: args.listName ?? null,
          materialName: args.materialName ?? null,
          baseSurface: args.baseSurface,
          compareSurface: args.compareSurface,
          quantityType: args.quantityType ?? "Earthwork",
        }),
      ),
    },
    material_volumes: {
      action: "material_volumes",
      inputSchema: SectionMaterialVolumesArgsSchema,
      responseSchema: GenericSectionResponseSchema,
      capabilities: ["query", "analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getSectionMaterialVolumes"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getSectionMaterialVolumes", {
          alignmentName: args.alignmentName,
          sampleLineGroupName: args.sampleLineGroupName,
          listName: args.listName ?? null,
        }),
      ),
    },
  },
  exposures: [
    {
      toolName: "civil3d_section",
      displayName: "Civil 3D Section",
      description: "Reads Civil 3D section data, manages sample lines, creates section views (offsets as distances: 20/20 = ±20 m), and computes material lists / cut-fill areas and volumes per station through a single domain tool.",
      inputShape: canonicalSectionInputShape,
      supportedActions: [...SECTION_ACTIONS],
      resolveAction: (rawArgs) => ({
        action: String(rawArgs.action ?? ""),
        args: rawArgs,
      }),
    },
    {
      toolName: "civil3d_section_view_create",
      displayName: "Civil 3D Section View Create",
      description: "Create Civil 3D section views for a sample line group at the specified insertion point. Optionally applies a style, band set, offset range (distances, 20/20 = ±20 m), station range, and production placement (sheetTemplate + layoutName).",
      inputShape: {
        alignmentName: z.string(),
        sampleLineGroupName: z.string(),
        insertionPoint: XyPointSchema,
        style: z.string().optional(),
        bandSetStyle: z.string().optional(),
        plotStyle: z.string().optional(),
        leftOffset: z.number().optional(),
        rightOffset: z.number().optional(),
        stationStart: z.number().optional(),
        stationEnd: z.number().optional(),
        sheetTemplate: z.string().optional(),
        layoutName: z.string().optional(),
      },
      supportedActions: ["view_create"],
      resolveAction: (rawArgs) => ({
        action: "view_create",
        args: {
          action: "view_create",
          alignmentName: rawArgs.alignmentName,
          sampleLineGroupName: rawArgs.sampleLineGroupName,
          insertionPoint: rawArgs.insertionPoint,
          style: rawArgs.style,
          bandSetStyle: rawArgs.bandSetStyle,
          plotStyle: rawArgs.plotStyle,
          leftOffset: rawArgs.leftOffset,
          rightOffset: rawArgs.rightOffset,
          stationStart: rawArgs.stationStart,
          stationEnd: rawArgs.stationEnd,
          sheetTemplate: rawArgs.sheetTemplate,
          layoutName: rawArgs.layoutName,
        },
      }),
    },
    {
      toolName: "civil3d_section_view_list",
      displayName: "Civil 3D Section View List",
      description: "List Civil 3D section views in the active drawing, optionally filtered by alignment and sample line group.",
      inputShape: {
        alignmentName: z.string().optional(),
        sampleLineGroupName: z.string().optional(),
      },
      supportedActions: ["view_list"],
      resolveAction: (rawArgs) => ({
        action: "view_list",
        args: {
          action: "view_list",
          alignmentName: rawArgs.alignmentName,
          sampleLineGroupName: rawArgs.sampleLineGroupName,
        },
      }),
    },
    {
      toolName: "civil3d_section_view_update_style",
      displayName: "Civil 3D Section View Update Style",
      description: "Update the display style and/or band set style on existing Civil 3D section views for a sample line group (all views, or only those of the given stations).",
      inputShape: {
        alignmentName: z.string(),
        sampleLineGroupName: z.string(),
        style: z.string().optional(),
        bandSetStyle: z.string().optional(),
        stations: z.array(z.number()).optional(),
      },
      supportedActions: ["view_update_style"],
      resolveAction: (rawArgs) => ({
        action: "view_update_style",
        args: {
          action: "view_update_style",
          alignmentName: rawArgs.alignmentName,
          sampleLineGroupName: rawArgs.sampleLineGroupName,
          style: rawArgs.style,
          bandSetStyle: rawArgs.bandSetStyle,
          stations: rawArgs.stations,
        },
      }),
    },
    {
      toolName: "civil3d_section_view_group_create",
      displayName: "Civil 3D Section View Group Create",
      description: "Alias of section view_create: creates section views for the stations of a sample line group (draft placement, or production placement with sheetTemplate + layoutName).",
      inputShape: {
        alignmentName: z.string(),
        sampleLineGroupName: z.string(),
        insertionPoint: XyPointSchema,
        style: z.string().optional(),
        bandSetStyle: z.string().optional(),
        plotStyle: z.string().optional(),
        leftOffset: z.number().optional(),
        rightOffset: z.number().optional(),
        stationStart: z.number().optional(),
        stationEnd: z.number().optional(),
        sheetTemplate: z.string().optional(),
        layoutName: z.string().optional(),
      },
      supportedActions: ["view_group_create"],
      resolveAction: (rawArgs) => ({
        action: "view_group_create",
        args: {
          action: "view_group_create",
          alignmentName: rawArgs.alignmentName,
          sampleLineGroupName: rawArgs.sampleLineGroupName,
          insertionPoint: rawArgs.insertionPoint,
          style: rawArgs.style,
          bandSetStyle: rawArgs.bandSetStyle,
          plotStyle: rawArgs.plotStyle,
          leftOffset: rawArgs.leftOffset,
          rightOffset: rawArgs.rightOffset,
          stationStart: rawArgs.stationStart,
          stationEnd: rawArgs.stationEnd,
          sheetTemplate: rawArgs.sheetTemplate,
          layoutName: rawArgs.layoutName,
        },
      }),
    },
    {
      toolName: "civil3d_section_view_export",
      displayName: "Civil 3D Section View Export",
      description: "Export Civil 3D section data to a CSV or text file, including station, offset, and surface elevation data per section.",
      inputShape: {
        alignmentName: z.string(),
        sampleLineGroupName: z.string(),
        outputPath: z.string(),
        overwrite: z.boolean().optional(),
        includeElevations: z.boolean().optional(),
        stationStart: z.number().optional(),
        stationEnd: z.number().optional(),
      },
      supportedActions: ["view_export"],
      resolveAction: (rawArgs) => ({
        action: "view_export",
        args: {
          action: "view_export",
          alignmentName: rawArgs.alignmentName,
          sampleLineGroupName: rawArgs.sampleLineGroupName,
          outputPath: rawArgs.outputPath,
          overwrite: rawArgs.overwrite,
          includeElevations: rawArgs.includeElevations,
          stationStart: rawArgs.stationStart,
          stationEnd: rawArgs.stationEnd,
        },
      }),
    },
  ],
};
