import { z } from "zod";
import { withApplicationConnection } from "../../utils/ConnectionManager.js";
import type { DomainToolDefinition } from "../domainRuntime.js";
import { XyPointSchema } from "../xyPoint.js";

const SheetSummarySchema = z.object({
  name: z.string(),
  number: z.string(),
  handle: z.string(),
  layoutName: z.string().nullable(),
});

const SheetSetSummarySchema = z.object({
  name: z.string(),
  handle: z.string(),
  description: z.string().nullable(),
  sheetCount: z.number(),
});

const SheetDetailSchema = z.object({
  name: z.string(),
  number: z.string(),
  handle: z.string(),
  layoutName: z.string().nullable(),
  viewportScale: z.number().nullable(),
  alignmentName: z.string().nullable(),
  profileName: z.string().nullable(),
  titleBlock: z.string().nullable(),
});

const GenericPlanProductionResponseSchema = z.object({}).passthrough();

const MAX_SHEET_ENTITIES = 2000;

const ViewportSpecSchema = z.object({
  x: z.number(),
  y: z.number(),
  width: z.number().positive(),
  height: z.number().positive(),
  viewCenterX: z.number(),
  viewCenterY: z.number(),
  scale: z.number().positive(),
  frozenLayers: z.array(z.string()).optional(),
  locked: z.boolean().optional(),
  annotationScale: z.string().optional(),
  twistDegrees: z.number().optional(),
});

const PaperRectSchema = z.object({ x: z.number(), y: z.number(), width: z.number().positive(), height: z.number().positive() });
const ModelWindowSchema = z.object({ minX: z.number(), minY: z.number(), maxX: z.number(), maxY: z.number() })
  .refine((value) => value.maxX > value.minX && value.maxY > value.minY, { message: "window needs maxX > minX and maxY > minY." });
const TitleAttributesSchema = z.record(z.string());
const TitleBlockSchema = z.object({
  blockName: z.string().min(1),
  sourcePath: z.string().optional(),
  x: z.number().optional(),
  y: z.number().optional(),
  scale: z.number().positive().optional(),
  rotation: z.number().optional(),
  layer: z.string().optional(),
  attributes: TitleAttributesSchema.optional(),
});
const MarginSchema = z.number().min(0).max(0.45);
const MAX_PLAN_PROFILE_SHEETS = 100;

const SheetLineSchema = z.object({ x1: z.number(), y1: z.number(), x2: z.number(), y2: z.number() });
const SheetPointSchema = z.union([XyPointSchema, z.object({ x: z.number(), y: z.number() })]);
const SheetPolylineSchema = z.object({ points: z.array(SheetPointSchema).min(2), closed: z.boolean().optional(), width: z.number().nonnegative().optional() });
const TextAlignSchema = z.enum(["left", "center", "right", "middle-left", "middle-center", "middle-right"]);
const SheetTextSchema = z.object({ text: z.string().min(1), x: z.number(), y: z.number(), height: z.number().positive(), align: TextAlignSchema.optional(), rotation: z.number().optional() });
const SheetTableSchema = z.object({
  x: z.number(),
  y: z.number(),
  rowHeight: z.number().positive(),
  textHeight: z.number().positive().optional(),
  columnWidths: z.array(z.number().positive()).min(1),
  columnAlign: z.array(z.enum(["left", "center", "right"])).optional(),
  rows: z.array(z.array(z.string())).min(1),
});

const ISO_PAPER_MM = { A4: [297, 210], A3: [420, 297], A2: [594, 420], A1: [841, 594], A0: [1189, 841] } as const;
function isoPaper(size: unknown): readonly [number, number] | undefined {
  return typeof size === "string" && size in ISO_PAPER_MM ? ISO_PAPER_MM[size as keyof typeof ISO_PAPER_MM] : undefined;
}
const PaperSizeSchema = z.enum(["A4", "A3", "A2", "A1", "A0"]).describe("ISO sheet, landscape (layout_create); paperWidth/paperHeight override it.");

const canonicalPlanProductionInputShape = {
  action: z.enum([
    "sheet_set_list",
    "sheet_set_get_info",
    "sheet_set_create",
    "sheet_add",
    "sheet_get_properties",
    "sheet_set_title_block",
    "plan_profile_sheet_update_alignment",
    "sheet_view_create",
    "sheet_view_set_scale",
    "sheet_publish_pdf",
    "sheet_set_export",
    "layout_create",
    "layout_add_entities",
    "layout_viewport_scale",
    "layout_delete",
    "layout_viewport_freeze",
    "layer_list",
    "layout_list",
    "layout_get",
    "layout_title_block",
    "layout_viewport_add",
    "plan_profile_sheets_create",
  ]),
  templatePath: z.string().optional(),
  templateLayout: z.string().optional(),
  blockName: z.string().optional(),
  sourcePath: z.string().optional(),
  x: z.number().optional(),
  y: z.number().optional(),
  rotation: z.number().optional(),
  attributes: TitleAttributesSchema.optional(),
  handle: z.string().optional(),
  window: ModelWindowSchema.optional(),
  profileViewName: z.string().optional(),
  rotate: z.boolean().optional(),
  twistDegrees: z.number().optional(),
  margin: MarginSchema.optional(),
  frozenLayers: z.array(z.string()).optional(),
  locked: z.boolean().optional(),
  includeProfile: z.boolean().optional(),
  overlap: z.number().optional(),
  layoutPrefix: z.string().optional(),
  maxSheets: z.number().int().optional(),
  planViewport: PaperRectSchema.optional(),
  profileViewport: PaperRectSchema.optional(),
  planFrozenLayers: z.array(z.string()).optional(),
  profileFrozenLayers: z.array(z.string()).optional(),
  frameLayer: z.string().optional(),
  titleBlock: TitleBlockSchema.optional(),
  layers: z.array(z.string()).optional(),
  thaw: z.boolean().optional(),
  annotationScale: z.string().optional(),
  device: z.string().optional(),
  paperWidth: z.number().optional(),
  paperHeight: z.number().optional(),
  media: z.string().optional(),
  viewports: z.array(ViewportSpecSchema).optional(),
  layer: z.string().optional(),
  lines: z.array(SheetLineSchema).optional(),
  polylines: z.array(SheetPolylineSchema).optional(),
  texts: z.array(SheetTextSchema).optional(),
  tables: z.array(SheetTableSchema).optional(),
  name: z.string().optional(),
  description: z.string().optional(),
  sheetSetName: z.string().optional(),
  sheetName: z.string().optional(),
  sheetNumber: z.string().optional(),
  layoutName: z.string().optional(),
  titleBlockPath: z.string().optional(),
  alignmentName: z.string().optional(),
  profileName: z.string().optional(),
  startStation: z.number().optional(),
  endStation: z.number().optional(),
  viewName: z.string().optional(),
  centerX: z.number().optional(),
  centerY: z.number().optional(),
  width: z.number().optional(),
  height: z.number().optional(),
  scale: z.number().optional().describe("Scale denominator N of 1:N (1000 = 1:1000). Omit in layout_viewport_add to use the smallest drawing scale that fits."),
  viewportHandle: z.string().optional(),
  layoutNames: z.array(z.string()).optional(),
  outputPath: z.string().optional(),
  overwrite: z.boolean().optional(),
  plotStyleTable: z.string().optional(),
  paperSize: z.string().optional(),
};

const SheetSetListArgsSchema = z.object({
  action: z.literal("sheet_set_list"),
});

const SheetSetGetInfoArgsSchema = z.object({
  action: z.literal("sheet_set_get_info"),
  name: z.string(),
});

const SheetSetCreateArgsSchema = z.object({
  action: z.literal("sheet_set_create"),
  name: z.string(),
  description: z.string().optional(),
});

const SheetAddArgsSchema = z.object({
  action: z.literal("sheet_add"),
  sheetSetName: z.string(),
  sheetName: z.string(),
  sheetNumber: z.string().optional(),
  layoutName: z.string().optional(),
});

const SheetGetPropertiesArgsSchema = z.object({
  action: z.literal("sheet_get_properties"),
  sheetSetName: z.string(),
  sheetName: z.string(),
});

const SheetSetTitleBlockArgsSchema = z.object({
  action: z.literal("sheet_set_title_block"),
  sheetSetName: z.string(),
  sheetName: z.string(),
  titleBlockPath: z.string(),
});

const PlanProfileSheetUpdateAlignmentArgsSchema = z.object({
  action: z.literal("plan_profile_sheet_update_alignment"),
  sheetSetName: z.string(),
  sheetName: z.string(),
  alignmentName: z.string(),
  profileName: z.string().optional(),
});

const SheetViewCreateArgsSchema = z.object({
  action: z.literal("sheet_view_create"),
  layoutName: z.string(),
  viewName: z.string().optional(),
  centerX: z.number().optional(),
  centerY: z.number().optional(),
  width: z.number().optional(),
  height: z.number().optional(),
  scale: z.number().optional(),
});

const SheetViewSetScaleArgsSchema = z.object({
  action: z.literal("sheet_view_set_scale"),
  layoutName: z.string(),
  viewportHandle: z.string().optional(),
  scale: z.number().positive(),
});

const SheetPublishPdfArgsSchema = z.object({
  action: z.literal("sheet_publish_pdf"),
  layoutNames: z.array(z.string()).min(1),
  outputPath: z.string(),
  overwrite: z.boolean().optional(),
  plotStyleTable: z.string().optional(),
  paperSize: z.string().optional(),
});

const SheetSetExportArgsSchema = z.object({
  action: z.literal("sheet_set_export"),
  sheetSetName: z.string(),
  outputPath: z.string(),
  overwrite: z.boolean().optional(),
  plotStyleTable: z.string().optional(),
});

const LayoutCreateArgsSchema = z.object({
  action: z.literal("layout_create"),
  layoutName: z.string().min(1),
  paperSize: PaperSizeSchema.optional(),
  device: z.string().optional(),
  paperWidth: z.number().positive().optional(),
  paperHeight: z.number().positive().optional(),
  media: z.string().optional(),
  plotStyleTable: z.string().optional(),
  templatePath: z.string().optional(),
  templateLayout: z.string().optional(),
  viewports: z.array(ViewportSpecSchema).max(10).optional(),
});

const LayoutListArgsSchema = z.object({ action: z.literal("layout_list") });

const LayoutGetArgsSchema = z.object({ action: z.literal("layout_get"), layoutName: z.string().min(1) });

const LayoutTitleBlockArgsSchema = TitleBlockSchema.extend({
  action: z.literal("layout_title_block"),
  layoutName: z.string().min(1),
});

const LayoutViewportAddArgsSchema = z.object({
  action: z.literal("layout_viewport_add"),
  layoutName: z.string().min(1),
  x: z.number(),
  y: z.number(),
  width: z.number().positive(),
  height: z.number().positive(),
  handle: z.string().min(1).optional(),
  window: ModelWindowSchema.optional(),
  alignmentName: z.string().min(1).optional(),
  profileViewName: z.string().min(1).optional(),
  startStation: z.number().optional(),
  endStation: z.number().optional(),
  rotate: z.boolean().optional(),
  twistDegrees: z.number().optional(),
  scale: z.number().positive().optional(),
  margin: MarginSchema.optional(),
  frozenLayers: z.array(z.string().min(1)).max(200).optional(),
  locked: z.boolean().optional(),
  annotationScale: z.string().optional(),
}).superRefine((value, ctx) => {
  const targets = [value.handle, value.window, value.alignmentName, value.profileViewName].filter((target) => target !== undefined).length;
  if (targets !== 1) ctx.addIssue({ code: z.ZodIssueCode.custom, message: "Give exactly one target: handle, window, alignmentName or profileViewName.", path: ["handle"] });
  if ((value.startStation !== undefined || value.endStation !== undefined) && value.alignmentName === undefined && value.profileViewName === undefined) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, message: "startStation/endStation only apply to alignmentName or profileViewName.", path: ["startStation"] });
  }
  if (value.startStation !== undefined && value.endStation !== undefined && value.endStation <= value.startStation) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, message: "endStation must be greater than startStation.", path: ["endStation"] });
  }
  if (value.twistDegrees !== undefined && value.alignmentName !== undefined) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, message: "twistDegrees does not apply to alignmentName (use rotate).", path: ["twistDegrees"] });
  }
});

const PlanProfileSheetsCreateArgsSchema = z.object({
  action: z.literal("plan_profile_sheets_create"),
  alignmentName: z.string().min(1),
  scale: z.number().positive(),
  profileViewName: z.string().min(1).optional(),
  includeProfile: z.boolean().optional(),
  startStation: z.number().optional(),
  endStation: z.number().optional(),
  overlap: z.number().nonnegative().optional(),
  margin: MarginSchema.optional(),
  layoutPrefix: z.string().min(1).optional(),
  maxSheets: z.number().int().min(1).max(MAX_PLAN_PROFILE_SHEETS).optional(),
  device: z.string().optional(),
  paperWidth: z.number().positive().optional(),
  paperHeight: z.number().positive().optional(),
  media: z.string().optional(),
  plotStyleTable: z.string().optional(),
  templatePath: z.string().optional(),
  templateLayout: z.string().optional(),
  planViewport: PaperRectSchema.optional(),
  profileViewport: PaperRectSchema.optional(),
  planFrozenLayers: z.array(z.string().min(1)).max(200).optional(),
  profileFrozenLayers: z.array(z.string().min(1)).max(200).optional(),
  annotationScale: z.string().optional(),
  frameLayer: z.string().min(1).optional(),
  titleBlock: TitleBlockSchema.optional(),
}).superRefine((value, ctx) => {
  if (value.startStation !== undefined && value.endStation !== undefined && value.endStation <= value.startStation) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, message: "endStation must be greater than startStation.", path: ["endStation"] });
  }
  if (value.includeProfile === false && (value.profileViewName !== undefined || value.profileViewport !== undefined)) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, message: "profileViewName/profileViewport need includeProfile.", path: ["includeProfile"] });
  }
});

const LayoutAddEntitiesArgsSchema = z.object({
  action: z.literal("layout_add_entities"),
  layoutName: z.string().min(1),
  layer: z.string().optional(),
  lines: z.array(SheetLineSchema).max(MAX_SHEET_ENTITIES).optional(),
  polylines: z.array(SheetPolylineSchema).max(MAX_SHEET_ENTITIES).optional(),
  texts: z.array(SheetTextSchema).max(MAX_SHEET_ENTITIES).optional(),
  tables: z.array(SheetTableSchema).max(50).optional(),
}).superRefine((value, ctx) => {
  const total = (value.lines?.length ?? 0) + (value.polylines?.length ?? 0) + (value.texts?.length ?? 0) + (value.tables?.length ?? 0);
  if (total === 0) ctx.addIssue({ code: z.ZodIssueCode.custom, message: "Provide at least one line, polyline, text or table.", path: ["lines"] });
});

const LayerListArgsSchema = z.object({ action: z.literal("layer_list") });

const LayoutViewportFreezeArgsSchema = z.object({ action: z.literal("layout_viewport_freeze"), layoutName: z.string().min(1), layers: z.array(z.string().min(1)).min(1).max(200), thaw: z.boolean().optional() });

const LayoutDeleteArgsSchema = z.object({ action: z.literal("layout_delete"), layoutName: z.string().min(1) });

const LayoutViewportScaleArgsSchema = z.object({
  action: z.literal("layout_viewport_scale"),
  layoutName: z.string().min(1),
  scale: z.number().positive(),
  viewportHandle: z.string().optional(),
  annotationScale: z.string().optional(),
});

export const PLAN_PRODUCTION_DOMAIN_DEFINITION: DomainToolDefinition = {
  domain: "plan_production",
  actions: {
    layout_create: {
      action: "layout_create",
      inputSchema: LayoutCreateArgsSchema,
      responseSchema: GenericPlanProductionResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createLayout"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createLayout", {
          layoutName: args.layoutName,
          device: args.device,
          paperWidth: args.paperWidth ?? isoPaper(args.paperSize)?.[0],
          paperHeight: args.paperHeight ?? isoPaper(args.paperSize)?.[1],
          media: args.media,
          plotStyleTable: args.plotStyleTable,
          templatePath: args.templatePath,
          templateLayout: args.templateLayout,
          viewports: args.viewports ?? [],
        }),
      ),
    },
    layout_list: {
      action: "layout_list",
      inputSchema: LayoutListArgsSchema,
      responseSchema: GenericPlanProductionResponseSchema,
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["listLayouts"],
      execute: async () => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("listLayouts", {}),
      ),
    },
    layout_get: {
      action: "layout_get",
      inputSchema: LayoutGetArgsSchema,
      responseSchema: GenericPlanProductionResponseSchema,
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getLayout"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getLayout", { layoutName: args.layoutName }),
      ),
    },
    layout_title_block: {
      action: "layout_title_block",
      inputSchema: LayoutTitleBlockArgsSchema,
      responseSchema: GenericPlanProductionResponseSchema,
      capabilities: ["create", "edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["setLayoutTitleBlock"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("setLayoutTitleBlock", {
          layoutName: args.layoutName,
          blockName: args.blockName,
          sourcePath: args.sourcePath,
          x: args.x,
          y: args.y,
          scale: args.scale,
          rotation: args.rotation,
          layer: args.layer,
          attributes: args.attributes ?? {},
        }),
      ),
    },
    layout_viewport_add: {
      action: "layout_viewport_add",
      inputSchema: LayoutViewportAddArgsSchema,
      responseSchema: GenericPlanProductionResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["addLayoutViewport"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("addLayoutViewport", {
          layoutName: args.layoutName,
          x: args.x,
          y: args.y,
          width: args.width,
          height: args.height,
          handle: args.handle,
          window: args.window,
          alignmentName: args.alignmentName,
          profileViewName: args.profileViewName,
          startStation: args.startStation,
          endStation: args.endStation,
          rotate: args.rotate,
          twistDegrees: args.twistDegrees,
          scale: args.scale,
          margin: args.margin,
          frozenLayers: args.frozenLayers ?? [],
          locked: args.locked,
          annotationScale: args.annotationScale,
        }),
      ),
    },
    plan_profile_sheets_create: {
      action: "plan_profile_sheets_create",
      inputSchema: PlanProfileSheetsCreateArgsSchema,
      responseSchema: GenericPlanProductionResponseSchema,
      capabilities: ["create", "generate"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createPlanProfileSheets"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createPlanProfileSheets", {
          alignmentName: args.alignmentName,
          scale: args.scale,
          profileViewName: args.profileViewName,
          includeProfile: args.includeProfile,
          startStation: args.startStation,
          endStation: args.endStation,
          overlap: args.overlap,
          margin: args.margin,
          layoutPrefix: args.layoutPrefix,
          maxSheets: args.maxSheets,
          device: args.device,
          paperWidth: args.paperWidth,
          paperHeight: args.paperHeight,
          media: args.media,
          plotStyleTable: args.plotStyleTable,
          templatePath: args.templatePath,
          templateLayout: args.templateLayout,
          planViewport: args.planViewport,
          profileViewport: args.profileViewport,
          planFrozenLayers: args.planFrozenLayers ?? [],
          profileFrozenLayers: args.profileFrozenLayers ?? [],
          annotationScale: args.annotationScale,
          frameLayer: args.frameLayer,
          titleBlock: args.titleBlock,
        }),
      ),
    },
    layout_add_entities: {
      action: "layout_add_entities",
      inputSchema: LayoutAddEntitiesArgsSchema,
      responseSchema: GenericPlanProductionResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["addLayoutEntities"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("addLayoutEntities", {
          layoutName: args.layoutName,
          layer: args.layer,
          lines: args.lines ?? [],
          polylines: args.polylines ?? [],
          texts: args.texts ?? [],
          tables: args.tables ?? [],
        }),
      ),
    },
    layout_viewport_scale: {
      action: "layout_viewport_scale",
      inputSchema: LayoutViewportScaleArgsSchema,
      responseSchema: GenericPlanProductionResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["setViewportScale"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("setViewportScale", {
          layoutName: args.layoutName,
          scale: args.scale,
          viewportHandle: args.viewportHandle,
          annotationScale: args.annotationScale,
        }),
      ),
    },
    layout_viewport_freeze: {
      action: "layout_viewport_freeze",
      inputSchema: LayoutViewportFreezeArgsSchema,
      responseSchema: GenericPlanProductionResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["freezeViewportLayers"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("freezeViewportLayers", { layoutName: args.layoutName, layers: args.layers, thaw: args.thaw ?? false }),
      ),
    },
    layout_delete: {
      action: "layout_delete",
      inputSchema: LayoutDeleteArgsSchema,
      responseSchema: GenericPlanProductionResponseSchema,
      capabilities: ["delete"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["deleteLayout"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("deleteLayout", { layoutName: args.layoutName }),
      ),
    },
    layer_list: {
      action: "layer_list",
      inputSchema: LayerListArgsSchema,
      responseSchema: GenericPlanProductionResponseSchema,
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["listLayers"],
      execute: async () => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("listLayers", {}),
      ),
    },
    sheet_set_list: {
      action: "sheet_set_list",
      inputSchema: SheetSetListArgsSchema,
      responseSchema: z.object({ sheetSets: z.array(SheetSetSummarySchema) }),
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["listSheetSets"],
      execute: async () => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("listSheetSets", {}),
      ),
    },
    sheet_set_get_info: {
      action: "sheet_set_get_info",
      inputSchema: SheetSetGetInfoArgsSchema,
      responseSchema: z.object({
        name: z.string(),
        handle: z.string(),
        description: z.string().nullable(),
        sheets: z.array(SheetSummarySchema),
      }),
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getSheetSetInfo"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getSheetSetInfo", { name: args.name }),
      ),
    },
    sheet_set_create: {
      action: "sheet_set_create",
      inputSchema: SheetSetCreateArgsSchema,
      responseSchema: z.object({ name: z.string(), handle: z.string(), created: z.boolean() }),
      capabilities: ["create", "manage"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createSheetSet"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createSheetSet", {
          name: args.name,
          description: args.description,
        }),
      ),
    },
    sheet_add: {
      action: "sheet_add",
      inputSchema: SheetAddArgsSchema,
      responseSchema: z.object({ name: z.string(), number: z.string(), handle: z.string(), added: z.boolean() }),
      capabilities: ["create", "manage"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["addSheet"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("addSheet", {
          sheetSetName: args.sheetSetName,
          sheetName: args.sheetName,
          sheetNumber: args.sheetNumber,
          layoutName: args.layoutName,
        }),
      ),
    },
    sheet_get_properties: {
      action: "sheet_get_properties",
      inputSchema: SheetGetPropertiesArgsSchema,
      responseSchema: SheetDetailSchema,
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getSheetProperties"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getSheetProperties", {
          sheetSetName: args.sheetSetName,
          sheetName: args.sheetName,
        }),
      ),
    },
    sheet_set_title_block: {
      action: "sheet_set_title_block",
      inputSchema: SheetSetTitleBlockArgsSchema,
      responseSchema: z.object({ sheetName: z.string(), titleBlock: z.string(), updated: z.boolean() }),
      capabilities: ["edit", "manage"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["setSheetTitleBlock"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("setSheetTitleBlock", {
          sheetSetName: args.sheetSetName,
          sheetName: args.sheetName,
          titleBlockPath: args.titleBlockPath,
        }),
      ),
    },
    plan_profile_sheet_update_alignment: {
      action: "plan_profile_sheet_update_alignment",
      inputSchema: PlanProfileSheetUpdateAlignmentArgsSchema,
      responseSchema: z.object({ sheetName: z.string(), alignmentName: z.string(), updated: z.boolean() }),
      capabilities: ["edit", "manage"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["updatePlanProfileSheetAlignment"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("updatePlanProfileSheetAlignment", {
          sheetSetName: args.sheetSetName,
          sheetName: args.sheetName,
          alignmentName: args.alignmentName,
          profileName: args.profileName,
        }),
      ),
    },
    sheet_view_create: {
      action: "sheet_view_create",
      inputSchema: SheetViewCreateArgsSchema,
      responseSchema: z.object({ handle: z.string(), layoutName: z.string(), scale: z.number().nullable(), created: z.boolean() }),
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createSheetView"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createSheetView", {
          layoutName: args.layoutName,
          viewName: args.viewName,
          centerX: args.centerX,
          centerY: args.centerY,
          width: args.width,
          height: args.height,
          scale: args.scale,
        }),
      ),
    },
    sheet_view_set_scale: {
      action: "sheet_view_set_scale",
      inputSchema: SheetViewSetScaleArgsSchema,
      responseSchema: z.object({ handle: z.string(), scale: z.number(), updated: z.boolean() }),
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["setSheetViewScale"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("setSheetViewScale", {
          layoutName: args.layoutName,
          viewportHandle: args.viewportHandle,
          scale: args.scale,
        }),
      ),
    },
    sheet_publish_pdf: {
      action: "sheet_publish_pdf",
      inputSchema: SheetPublishPdfArgsSchema,
      responseSchema: z.object({ outputPath: z.string(), sheetsPublished: z.number(), published: z.boolean() }),
      capabilities: ["export", "generate"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["publishSheetPdf"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("publishSheetPdf", {
          layoutNames: args.layoutNames,
          outputPath: args.outputPath,
          overwrite: args.overwrite ?? false,
          plotStyleTable: args.plotStyleTable,
          paperSize: args.paperSize,
        }),
      ),
    },
    sheet_set_export: {
      action: "sheet_set_export",
      inputSchema: SheetSetExportArgsSchema,
      responseSchema: z.object({
        sheetSetName: z.string(),
        outputPath: z.string(),
        sheetsExported: z.number(),
        exported: z.boolean(),
      }),
      capabilities: ["export", "generate"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["exportSheetSet"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("exportSheetSet", {
          sheetSetName: args.sheetSetName,
          outputPath: args.outputPath,
          overwrite: args.overwrite ?? false,
          plotStyleTable: args.plotStyleTable,
        }),
      ),
    },
  },
  exposures: [
    {
      toolName: "civil3d_plan_production",
      displayName: "Civil 3D Plan Production",
      description: "Sheets (layouts) and PDF: layout_create (page setup or .dwt template, scaled viewports), layout_title_block (title block with attributes), layout_viewport_add (viewport fitted to an object, window, alignment stretch turned to the road, or profile view), plan_profile_sheets_create (plan + profile sheet series along an alignment, one layout per stretch, with title block placeholders), layout_list (layouts with page size and viewport count), layout_get, sheet_publish_pdf (several layouts in one PDF, paperSize and plotStyleTable overrides). Civil 3D sheet sets, view frames and Create Sheets have no API (sheet_set_* actions report it).",
      inputShape: canonicalPlanProductionInputShape,
      supportedActions: [
        "sheet_set_list",
        "sheet_set_get_info",
        "sheet_set_create",
        "sheet_add",
        "sheet_get_properties",
        "sheet_set_title_block",
        "plan_profile_sheet_update_alignment",
        "sheet_view_create",
        "sheet_view_set_scale",
        "sheet_publish_pdf",
        "sheet_set_export",
        "layout_create",
        "layout_add_entities",
        "layout_viewport_scale",
        "layout_delete",
        "layout_viewport_freeze",
        "layer_list",
        "layout_list",
        "layout_get",
        "layout_title_block",
        "layout_viewport_add",
        "plan_profile_sheets_create",
      ],
      resolveAction: (rawArgs) => ({ action: String(rawArgs.action ?? ""), args: rawArgs }),
    },
    {
      toolName: "civil3d_sheet_set_list",
      displayName: "Civil 3D Sheet Set List",
      description: "Lists all Plan Production sheet sets in the active drawing.",
      inputShape: {},
      supportedActions: ["sheet_set_list"],
      resolveAction: () => ({ action: "sheet_set_list", args: { action: "sheet_set_list" } }),
    },
    {
      toolName: "civil3d_sheet_set_get_info",
      displayName: "Civil 3D Sheet Set Get Info",
      description: "Gets detailed information about a Plan Production sheet set including all sheets.",
      inputShape: { name: z.string() },
      supportedActions: ["sheet_set_get_info"],
      resolveAction: (rawArgs) => ({ action: "sheet_set_get_info", args: { action: "sheet_set_get_info", name: rawArgs.name } }),
    },
    {
      toolName: "civil3d_sheet_set_create",
      displayName: "Civil 3D Sheet Set Create",
      description: "Creates a new Plan Production sheet set in the active drawing.",
      inputShape: { name: z.string(), description: z.string().optional() },
      supportedActions: ["sheet_set_create"],
      resolveAction: (rawArgs) => ({
        action: "sheet_set_create",
        args: { action: "sheet_set_create", name: rawArgs.name, description: rawArgs.description },
      }),
    },
    {
      toolName: "civil3d_sheet_add",
      displayName: "Civil 3D Sheet Add",
      description: "Adds a new sheet to an existing Plan Production sheet set.",
      inputShape: {
        sheetSetName: z.string(),
        sheetName: z.string(),
        sheetNumber: z.string().optional(),
        layoutName: z.string().optional(),
      },
      supportedActions: ["sheet_add"],
      resolveAction: (rawArgs) => ({
        action: "sheet_add",
        args: {
          action: "sheet_add",
          sheetSetName: rawArgs.sheetSetName,
          sheetName: rawArgs.sheetName,
          sheetNumber: rawArgs.sheetNumber,
          layoutName: rawArgs.layoutName,
        },
      }),
    },
    {
      toolName: "civil3d_sheet_get_properties",
      displayName: "Civil 3D Sheet Get Properties",
      description: "Gets full properties of a specific sheet within a Plan Production sheet set.",
      inputShape: { sheetSetName: z.string(), sheetName: z.string() },
      supportedActions: ["sheet_get_properties"],
      resolveAction: (rawArgs) => ({
        action: "sheet_get_properties",
        args: { action: "sheet_get_properties", sheetSetName: rawArgs.sheetSetName, sheetName: rawArgs.sheetName },
      }),
    },
    {
      toolName: "civil3d_sheet_set_title_block",
      displayName: "Civil 3D Sheet Set Title Block",
      description: "Sets or updates the title block template on a sheet within a Plan Production sheet set.",
      inputShape: { sheetSetName: z.string(), sheetName: z.string(), titleBlockPath: z.string() },
      supportedActions: ["sheet_set_title_block"],
      resolveAction: (rawArgs) => ({
        action: "sheet_set_title_block",
        args: {
          action: "sheet_set_title_block",
          sheetSetName: rawArgs.sheetSetName,
          sheetName: rawArgs.sheetName,
          titleBlockPath: rawArgs.titleBlockPath,
        },
      }),
    },
    {
      toolName: "civil3d_plan_profile_sheet_update_alignment",
      displayName: "Civil 3D Plan Profile Sheet Update Alignment",
      description: "Updates the alignment and optionally the profile on an existing Plan/Profile sheet.",
      inputShape: {
        sheetSetName: z.string(),
        sheetName: z.string(),
        alignmentName: z.string(),
        profileName: z.string().optional(),
      },
      supportedActions: ["plan_profile_sheet_update_alignment"],
      resolveAction: (rawArgs) => ({
        action: "plan_profile_sheet_update_alignment",
        args: {
          action: "plan_profile_sheet_update_alignment",
          sheetSetName: rawArgs.sheetSetName,
          sheetName: rawArgs.sheetName,
          alignmentName: rawArgs.alignmentName,
          profileName: rawArgs.profileName,
        },
      }),
    },
    {
      toolName: "civil3d_sheet_view_create",
      displayName: "Civil 3D Sheet View Create",
      description: "Creates a viewport or view on a sheet layout.",
      inputShape: {
        layoutName: z.string(),
        viewName: z.string().optional(),
        centerX: z.number().optional(),
        centerY: z.number().optional(),
        width: z.number().optional(),
        height: z.number().optional(),
        scale: z.number().optional(),
      },
      supportedActions: ["sheet_view_create"],
      resolveAction: (rawArgs) => ({
        action: "sheet_view_create",
        args: {
          action: "sheet_view_create",
          layoutName: rawArgs.layoutName,
          viewName: rawArgs.viewName,
          centerX: rawArgs.centerX,
          centerY: rawArgs.centerY,
          width: rawArgs.width,
          height: rawArgs.height,
          scale: rawArgs.scale,
        },
      }),
    },
    {
      toolName: "civil3d_sheet_view_set_scale",
      displayName: "Civil 3D Sheet View Set Scale",
      description: "Updates the scale of a viewport on a sheet layout.",
      inputShape: {
        layoutName: z.string(),
        viewportHandle: z.string().optional(),
        scale: z.number().positive(),
      },
      supportedActions: ["sheet_view_set_scale"],
      resolveAction: (rawArgs) => ({
        action: "sheet_view_set_scale",
        args: {
          action: "sheet_view_set_scale",
          layoutName: rawArgs.layoutName,
          viewportHandle: rawArgs.viewportHandle,
          scale: rawArgs.scale,
        },
      }),
    },
    {
      toolName: "civil3d_sheet_publish_pdf",
      displayName: "Civil 3D Sheet Publish PDF",
      description: "Publishes one or more sheet layouts to a PDF file.",
      inputShape: {
        layoutNames: z.array(z.string()).min(1),
        outputPath: z.string(),
        overwrite: z.boolean().optional(),
        plotStyleTable: z.string().optional(),
        paperSize: z.string().optional(),
      },
      supportedActions: ["sheet_publish_pdf"],
      resolveAction: (rawArgs) => ({
        action: "sheet_publish_pdf",
        args: {
          action: "sheet_publish_pdf",
          layoutNames: rawArgs.layoutNames,
          outputPath: rawArgs.outputPath,
          overwrite: rawArgs.overwrite,
          plotStyleTable: rawArgs.plotStyleTable,
          paperSize: rawArgs.paperSize,
        },
      }),
    },
    {
      toolName: "civil3d_sheet_set_export",
      displayName: "Civil 3D Sheet Set Export",
      description: "Exports all sheets in a Plan Production sheet set to a single multi-page PDF.",
      inputShape: { sheetSetName: z.string(), outputPath: z.string(), overwrite: z.boolean().optional(), plotStyleTable: z.string().optional() },
      supportedActions: ["sheet_set_export"],
      resolveAction: (rawArgs) => ({
        action: "sheet_set_export",
        args: {
          action: "sheet_set_export",
          sheetSetName: rawArgs.sheetSetName,
          outputPath: rawArgs.outputPath,
          overwrite: rawArgs.overwrite,
          plotStyleTable: rawArgs.plotStyleTable,
        },
      }),
    },
  ],
};
