import { z } from "zod";
import { withApplicationConnection } from "../../utils/ConnectionManager.js";
import type { DomainToolDefinition } from "../domainRuntime.js";

const Point2DSchema = z.object({
  x: z.number(),
  y: z.number(),
});

const AlignmentPiSchema = z.object({
  x: z.number(),
  y: z.number(),
  radius: z.number().positive().optional(),
  spiralIn: z.number().min(0).optional(),
  spiralOut: z.number().min(0).optional(),
}).refine(
  (point) => (point.spiralIn === undefined && point.spiralOut === undefined) || point.radius !== undefined,
  { message: "spiralIn/spiralOut need a radius on the same point." },
);

const GenericAlignmentResponseSchema = z.object({}).passthrough();

const AlignmentSummarySchema = z.object({
  name: z.string(),
  handle: z.string(),
  type: z.enum(["centerline", "offset", "curb_return", "rail"]),
  length: z.number(),
  startStation: z.number(),
  endStation: z.number(),
  site: z.string().nullable(),
  profileCount: z.number(),
  isReference: z.boolean(),
});

const AlignmentListResponseSchema = z.object({
  alignments: z.array(AlignmentSummarySchema),
});

const AlignmentEntitySchema = z.object({
  index: z.number(),
  entityId: z.number().optional(),
  type: z.enum(["line", "arc", "spiral", "spiral_curve"]),
  entityType: z.string().optional(),
  startStation: z.number(),
  endStation: z.number(),
  length: z.number(),
  start: Point2DSchema.nullable().optional(),
  end: Point2DSchema.nullable().optional(),
  angleDegrees: z.number().optional().describe("Line direction, counter-clockwise from +X (math angle)."),
  azimuthDegrees: z.number().optional().describe("Line azimuth, clockwise from north (0-360)."),
  radius: z.number().optional(),
  deltaDegrees: z.number().optional(),
  direction: z.enum(["left", "right"]).optional(),
  center: Point2DSchema.optional(),
  piStation: z.number().optional(),
  pi: Point2DSchema.optional(),
  spiralLengths: z.array(z.number()).optional(),
});

const StationEquationSchema = z.object({
  index: z.number(),
  rawStationBack: z.number(),
  stationBack: z.number(),
  stationAhead: z.number(),
  direction: z.enum(["increasing", "decreasing"]),
});

const DesignSpeedSchema = z.object({
  station: z.number(),
  speed: z.number(),
});

const AlignmentDetailResponseSchema = z.object({
  name: z.string(),
  handle: z.string(),
  type: z.string(),
  style: z.string(),
  layer: z.string(),
  length: z.number(),
  startStation: z.number(),
  endStation: z.number(),
  entityCount: z.number(),
  entities: z.array(AlignmentEntitySchema),
  dependentProfiles: z.array(z.string()),
  dependentCorridors: z.array(z.string()),
  stationEquations: z.array(StationEquationSchema).optional(),
  designSpeeds: z.array(DesignSpeedSchema).optional(),
  isReference: z.boolean(),
});

const AlignmentStationToPointResponseSchema = z.object({
  x: z.number(),
  y: z.number(),
  station: z.number(),
  offset: z.number(),
  units: z.string(),
});

const AlignmentPointToStationResponseSchema = z.object({
  station: z.number(),
  offset: z.number(),
  distanceFromAlignment: z.number(),
  units: z.string(),
});

const AlignmentReportStationSampleSchema = z.object({
  station: z.number(),
  x: z.number(),
  y: z.number(),
});

const AlignmentStationSamplesResponseSchema = z.object({
  samples: z.array(AlignmentReportStationSampleSchema),
  offset: z.number().optional(),
  units: z.string().optional(),
});

const AlignmentReportResponseSchema = z.object({
  alignment: AlignmentDetailResponseSchema,
  summary: z.object({
    interval: z.number(),
    sampleCount: z.number(),
    startStation: z.number(),
    endStation: z.number(),
    length: z.number(),
    entityCount: z.number(),
    entityTypeBreakdown: z.object({
      line: z.number(),
      arc: z.number(),
      spiral: z.number(),
      spiral_curve: z.number(),
    }),
    dependentProfileCount: z.number(),
    dependentCorridorCount: z.number(),
  }),
  offset: z.number(),
  units: z.string().optional(),
  stationSamples: z.array(AlignmentReportStationSampleSchema),
});

const canonicalAlignmentInputShape = {
  action: z.enum([
    "list",
    "get",
    "station_to_point",
    "point_to_station",
    "create",
    "delete",
    "report",
    "add_tangent",
    "delete_entity",
    "set_station_equation",
    "delete_station_equation",
    "offset_create",
    "edit",
    "set_design_speed",
  ]),
  name: z.string().optional(),
  station: z.number().optional(),
  offset: z.number().optional().describe("station_to_point/report: offset from the alignment; offset_create: distance of the new alignment (negative = left, positive = right)."),
  x: z.number().optional(),
  y: z.number().optional(),
  points: z.array(AlignmentPiSchema).optional()
    .describe("create: PIs in order. Interior PIs may carry radius (and spiralIn/spiralOut lengths, clothoid); if no point has a radius, Civil 3D adds curves with its default radius. If some PIs have a radius, the interior PIs without one stay as sharp angle points (no curve)."),
  polylineHandle: z.string().optional().describe("create: build the alignment from this existing polyline (kept in the drawing) instead of points."),
  addCurvesBetweenTangents: z.boolean().optional().describe("create with polylineHandle: let Civil 3D add default-radius curves at polyline vertices (default false)."),
  site: z.string().optional(),
  style: z.string().optional(),
  layer: z.string().optional(),
  labelSet: z.string().optional(),
  interval: z.number().positive().optional(),
  maximumSamples: z.number().int().positive().max(200).optional(),
  startX: z.number().optional(),
  startY: z.number().optional(),
  endX: z.number().optional(),
  endY: z.number().optional(),
  entityIndex: z.number().int().min(0).optional(),
  rawStation: z.number().optional(),
  nominalStation: z.number().optional(),
  direction: z.enum(["increasing", "decreasing"]).optional().describe("set_station_equation: whether stations grow after the equation (default increasing)."),
  tolerance: z.number().min(0).optional(),
  offsetName: z.string().optional(),
  startStation: z.number().optional().describe("offset_create: start of a partial offset; edit: new start station (reference point station)."),
  endStation: z.number().optional(),
  newName: z.string().optional().describe("edit: rename the alignment."),
  designSpeeds: z.array(z.object({ station: z.number(), speed: z.number().positive() })).optional()
    .describe("set_design_speed: design speeds (km/h) by station; needed for superelevation."),
  replace: z.boolean().optional().describe("set_design_speed: remove existing design speeds first."),
  force: z.boolean().optional().describe("delete: delete even if a corridor baseline uses the alignment."),
};

const AlignmentListArgsSchema = z.object({
  action: z.literal("list"),
});

const AlignmentGetArgsSchema = z.object({
  action: z.literal("get"),
  name: z.string(),
});

const AlignmentStationToPointArgsSchema = z.object({
  action: z.literal("station_to_point"),
  name: z.string(),
  station: z.number(),
  offset: z.number().optional(),
});

const AlignmentPointToStationArgsSchema = z.object({
  action: z.literal("point_to_station"),
  name: z.string(),
  x: z.number(),
  y: z.number(),
});

const AlignmentCreateArgsSchema = z.object({
  action: z.literal("create"),
  name: z.string(),
  points: z.array(AlignmentPiSchema).min(2).optional(),
  polylineHandle: z.string().optional(),
  addCurvesBetweenTangents: z.boolean().optional(),
  site: z.string().optional(),
  style: z.string().optional(),
  layer: z.string().optional(),
  labelSet: z.string().optional(),
}).refine(
  (args) => (args.points === undefined) !== (args.polylineHandle === undefined),
  { message: "Pass points (at least two) or polylineHandle, not both." },
).refine(
  (args) => {
    const points = args.points ?? [];
    return points.every((point, index) =>
      (index > 0 && index < points.length - 1)
      || (point.radius === undefined && point.spiralIn === undefined && point.spiralOut === undefined));
  },
  { message: "radius/spiralIn/spiralOut only go on interior points (not the first or last)." },
);

const AlignmentDeleteArgsSchema = z.object({
  action: z.literal("delete"),
  name: z.string(),
  force: z.boolean().optional(),
});

const AlignmentReportArgsSchema = z.object({
  action: z.literal("report"),
  name: z.string(),
  interval: z.number().positive().optional(),
  offset: z.number().optional(),
  maximumSamples: z.number().int().positive().max(200).optional(),
});

const AlignmentAddTangentArgsSchema = z.object({
  action: z.literal("add_tangent"),
  name: z.string(),
  startX: z.number(),
  startY: z.number(),
  endX: z.number(),
  endY: z.number(),
});


const AlignmentDeleteEntityArgsSchema = z.object({
  action: z.literal("delete_entity"),
  name: z.string(),
  entityIndex: z.number().int().min(0),
});

const AlignmentSetStationEquationArgsSchema = z.object({
  action: z.literal("set_station_equation"),
  name: z.string(),
  rawStation: z.number(),
  nominalStation: z.number(),
  direction: z.enum(["increasing", "decreasing"]).optional(),
});

const AlignmentDeleteStationEquationArgsSchema = z.object({
  action: z.literal("delete_station_equation"),
  name: z.string(),
  rawStation: z.number(),
  tolerance: z.number().min(0).optional(),
});

const AlignmentOffsetCreateArgsSchema = z.object({
  action: z.literal("offset_create"),
  name: z.string(),
  offsetName: z.string(),
  offset: z.number(),
  startStation: z.number().optional(),
  endStation: z.number().optional(),
  style: z.string().optional(),
  layer: z.string().optional(),
  labelSet: z.string().optional(),
}).refine(
  (args) => (args.startStation === undefined) === (args.endStation === undefined),
  { message: "Pass both startStation and endStation, or neither for the full length." },
);

const AlignmentEditArgsSchema = z.object({
  action: z.literal("edit"),
  name: z.string(),
  newName: z.string().optional(),
  style: z.string().optional(),
  labelSet: z.string().optional(),
  layer: z.string().optional(),
  startStation: z.number().optional(),
}).refine(
  (args) => args.newName !== undefined || args.style !== undefined || args.labelSet !== undefined
    || args.layer !== undefined || args.startStation !== undefined,
  { message: "edit needs at least one of newName, style, labelSet, layer or startStation." },
);

const AlignmentSetDesignSpeedArgsSchema = z.object({
  action: z.literal("set_design_speed"),
  name: z.string(),
  designSpeeds: z.array(z.object({ station: z.number(), speed: z.number().positive() })).min(1),
  replace: z.boolean().optional(),
});

function buildStationSequence(startStation: number, endStation: number, interval: number, maximumSamples: number) {
  const stations: number[] = [];
  const length = Math.max(0, endStation - startStation);
  const estimatedSamples = Math.floor(length / interval) + 2;

  if (estimatedSamples > maximumSamples) {
    throw new Error(
      `Alignment report would require ${estimatedSamples} samples, which exceeds the maximum of ${maximumSamples}. ` +
      "Increase the interval or maximumSamples.",
    );
  }

  let currentStation = startStation;
  while (currentStation < endStation) {
    stations.push(Number(currentStation.toFixed(6)));
    currentStation += interval;
  }

  if (stations.length === 0 || stations[stations.length - 1] !== endStation) {
    stations.push(Number(endStation.toFixed(6)));
  }

  return stations;
}

export const ALIGNMENT_DOMAIN_DEFINITION: DomainToolDefinition = {
  domain: "alignment",
  actions: {
    list: {
      action: "list",
      inputSchema: AlignmentListArgsSchema,
      responseSchema: AlignmentListResponseSchema,
      capabilities: ["query"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["listAlignments"],
      execute: async () => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("listAlignments", {}),
      ),
    },
    get: {
      action: "get",
      inputSchema: AlignmentGetArgsSchema,
      responseSchema: AlignmentDetailResponseSchema,
      capabilities: ["query", "inspect"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getAlignment"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("getAlignment", {
          name: args.name,
        }),
      ),
    },
    station_to_point: {
      action: "station_to_point",
      inputSchema: AlignmentStationToPointArgsSchema,
      responseSchema: AlignmentStationToPointResponseSchema,
      capabilities: ["query", "analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["alignmentStationToPoint"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("alignmentStationToPoint", {
          name: args.name,
          station: args.station,
          offset: args.offset ?? 0,
        }),
      ),
    },
    point_to_station: {
      action: "point_to_station",
      inputSchema: AlignmentPointToStationArgsSchema,
      responseSchema: AlignmentPointToStationResponseSchema,
      capabilities: ["query", "analyze"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["alignmentPointToStation"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("alignmentPointToStation", {
          name: args.name,
          x: args.x,
          y: args.y,
        }),
      ),
    },
    create: {
      action: "create",
      inputSchema: AlignmentCreateArgsSchema,
      responseSchema: GenericAlignmentResponseSchema,
      capabilities: ["create"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["createAlignment"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("createAlignment", {
          name: args.name,
          points: args.points,
          polylineHandle: args.polylineHandle,
          addCurvesBetweenTangents: args.addCurvesBetweenTangents,
          site: args.site,
          style: args.style,
          layer: args.layer,
          labelSet: args.labelSet,
        }),
      ),
    },
    delete: {
      action: "delete",
      inputSchema: AlignmentDeleteArgsSchema,
      responseSchema: GenericAlignmentResponseSchema,
      capabilities: ["delete"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["deleteAlignment"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("deleteAlignment", {
          name: args.name,
          force: args.force,
        }),
      ),
    },
    report: {
      action: "report",
      inputSchema: AlignmentReportArgsSchema,
      responseSchema: AlignmentReportResponseSchema,
      capabilities: ["query", "analyze", "generate"],
      requiresActiveDrawing: true,
      safeForRetry: true,
      pluginMethods: ["getAlignment", "alignmentSampleStations"],
      execute: async (args) => await withApplicationConnection(async (appClient) => {
        const alignment = AlignmentDetailResponseSchema.parse(
          await appClient.sendCommand("getAlignment", {
            name: args.name,
          }),
        );

        const interval = Number(
          args.interval ?? Math.max((alignment.endStation - alignment.startStation) / 20, 25),
        );
        const maximumSamples = Number(args.maximumSamples ?? 100);
        const stations = buildStationSequence(
          alignment.startStation,
          alignment.endStation,
          interval,
          maximumSamples,
        );

        const sampled = AlignmentStationSamplesResponseSchema.parse(
          await appClient.sendCommand("alignmentSampleStations", {
            name: args.name,
            stations,
            offset: args.offset ?? 0,
          }),
        );
        const stationSamples = sampled.samples;

        const entityTypeBreakdown = alignment.entities.reduce(
          (accumulator, entity) => {
            accumulator[entity.type] += 1;
            return accumulator;
          },
          { line: 0, arc: 0, spiral: 0, spiral_curve: 0 },
        );

        return {
          alignment,
          summary: {
            interval,
            sampleCount: stationSamples.length,
            startStation: alignment.startStation,
            endStation: alignment.endStation,
            length: alignment.length,
            entityCount: alignment.entityCount,
            entityTypeBreakdown,
            dependentProfileCount: alignment.dependentProfiles.length,
            dependentCorridorCount: alignment.dependentCorridors.length,
          },
          offset: sampled.offset ?? args.offset ?? 0,
          units: sampled.units,
          stationSamples,
        };
      }),
    },
    add_tangent: {
      action: "add_tangent",
      inputSchema: AlignmentAddTangentArgsSchema,
      responseSchema: GenericAlignmentResponseSchema,
      capabilities: ["create", "edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["alignmentAddTangent"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("alignmentAddTangent", {
          alignmentName: args.name,
          startX: args.startX,
          startY: args.startY,
          endX: args.endX,
          endY: args.endY,
        }),
      ),
    },

    delete_entity: {
      action: "delete_entity",
      inputSchema: AlignmentDeleteEntityArgsSchema,
      responseSchema: GenericAlignmentResponseSchema,
      capabilities: ["edit", "delete"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["alignmentDeleteEntity"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("alignmentDeleteEntity", {
          alignmentName: args.name,
          entityIndex: args.entityIndex,
        }),
      ),
    },
    set_station_equation: {
      action: "set_station_equation",
      inputSchema: AlignmentSetStationEquationArgsSchema,
      responseSchema: GenericAlignmentResponseSchema,
      capabilities: ["edit", "manage"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["alignmentSetStationEquation"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("alignmentSetStationEquation", {
          alignmentName: args.name,
          rawStation: args.rawStation,
          nominalStation: args.nominalStation,
          direction: args.direction,
        }),
      ),
    },
    delete_station_equation: {
      action: "delete_station_equation",
      inputSchema: AlignmentDeleteStationEquationArgsSchema,
      responseSchema: GenericAlignmentResponseSchema,
      capabilities: ["edit", "delete"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["alignmentDeleteStationEquation"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("alignmentDeleteStationEquation", {
          alignmentName: args.name,
          rawStation: args.rawStation,
          tolerance: args.tolerance,
        }),
      ),
    },
    edit: {
      action: "edit",
      inputSchema: AlignmentEditArgsSchema,
      responseSchema: GenericAlignmentResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["alignmentEdit"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("alignmentEdit", {
          alignmentName: args.name,
          newName: args.newName,
          style: args.style,
          labelSet: args.labelSet,
          layer: args.layer,
          startStation: args.startStation,
        }),
      ),
    },
    set_design_speed: {
      action: "set_design_speed",
      inputSchema: AlignmentSetDesignSpeedArgsSchema,
      responseSchema: GenericAlignmentResponseSchema,
      capabilities: ["edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["alignmentSetDesignSpeed"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("alignmentSetDesignSpeed", {
          alignmentName: args.name,
          designSpeeds: args.designSpeeds,
          replace: args.replace,
        }),
      ),
    },
    offset_create: {
      action: "offset_create",
      inputSchema: AlignmentOffsetCreateArgsSchema,
      responseSchema: GenericAlignmentResponseSchema,
      capabilities: ["create", "edit"],
      requiresActiveDrawing: true,
      safeForRetry: false,
      pluginMethods: ["alignmentOffsetCreate"],
      execute: async (args) => await withApplicationConnection(
        async (appClient) => await appClient.sendCommand("alignmentOffsetCreate", {
          alignmentName: args.name,
          offsetName: args.offsetName,
          offset: args.offset,
          startStation: args.startStation,
          endStation: args.endStation,
          style: args.style,
          layer: args.layer,
          labelSet: args.labelSet,
        }),
      ),
    },
  },
  exposures: [
    {
      toolName: "civil3d_alignment",
      displayName: "Civil 3D Alignment",
      description: "Reads Civil 3D alignments (get returns radius, PI, deflection and points per entity), creates them from PIs with radius/spirals or from a polyline, and edits them (tangents, station equations, offsets, name/style/label set/start station, design speeds) through a single domain tool.",
      inputShape: canonicalAlignmentInputShape,
      supportedActions: [
        "list",
        "get",
        "station_to_point",
        "point_to_station",
        "create",
        "delete",
        "report",
        "add_tangent",
        "delete_entity",
        "set_station_equation",
        "delete_station_equation",
        "offset_create",
        "edit",
        "set_design_speed",
      ],
      resolveAction: (rawArgs) => ({
        action: String(rawArgs.action ?? ""),
        args: rawArgs,
      }),
    },
    {
      toolName: "civil3d_alignment_report",
      displayName: "Civil 3D Alignment Report",
      description: "Builds a structured alignment report by fetching alignment geometry and sampling station locations.",
      inputShape: {
        alignmentName: z.string(),
        interval: z.number().positive().optional(),
        offset: z.number().optional(),
        maximumSamples: z.number().int().positive().max(200).optional(),
      },
      supportedActions: ["report"],
      resolveAction: (rawArgs) => ({
        action: "report",
        args: {
          action: "report",
          name: rawArgs.alignmentName,
          interval: rawArgs.interval,
          offset: rawArgs.offset,
          maximumSamples: rawArgs.maximumSamples,
        },
      }),
    },
    {
      toolName: "civil3d_alignment_add_tangent",
      displayName: "Civil 3D Alignment Add Tangent",
      description: "Appends a fixed tangent (straight line) entity to a Civil 3D alignment using two end points.",
      inputShape: {
        alignmentName: z.string(),
        startX: z.number(),
        startY: z.number(),
        endX: z.number(),
        endY: z.number(),
      },
      supportedActions: ["add_tangent"],
      resolveAction: (rawArgs) => ({
        action: "add_tangent",
        args: {
          action: "add_tangent",
          name: rawArgs.alignmentName,
          startX: rawArgs.startX,
          startY: rawArgs.startY,
          endX: rawArgs.endX,
          endY: rawArgs.endY,
        },
      }),
    },

    {
      toolName: "civil3d_alignment_delete_entity",
      displayName: "Civil 3D Alignment Delete Entity",
      description: "Deletes a single entity (tangent, curve, or spiral) from a Civil 3D alignment by its zero-based index.",
      inputShape: {
        alignmentName: z.string(),
        entityIndex: z.number().int().min(0),
      },
      supportedActions: ["delete_entity"],
      resolveAction: (rawArgs) => ({
        action: "delete_entity",
        args: {
          action: "delete_entity",
          name: rawArgs.alignmentName,
          entityIndex: rawArgs.entityIndex,
        },
      }),
    },
    {
      toolName: "civil3d_alignment_set_station_equation",
      displayName: "Civil 3D Alignment Set Station Equation",
      description: "Adds a station equation to a Civil 3D alignment, allowing the nominal station to differ from the raw measured station.",
      inputShape: {
        alignmentName: z.string(),
        rawStation: z.number(),
        nominalStation: z.number(),
        direction: z.enum(["increasing", "decreasing"]).optional(),
      },
      supportedActions: ["set_station_equation"],
      resolveAction: (rawArgs) => ({
        action: "set_station_equation",
        args: {
          action: "set_station_equation",
          name: rawArgs.alignmentName,
          rawStation: rawArgs.rawStation,
          nominalStation: rawArgs.nominalStation,
          direction: rawArgs.direction,
        },
      }),
    },

    {
      toolName: "civil3d_alignment_offset_create",
      displayName: "Civil 3D Alignment Offset Create",
      description: "Creates a new offset alignment at a constant distance from an existing base alignment.",
      inputShape: {
        alignmentName: z.string(),
        offsetName: z.string(),
        offset: z.number(),
        style: z.string().optional(),
        layer: z.string().optional(),
        labelSet: z.string().optional(),
        startStation: z.number().optional(),
        endStation: z.number().optional(),
      },
      supportedActions: ["offset_create"],
      resolveAction: (rawArgs) => ({
        action: "offset_create",
        args: {
          action: "offset_create",
          name: rawArgs.alignmentName,
          offsetName: rawArgs.offsetName,
          offset: rawArgs.offset,
          style: rawArgs.style,
          layer: rawArgs.layer,
          labelSet: rawArgs.labelSet,
          startStation: rawArgs.startStation,
          endStation: rawArgs.endStation,
        },
      }),
    },
  ],
};
