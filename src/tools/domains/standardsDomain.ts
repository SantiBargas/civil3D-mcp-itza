import { z } from "zod";
import { withApplicationConnection } from "../../utils/ConnectionManager.js";
import { lookupFrameworkStandards } from "../../standards/FrameworkStandardsService.js";
import type { DomainToolDefinition } from "../domainRuntime.js";
import { applyParamAliases } from "../paramAliases.js";

const LabelPointSchema = z.object({
  x: z.number(),
  y: z.number(),
});

const LINEWEIGHTS = [0, 5, 9, 13, 15, 18, 20, 25, 30, 35, 40, 50, 53, 60, 70, 80, 90, 100, 106, 120, 140, 158, 200, 211, -1, -2, -3];

// Hundredths of a millimetre (25 = 0.25 mm); -1 ByLayer, -2 ByBlock, -3 Default.
const LineweightSchema = z.number().int().refine((value) => LINEWEIGHTS.includes(value), {
  message: `lineweight must be one of ${LINEWEIGHTS.join(", ")} (hundredths of mm; -1 ByLayer, -2 ByBlock, -3 Default).`,
});

// ACI 0-256 (0 ByBlock, 256 ByLayer), "ByLayer", "ByBlock" or "R,G,B".
const ColorSchema = z.union([
  z.number().int().min(0).max(256),
  z.string().regex(/^(?:bylayer|byblock|\d{1,3}|\d{1,3}\s*,\s*\d{1,3}\s*,\s*\d{1,3})$/i, "color must be ByLayer, ByBlock, an ACI index or \"R,G,B\"."),
]);

const StyleNameSchema = z.string().min(1).max(255).refine((name) => name.trim() === name && name.trim().length > 0, {
  message: "style names cannot be blank or start/end with spaces.",
});

const TextBorderSchema = z.object({
  visible: z.boolean().optional(),
  type: z.enum(["rectangular", "rounded_rectangular", "circular"]).optional(),
  backgroundMask: z.boolean().optional(),
  gap: z.number().nonnegative().optional(),
  color: ColorSchema.optional(),
  lineweight: LineweightSchema.optional(),
});

// AP = period, AC = comma in the field codes (<[Station Value(...|AC|...)]>).
const DecimalSeparatorSchema = z.enum(["comma", "period"]);

const LabelStyleComponentEditSchema = z.object({
  name: z.string().min(1),
  border: TextBorderSchema.optional(),
  contents: z.string().optional(),
  height: z.number().positive().optional(),
  xOffset: z.number().optional(),
  yOffset: z.number().optional(),
  angle: z.number().optional(),
  maxWidth: z.number().nonnegative().optional(),
  visible: z.boolean().optional(),
  color: ColorSchema.optional(),
  lineweight: LineweightSchema.optional(),
});

const atLeastOne = (value: Record<string, unknown>): boolean => Object.values(value).some((entry) => entry !== undefined);

const DraggedStateSchema = z.object({
  displayAs: z.enum(["composed", "stacked"]).optional(),
  color: ColorSchema.optional(),
  lineweight: LineweightSchema.optional(),
  linetype: z.string().min(1).optional(),
  textHeight: z.number().positive().optional(),
  maxTextWidth: z.number().nonnegative().optional(),
  gap: z.number().nonnegative().optional(),
  backgroundMask: z.boolean().optional(),
  borderVisible: z.boolean().optional(),
  borderType: z.enum(["rectangular", "rounded_rectangular", "circular"]).optional(),
  leaderAttachment: z.enum(["top_of_top_line", "middle_of_top_line", "middle", "middle_of_bottom_line", "bottom_of_bottom_line"]).optional(),
  leaderJustification: z.boolean().optional(),
}).refine(atLeastOne, { message: "draggedState needs at least one setting." });

const LeaderSchema = z.object({
  visible: z.boolean().optional(),
  color: ColorSchema.optional(),
  lineweight: LineweightSchema.optional(),
  linetype: z.string().min(1).optional(),
  shape: z.enum(["straight", "spline"]).optional(),
  arrowheadStyle: z.string().min(1).optional(),
  arrowheadSize: z.number().positive().optional(),
}).refine(atLeastOne, { message: "leader needs at least one setting." });

const LabelStyleAddComponentSchema = z.object({
  name: z.string().min(1),
  type: z.enum(["text", "line", "block", "tick", "direction_arrow"]).optional(),
});

const DisplayEditSchema = z.object({
  view: z.enum(["plan", "model", "profile", "section"]),
  // One component, several separated by commas, or "*" for all; may be omitted on single-component views.
  component: z.string().min(1).optional(),
  visible: z.boolean().optional(),
  color: ColorSchema.optional(),
  lineweight: LineweightSchema.optional(),
  linetype: z.string().min(1).optional(),
  linetypeScale: z.number().positive().optional(),
  layer: z.string().min(1).optional(),
}).refine(
  (edit) => [edit.visible, edit.color, edit.lineweight, edit.linetype, edit.linetypeScale, edit.layer].some((value) => value !== undefined),
  { message: "Each display edit needs at least one of visible, color, lineweight, linetype, linetypeScale or layer." },
);

const LABEL_STYLE_KINDS = [
  "parcel_area",
  "parcel_line",
  "parcel_curve",
  "pipe",
  "structure",
  "surface_contour",
  "surface_spot_elevation",
  "surface_slope",
  "alignment_major_station",
  "alignment_minor_station",
  "alignment_geometry_point",
  "alignment_station_offset",
  "alignment_line",
  "alignment_curve",
  "profile_major_station",
  "profile_minor_station",
  "profile_line",
  "profile_curve",
  "profile_grade_break",
  "point",
  "general_note",
  "general_line",
  "general_curve",
] as const;
const LabelStyleKindSchema = z.enum(LABEL_STYLE_KINDS);

const LabelListObjectTypeSchema = z.enum(["alignment", "profile", "surface", "pipe_network"]);
const StyleObjectTypeSchema = z.enum([
  "surface",
  "alignment",
  "profile",
  "corridor",
  "pipe",
  "structure",
  "point",
  "section",
  "assembly",
  "parcel",
  "feature_line",
  "sample_line",
  "profile_view",
  "section_view",
  "band_profile_data",
  "band_vertical_geometry",
  "band_horizontal_geometry",
  "band_superelevation",
  "band_sectional_data",
  "band_pipe_network",
  "band_section_data",
  "band_section_segment",
  "profile_view_band_set",
  "section_view_band_set",
  "alignment_label_set",
  "profile_label_set",
]);

const PROFILE_BAND_TYPES = ["profile_data", "vertical_geometry", "horizontal_geometry", "superelevation", "sectional_data", "pipe_network"] as const;
const SECTION_BAND_TYPES = ["section_data", "section_segment"] as const;
const BandTypeSchema = z.enum([...PROFILE_BAND_TYPES, ...SECTION_BAND_TYPES]);
const ViewTypeSchema = z.enum(["profile", "section"]);

const BandLabelEditSchema = z.object({
  // Label slot of the band (title, major_station, vertical_geometry_point, ...); band_style_get lists them.
  slot: z.string().min(1),
  components: z.array(LabelStyleComponentEditSchema).max(50).optional(),
  decimalSeparator: DecimalSeparatorSchema.optional(),
}).refine(
  (edit) => (edit.components?.length ?? 0) > 0 || edit.decimalSeparator !== undefined,
  { message: "Each labels entry needs components or decimalSeparator." },
);

const bandStyleEditFields = {
  description: z.string().optional(),
  bandHeight: z.number().positive().optional(),
  title: z.string().optional(),
  textHeight: z.number().positive().optional(),
  textStyle: z.string().min(1).optional(),
  titleLocation: z.enum(["left", "center", "right"]).optional(),
  titleBoxPosition: z.enum(["left", "right"]).optional(),
  titleBoxWidth: z.number().positive().optional(),
  offsetFromBand: z.number().optional(),
  display: z.array(DisplayEditSchema).max(100).optional(),
  createLayers: z.boolean().optional(),
  labels: z.array(BandLabelEditSchema).max(20).optional(),
  decimalSeparator: DecimalSeparatorSchema.optional(),
  detail: z.boolean().optional(),
};

const BandSetItemPropsShape = {
  gap: z.number().nonnegative().optional(),
  majorInterval: z.number().positive().optional(),
  minorInterval: z.number().positive().optional(),
  showLabels: z.boolean().optional(),
  weeding: z.number().nonnegative().optional(),
  staggerLabels: z.enum(["none", "left", "right", "both"]).optional(),
  staggerLineHeight: z.number().nonnegative().optional(),
  labelAtStart: z.boolean().optional(),
  labelAtEnd: z.boolean().optional(),
};

const BandSetItemSchema = z.object({
  bandType: BandTypeSchema,
  bandStyle: z.string().min(1),
  ...BandSetItemPropsShape,
});

const BandSetItemEditSchema = z.object({
  location: z.enum(["top", "bottom"]).optional(),
  index: z.number().int().nonnegative(),
  bandStyle: z.string().min(1).optional(),
  ...BandSetItemPropsShape,
});

const ALIGNMENT_LABEL_SET_ITEM_TYPES = ["major_station", "minor_station", "geometry_point", "profile_geometry_point", "station_equation", "design_speed", "superelevation_critical_points"] as const;
const PROFILE_LABEL_SET_ITEM_TYPES = ["major_station", "minor_station", "horizontal_geometry_point", "grade_break", "line", "curve", "crest_curve", "sag_curve"] as const;
const LabelSetTypeSchema = z.enum(["alignment", "profile"]);

const labelSetItemPropsShape = {
  increment: z.number().positive().optional(),
  // AlignmentPointType names (Begin, End, TanTan, TanCurve, ...) or ProfilePointType names for profile_geometry_point.
  geometryPoints: z.array(z.string().min(1)).max(20).optional(),
  weeding: z.number().nonnegative().optional(),
  staggerLabels: z.enum(["none", "left", "right", "both"]).optional(),
  staggerLineHeight1: z.number().nonnegative().optional(),
  staggerLineHeight2: z.number().nonnegative().optional(),
  dimensionAnchor: z.enum(["fixed_elevation", "distance_above", "distance_below", "graph_view_top", "graph_view_bottom"]).optional(),
  dimensionAnchorValue: z.number().optional(),
};

const LabelSetItemSchema = z.object({
  type: z.string().min(1),
  labelStyle: z.string().min(1),
  ...labelSetItemPropsShape,
});

const LabelSetItemEditSchema = z.object({
  index: z.number().int().nonnegative(),
  labelStyle: z.string().min(1).optional(),
  ...labelSetItemPropsShape,
});

const PROFILE_ONLY_ITEM_KEYS = ["weeding", "staggerLabels", "staggerLineHeight1", "staggerLineHeight2", "dimensionAnchor", "dimensionAnchorValue"] as const;

function checkLabelSetItems(
  setType: "alignment" | "profile",
  items: z.infer<typeof LabelSetItemSchema>[] | undefined,
  ctx: z.RefinementCtx,
): void {
  const valid: readonly string[] = setType === "alignment" ? ALIGNMENT_LABEL_SET_ITEM_TYPES : PROFILE_LABEL_SET_ITEM_TYPES;
  let sawMajor = false;
  (items ?? []).forEach((item, index) => {
    if (!valid.includes(item.type)) {
      ctx.addIssue({ code: z.ZodIssueCode.custom, path: ["items", index, "type"], message: `${item.type} is not a ${setType} label set item type. Valid: ${valid.join(", ")}.` });
    }
    if (item.type === "minor_station" && !sawMajor) {
      ctx.addIssue({ code: z.ZodIssueCode.custom, path: ["items", index, "type"], message: "minor_station goes after the major_station it belongs to." });
    }
    if (item.type === "major_station") sawMajor = true;
    if (item.increment !== undefined && item.type !== "major_station" && item.type !== "minor_station") {
      ctx.addIssue({ code: z.ZodIssueCode.custom, path: ["items", index, "increment"], message: "increment only applies to major_station and minor_station." });
    }
    if (setType === "alignment") {
      for (const key of PROFILE_ONLY_ITEM_KEYS) {
        if (item[key] !== undefined) ctx.addIssue({ code: z.ZodIssueCode.custom, path: ["items", index, key], message: `${key} only applies to profile label sets.` });
      }
    }
  });
}

const BAND_AND_SET_ACTIONS = [
  "band_style_get",
  "band_style_create",
  "band_style_edit",
  "band_set_get",
  "band_set_create",
  "band_set_edit",
  "label_set_get",
  "label_set_create",
  "label_set_edit",
  "label_set_apply",
  "profile_label_add",
] as const;

const GenericStandardsResponseSchema = z.object({}).passthrough();

const StyleSummarySchema = z.object({
  name: z.string(),
  handle: z.string(),
  isDefault: z.boolean(),
});

const canonicalStandardsInputShape = {
  action: z.enum([
    "label_list",
    "label_add",
    "label_add_many",
    "label_delete_many",
    "label_move",
    "label_style_get",
    "label_style_create",
    "label_style_edit",
    "label_list_styles",
    "style_list",
    "style_get",
    "style_create",
    "style_edit",
    "style_import",
    ...BAND_AND_SET_ACTIONS,
    "lookup",
    "check_labels",
    "check_drawing_standards",
    "fix_drawing_standards",
  ]),
  baseStyle: z.string().optional(),
  newName: z.string().optional(),
  draggedState: DraggedStateSchema.optional(),
  leader: LeaderSchema.optional(),
  decimalSeparator: DecimalSeparatorSchema.optional(),
  detail: z.boolean().optional(),
  bandType: BandTypeSchema.optional(),
  bandHeight: z.number().optional(),
  title: z.string().optional(),
  textHeight: z.number().optional(),
  titleLocation: z.enum(["left", "center", "right"]).optional(),
  titleBoxPosition: z.enum(["left", "right"]).optional(),
  titleBoxWidth: z.number().optional(),
  offsetFromBand: z.number().optional(),
  labels: z.array(BandLabelEditSchema).optional(),
  viewType: ViewTypeSchema.optional(),
  name: z.string().optional(),
  baseSet: z.string().optional(),
  top: z.array(BandSetItemSchema).optional(),
  bottom: z.array(BandSetItemSchema).optional(),
  // band_set_edit: {location, index, bandStyle, intervals...}; label_set_edit: {index, labelStyle, increment, ...}.
  itemEdits: z.array(z.record(z.string(), z.unknown())).optional(),
  matchIncrementToGridIntervals: z.boolean().optional(),
  setType: LabelSetTypeSchema.optional(),
  items: z.array(LabelSetItemSchema).optional(),
  alignmentName: z.string().optional(),
  profileName: z.string().optional(),
  profileViewName: z.string().optional(),
  replaceExisting: z.boolean().optional(),
  increment: z.number().optional(),
  components: z.array(LabelStyleComponentEditSchema).optional(),
  addComponents: z.array(LabelStyleAddComponentSchema).optional(),
  removeComponents: z.array(z.string()).optional(),
  textStyle: z.string().optional(),
  display: z.array(DisplayEditSchema).optional(),
  description: z.string().optional(),
  createLayers: z.boolean().optional(),
  sourcePath: z.string().optional(),
  styleNames: z.array(z.string()).optional(),
  conflict: z.enum(["skip", "overwrite", "rename"]).optional(),
  handles: z.array(z.string()).optional(),
  moves: z.array(z.lazy(() => LabelMoveSchema)).optional(),
  namePattern: z.string().optional(),
  // Union of label_add_many kinds and label_style_* kinds; each action validates its own subset.
  kind: z.enum(["parcel_segment", ...LABEL_STYLE_KINDS]).optional(),
  siteName: z.string().optional(),
  networkName: z.string().optional(),
  names: z.array(z.string()).optional(),
  curveLabelStyle: z.string().optional(),
  layer: z.string().optional(),
  ratio: z.number().optional(),
  offsetX: z.number().optional(),
  offsetY: z.number().optional(),
  minLength: z.number().optional(),
  skipLabeled: z.boolean().optional(),
  position: z.number().optional(),
  positionMinLength: z.number().optional(),
  objectType: z.string().optional(),
  objectName: z.string().optional(),
  labelType: z.string().optional(),
  labelStyle: z.string().optional(),
  station: z.number().optional(),
  point: LabelPointSchema.optional(),
  styleName: z.string().optional(),
  query: z.string().optional(),
  topic: z.string().optional(),
  tags: z.array(z.string()).optional(),
  maxResults: z.number().optional(),
  checkMissing: z.boolean().optional(),
  checkStyleViolations: z.boolean().optional(),
  layerPrefix: z.string().optional(),
  checkLineweights: z.boolean().optional(),
  checkColors: z.boolean().optional(),
  fixSpaces: z.boolean().optional(),
  maxNameLength: z.number().optional(),
  colorIndex: z.number().optional(),
  lineweight: z.number().optional(),
  dryRun: z.boolean().optional(),
};

const LabelListArgsSchema = z.object({
  action: z.literal("label_list"),
  objectType: LabelListObjectTypeSchema,
  objectName: z.string(),
});

const LabelAddArgsSchema = z.object({
  action: z.literal("label_add"),
  objectType: z.string(),
  objectName: z.string(),
  labelType: z.string(),
  labelStyle: z.string().optional(),
  station: z.number().optional(),
  point: LabelPointSchema.optional(),
  // Profile label sets live in a profile view.
  profileViewName: z.string().min(1).optional(),
  replaceExisting: z.boolean().optional(),
});

const LabelAddManyArgsSchema = z.object({
  action: z.literal("label_add_many"),
  kind: z.enum(["parcel_area", "parcel_segment", "pipe", "structure"]),
  siteName: z.string().optional(),
  networkName: z.string().optional(),
  names: z.array(z.string()).optional(),
  namePattern: z.string().optional(),
  labelStyle: z.string().optional(),
  curveLabelStyle: z.string().optional(),
  layer: z.string().optional(),
  ratio: z.number().min(0).max(1).optional(),
  offsetX: z.number().optional(),
  offsetY: z.number().optional(),
  minLength: z.number().nonnegative().optional(),
  skipLabeled: z.boolean().optional(),
  position: z.number().min(0).max(1).optional(),
  positionMinLength: z.number().nonnegative().optional(),
}).superRefine((value, ctx) => {
  const parcelKind = value.kind === "parcel_area" || value.kind === "parcel_segment";
  if (parcelKind && !value.siteName) ctx.addIssue({ code: z.ZodIssueCode.custom, message: `${value.kind} labels need siteName.`, path: ["siteName"] });
  if (!parcelKind && !value.networkName) ctx.addIssue({ code: z.ZodIssueCode.custom, message: `${value.kind} labels need networkName.`, path: ["networkName"] });
});

const LabelMoveSchema = z.object({
  handle: z.string().min(1),
  x: z.number().optional(),
  y: z.number().optional(),
  dx: z.number().optional(),
  dy: z.number().optional(),
  rotation: z.number().optional().describe("Degrees."),
  reset: z.boolean().optional().describe("Back to the position the label style gives it."),
});

const LabelMoveArgsSchema = z.object({
  action: z.literal("label_move"),
  moves: z.array(LabelMoveSchema).min(1).max(500),
});

const LabelDeleteManyArgsSchema = z.object({
  action: z.literal("label_delete_many"),
  handles: z.array(z.string().min(1)).min(1).max(2000),
});


const LabelStyleGetArgsSchema = z.object({
  action: z.literal("label_style_get"),
  kind: LabelStyleKindSchema,
  styleName: z.string().min(1),
});

const LabelStyleCreateArgsSchema = z.object({
  action: z.literal("label_style_create"),
  kind: LabelStyleKindSchema,
  baseStyle: z.string().min(1),
  newName: StyleNameSchema,
  components: z.array(LabelStyleComponentEditSchema).max(50).optional(),
  addComponents: z.array(LabelStyleAddComponentSchema).max(20).optional(),
  removeComponents: z.array(z.string().min(1)).max(50).optional(),
  layer: z.string().min(1).optional(),
  textStyle: z.string().min(1).optional(),
  draggedState: DraggedStateSchema.optional(),
  leader: LeaderSchema.optional(),
  decimalSeparator: DecimalSeparatorSchema.optional(),
});

const LabelStyleEditArgsSchema = z.object({
  action: z.literal("label_style_edit"),
  kind: LabelStyleKindSchema,
  styleName: z.string().min(1),
  components: z.array(LabelStyleComponentEditSchema).max(50).optional(),
  addComponents: z.array(LabelStyleAddComponentSchema).max(20).optional(),
  removeComponents: z.array(z.string().min(1)).max(50).optional(),
  layer: z.string().min(1).optional(),
  textStyle: z.string().min(1).optional(),
  draggedState: DraggedStateSchema.optional(),
  leader: LeaderSchema.optional(),
  decimalSeparator: DecimalSeparatorSchema.optional(),
}).refine(
  (args) => (args.components?.length ?? 0) > 0 || (args.addComponents?.length ?? 0) > 0 ||
    (args.removeComponents?.length ?? 0) > 0 || args.layer !== undefined || args.textStyle !== undefined ||
    args.draggedState !== undefined || args.leader !== undefined || args.decimalSeparator !== undefined,
  { message: "label_style_edit needs components, addComponents, removeComponents, layer, textStyle, draggedState, leader or decimalSeparator." },
);

const StyleCreateArgsSchema = z.object({
  action: z.literal("style_create"),
  objectType: StyleObjectTypeSchema,
  baseStyle: z.string().min(1),
  newName: StyleNameSchema,
  description: z.string().optional(),
  display: z.array(DisplayEditSchema).max(100).optional(),
  createLayers: z.boolean().optional(),
  detail: z.boolean().optional(),
});

const StyleEditArgsSchema = z.object({
  action: z.literal("style_edit"),
  objectType: StyleObjectTypeSchema,
  styleName: z.string().min(1),
  description: z.string().optional(),
  display: z.array(DisplayEditSchema).max(100).optional(),
  createLayers: z.boolean().optional(),
  detail: z.boolean().optional(),
}).refine(
  (args) => (args.display?.length ?? 0) > 0 || args.description !== undefined,
  { message: "style_edit needs display edits or a description." },
);

const StyleImportArgsSchema = z.object({
  action: z.literal("style_import"),
  sourcePath: z.string().min(1).refine((value) => /\.(?:dwg|dwt)$/i.test(value), { message: "sourcePath must be a .dwg or .dwt file." }),
  objectType: StyleObjectTypeSchema.optional(),
  kind: LabelStyleKindSchema.optional(),
  styleNames: z.array(z.string().min(1)).min(1).max(100),
  conflict: z.enum(["skip", "overwrite", "rename"]).optional(),
}).refine(
  (args) => (args.objectType === undefined) !== (args.kind === undefined),
  { message: "style_import needs exactly one of objectType (object styles) or kind (label styles).", path: ["objectType"] },
);

function bandStylePayload(args: Record<string, unknown>): Record<string, unknown> {
  return {
    description: args.description,
    bandHeight: args.bandHeight,
    title: args.title,
    textHeight: args.textHeight,
    textStyle: args.textStyle,
    titleLocation: args.titleLocation,
    titleBoxPosition: args.titleBoxPosition,
    titleBoxWidth: args.titleBoxWidth,
    offsetFromBand: args.offsetFromBand,
    display: args.display ?? [],
    createLayers: args.createLayers ?? false,
    labels: args.labels ?? [],
    decimalSeparator: args.decimalSeparator,
    detail: args.detail,
  };
}

const BandStyleGetArgsSchema = z.object({
  action: z.literal("band_style_get"),
  bandType: BandTypeSchema,
  styleName: z.string().min(1),
});

const BandStyleCreateArgsSchema = z.object({
  action: z.literal("band_style_create"),
  bandType: BandTypeSchema,
  baseStyle: z.string().min(1),
  newName: StyleNameSchema,
  ...bandStyleEditFields,
});

const BandStyleEditArgsSchema = z.object({
  action: z.literal("band_style_edit"),
  bandType: BandTypeSchema,
  styleName: z.string().min(1),
  ...bandStyleEditFields,
}).refine(
  (args) => [args.description, args.bandHeight, args.title, args.textHeight, args.textStyle, args.titleLocation, args.titleBoxPosition,
    args.titleBoxWidth, args.offsetFromBand, args.decimalSeparator].some((value) => value !== undefined) ||
    (args.display?.length ?? 0) > 0 || (args.labels?.length ?? 0) > 0,
  { message: "band_style_edit needs at least one property, display, labels or decimalSeparator." },
);

function checkBandsForView(
  viewType: "profile" | "section",
  locations: Record<"top" | "bottom", z.infer<typeof BandSetItemSchema>[] | undefined>,
  ctx: z.RefinementCtx,
): void {
  const valid: readonly string[] = viewType === "profile" ? PROFILE_BAND_TYPES : SECTION_BAND_TYPES;
  for (const location of ["top", "bottom"] as const) {
    (locations[location] ?? []).forEach((item, index) => {
      if (!valid.includes(item.bandType)) {
        ctx.addIssue({ code: z.ZodIssueCode.custom, path: [location, index, "bandType"], message: `${item.bandType} bands do not go in a ${viewType} view band set. Valid: ${valid.join(", ")}.` });
      }
    });
  }
}

const BandSetGetArgsSchema = z.object({
  action: z.literal("band_set_get"),
  viewType: ViewTypeSchema,
  name: z.string().min(1),
});

const BandSetCreateArgsSchema = z.object({
  action: z.literal("band_set_create"),
  viewType: ViewTypeSchema,
  newName: StyleNameSchema,
  baseSet: z.string().min(1).optional(),
  description: z.string().optional(),
  matchIncrementToGridIntervals: z.boolean().optional(),
  top: z.array(BandSetItemSchema).max(20).optional(),
  bottom: z.array(BandSetItemSchema).max(20).optional(),
}).superRefine((args, ctx) => checkBandsForView(args.viewType, { top: args.top, bottom: args.bottom }, ctx));

const BandSetEditArgsSchema = z.object({
  action: z.literal("band_set_edit"),
  viewType: ViewTypeSchema,
  name: z.string().min(1),
  description: z.string().optional(),
  matchIncrementToGridIntervals: z.boolean().optional(),
  top: z.array(BandSetItemSchema).max(20).optional(),
  bottom: z.array(BandSetItemSchema).max(20).optional(),
  itemEdits: z.array(BandSetItemEditSchema).max(40).optional(),
}).superRefine((args, ctx) => {
  checkBandsForView(args.viewType, { top: args.top, bottom: args.bottom }, ctx);
  if (args.top === undefined && args.bottom === undefined && (args.itemEdits?.length ?? 0) === 0 &&
    args.matchIncrementToGridIntervals === undefined && args.description === undefined) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, message: "band_set_edit needs top, bottom, itemEdits, matchIncrementToGridIntervals or description." });
  }
});

const LabelSetGetArgsSchema = z.object({
  action: z.literal("label_set_get"),
  setType: LabelSetTypeSchema,
  name: z.string().min(1),
});

const LabelSetCreateArgsSchema = z.object({
  action: z.literal("label_set_create"),
  setType: LabelSetTypeSchema,
  newName: StyleNameSchema,
  baseSet: z.string().min(1).optional(),
  description: z.string().optional(),
  items: z.array(LabelSetItemSchema).max(50).optional(),
}).superRefine((args, ctx) => {
  if (args.baseSet === undefined && args.items === undefined) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, path: ["items"], message: "label_set_create needs baseSet and/or items." });
  }
  checkLabelSetItems(args.setType, args.items, ctx);
});

const LabelSetEditArgsSchema = z.object({
  action: z.literal("label_set_edit"),
  setType: LabelSetTypeSchema,
  name: z.string().min(1),
  description: z.string().optional(),
  items: z.array(LabelSetItemSchema).max(50).optional(),
  itemEdits: z.array(LabelSetItemEditSchema).max(50).optional(),
}).superRefine((args, ctx) => {
  if (args.items !== undefined && args.itemEdits !== undefined) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, path: ["itemEdits"], message: "Give items (replace every item) or itemEdits (change by index), not both." });
  }
  if (args.items === undefined && args.itemEdits === undefined && args.description === undefined) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, message: "label_set_edit needs items, itemEdits or description." });
  }
  checkLabelSetItems(args.setType, args.items, ctx);
});

const LabelSetApplyArgsSchema = z.object({
  action: z.literal("label_set_apply"),
  setType: LabelSetTypeSchema,
  name: z.string().min(1),
  alignmentName: z.string().min(1),
  profileName: z.string().min(1).optional(),
  profileViewName: z.string().min(1).optional(),
  replaceExisting: z.boolean().optional(),
}).superRefine((args, ctx) => {
  if (args.setType === "profile" && (args.profileName === undefined || args.profileViewName === undefined)) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, path: ["profileViewName"], message: "A profile label set needs profileName and profileViewName." });
  }
});

const PROFILE_LABEL_TYPES = [
  "major_station",
  "minor_station",
  "horizontal_geometry_point",
  "grade_break",
  "line",
  "curve",
  "crest_curve",
  "sag_curve",
] as const;

const ProfileLabelAddArgsSchema = z.object({
  action: z.literal("profile_label_add"),
  alignmentName: z.string().min(1),
  profileName: z.string().min(1),
  profileViewName: z.string().min(1),
  labelType: z.enum(PROFILE_LABEL_TYPES),
  labelStyle: z.string().min(1),
  increment: z.number().positive().optional(),
}).superRefine((args, ctx) => {
  const stationLabel = args.labelType === "major_station" || args.labelType === "minor_station";
  if (stationLabel && args.increment === undefined) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, path: ["increment"], message: `${args.labelType} labels need increment.` });
  }
  if (!stationLabel && args.increment !== undefined) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, path: ["increment"], message: "increment only applies to major_station and minor_station." });
  }
});

const LabelListStylesArgsSchema = z.object({
  action: z.literal("label_list_styles"),
  objectType: z.string(),
});

const StyleListArgsSchema = z.object({
  action: z.literal("style_list"),
  objectType: StyleObjectTypeSchema,
});

const StyleGetArgsSchema = z.object({
  action: z.literal("style_get"),
  objectType: StyleObjectTypeSchema,
  styleName: z.string(),
});

const StandardsLookupArgsSchema = z.object({
  action: z.literal("lookup"),
  query: z.string().optional(),
  topic: z.string().optional(),
  tags: z.array(z.string()).optional(),
  maxResults: z.number().int().min(1).max(20).optional(),
});

const QcLabelsArgsSchema = z.object({
  action: z.literal("check_labels"),
  objectType: z.enum(["alignment", "profile", "surface", "pipe_network", "all"]).optional(),
  checkMissing: z.boolean().optional(),
  checkStyleViolations: z.boolean().optional(),
});

const QcDrawingStandardsArgsSchema = z.object({
  action: z.literal("check_drawing_standards"),
  layerPrefix: z.string().optional(),
  checkLineweights: z.boolean().optional(),
  checkColors: z.boolean().optional(),
});

const QcFixDrawingStandardsArgsSchema = z.object({
  action: z.literal("fix_drawing_standards"),
  layerPrefix: z.string().optional(),
  fixSpaces: z.boolean().optional(),
  maxNameLength: z.number().int().positive().optional(),
  colorIndex: z.number().int().min(1).max(255).optional(),
  lineweight: z.number().int().optional(),
  dryRun: z.boolean().optional(),
});

export const STANDARDS_DOMAIN_DEFINITION: DomainToolDefinition = {
  domain: "standards",
  actions: {
    label_list: {
      action: "label_list",
      inputSchema: LabelListArgsSchema,
      responseSchema: z.object({ labels: z.array(GenericStandardsResponseSchema) }).passthrough(),
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["listLabels"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("listLabels", {
          objectType: args.objectType,
          objectName: args.objectName,
        }),
      ),
    },
    label_add: {
      action: "label_add",
      inputSchema: LabelAddArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["create", "edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["addLabel"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("addLabel", {
          objectType: args.objectType,
          objectName: args.objectName,
          labelType: args.labelType,
          labelStyle: args.labelStyle,
          station: args.station,
          point: args.point,
          profileViewName: args.profileViewName,
          replaceExisting: args.replaceExisting,
        }),
      ),
    },
    label_add_many: {
      action: "label_add_many",
      inputSchema: LabelAddManyArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["create", "edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["addLabels"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("addLabels", {
          kind: args.kind,
          siteName: args.siteName,
          networkName: args.networkName,
          names: args.names,
          namePattern: args.namePattern,
          labelStyle: args.labelStyle,
          curveLabelStyle: args.curveLabelStyle,
          layer: args.layer,
          ratio: args.ratio,
          offsetX: args.offsetX,
          offsetY: args.offsetY,
          minLength: args.minLength,
          skipLabeled: args.skipLabeled,
          position: args.position,
          positionMinLength: args.positionMinLength,
        }),
      ),
    },
    label_style_get: {
      action: "label_style_get",
      inputSchema: LabelStyleGetArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getLabelStyle"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getLabelStyle", { kind: args.kind, styleName: args.styleName }),
      ),
    },
    label_style_create: {
      action: "label_style_create",
      inputSchema: LabelStyleCreateArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createLabelStyle"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createLabelStyle", {
          kind: args.kind,
          baseStyle: args.baseStyle,
          newName: args.newName,
          components: args.components ?? [],
          addComponents: args.addComponents,
          removeComponents: args.removeComponents,
          layer: args.layer,
          textStyle: args.textStyle,
          draggedState: args.draggedState,
          leader: args.leader,
          decimalSeparator: args.decimalSeparator,
        }),
      ),
    },
    label_style_edit: {
      action: "label_style_edit",
      inputSchema: LabelStyleEditArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["editLabelStyle"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("editLabelStyle", {
          kind: args.kind,
          styleName: args.styleName,
          components: args.components ?? [],
          addComponents: args.addComponents,
          removeComponents: args.removeComponents,
          layer: args.layer,
          textStyle: args.textStyle,
          draggedState: args.draggedState,
          leader: args.leader,
          decimalSeparator: args.decimalSeparator,
        }),
      ),
    },
    style_create: {
      action: "style_create",
      inputSchema: StyleCreateArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createStyle"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createStyle", {
          objectType: args.objectType,
          baseStyle: args.baseStyle,
          newName: args.newName,
          description: args.description,
          display: args.display ?? [],
          createLayers: args.createLayers ?? false,
          detail: args.detail,
        }),
      ),
    },
    style_edit: {
      action: "style_edit",
      inputSchema: StyleEditArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["editStyle"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("editStyle", {
          objectType: args.objectType,
          styleName: args.styleName,
          description: args.description,
          display: args.display ?? [],
          createLayers: args.createLayers ?? false,
          detail: args.detail,
        }),
      ),
    },
    style_import: {
      action: "style_import",
      inputSchema: StyleImportArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["import", "create", "edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["importStyles"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("importStyles", {
          sourcePath: args.sourcePath,
          objectType: args.objectType,
          kind: args.kind,
          styleNames: args.styleNames,
          conflict: args.conflict ?? "skip",
        }),
      ),
    },
    band_style_get: {
      action: "band_style_get",
      inputSchema: BandStyleGetArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getBandStyle"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getBandStyle", { bandType: args.bandType, styleName: args.styleName }),
      ),
    },
    band_style_create: {
      action: "band_style_create",
      inputSchema: BandStyleCreateArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createBandStyle"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createBandStyle", {
          bandType: args.bandType,
          baseStyle: args.baseStyle,
          newName: args.newName,
          ...bandStylePayload(args),
        }),
      ),
    },
    band_style_edit: {
      action: "band_style_edit",
      inputSchema: BandStyleEditArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["editBandStyle"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("editBandStyle", {
          bandType: args.bandType,
          styleName: args.styleName,
          ...bandStylePayload(args),
        }),
      ),
    },
    band_set_get: {
      action: "band_set_get",
      inputSchema: BandSetGetArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getBandSet"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getBandSet", { viewType: args.viewType, name: args.name }),
      ),
    },
    band_set_create: {
      action: "band_set_create",
      inputSchema: BandSetCreateArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createBandSet"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createBandSet", {
          viewType: args.viewType,
          newName: args.newName,
          baseSet: args.baseSet,
          description: args.description,
          matchIncrementToGridIntervals: args.matchIncrementToGridIntervals,
          top: args.top,
          bottom: args.bottom,
        }),
      ),
    },
    band_set_edit: {
      action: "band_set_edit",
      inputSchema: BandSetEditArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["editBandSet"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("editBandSet", {
          viewType: args.viewType,
          name: args.name,
          description: args.description,
          matchIncrementToGridIntervals: args.matchIncrementToGridIntervals,
          top: args.top,
          bottom: args.bottom,
          itemEdits: args.itemEdits,
        }),
      ),
    },
    label_set_get: {
      action: "label_set_get",
      inputSchema: LabelSetGetArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getLabelSet"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getLabelSet", { setType: args.setType, name: args.name }),
      ),
    },
    label_set_create: {
      action: "label_set_create",
      inputSchema: LabelSetCreateArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createLabelSet"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createLabelSet", {
          setType: args.setType,
          newName: args.newName,
          baseSet: args.baseSet,
          description: args.description,
          items: args.items,
        }),
      ),
    },
    label_set_edit: {
      action: "label_set_edit",
      inputSchema: LabelSetEditArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["editLabelSet"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("editLabelSet", {
          setType: args.setType,
          name: args.name,
          description: args.description,
          items: args.items,
          itemEdits: args.itemEdits,
        }),
      ),
    },
    label_set_apply: {
      action: "label_set_apply",
      inputSchema: LabelSetApplyArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["create", "edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["applyLabelSet"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("applyLabelSet", {
          setType: args.setType,
          name: args.name,
          alignmentName: args.alignmentName,
          profileName: args.profileName,
          profileViewName: args.profileViewName,
          replaceExisting: args.replaceExisting ?? true,
        }),
      ),
    },
    profile_label_add: {
      action: "profile_label_add",
      inputSchema: ProfileLabelAddArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["addProfileLabel"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("addProfileLabel", {
          alignmentName: args.alignmentName,
          profileName: args.profileName,
          profileViewName: args.profileViewName,
          labelType: args.labelType,
          labelStyle: args.labelStyle,
          increment: args.increment,
        }),
      ),
    },
    label_move: {
      action: "label_move",
      inputSchema: LabelMoveArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["moveLabels"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("moveLabels", { moves: args.moves }),
      ),
    },
    label_delete_many: {
      action: "label_delete_many",
      inputSchema: LabelDeleteManyArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["delete"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["deleteLabels"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("deleteLabels", { handles: args.handles }),
      ),
    },
    label_list_styles: {
      action: "label_list_styles",
      inputSchema: LabelListStylesArgsSchema,
      responseSchema: z.object({
        objectType: z.string().optional(),
        styles: z.array(GenericStandardsResponseSchema),
      }).passthrough(),
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["listLabelStyles"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("listLabelStyles", {
          objectType: args.objectType,
        }),
      ),
    },
    style_list: {
      action: "style_list",
      inputSchema: StyleListArgsSchema,
      responseSchema: z.object({
        objectType: z.string(),
        styles: z.array(StyleSummarySchema),
      }),
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["listStyles"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("listStyles", {
          objectType: args.objectType,
        }),
      ),
    },
    style_get: {
      action: "style_get",
      inputSchema: StyleGetArgsSchema,
      responseSchema: z.object({
        name: z.string().nullable(),
        objectType: z.string(),
        handle: z.string().nullable(),
        description: z.string().nullable().optional(),
        isUsed: z.boolean().nullable().optional(),
        createdBy: z.string().nullable().optional(),
        modifiedBy: z.string().nullable().optional(),
        dateCreated: z.string().nullable().optional(),
        dateModified: z.string().nullable().optional(),
        contours: z.object({
          majorInterval: z.number().nullable(),
          minorInterval: z.number().nullable(),
          baseElevation: z.number().nullable(),
        }).optional(),
        markerType: z.string().nullable().optional(),
        visibleComponents: z.record(
          z.string(),
          z.array(z.object({ component: z.string(), layer: z.string().nullable() })),
        ).optional(),
        display: z.record(z.string(), z.array(z.object({ component: z.string() }).passthrough())).optional(),
      }).passthrough(),
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getStyle"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getStyle", {
          objectType: args.objectType,
          styleName: args.styleName,
        }),
      ),
    },
    lookup: {
      action: "lookup",
      inputSchema: StandardsLookupArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: false,
      safeForRetry: true,
      execute: async (args) => {
        const parsedArgs = StandardsLookupArgsSchema.parse(args);
        return await lookupFrameworkStandards({
          query: parsedArgs.query,
          topic: parsedArgs.topic,
          tags: parsedArgs.tags,
          maxResults: parsedArgs.maxResults,
        });
      },
    },
    check_labels: {
      action: "check_labels",
      inputSchema: QcLabelsArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["query", "inspect", "analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["qcCheckLabels"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("qcCheckLabels", {
          objectType: args.objectType ?? "all",
          checkMissing: args.checkMissing ?? true,
          checkStyleViolations: args.checkStyleViolations ?? true,
        }),
      ),
    },
    check_drawing_standards: {
      action: "check_drawing_standards",
      inputSchema: QcDrawingStandardsArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["query", "inspect", "analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["qcCheckDrawingStandards"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("qcCheckDrawingStandards", {
          layerPrefix: args.layerPrefix ?? null,
          checkLineweights: args.checkLineweights ?? true,
          checkColors: args.checkColors ?? true,
        }),
      ),
    },
    fix_drawing_standards: {
      action: "fix_drawing_standards",
      inputSchema: QcFixDrawingStandardsArgsSchema,
      responseSchema: GenericStandardsResponseSchema,
      capabilities: ["edit", "manage"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["qcFixDrawingStandards"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("qcFixDrawingStandards", {
          layerPrefix: args.layerPrefix ?? null,
          fixSpaces: args.fixSpaces ?? true,
          maxNameLength: args.maxNameLength ?? 64,
          colorIndex: args.colorIndex ?? null,
          lineweight: args.lineweight ?? null,
          dryRun: args.dryRun ?? false,
        }),
      ),
    },
  },
  exposures: [
    {
      toolName: "civil3d_standards",
      displayName: "Civil 3D Standards",
      description: "Inspects and manages Civil 3D styles, labels, standards guidance, and drawing-standard compliance through a single domain tool.",
      inputShape: canonicalStandardsInputShape,
      supportedActions: [
        "label_list",
        "label_add",
        "label_add_many",
        "label_delete_many",
        "label_move",
        "label_style_get",
        "label_style_create",
        "label_style_edit",
        "label_list_styles",
        "style_list",
        "style_get",
        "style_create",
        "style_edit",
        "style_import",
        ...BAND_AND_SET_ACTIONS,
        "lookup",
        "check_labels",
        "check_drawing_standards",
        "fix_drawing_standards",
      ],
      capabilities: ["query", "inspect", "create", "edit", "delete", "manage", "analyze", "import"],
      requiresActiveDrawing: false,
      safeForRetry: false,
      resolveAction: (rawArgs) => ({ action: String(rawArgs.action ?? ""), args: applyParamAliases(rawArgs, { style_create: [["name", "newName"]], label_style_create: [["name", "newName"]], band_style_create: [["name", "newName"]] }) }),
    },
    {
      toolName: "civil3d_label",
      displayName: "Civil 3D Label",
      description: "Manages labels on Civil 3D objects.",
      inputShape: {
        action: z.enum(["list", "add", "list_styles"]),
        objectType: z.string(),
        objectName: z.string().optional(),
        labelType: z.string().optional(),
        labelStyle: z.string().optional(),
        station: z.number().optional(),
        point: LabelPointSchema.optional(),
      },
      supportedActions: ["label_list", "label_add", "label_list_styles"],
      operations: ["list", "add", "list_styles"],
      resolveAction: (rawArgs) => ({
        action:
          rawArgs.action === "list"
            ? "label_list"
            : rawArgs.action === "add"
              ? "label_add"
              : "label_list_styles",
        args: rawArgs.action === "list"
          ? { action: "label_list", objectType: rawArgs.objectType, objectName: rawArgs.objectName }
          : rawArgs.action === "add"
            ? {
              action: "label_add",
              objectType: rawArgs.objectType,
              objectName: rawArgs.objectName,
              labelType: rawArgs.labelType,
              labelStyle: rawArgs.labelStyle,
              station: rawArgs.station,
              point: rawArgs.point,
            }
            : { action: "label_list_styles", objectType: rawArgs.objectType },
      }),
    },
    {
      toolName: "civil3d_style",
      displayName: "Civil 3D Style",
      description: "Lists and inspects Civil 3D styles for supported object types.",
      inputShape: {
        action: z.enum(["list", "get"]),
        objectType: StyleObjectTypeSchema,
        styleName: z.string().optional(),
      },
      supportedActions: ["style_list", "style_get"],
      operations: ["list", "get"],
      resolveAction: (rawArgs) => ({
        action: rawArgs.action === "list" ? "style_list" : "style_get",
        args: rawArgs.action === "list"
          ? { action: "style_list", objectType: rawArgs.objectType }
          : { action: "style_get", objectType: rawArgs.objectType, styleName: rawArgs.styleName },
      }),
    },
    {
      toolName: "civil3d_standards_lookup",
      displayName: "Civil 3D Standards Lookup",
      description: "Looks up Civil 3D standards, template governance, layer/style guidance, and labeling conventions.",
      inputShape: {
        query: z.string().optional(),
        topic: z.string().optional(),
        tags: z.array(z.string()).optional(),
        maxResults: z.number().int().min(1).max(20).optional(),
      },
      supportedActions: ["lookup"],
      resolveAction: (rawArgs) => ({
        action: "lookup",
        args: {
          action: "lookup",
          query: rawArgs.query,
          topic: rawArgs.topic,
          tags: rawArgs.tags,
          maxResults: rawArgs.maxResults,
        },
      }),
    },
    {
      toolName: "civil3d_qc_check_labels",
      displayName: "Civil 3D QC Check Labels",
      description: "Checks Civil 3D labels for missing labels and style-standard violations.",
      inputShape: {
        objectType: z.enum(["alignment", "profile", "surface", "pipe_network", "all"]).optional(),
        checkMissing: z.boolean().optional(),
        checkStyleViolations: z.boolean().optional(),
      },
      supportedActions: ["check_labels"],
      resolveAction: (rawArgs) => ({
        action: "check_labels",
        args: {
          action: "check_labels",
          objectType: rawArgs.objectType,
          checkMissing: rawArgs.checkMissing,
          checkStyleViolations: rawArgs.checkStyleViolations,
        },
      }),
    },
    {
      toolName: "civil3d_qc_check_drawing_standards",
      displayName: "Civil 3D QC Check Drawing Standards",
      description: "Audits the active drawing against CAD standards for layer naming, lineweights, and colors.",
      inputShape: {
        layerPrefix: z.string().optional(),
        checkLineweights: z.boolean().optional(),
        checkColors: z.boolean().optional(),
      },
      supportedActions: ["check_drawing_standards"],
      resolveAction: (rawArgs) => ({
        action: "check_drawing_standards",
        args: {
          action: "check_drawing_standards",
          layerPrefix: rawArgs.layerPrefix,
          checkLineweights: rawArgs.checkLineweights,
          checkColors: rawArgs.checkColors,
        },
      }),
    },
    {
      toolName: "civil3d_qc_fix_drawing_standards",
      displayName: "Civil 3D QC Fix Drawing Standards",
      description: "Automatically remediates drawing-standard layer issues.",
      inputShape: {
        layerPrefix: z.string().optional(),
        fixSpaces: z.boolean().optional(),
        maxNameLength: z.number().int().positive().optional(),
        colorIndex: z.number().int().min(1).max(255).optional(),
        lineweight: z.number().int().optional(),
        dryRun: z.boolean().optional(),
      },
      supportedActions: ["fix_drawing_standards"],
      resolveAction: (rawArgs) => ({
        action: "fix_drawing_standards",
        args: {
          action: "fix_drawing_standards",
          layerPrefix: rawArgs.layerPrefix,
          fixSpaces: rawArgs.fixSpaces,
          maxNameLength: rawArgs.maxNameLength,
          colorIndex: rawArgs.colorIndex,
          lineweight: rawArgs.lineweight,
          dryRun: rawArgs.dryRun,
        },
      }),
    },
  ],
};
