import { z } from "zod";
import { withApplicationConnection } from "../../utils/ConnectionManager.js";
import type { DomainToolDefinition } from "../domainRuntime.js";

const Point2DSchema = z.object({
  x: z.number(),
  y: z.number(),
});

const Point3DSchema = z.object({
  x: z.number(),
  y: z.number(),
  z: z.number(),
});

const Point2DOr3DSchema = z.union([Point3DSchema, Point2DSchema]);

const GenericSurfaceResponseSchema = z.object({}).passthrough();

const SurfaceTypeSchema = z.enum(["TIN", "Grid", "TINVolume", "GridVolume"]);

const SurfaceSummarySchema = z.object({
  name: z.string(),
  handle: z.string(),
  type: SurfaceTypeSchema,
  isReference: z.boolean(),
  sourcePath: z.string().nullable(),
});

const SurfaceListResponseSchema = z.object({
  surfaces: z.array(SurfaceSummarySchema),
});

const SurfaceDetailResponseSchema = z.object({
  name: z.string(),
  handle: z.string(),
  type: SurfaceTypeSchema,
  style: z.string(),
  layer: z.string(),
  // Volume surfaces have no terrain areas; Grid and volume surfaces have no triangle count.
  statistics: z.object({
    minimumElevation: z.number(),
    maximumElevation: z.number(),
    meanElevation: z.number(),
    area2d: z.number().nullable(),
    area3d: z.number().nullable(),
    numberOfPoints: z.number(),
    numberOfTriangles: z.number().nullable(),
  }),
  boundingBox: z.object({
    minX: z.number(),
    minY: z.number(),
    maxX: z.number(),
    maxY: z.number(),
  }),
  units: z.string(),
  isReference: z.boolean(),
});

const SurfaceElevationResponseSchema = z.object({
  elevation: z.number(),
  units: z.string(),
  surfaceName: z.string(),
});

const SurfaceVolumeResultSchema = z.object({
  baseSurface: z.string(),
  comparisonSurface: z.string(),
  cutVolume: z.number(),
  fillVolume: z.number(),
  netVolume: z.number(),
  cutArea: z.number().nullable(),
  fillArea: z.number().nullable(),
  method: z.string(),
  cutFactor: z.number().optional(),
  fillFactor: z.number().optional(),
  adjustedCutVolume: z.number().optional(),
  adjustedFillVolume: z.number().optional(),
  adjustedNetVolume: z.number().optional(),
  units: z.object({
    volume: z.string(),
    area: z.string(),
  }),
});

const SurfaceVolumeResponseSchema = z.object({
  cutVolume: z.number(),
  fillVolume: z.number(),
  netVolume: z.number(),
  cutArea: z.number().nullable(),
  fillArea: z.number().nullable(),
  units: z.object({
    volume: z.string(),
    area: z.string(),
  }),
});

const SurfaceStatisticsResultSchema = z.object({
  surfaceName: z.string(),
  minimumElevation: z.number(),
  maximumElevation: z.number(),
  meanElevation: z.number(),
  area2d: z.number().nullable(),
  area3d: z.number().nullable(),
  numberOfPoints: z.number(),
  numberOfTriangles: z.number().nullable(),
  units: z.object({
    horizontal: z.string(),
    vertical: z.string(),
    area: z.string(),
  }),
});

const FlowPathPointSchema = z.object({
  x: z.number(),
  y: z.number(),
  elevation: z.number(),
});

const SurfaceElevationAlongResponseSchema = z.object({
  surfaceName: z.string(),
  samples: z.array(z.object({
    x: z.number(),
    y: z.number(),
    station: z.number().optional(),
    elevation: z.number().nullable(),
  })),
  units: z.string(),
});

const HydrologyFlowPathResponseSchema = z.object({
  surfaceName: z.string(),
  status: z.enum(["complete", "stopped_flat", "stopped_local_minimum", "max_steps_reached"]),
  stepDistance: z.number(),
  stepCount: z.number(),
  totalDistance: z.number(),
  dropElevation: z.number(),
  startPoint: FlowPathPointSchema,
  endPoint: FlowPathPointSchema,
  points: z.array(FlowPathPointSchema),
  units: z.object({
    horizontal: z.string(),
    vertical: z.string(),
  }),
});

const HydrologyRunoffResponseSchema = z.object({
  method: z.literal("rational"),
  drainageArea: z.number(),
  runoffCoefficient: z.number(),
  rainfallIntensity: z.number(),
  areaUnits: z.enum(["acres", "hectares"]),
  intensityUnits: z.enum(["in_per_hr", "mm_per_hr"]),
  runoffRate: z.object({
    cfs: z.number(),
    cubicMetersPerSecond: z.number(),
  }),
  normalizedInputs: z.object({
    drainageAreaAcres: z.number(),
    drainageAreaHectares: z.number(),
    rainfallIntensityInPerHr: z.number(),
    rainfallIntensityMmPerHr: z.number(),
  }),
});

const DrainageElevationProfileSchema = z.object({
  surfaceName: z.string(),
  sampleCount: z.number(),
  startElevation: z.number(),
  endElevation: z.number(),
  minimumElevation: z.number(),
  maximumElevation: z.number(),
  totalDrop: z.number(),
  units: z.string(),
  samples: z.array(FlowPathPointSchema),
});

const SurfaceComparisonWorkflowResponseSchema = z.object({
  baseSurface: SurfaceDetailResponseSchema,
  comparisonSurface: SurfaceDetailResponseSchema,
  volumeAnalysis: SurfaceVolumeResponseSchema,
  summary: z.object({
    baseSurfaceName: z.string(),
    comparisonSurfaceName: z.string(),
    elevationDeltaMean: z.number(),
    elevationDeltaMin: z.number(),
    elevationDeltaMax: z.number(),
    area2dDelta: z.number().nullable(),
    area3dDelta: z.number().nullable(),
    pointCountDelta: z.number(),
    triangleCountDelta: z.number().nullable(),
    netVolumeDirection: z.enum(["cut", "fill", "balanced"]),
  }),
});

const SurfaceDrainageWorkflowResponseSchema = z.object({
  surface: SurfaceDetailResponseSchema,
  flowPath: HydrologyFlowPathResponseSchema,
  elevationProfile: DrainageElevationProfileSchema,
  runoffEstimate: HydrologyRunoffResponseSchema,
});

const canonicalSurfaceInputShape = {
  action: z.enum([
    "list",
    "get",
    "get_elevation",
    "get_elevation_along",
    "get_statistics",
    "create",
    "delete",
    "add_points",
    "add_breakline",
    "add_boundary",
    "extract_contours",
    "compute_volume",
    "volume_calculate",
    "volume_report",
    "volume_by_region",
    "analyze_slope",
    "analyze_elevation",
    "analyze_directions",
    "contour_interval_set",
    "statistics_get",
    "sample_elevations",
    "create_from_dem",
    "comparison_workflow",
    "drainage_workflow",
    "add_point_group",
    "style_set",
    "analysis_generate",
    "label_add",
    "create_from_las",
    "add_contours",
    "build_options_set",
    "boundary_list",
    "boundary_remove",
    "volume_surface_create",
    "paste_surface",
    "raise_lower",
    "rename",
  ]),
  name: z.string().optional(),
  x: z.number().optional(),
  y: z.number().optional(),
  points: z.array(Point2DOr3DSchema).optional(),
  entityHandles: z.array(z.string()).optional(),
  analysisType: z.enum(["elevations", "slopes", "directions", "contours", "watersheds"]).optional(),
  style: z.string().optional(),
  layer: z.string().optional(),
  majorLayer: z.string().optional(),
  includeHandles: z.boolean().optional(),
  description: z.string().optional(),
  breaklineType: z.enum(["standard", "proximity", "non_destructive"]).optional(),
  boundaryType: z.enum(["show", "hide", "outer", "data_clip"]).optional(),
  boundaryName: z.string().optional(),
  boundaryIndex: z.number().int().min(0).optional(),
  nonDestructive: z.boolean().optional(),
  midOrdinateDistance: z.number().positive().optional(),
  maximumDistance: z.number().nonnegative().optional(),
  weedingDistance: z.number().nonnegative().optional(),
  weedingAngle: z.number().nonnegative().optional(),
  maximumTriangleLength: z.number().positive().nullable().optional(),
  excludeElevationsBelow: z.number().nullable().optional(),
  excludeElevationsAbove: z.number().nullable().optional(),
  minorInterval: z.number().optional(),
  majorInterval: z.number().optional(),
  baseSurface: z.string().optional(),
  comparisonSurface: z.string().optional(),
  sourceSurface: z.string().optional(),
  newName: z.string().optional(),
  deltaElevation: z.number().optional(),
  cutFactor: z.number().positive().optional(),
  fillFactor: z.number().positive().optional(),
  // Shared by volume actions (tin_volume) and sample_elevations (grid…); each action's own schema narrows it.
  method: z.enum(["tin_volume", "grid", "points", "transect"]).optional(),
  format: z.enum(["summary", "detailed"]).optional(),
  pointGroup: z.string().optional(),
  labelKind: z.enum(["spot_elevation", "slope", "slope_two_point", "contour"]).optional(),
  labelStyle: z.string().optional(),
  interval: z.number().positive().optional(),
  classifications: z.array(z.number().int().min(0).max(255)).optional(),
  thinning: z.enum(["mean", "min"]).optional(),
  maxPoints: z.number().int().positive().optional(),
  boundary: z.array(Point2DSchema).optional(),
  ranges: z.array(z.object({ min: z.number(), max: z.number() })).optional(),
  numRanges: z.number().int().optional(),
  gridSpacing: z.number().positive().optional(),
  startPoint: Point2DSchema.optional(),
  endPoint: Point2DSchema.optional(),
  numSamples: z.number().int().min(2).optional(),
  filePath: z.string().optional(),
  stepDistance: z.number().positive().optional(),
  maxSteps: z.number().int().positive().optional(),
  drainageArea: z.number().positive().optional(),
  runoffCoefficient: z.number().min(0).max(1).optional(),
  rainfallIntensity: z.number().positive().optional(),
  areaUnits: z.enum(["acres", "hectares"]).optional(),
  intensityUnits: z.enum(["in_per_hr", "mm_per_hr"]).optional(),
};

const SurfaceListArgsSchema = z.object({
  action: z.literal("list"),
});

const SurfaceGetArgsSchema = z.object({
  action: z.literal("get"),
  name: z.string(),
});

const SurfaceGetElevationArgsSchema = z.object({
  action: z.literal("get_elevation"),
  name: z.string(),
  x: z.number(),
  y: z.number(),
});

const SurfaceGetElevationAlongArgsSchema = z.object({
  action: z.literal("get_elevation_along"),
  name: z.string(),
  points: z.array(Point2DSchema).min(1),
  stepDistance: z.number().positive().optional(),
});

const SurfaceAddPointGroupArgsSchema = z.object({
  action: z.literal("add_point_group"),
  name: z.string(),
  pointGroup: z.string(),
});

const SurfaceStyleSetArgsSchema = z.object({
  action: z.literal("style_set"),
  name: z.string(),
  style: z.string(),
});

const SurfaceAnalysisGenerateArgsSchema = z.object({
  action: z.literal("analysis_generate"),
  name: z.string(),
  analysisType: z.enum(["elevations", "slopes", "directions"]),
  numRanges: z.number().int().min(1).max(64).optional(),
  // elevations: drawing units; slopes: percent; directions: degrees.
  ranges: z.array(z.object({ min: z.number(), max: z.number() })).optional(),
});

const SurfaceLabelAddArgsSchema = z.object({
  action: z.literal("label_add"),
  name: z.string(),
  labelKind: z.enum(["spot_elevation", "slope", "slope_two_point", "contour"]),
  points: z.array(Point2DSchema).optional(),
  startPoint: Point2DSchema.optional(),
  endPoint: Point2DSchema.optional(),
  interval: z.number().positive().optional(),
  labelStyle: z.string().optional(),
});

const SurfaceCreateFromLasArgsSchema = z.object({
  action: z.literal("create_from_las"),
  filePath: z.string(),
  name: z.string(),
  style: z.string().optional(),
  layer: z.string().optional(),
  description: z.string().optional(),
  gridSpacing: z.number().positive().optional(),
  // ASPRS classes; default [2] = ground. Empty array = every class.
  classifications: z.array(z.number().int().min(0).max(255)).optional(),
  thinning: z.enum(["mean", "min"]).optional(),
  maxPoints: z.number().int().positive().optional(),
  // Clips the cloud before thinning and becomes the surface's outer boundary.
  boundary: z.array(Point2DSchema).min(3).optional(),
});

const SurfaceGetStatisticsArgsSchema = z.object({
  action: z.literal("get_statistics"),
  name: z.string(),
  analysisType: z.enum(["elevations", "slopes", "contours", "watersheds"]).optional(),
});

const SurfaceCreateArgsSchema = z.object({
  action: z.literal("create"),
  name: z.string(),
  style: z.string().optional(),
  layer: z.string().optional(),
  description: z.string().optional(),
});

const SurfaceDeleteArgsSchema = z.object({
  action: z.literal("delete"),
  name: z.string(),
});

const SurfaceAddPointsArgsSchema = z.object({
  action: z.literal("add_points"),
  name: z.string(),
  points: z.array(Point3DSchema),
  description: z.string().optional(),
});

const oneSourceMessage = "Pass either 'points' or 'entityHandles', not both.";

const hasExactlyOneSource = (value: { points?: unknown[]; entityHandles?: string[] }): boolean =>
  (value.points !== undefined && value.points.length > 0) !== (value.entityHandles !== undefined && value.entityHandles.length > 0);

const isMajorMultipleOfMinor = (value: { minorInterval: number; majorInterval: number }): boolean => {
  const ratio = value.majorInterval / value.minorInterval;
  return value.majorInterval >= value.minorInterval && Math.abs(ratio - Math.round(ratio)) < 1e-6;
};

const majorMultipleMessage = "majorInterval must be >= minorInterval and a whole multiple of it.";

const SurfaceAddBreaklineArgsSchema = z.object({
  action: z.literal("add_breakline"),
  name: z.string(),
  breaklineType: z.enum(["standard", "proximity", "non_destructive"]).optional(),
  // standard/non_destructive need 3D points; proximity takes its elevations from the TIN points it touches.
  points: z.array(Point3DSchema).min(2).optional(),
  // 3D polylines, feature lines, survey figures, lines or polylines in the drawing.
  entityHandles: z.array(z.string()).min(1).optional(),
  midOrdinateDistance: z.number().positive().optional(),
  description: z.string().optional(),
}).refine(hasExactlyOneSource, { message: oneSourceMessage });

const SurfaceAddBoundaryArgsSchema = z.object({
  action: z.literal("add_boundary"),
  name: z.string(),
  boundaryType: z.enum(["show", "hide", "outer", "data_clip"]),
  points: z.array(Point2DSchema).min(3).optional(),
  // Closed polylines / feature lines / parcels in the drawing.
  entityHandles: z.array(z.string()).min(1).optional(),
  boundaryName: z.string().optional(),
  nonDestructive: z.boolean().optional(),
  midOrdinateDistance: z.number().positive().optional(),
}).refine(hasExactlyOneSource, { message: oneSourceMessage });

const SurfaceBoundaryListArgsSchema = z.object({
  action: z.literal("boundary_list"),
  name: z.string(),
});

const SurfaceBoundaryRemoveArgsSchema = z.object({
  action: z.literal("boundary_remove"),
  name: z.string(),
  boundaryName: z.string().optional(),
  boundaryIndex: z.number().int().min(0).optional(),
}).refine((value) => (value.boundaryName !== undefined) !== (value.boundaryIndex !== undefined), {
  message: "Pass exactly one of 'boundaryName' or 'boundaryIndex' (from boundary_list).",
});

const SurfaceAddContoursArgsSchema = z.object({
  action: z.literal("add_contours"),
  name: z.string(),
  // Polylines whose elevation is the contour elevation (2D polylines with elevation, or 3D polylines).
  entityHandles: z.array(z.string()).min(1),
  midOrdinateDistance: z.number().positive().optional(),
  maximumDistance: z.number().nonnegative().optional(),
  weedingDistance: z.number().nonnegative().optional(),
  weedingAngle: z.number().nonnegative().optional(),
  description: z.string().optional(),
});

const SurfaceBuildOptionsSetArgsSchema = z.object({
  action: z.literal("build_options_set"),
  name: z.string(),
  // null turns the option off.
  maximumTriangleLength: z.number().positive().nullable().optional(),
  excludeElevationsBelow: z.number().nullable().optional(),
  excludeElevationsAbove: z.number().nullable().optional(),
}).refine(
  (value) => value.maximumTriangleLength !== undefined || value.excludeElevationsBelow !== undefined || value.excludeElevationsAbove !== undefined,
  { message: "Pass at least one of maximumTriangleLength, excludeElevationsBelow, excludeElevationsAbove." },
);

const SurfaceVolumeSurfaceCreateArgsSchema = z.object({
  action: z.literal("volume_surface_create"),
  name: z.string(),
  baseSurface: z.string(),
  comparisonSurface: z.string(),
  style: z.string().optional(),
  layer: z.string().optional(),
  description: z.string().optional(),
  // Bulking (cut) and shrinkage (fill) factors applied to the adjusted volumes.
  cutFactor: z.number().positive().optional(),
  fillFactor: z.number().positive().optional(),
  boundary: z.array(Point2DSchema).min(3).optional(),
});

const SurfacePasteArgsSchema = z.object({
  action: z.literal("paste_surface"),
  name: z.string(),
  sourceSurface: z.string(),
});

const SurfaceRaiseLowerArgsSchema = z.object({
  action: z.literal("raise_lower"),
  name: z.string(),
  deltaElevation: z.number().refine((value) => value !== 0, { message: "deltaElevation must not be 0." }),
});

const SurfaceRenameArgsSchema = z.object({
  action: z.literal("rename"),
  name: z.string(),
  newName: z.string().min(1).optional(),
  description: z.string().optional(),
}).refine((value) => value.newName !== undefined || value.description !== undefined, {
  message: "Pass newName and/or description.",
});

const SurfaceExtractContoursArgsSchema = z.object({
  action: z.literal("extract_contours"),
  name: z.string(),
  minorInterval: z.number().positive(),
  majorInterval: z.number().positive(),
  layer: z.string().optional(),
  majorLayer: z.string().optional(),
  includeHandles: z.boolean().optional(),
}).refine(isMajorMultipleOfMinor, { message: majorMultipleMessage });

const SurfaceComputeVolumeArgsSchema = z.object({
  action: z.literal("compute_volume"),
  baseSurface: z.string(),
  comparisonSurface: z.string(),
});

const SurfaceVolumeCalculateArgsSchema = z.object({
  action: z.literal("volume_calculate"),
  baseSurface: z.string(),
  comparisonSurface: z.string(),
  // Only Civil 3D's TIN volume method is implemented.
  method: z.literal("tin_volume").optional(),
  cutFactor: z.number().positive().optional(),
  fillFactor: z.number().positive().optional(),
});

const SurfaceVolumeReportArgsSchema = z.object({
  action: z.literal("volume_report"),
  baseSurface: z.string(),
  comparisonSurface: z.string(),
  format: z.enum(["summary", "detailed"]).optional(),
});

const SurfaceVolumeByRegionArgsSchema = z.object({
  action: z.literal("volume_by_region"),
  baseSurface: z.string(),
  comparisonSurface: z.string(),
  boundary: z.array(Point2DSchema).min(3),
});

// analyze_* only read the ranges stored on the surface; analysis_generate sets them.
const SurfaceAnalyzeSlopeArgsSchema = z.object({
  action: z.literal("analyze_slope"),
  name: z.string(),
});

const SurfaceAnalyzeElevationArgsSchema = z.object({
  action: z.literal("analyze_elevation"),
  name: z.string(),
});

const SurfaceAnalyzeDirectionsArgsSchema = z.object({
  action: z.literal("analyze_directions"),
  name: z.string(),
});

const SurfaceWatershedAddArgsSchema = z.object({
  action: z.literal("watershed_add"),
  name: z.string(),
  depthThreshold: z.number().positive().optional(),
  mergeAdjacentWatersheds: z.boolean().optional(),
});

const SurfaceContourIntervalSetArgsSchema = z.object({
  action: z.literal("contour_interval_set"),
  name: z.string(),
  minorInterval: z.number().positive(),
  majorInterval: z.number().positive(),
}).refine(isMajorMultipleOfMinor, { message: majorMultipleMessage });

const SurfaceStatisticsGetArgsSchema = z.object({
  action: z.literal("statistics_get"),
  name: z.string(),
});

const SurfaceSampleElevationsArgsSchema = z.object({
  action: z.literal("sample_elevations"),
  name: z.string(),
  method: z.enum(["grid", "points", "transect"]),
  gridSpacing: z.number().positive().optional(),
  points: z.array(Point2DSchema).optional(),
  startPoint: Point2DSchema.optional(),
  endPoint: Point2DSchema.optional(),
  numSamples: z.number().int().min(2).max(5000).optional(),
  boundary: z.array(Point2DSchema).min(3).optional(),
});

const SurfaceCreateFromDemArgsSchema = z.object({
  action: z.literal("create_from_dem"),
  filePath: z.string(),
  name: z.string(),
  style: z.string().optional(),
  layer: z.string().optional(),
  description: z.string().optional(),
});

const SurfaceComparisonWorkflowArgsSchema = z.object({
  action: z.literal("comparison_workflow"),
  baseSurface: z.string(),
  comparisonSurface: z.string(),
});

const SurfaceDrainageWorkflowArgsSchema = z.object({
  action: z.literal("drainage_workflow"),
  name: z.string(),
  x: z.number(),
  y: z.number(),
  stepDistance: z.number().positive().optional(),
  maxSteps: z.number().int().positive().optional(),
  drainageArea: z.number().positive(),
  runoffCoefficient: z.number().min(0).max(1),
  rainfallIntensity: z.number().positive(),
  areaUnits: z.enum(["acres", "hectares"]),
  intensityUnits: z.enum(["in_per_hr", "mm_per_hr"]),
});

function nullableDelta(comparison: number | null, base: number | null): number | null {
  return comparison === null || base === null ? null : comparison - base;
}

type FlowPath = z.infer<typeof HydrologyFlowPathResponseSchema>;
type DrainageElevationProfile = z.infer<typeof DrainageElevationProfileSchema>;

// The flow path already carries the sampled elevations; resampling them could only add nulls.
export function buildDrainageElevationProfile(flowPath: FlowPath): DrainageElevationProfile {
  const elevations = flowPath.points.map((point) => point.elevation);
  const startElevation = elevations[0] ?? flowPath.startPoint.elevation;
  const endElevation = elevations[elevations.length - 1] ?? flowPath.endPoint.elevation;
  return {
    surfaceName: flowPath.surfaceName,
    sampleCount: flowPath.points.length,
    startElevation,
    endElevation,
    minimumElevation: elevations.length > 0 ? Math.min(...elevations) : Math.min(startElevation, endElevation),
    maximumElevation: elevations.length > 0 ? Math.max(...elevations) : Math.max(startElevation, endElevation),
    totalDrop: startElevation - endElevation,
    units: flowPath.units.vertical,
    samples: flowPath.points,
  };
}

export const SURFACE_DOMAIN_DEFINITION: DomainToolDefinition = {
  domain: "surface",
  actions: {
    list: {
      action: "list",
      inputSchema: SurfaceListArgsSchema,
      responseSchema: SurfaceListResponseSchema,
      capabilities: ["query"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["listSurfaces"],
      execute: async () => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("listSurfaces", {}),
      ),
    },
    get: {
      action: "get",
      inputSchema: SurfaceGetArgsSchema,
      responseSchema: SurfaceDetailResponseSchema,
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getSurface"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getSurface", {
          name: args.name,
        }),
      ),
    },
    get_elevation: {
      action: "get_elevation",
      inputSchema: SurfaceGetElevationArgsSchema,
      responseSchema: SurfaceElevationResponseSchema,
      capabilities: ["query", "analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getSurfaceElevation"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getSurfaceElevation", {
          name: args.name,
          x: args.x,
          y: args.y,
        }),
      ),
    },
    get_elevation_along: {
      action: "get_elevation_along",
      inputSchema: SurfaceGetElevationAlongArgsSchema,
      responseSchema: SurfaceElevationAlongResponseSchema,
      capabilities: ["query", "analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getSurfaceElevationsAlong"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getSurfaceElevationsAlong", {
          name: args.name,
          points: args.points,
          stepDistance: args.stepDistance,
        }),
      ),
    },
    get_statistics: {
      action: "get_statistics",
      inputSchema: SurfaceGetStatisticsArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getSurfaceStatistics"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getSurfaceStatistics", {
          name: args.name,
          analysisType: args.analysisType,
        }),
      ),
    },
    create: {
      action: "create",
      inputSchema: SurfaceCreateArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createSurface"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createSurface", {
          name: args.name,
          style: args.style,
          layer: args.layer,
          description: args.description,
        }),
      ),
    },
    delete: {
      action: "delete",
      inputSchema: SurfaceDeleteArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["delete"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["deleteSurface"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("deleteSurface", {
          name: args.name,
        }),
      ),
    },
    add_points: {
      action: "add_points",
      inputSchema: SurfaceAddPointsArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["addSurfacePoints"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("addSurfacePoints", {
          name: args.name,
          points: args.points,
          description: args.description,
        }),
      ),
    },
    add_breakline: {
      action: "add_breakline",
      inputSchema: SurfaceAddBreaklineArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["addSurfaceBreakline"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("addSurfaceBreakline", {
          name: args.name,
          breaklineType: args.breaklineType ?? "standard",
          points: args.points,
          entityHandles: args.entityHandles,
          midOrdinateDistance: args.midOrdinateDistance,
          description: args.description,
        }),
      ),
    },
    add_boundary: {
      action: "add_boundary",
      inputSchema: SurfaceAddBoundaryArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["addSurfaceBoundary"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("addSurfaceBoundary", {
          name: args.name,
          boundaryType: args.boundaryType,
          points: args.points,
          entityHandles: args.entityHandles,
          boundaryName: args.boundaryName,
          nonDestructive: args.nonDestructive,
          midOrdinateDistance: args.midOrdinateDistance,
        }),
      ),
    },
    boundary_list: {
      action: "boundary_list",
      inputSchema: SurfaceBoundaryListArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["listSurfaceBoundaries"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("listSurfaceBoundaries", {
          name: args.name,
        }),
      ),
    },
    boundary_remove: {
      action: "boundary_remove",
      inputSchema: SurfaceBoundaryRemoveArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["edit", "delete"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["removeSurfaceBoundary"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("removeSurfaceBoundary", {
          name: args.name,
          boundaryName: args.boundaryName,
          boundaryIndex: args.boundaryIndex,
        }),
      ),
    },
    add_contours: {
      action: "add_contours",
      inputSchema: SurfaceAddContoursArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["addSurfaceContours"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("addSurfaceContours", {
          name: args.name,
          entityHandles: args.entityHandles,
          midOrdinateDistance: args.midOrdinateDistance,
          maximumDistance: args.maximumDistance,
          weedingDistance: args.weedingDistance,
          weedingAngle: args.weedingAngle,
          description: args.description,
        }),
      ),
    },
    build_options_set: {
      action: "build_options_set",
      inputSchema: SurfaceBuildOptionsSetArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["setSurfaceBuildOptions"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("setSurfaceBuildOptions", {
          name: args.name,
          maximumTriangleLength: args.maximumTriangleLength,
          excludeElevationsBelow: args.excludeElevationsBelow,
          excludeElevationsAbove: args.excludeElevationsAbove,
        }),
      ),
    },
    volume_surface_create: {
      action: "volume_surface_create",
      inputSchema: SurfaceVolumeSurfaceCreateArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createVolumeSurface"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createVolumeSurface", {
          name: args.name,
          baseSurface: args.baseSurface,
          comparisonSurface: args.comparisonSurface,
          style: args.style,
          layer: args.layer,
          description: args.description,
          cutFactor: args.cutFactor,
          fillFactor: args.fillFactor,
          boundary: args.boundary,
        }),
      ),
    },
    paste_surface: {
      action: "paste_surface",
      inputSchema: SurfacePasteArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["pasteSurface"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("pasteSurface", {
          name: args.name,
          sourceSurface: args.sourceSurface,
        }),
      ),
    },
    raise_lower: {
      action: "raise_lower",
      inputSchema: SurfaceRaiseLowerArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["raiseSurface"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("raiseSurface", {
          name: args.name,
          deltaElevation: args.deltaElevation,
        }),
      ),
    },
    rename: {
      action: "rename",
      inputSchema: SurfaceRenameArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["renameSurface"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("renameSurface", {
          name: args.name,
          newName: args.newName,
          description: args.description,
        }),
      ),
    },
    extract_contours: {
      action: "extract_contours",
      inputSchema: SurfaceExtractContoursArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      // It draws polylines in the drawing, so it needs approval like any other write.
      capabilities: ["create", "generate"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["extractSurfaceContours"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("extractSurfaceContours", {
          name: args.name,
          minorInterval: args.minorInterval,
          majorInterval: args.majorInterval,
          layer: args.layer,
          majorLayer: args.majorLayer,
          includeHandles: args.includeHandles ?? false,
        }),
      ),
    },
    compute_volume: {
      action: "compute_volume",
      inputSchema: SurfaceComputeVolumeArgsSchema,
      responseSchema: SurfaceVolumeResponseSchema,
      capabilities: ["query", "analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["computeSurfaceVolume"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("computeSurfaceVolume", {
          baseSurface: args.baseSurface,
          comparisonSurface: args.comparisonSurface,
        }),
      ),
    },
    volume_calculate: {
      action: "volume_calculate",
      inputSchema: SurfaceVolumeCalculateArgsSchema,
      responseSchema: SurfaceVolumeResultSchema,
      capabilities: ["query", "analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["calculateSurfaceVolume"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("calculateSurfaceVolume", {
          baseSurface: args.baseSurface,
          comparisonSurface: args.comparisonSurface,
          method: "tin_volume",
          cutFactor: args.cutFactor,
          fillFactor: args.fillFactor,
        }),
      ),
    },
    volume_report: {
      action: "volume_report",
      inputSchema: SurfaceVolumeReportArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["query", "analyze", "generate"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getSurfaceVolumeReport"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getSurfaceVolumeReport", {
          baseSurface: args.baseSurface,
          comparisonSurface: args.comparisonSurface,
          format: args.format ?? "summary",
        }),
      ),
    },
    volume_by_region: {
      action: "volume_by_region",
      inputSchema: SurfaceVolumeByRegionArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["query", "analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["calculateSurfaceVolumeByRegion"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("calculateSurfaceVolumeByRegion", {
          baseSurface: args.baseSurface,
          comparisonSurface: args.comparisonSurface,
          boundary: args.boundary,
        }),
      ),
    },
    analyze_slope: {
      action: "analyze_slope",
      inputSchema: SurfaceAnalyzeSlopeArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["query", "analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["analyzeSurfaceSlope"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("analyzeSurfaceSlope", {
          name: args.name,
        }),
      ),
    },
    analyze_elevation: {
      action: "analyze_elevation",
      inputSchema: SurfaceAnalyzeElevationArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["query", "analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["analyzeSurfaceElevation"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("analyzeSurfaceElevation", {
          name: args.name,
        }),
      ),
    },
    analyze_directions: {
      action: "analyze_directions",
      inputSchema: SurfaceAnalyzeDirectionsArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["query", "analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["analyzeSurfaceDirections"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("analyzeSurfaceDirections", {
          name: args.name,
        }),
      ),
    },
    watershed_add: {
      action: "watershed_add",
      inputSchema: SurfaceWatershedAddArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      // The plugin only reports NOT_SUPPORTED (the .NET API cannot compute watersheds): nothing to approve.
      capabilities: ["analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["addSurfaceWatershed"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("addSurfaceWatershed", {
          name: args.name,
          depthThreshold: args.depthThreshold ?? 0.1,
          mergeAdjacentWatersheds: args.mergeAdjacentWatersheds ?? false,
        }),
      ),
    },
    contour_interval_set: {
      action: "contour_interval_set",
      inputSchema: SurfaceContourIntervalSetArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["edit", "manage"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["setSurfaceContourInterval"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("setSurfaceContourInterval", {
          name: args.name,
          minorInterval: args.minorInterval,
          majorInterval: args.majorInterval,
        }),
      ),
    },
    statistics_get: {
      action: "statistics_get",
      inputSchema: SurfaceStatisticsGetArgsSchema,
      responseSchema: SurfaceStatisticsResultSchema,
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getSurfaceStatisticsDetailed"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getSurfaceStatisticsDetailed", {
          name: args.name,
        }),
      ),
    },
    sample_elevations: {
      action: "sample_elevations",
      inputSchema: SurfaceSampleElevationsArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["query", "analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["sampleSurfaceElevations"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("sampleSurfaceElevations", {
          name: args.name,
          method: args.method,
          gridSpacing: args.gridSpacing,
          points: args.points,
          startPoint: args.startPoint,
          endPoint: args.endPoint,
          numSamples: args.numSamples,
          boundary: args.boundary,
        }),
      ),
    },
    create_from_dem: {
      action: "create_from_dem",
      inputSchema: SurfaceCreateFromDemArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["create", "import"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createSurfaceFromDem"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createSurfaceFromDem", {
          filePath: args.filePath,
          name: args.name,
          style: args.style,
          layer: args.layer,
          description: args.description,
        }),
      ),
    },
    comparison_workflow: {
      action: "comparison_workflow",
      inputSchema: SurfaceComparisonWorkflowArgsSchema,
      responseSchema: SurfaceComparisonWorkflowResponseSchema,
      capabilities: ["query", "analyze", "generate"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getSurface", "computeSurfaceVolume"],
      execute: async (args) => await withApplicationConnection(async (appClient) => {
        const baseSurface = SurfaceDetailResponseSchema.parse(
          await appClient.sendCommand("getSurface", {
            name: args.baseSurface,
          }),
        );

        const comparisonSurface = SurfaceDetailResponseSchema.parse(
          await appClient.sendCommand("getSurface", {
            name: args.comparisonSurface,
          }),
        );

        const volumeAnalysis = SurfaceVolumeResponseSchema.parse(
          await appClient.sendCommand("computeSurfaceVolume", {
            baseSurface: args.baseSurface,
            comparisonSurface: args.comparisonSurface,
          }),
        );

        const netVolumeDirection = volumeAnalysis.netVolume > 0
          ? "fill"
          : volumeAnalysis.netVolume < 0
            ? "cut"
            : "balanced";

        return {
          baseSurface,
          comparisonSurface,
          volumeAnalysis,
          summary: {
            baseSurfaceName: baseSurface.name,
            comparisonSurfaceName: comparisonSurface.name,
            elevationDeltaMean: comparisonSurface.statistics.meanElevation - baseSurface.statistics.meanElevation,
            elevationDeltaMin: comparisonSurface.statistics.minimumElevation - baseSurface.statistics.minimumElevation,
            elevationDeltaMax: comparisonSurface.statistics.maximumElevation - baseSurface.statistics.maximumElevation,
            area2dDelta: nullableDelta(comparisonSurface.statistics.area2d, baseSurface.statistics.area2d),
            area3dDelta: nullableDelta(comparisonSurface.statistics.area3d, baseSurface.statistics.area3d),
            pointCountDelta: comparisonSurface.statistics.numberOfPoints - baseSurface.statistics.numberOfPoints,
            triangleCountDelta: nullableDelta(comparisonSurface.statistics.numberOfTriangles, baseSurface.statistics.numberOfTriangles),
            netVolumeDirection,
          },
        };
      }),
    },
    drainage_workflow: {
      action: "drainage_workflow",
      inputSchema: SurfaceDrainageWorkflowArgsSchema,
      responseSchema: SurfaceDrainageWorkflowResponseSchema,
      capabilities: ["query", "analyze", "generate"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getSurface", "traceHydrologyFlowPath", "estimateHydrologyRunoff"],
      execute: async (args) => await withApplicationConnection(async (appClient) => {
        const surface = SurfaceDetailResponseSchema.parse(
          await appClient.sendCommand("getSurface", {
            name: args.name,
          }),
        );

        const flowPath = HydrologyFlowPathResponseSchema.parse(
          await appClient.sendCommand("traceHydrologyFlowPath", {
            surfaceName: args.name,
            x: args.x,
            y: args.y,
            stepDistance: args.stepDistance,
            maxSteps: args.maxSteps,
          }),
        );

        const runoffEstimate = HydrologyRunoffResponseSchema.parse(
          await appClient.sendCommand("estimateHydrologyRunoff", {
            drainageArea: args.drainageArea,
            runoffCoefficient: args.runoffCoefficient,
            rainfallIntensity: args.rainfallIntensity,
            areaUnits: args.areaUnits,
            intensityUnits: args.intensityUnits,
          }),
        );

        return {
          surface,
          flowPath,
          elevationProfile: buildDrainageElevationProfile(flowPath),
          runoffEstimate,
        };
      }),
    },
    add_point_group: {
      action: "add_point_group",
      inputSchema: SurfaceAddPointGroupArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["addSurfacePointGroup"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("addSurfacePointGroup", {
          name: args.name,
          pointGroup: args.pointGroup,
        }),
      ),
    },
    style_set: {
      action: "style_set",
      inputSchema: SurfaceStyleSetArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["setSurfaceStyle"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("setSurfaceStyle", {
          name: args.name,
          style: args.style,
        }),
      ),
    },
    analysis_generate: {
      action: "analysis_generate",
      inputSchema: SurfaceAnalysisGenerateArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["edit", "analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["generateSurfaceAnalysis"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("generateSurfaceAnalysis", {
          name: args.name,
          analysisType: args.analysisType,
          numRanges: args.numRanges,
          ranges: args.ranges,
        }),
      ),
    },
    label_add: {
      action: "label_add",
      inputSchema: SurfaceLabelAddArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["addSurfaceLabels"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("addSurfaceLabels", {
          name: args.name,
          labelKind: args.labelKind,
          points: args.points,
          startPoint: args.startPoint,
          endPoint: args.endPoint,
          interval: args.interval,
          labelStyle: args.labelStyle,
        }),
      ),
    },
    create_from_las: {
      action: "create_from_las",
      inputSchema: SurfaceCreateFromLasArgsSchema,
      responseSchema: GenericSurfaceResponseSchema,
      capabilities: ["create", "import"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createSurfaceFromLas"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createSurfaceFromLas", {
          filePath: args.filePath,
          name: args.name,
          style: args.style,
          layer: args.layer,
          description: args.description,
          gridSpacing: args.gridSpacing,
          classifications: args.classifications,
          thinning: args.thinning,
          maxPoints: args.maxPoints,
          boundary: args.boundary,
        }),
      ),
    },
  },
  exposures: [
    {
      toolName: "civil3d_surface",
      displayName: "Civil 3D Surface",
      description: "Reads, analyzes, edits, and automates Civil 3D surface workflows through a single domain tool.",
      inputShape: canonicalSurfaceInputShape,
      supportedActions: [
        "list",
        "get",
        "get_elevation",
        "get_elevation_along",
        "get_statistics",
        "create",
        "delete",
        "add_points",
        "add_breakline",
        "add_boundary",
        "extract_contours",
        "compute_volume",
        "volume_calculate",
        "volume_report",
        "volume_by_region",
        "analyze_slope",
        "analyze_elevation",
        "analyze_directions",
        "contour_interval_set",
        "statistics_get",
        "sample_elevations",
        "create_from_dem",
        "comparison_workflow",
        "drainage_workflow",
        "add_point_group",
        "style_set",
        "analysis_generate",
        "label_add",
        "create_from_las",
        "add_contours",
        "build_options_set",
        "boundary_list",
        "boundary_remove",
        "volume_surface_create",
        "paste_surface",
        "raise_lower",
        "rename",
      ],
      resolveAction: (rawArgs) => ({
        action: String(rawArgs.action ?? ""),
        args: rawArgs,
      }),
    },
    {
      toolName: "civil3d_surface_edit",
      displayName: "Civil 3D Surface Edit",
      description: "Modifies Civil 3D surface data by adding points, breaklines, boundaries, extracting contours, and computing volumes.",
      inputShape: {
        action: z.enum(["add_points", "add_breakline", "add_boundary", "extract_contours", "compute_volume"]),
        name: z.string().optional(),
        points: z.array(Point2DOr3DSchema).optional(),
        entityHandles: z.array(z.string()).optional(),
        description: z.string().optional(),
        breaklineType: z.enum(["standard", "proximity", "non_destructive"]).optional(),
        boundaryType: z.enum(["show", "hide", "outer", "data_clip"]).optional(),
        minorInterval: z.number().optional(),
        majorInterval: z.number().optional(),
        baseSurface: z.string().optional(),
        comparisonSurface: z.string().optional(),
        midOrdinateDistance: z.number().positive().optional(),
        boundaryName: z.string().optional(),
        nonDestructive: z.boolean().optional(),
        layer: z.string().optional(),
        majorLayer: z.string().optional(),
        includeHandles: z.boolean().optional(),
      },
      supportedActions: ["add_points", "add_breakline", "add_boundary", "extract_contours", "compute_volume"],
      resolveAction: (rawArgs) => ({
        action: String(rawArgs.action ?? ""),
        args: rawArgs,
      }),
    },
    {
      toolName: "civil3d_surface_volume_calculate",
      displayName: "Civil 3D Surface Volume Calculate",
      description: "Calculate cut/fill volumes between two Civil 3D surfaces.",
      inputShape: {
        baseSurface: z.string(),
        comparisonSurface: z.string(),
        method: z.literal("tin_volume").optional(),
        cutFactor: z.number().positive().optional(),
        fillFactor: z.number().positive().optional(),
      },
      supportedActions: ["volume_calculate"],
      resolveAction: (rawArgs) => ({
        action: "volume_calculate",
        args: {
          action: "volume_calculate",
          baseSurface: rawArgs.baseSurface,
          comparisonSurface: rawArgs.comparisonSurface,
          method: rawArgs.method,
          cutFactor: rawArgs.cutFactor,
          fillFactor: rawArgs.fillFactor,
        },
      }),
    },
    {
      toolName: "civil3d_surface_volume_report",
      displayName: "Civil 3D Surface Volume Report",
      description: "Generate a formatted volume report comparing two Civil 3D surfaces.",
      inputShape: {
        baseSurface: z.string(),
        comparisonSurface: z.string(),
        format: z.enum(["summary", "detailed"]).optional(),
      },
      supportedActions: ["volume_report"],
      resolveAction: (rawArgs) => ({
        action: "volume_report",
        args: {
          action: "volume_report",
          baseSurface: rawArgs.baseSurface,
          comparisonSurface: rawArgs.comparisonSurface,
          format: rawArgs.format,
        },
      }),
    },
    {
      toolName: "civil3d_surface_volume_by_region",
      displayName: "Civil 3D Surface Volume By Region",
      description: "Calculate cut/fill volumes between two surfaces within a specific polygon region boundary.",
      inputShape: {
        baseSurface: z.string(),
        comparisonSurface: z.string(),
        boundary: z.array(Point2DSchema).min(3),
      },
      supportedActions: ["volume_by_region"],
      resolveAction: (rawArgs) => ({
        action: "volume_by_region",
        args: {
          action: "volume_by_region",
          baseSurface: rawArgs.baseSurface,
          comparisonSurface: rawArgs.comparisonSurface,
          boundary: rawArgs.boundary,
        },
      }),
    },
    {
      toolName: "civil3d_surface_analyze_slope",
      displayName: "Civil 3D Surface Analyze Slope",
      description: "Reads the slope ranges stored on a Civil 3D surface (set them with civil3d_surface analysis_generate).",
      inputShape: {
        name: z.string(),
      },
      supportedActions: ["analyze_slope"],
      resolveAction: (rawArgs) => ({
        action: "analyze_slope",
        args: {
          action: "analyze_slope",
          name: rawArgs.name,
        },
      }),
    },
    {
      toolName: "civil3d_surface_analyze_elevation",
      displayName: "Civil 3D Surface Analyze Elevation",
      description: "Reads the elevation ranges stored on a Civil 3D surface (set them with civil3d_surface analysis_generate).",
      inputShape: {
        name: z.string(),
      },
      supportedActions: ["analyze_elevation"],
      resolveAction: (rawArgs) => ({
        action: "analyze_elevation",
        args: {
          action: "analyze_elevation",
          name: rawArgs.name,
        },
      }),
    },
    {
      toolName: "civil3d_surface_analyze_directions",
      displayName: "Civil 3D Surface Analyze Directions",
      description: "Reads the direction ranges stored on a Civil 3D surface (set them with civil3d_surface analysis_generate).",
      inputShape: {
        name: z.string(),
      },
      supportedActions: ["analyze_directions"],
      resolveAction: (rawArgs) => ({
        action: "analyze_directions",
        args: {
          action: "analyze_directions",
          name: rawArgs.name,
        },
      }),
    },
    {
      toolName: "civil3d_surface_watershed_add",
      displayName: "Civil 3D Surface Watershed Add",
      description: "Adds watershed analysis results to a Civil 3D surface.",
      inputShape: {
        name: z.string(),
        depthThreshold: z.number().positive().optional(),
        mergeAdjacentWatersheds: z.boolean().optional(),
      },
      supportedActions: ["watershed_add"],
      resolveAction: (rawArgs) => ({
        action: "watershed_add",
        args: {
          action: "watershed_add",
          name: rawArgs.name,
          depthThreshold: rawArgs.depthThreshold,
          mergeAdjacentWatersheds: rawArgs.mergeAdjacentWatersheds,
        },
      }),
    },
    {
      toolName: "civil3d_surface_contour_interval_set",
      displayName: "Civil 3D Surface Contour Interval Set",
      description: "Set minor and major contour display intervals for a Civil 3D surface.",
      inputShape: {
        name: z.string(),
        minorInterval: z.number().positive(),
        majorInterval: z.number().positive(),
      },
      supportedActions: ["contour_interval_set"],
      resolveAction: (rawArgs) => ({
        action: "contour_interval_set",
        args: {
          action: "contour_interval_set",
          name: rawArgs.name,
          minorInterval: rawArgs.minorInterval,
          majorInterval: rawArgs.majorInterval,
        },
      }),
    },
    {
      toolName: "civil3d_surface_statistics_get",
      displayName: "Civil 3D Surface Statistics Get",
      description: "Retrieve detailed statistics for a single Civil 3D surface.",
      inputShape: {
        name: z.string(),
      },
      supportedActions: ["statistics_get"],
      resolveAction: (rawArgs) => ({
        action: "statistics_get",
        args: {
          action: "statistics_get",
          name: rawArgs.name,
        },
      }),
    },
    {
      toolName: "civil3d_surface_sample_elevations",
      displayName: "Civil 3D Surface Sample Elevations",
      description: "Sample elevations on a Civil 3D surface using grid, point, or transect methods.",
      inputShape: {
        name: z.string(),
        method: z.enum(["grid", "points", "transect"]),
        gridSpacing: z.number().positive().optional(),
        points: z.array(Point2DSchema).optional(),
        startPoint: Point2DSchema.optional(),
        endPoint: Point2DSchema.optional(),
        numSamples: z.number().int().min(2).optional(),
        boundary: z.array(Point2DSchema).optional(),
      },
      supportedActions: ["sample_elevations"],
      resolveAction: (rawArgs) => ({
        action: "sample_elevations",
        args: {
          action: "sample_elevations",
          name: rawArgs.name,
          method: rawArgs.method,
          gridSpacing: rawArgs.gridSpacing,
          points: rawArgs.points,
          startPoint: rawArgs.startPoint,
          endPoint: rawArgs.endPoint,
          numSamples: rawArgs.numSamples,
          boundary: rawArgs.boundary,
        },
      }),
    },
    {
      toolName: "civil3d_surface_create_from_dem",
      displayName: "Civil 3D Surface Create From DEM",
      description: "Create a Civil 3D TIN surface by importing a DEM or raster terrain file.",
      inputShape: {
        filePath: z.string(),
        name: z.string(),
        style: z.string().optional(),
        layer: z.string().optional(),
        description: z.string().optional(),
      },
      supportedActions: ["create_from_dem"],
      resolveAction: (rawArgs) => ({
        action: "create_from_dem",
        args: {
          action: "create_from_dem",
          filePath: rawArgs.filePath,
          name: rawArgs.name,
          style: rawArgs.style,
          layer: rawArgs.layer,
          description: rawArgs.description,
        },
      }),
    },
    {
      toolName: "civil3d_surface_comparison_workflow",
      displayName: "Civil 3D Surface Comparison Workflow",
      description: "Builds a structured surface comparison by fetching two surfaces and computing cut/fill differences.",
      inputShape: {
        baseSurface: z.string(),
        comparisonSurface: z.string(),
      },
      supportedActions: ["comparison_workflow"],
      resolveAction: (rawArgs) => ({
        action: "comparison_workflow",
        args: {
          action: "comparison_workflow",
          baseSurface: rawArgs.baseSurface,
          comparisonSurface: rawArgs.comparisonSurface,
        },
      }),
    },
    {
      toolName: "civil3d_surface_drainage_workflow",
      displayName: "Civil 3D Surface Drainage Workflow",
      description: "Runs a surface drainage workflow by tracing a flow path, sampling elevations, and estimating runoff.",
      inputShape: {
        surfaceName: z.string(),
        x: z.number(),
        y: z.number(),
        stepDistance: z.number().positive().optional(),
        maxSteps: z.number().int().positive().optional(),
        drainageArea: z.number().positive(),
        runoffCoefficient: z.number().min(0).max(1),
        rainfallIntensity: z.number().positive(),
        areaUnits: z.enum(["acres", "hectares"]),
        intensityUnits: z.enum(["in_per_hr", "mm_per_hr"]),
      },
      supportedActions: ["drainage_workflow"],
      resolveAction: (rawArgs) => ({
        action: "drainage_workflow",
        args: {
          action: "drainage_workflow",
          name: rawArgs.surfaceName,
          x: rawArgs.x,
          y: rawArgs.y,
          stepDistance: rawArgs.stepDistance,
          maxSteps: rawArgs.maxSteps,
          drainageArea: rawArgs.drainageArea,
          runoffCoefficient: rawArgs.runoffCoefficient,
          rainfallIntensity: rawArgs.rainfallIntensity,
          areaUnits: rawArgs.areaUnits,
          intensityUnits: rawArgs.intensityUnits,
        },
      }),
    },
  ],
};
