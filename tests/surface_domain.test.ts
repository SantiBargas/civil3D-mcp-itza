import { beforeEach, describe, expect, it, vi } from "vitest";

const { sendCommandMock } = vi.hoisted(() => ({
  sendCommandMock: vi.fn(),
}));

vi.mock("../src/utils/ConnectionManager.js", () => ({
  withApplicationConnection: async <T>(
    operation: (client: { sendCommand: typeof sendCommandMock }) => Promise<T>,
  ) => await operation({
    sendCommand: sendCommandMock,
  }),
}));

import { SURFACE_DOMAIN_DEFINITION } from "../src/tools/domains/surfaceDomain.js";

const actions = SURFACE_DOMAIN_DEFINITION.actions;

function parse(action: string, args: Record<string, unknown>): Record<string, unknown> {
  return actions[action].inputSchema.parse({ action, ...args }) as Record<string, unknown>;
}

async function run(action: string, args: Record<string, unknown>): Promise<unknown> {
  return await actions[action].execute(parse(action, args));
}

const surfaceDetail = (overrides: Record<string, unknown> = {}): Record<string, unknown> => ({
  name: "TN",
  handle: "2A",
  type: "TIN",
  style: "Standard",
  layer: "C-TOPO",
  statistics: {
    minimumElevation: 100,
    maximumElevation: 120,
    meanElevation: 110,
    area2d: 5000,
    area3d: 5100,
    numberOfPoints: 400,
    numberOfTriangles: 780,
  },
  boundingBox: { minX: 0, minY: 0, maxX: 100, maxY: 50 },
  units: "meters",
  isReference: false,
  ...overrides,
});

describe("surface domain", () => {
  beforeEach(() => {
    sendCommandMock.mockReset();
    sendCommandMock.mockResolvedValue({});
  });

  it("maps create to createSurface", async () => {
    await run("create", { name: "TN", style: "Curvas 1 m", layer: "C-TOPO", description: "Relevamiento" });
    expect(sendCommandMock).toHaveBeenCalledWith("createSurface", {
      name: "TN",
      style: "Curvas 1 m",
      layer: "C-TOPO",
      description: "Relevamiento",
    });
  });

  it("maps create_from_las including boundary and thinning", async () => {
    const boundary = [{ x: 0, y: 0 }, { x: 10, y: 0 }, { x: 10, y: 10 }];
    await run("create_from_las", {
      filePath: "C:/datos/nube.las",
      name: "TN-LAS",
      gridSpacing: 2,
      classifications: [2],
      thinning: "min",
      maxPoints: 100000,
      boundary,
    });
    expect(sendCommandMock).toHaveBeenCalledWith("createSurfaceFromLas", {
      filePath: "C:/datos/nube.las",
      name: "TN-LAS",
      style: undefined,
      layer: undefined,
      description: undefined,
      gridSpacing: 2,
      classifications: [2],
      thinning: "min",
      maxPoints: 100000,
      boundary,
    });
  });

  it("rejects a LAS boundary with fewer than 3 points", () => {
    expect(() => parse("create_from_las", { filePath: "a.las", name: "X", boundary: [{ x: 0, y: 0 }, { x: 1, y: 1 }] })).toThrow();
  });

  it("sends tin_volume with cut/fill factors and rejects unimplemented methods", async () => {
    await run("volume_calculate", { baseSurface: "TN", comparisonSurface: "Rasante", cutFactor: 1.2, fillFactor: 0.9 });
    expect(sendCommandMock).toHaveBeenCalledWith("calculateSurfaceVolume", {
      baseSurface: "TN",
      comparisonSurface: "Rasante",
      method: "tin_volume",
      cutFactor: 1.2,
      fillFactor: 0.9,
    });
    expect(() => parse("volume_calculate", { baseSurface: "TN", comparisonSurface: "R", method: "average_end_area" })).toThrow();
  });

  it("maps volume_by_region and volume_surface_create", async () => {
    const boundary = [{ x: 0, y: 0 }, { x: 20, y: 0 }, { x: 20, y: 20 }];
    await run("volume_by_region", { baseSurface: "TN", comparisonSurface: "Rasante", boundary });
    expect(sendCommandMock).toHaveBeenLastCalledWith("calculateSurfaceVolumeByRegion", {
      baseSurface: "TN",
      comparisonSurface: "Rasante",
      boundary,
    });

    await run("volume_surface_create", { name: "Vol", baseSurface: "TN", comparisonSurface: "Rasante", cutFactor: 1.25 });
    expect(sendCommandMock).toHaveBeenLastCalledWith("createVolumeSurface", {
      name: "Vol",
      baseSurface: "TN",
      comparisonSurface: "Rasante",
      style: undefined,
      layer: undefined,
      description: undefined,
      cutFactor: 1.25,
      fillFactor: undefined,
      boundary: undefined,
    });
  });

  it("accepts breaklines from entity handles and needs exactly one source", async () => {
    await run("add_breakline", { name: "TN", entityHandles: ["1F3"] });
    expect(sendCommandMock).toHaveBeenCalledWith("addSurfaceBreakline", {
      name: "TN",
      breaklineType: "standard",
      points: undefined,
      entityHandles: ["1F3"],
      midOrdinateDistance: undefined,
      description: undefined,
    });
    expect(() => parse("add_breakline", { name: "TN" })).toThrow();
    expect(() => parse("add_breakline", {
      name: "TN",
      entityHandles: ["1F3"],
      points: [{ x: 0, y: 0, z: 1 }, { x: 1, y: 1, z: 2 }],
    })).toThrow();
    expect(() => parse("add_breakline", { name: "TN", breaklineType: "wall", entityHandles: ["1F3"] })).toThrow();
  });

  it("validates contour intervals and forwards extract_contours layers", async () => {
    expect(() => parse("extract_contours", { name: "TN", minorInterval: 1, majorInterval: 2.5 })).toThrow();
    expect(() => parse("contour_interval_set", { name: "TN", minorInterval: 5, majorInterval: 1 })).toThrow();
    await run("extract_contours", { name: "TN", minorInterval: 1, majorInterval: 5, layer: "C-CURVAS", majorLayer: "C-CURVAS-MAY" });
    expect(sendCommandMock).toHaveBeenCalledWith("extractSurfaceContours", {
      name: "TN",
      minorInterval: 1,
      majorInterval: 5,
      layer: "C-CURVAS",
      majorLayer: "C-CURVAS-MAY",
      includeHandles: false,
    });
  });

  it("passes null build options through to turn them off", async () => {
    await run("build_options_set", { name: "TN", maximumTriangleLength: null, excludeElevationsBelow: 0 });
    expect(sendCommandMock).toHaveBeenCalledWith("setSurfaceBuildOptions", {
      name: "TN",
      maximumTriangleLength: null,
      excludeElevationsBelow: 0,
      excludeElevationsAbove: undefined,
    });
    expect(() => parse("build_options_set", { name: "TN" })).toThrow();
  });

  it("accepts null areas and triangle counts for grid and volume surfaces", async () => {
    const detail = surfaceDetail({
      type: "GridVolume",
      statistics: {
        minimumElevation: -2,
        maximumElevation: 3,
        meanElevation: 0.4,
        area2d: null,
        area3d: null,
        numberOfPoints: 50,
        numberOfTriangles: null,
      },
    });
    expect(() => actions.get.responseSchema!.parse(detail)).not.toThrow();

    sendCommandMock.mockImplementation(async (method: string) => method === "getSurface"
      ? detail
      : { cutVolume: 10, fillVolume: 4, netVolume: -6, cutArea: null, fillArea: null, units: { volume: "m^3", area: "m^2" } });
    const result = await run("comparison_workflow", { baseSurface: "A", comparisonSurface: "B" }) as {
      summary: { area2dDelta: number | null; triangleCountDelta: number | null; netVolumeDirection: string };
    };
    expect(result.summary.area2dDelta).toBeNull();
    expect(result.summary.triangleCountDelta).toBeNull();
    expect(result.summary.netVolumeDirection).toBe("cut");
  });

  it("builds the drainage profile from the flow path without resampling", async () => {
    const points = [
      { x: 0, y: 0, elevation: 110 },
      { x: 5, y: 0, elevation: 108 },
      { x: 10, y: 0, elevation: 107.5 },
    ];
    sendCommandMock.mockImplementation(async (method: string) => {
      if (method === "getSurface") return surfaceDetail();
      if (method === "traceHydrologyFlowPath") {
        return {
          surfaceName: "TN",
          status: "complete",
          stepDistance: 5,
          stepCount: 2,
          totalDistance: 10,
          dropElevation: 2.5,
          startPoint: points[0],
          endPoint: points[2],
          points,
          units: { horizontal: "meters", vertical: "meters" },
        };
      }
      return {
        method: "rational",
        drainageArea: 1,
        runoffCoefficient: 0.5,
        rainfallIntensity: 50,
        areaUnits: "hectares",
        intensityUnits: "mm_per_hr",
        runoffRate: { cfs: 2.4, cubicMetersPerSecond: 0.069 },
        normalizedInputs: { drainageAreaAcres: 2.47, drainageAreaHectares: 1, rainfallIntensityInPerHr: 1.97, rainfallIntensityMmPerHr: 50 },
      };
    });

    const result = await run("drainage_workflow", {
      name: "TN",
      x: 0,
      y: 0,
      drainageArea: 1,
      runoffCoefficient: 0.5,
      rainfallIntensity: 50,
      areaUnits: "hectares",
      intensityUnits: "mm_per_hr",
    }) as { elevationProfile: { totalDrop: number; minimumElevation: number; sampleCount: number } };

    expect(sendCommandMock).not.toHaveBeenCalledWith("getSurfaceElevationsAlong", expect.anything());
    expect(result.elevationProfile.sampleCount).toBe(3);
    expect(result.elevationProfile.minimumElevation).toBe(107.5);
    expect(result.elevationProfile.totalDrop).toBeCloseTo(2.5);
  });

  it("keeps watershed_add off the canonical tool and analyze_* free of range inputs", () => {
    const canonical = SURFACE_DOMAIN_DEFINITION.exposures.find((exposure) => exposure.toolName === "civil3d_surface");
    expect(canonical?.supportedActions).not.toContain("watershed_add");
    expect(canonical?.supportedActions).toContain("volume_surface_create");
    expect(parse("analyze_slope", { name: "TN", numRanges: 4 })).toEqual({ action: "analyze_slope", name: "TN" });
  });
});
