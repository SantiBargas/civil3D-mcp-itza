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

import { CORRIDOR_DOMAIN_DEFINITION } from "../src/tools/domains/corridorDomain.js";
import { isApprovalRequired } from "../src/tools/approvalPolicy.js";
import { GENERATED_TOOL_CATALOG_ENTRIES } from "../src/tools/toolManifest.js";

const { actions, exposures } = CORRIDOR_DOMAIN_DEFINITION;
const canonical = exposures.find((exposure) => exposure.toolName === "civil3d_corridor")!;

function alias(toolName: string): (typeof exposures)[number] {
  const found = exposures.find((exposure) => exposure.toolName === toolName);
  if (!found) throw new Error(`missing alias ${toolName}`);
  return found;
}

describe("civil3d_corridor new actions", () => {
  beforeEach(() => {
    sendCommandMock.mockReset();
    sendCommandMock.mockResolvedValue({});
  });

  it.each(["surface_edit", "style_set", "baseline_add", "baseline_delete", "feature_lines_export"])(
    "advertises and requires approval for %s",
    (action) => {
      const corridor = GENERATED_TOOL_CATALOG_ENTRIES.find((entry) => entry.toolName === "civil3d_corridor");
      expect(corridor!.operations).toContain(action);
      expect(canonical.supportedActions).toContain(action);
      expect(isApprovalRequired({
        toolName: "civil3d_corridor",
        action,
        capabilities: actions[action].capabilities,
        safeForRetry: actions[action].safeForRetry,
        requiresActiveDrawing: true,
      })).toBe(true);
    },
  );

  it("maps style_set and rejects it without styles", async () => {
    expect(actions.style_set.inputSchema.safeParse({ action: "style_set", name: "Calle 3" }).success).toBe(false);
    await actions.style_set.execute({ action: "style_set", name: "Calle 3", codeSetStyle: "All Codes" });
    expect(sendCommandMock).toHaveBeenCalledWith("setCorridorStyle", {
      corridorName: "Calle 3",
      style: null,
      codeSetStyle: "All Codes",
    });
  });

  it("maps surface_edit with boundary, breaklines and overhang", async () => {
    expect(actions.surface_edit.inputSchema.safeParse({ action: "surface_edit", name: "C", corridorSurface: "S" }).success).toBe(false);
    expect(actions.surface_edit.inputSchema.safeParse({
      action: "surface_edit", name: "C", corridorSurface: "S", overhangCorrection: "sideways",
    }).success).toBe(false);
    await actions.surface_edit.execute({
      action: "surface_edit",
      name: "Calle 3",
      corridorSurface: "Calle 3 - Datum",
      boundary: "Daylight",
      featureLineCodes: ["ETW"],
      overhangCorrection: "bottom_links",
    });
    expect(sendCommandMock).toHaveBeenCalledWith("editCorridorSurface", {
      corridorName: "Calle 3",
      corridorSurface: "Calle 3 - Datum",
      linkCodes: null,
      featureLineCodes: ["ETW"],
      boundary: "Daylight",
      overhangCorrection: "bottom_links",
      style: null,
      replaceBoundary: null,
      rebuild: true,
    });
  });

  it("passes the new corridorSurfaces fields through surface_add untouched", async () => {
    const corridorSurfaces = [{
      name: "Calle 3 - Top",
      linkCodes: ["Top"],
      featureLineCodes: ["Back_Curb"],
      boundary: "extents",
      overhangCorrection: "top_links" as const,
      style: "Contours 1m and 5m",
    }];
    expect(actions.surface_add.inputSchema.safeParse({ action: "surface_add", name: "Calle 3", corridorSurfaces }).success).toBe(true);
    await actions.surface_add.execute({ action: "surface_add", name: "Calle 3", corridorSurfaces });
    expect(sendCommandMock).toHaveBeenCalledWith("addCorridorSurfaces", { corridorName: "Calle 3", corridorSurfaces, rebuild: true });
  });

  it("maps baseline_add and baseline_delete", async () => {
    await actions.baseline_add.execute({
      action: "baseline_add",
      name: "Calle 3",
      alignmentName: "Calle 3B",
      profileName: "Rasante",
      assemblyName: "Calle 15 m",
      targetSurface: "Terreno Natural",
      rebuild: false,
    });
    expect(sendCommandMock).toHaveBeenNthCalledWith(1, "addCorridorBaseline", {
      corridorName: "Calle 3",
      alignmentName: "Calle 3B",
      profileName: "Rasante",
      baselineName: null,
      assemblyName: "Calle 15 m",
      startStation: null,
      endStation: null,
      frequency: 10,
      frequencyAtCurves: null,
      frequencyOptions: null,
      targetSurface: "Terreno Natural",
      rebuild: false,
    });

    await actions.baseline_delete.execute({ action: "baseline_delete", name: "Calle 3", baselineIndex: 1 });
    expect(sendCommandMock).toHaveBeenNthCalledWith(2, "deleteCorridorBaseline", {
      corridorName: "Calle 3",
      baselineIndex: 1,
      rebuild: true,
    });
  });

  it("maps feature_lines_export with defaults and requires codes", async () => {
    expect(actions.feature_lines_export.inputSchema.safeParse({ action: "feature_lines_export", name: "C", codes: [] }).success).toBe(false);
    await actions.feature_lines_export.execute({ action: "feature_lines_export", name: "Calle 3", codes: ["Back_Curb"] });
    expect(sendCommandMock).toHaveBeenCalledWith("exportCorridorFeatureLines", {
      corridorName: "Calle 3",
      codes: ["Back_Curb"],
      baselineIndex: 0,
      exportAs: "polyline3d",
      siteName: null,
      dynamic: true,
      layer: null,
    });
  });
});

describe("civil3d_corridor target_mapping_set", () => {
  beforeEach(() => {
    sendCommandMock.mockReset();
    sendCommandMock.mockResolvedValue({});
  });

  it("accepts polyline by handle, feature lines and profile with alignmentName; rejects targets without name or handle", () => {
    const base = { action: "target_mapping_set", name: "Calle 3" };
    expect(actions.target_mapping_set.inputSchema.safeParse({
      ...base,
      targets: [
        { parameterName: "Width Target", targetType: "polyline", targetHandle: "2A1F", subassemblyName: "Left" },
        { parameterName: "Elevation Target", targetType: "featureline", targetName: "FL cordón" },
        { parameterName: "Elevation Target", targetType: "profile", targetName: "Rasante", alignmentName: "Calle 3" },
      ],
    }).success).toBe(true);
    expect(actions.target_mapping_set.inputSchema.safeParse({
      ...base,
      targets: [{ parameterName: "Width Target", targetType: "polyline" }],
    }).success).toBe(false);
  });

  it("sends subassemblyName, targetHandle, alignmentName, allRegions and rebuild", async () => {
    const targets = [
      { parameterName: "Target Surface", targetType: "surface" as const, targetName: "Terreno Natural", subassemblyName: "Right" },
      { parameterName: "Width Target", targetType: "polyline" as const, targetHandle: "2A1F" },
      { parameterName: "Elevation Target", targetType: "profile" as const, targetName: "Rasante", alignmentName: "Calle 3B" },
    ];
    await actions.target_mapping_set.execute({ action: "target_mapping_set", name: "Calle 3", allRegions: true, targets, rebuild: false });
    expect(sendCommandMock).toHaveBeenCalledWith("setCorridorTargetMappings", {
      corridorName: "Calle 3",
      regionIndex: 0,
      allRegions: true,
      baselineIndex: 0,
      targets,
      rebuild: false,
    });
  });

  it("alias keeps subassemblyName, allRegions and rebuild", () => {
    const targets = [{ parameterName: "Target Surface", targetType: "surface", targetName: "TN", subassemblyName: "Left" }];
    const resolved = alias("civil3d_corridor_target_mapping_set").resolveAction({
      corridorName: "Calle 3", targets, allRegions: true, rebuild: false,
    });
    expect(resolved.args).toMatchObject({ name: "Calle 3", targets, allRegions: true, rebuild: false });
  });
});

describe("civil3d_corridor regions and rebuild flag", () => {
  beforeEach(() => {
    sendCommandMock.mockReset();
    sendCommandMock.mockResolvedValue({});
  });

  it("region_edit accepts targetSurface alone and sends it", async () => {
    expect(actions.region_edit.inputSchema.safeParse({
      action: "region_edit", name: "C", regionIndex: 0, targetSurface: "Terreno Natural",
    }).success).toBe(true);
    await actions.region_edit.execute({
      action: "region_edit", name: "Calle 3", regionIndex: 1, assemblyName: "Calle 12 m", targetSurface: "Terreno Natural", rebuild: false,
    });
    expect(sendCommandMock).toHaveBeenCalledWith("editCorridorRegion", expect.objectContaining({
      corridorName: "Calle 3",
      regionIndex: 1,
      assemblyName: "Calle 12 m",
      targetSurface: "Terreno Natural",
      rebuild: false,
    }));
  });

  it("region_add sends frequencyOptions and rebuild", async () => {
    await actions.region_add.execute({
      action: "region_add",
      name: "Calle 3",
      assemblyName: "Calle 15 m",
      startStation: 0,
      endStation: 50,
      frequencyOptions: { atHorizontalGeometryPoints: true },
      rebuild: false,
    });
    expect(sendCommandMock).toHaveBeenCalledWith("addCorridorRegion", expect.objectContaining({
      frequencyOptions: { atHorizontalGeometryPoints: true },
      targetSurface: null,
      rebuild: false,
    }));
  });

  it("region_add alias no longer drops targetSurface", () => {
    const resolved = alias("civil3d_corridor_region_add").resolveAction({
      corridorName: "Calle 3", assemblyName: "A", startStation: 0, endStation: 10, targetSurface: "Terreno Natural",
    });
    expect(resolved.args).toMatchObject({ name: "Calle 3", targetSurface: "Terreno Natural" });
  });

  it("region_delete defaults rebuild to true", async () => {
    await actions.region_delete.execute({ action: "region_delete", name: "Calle 3", regionIndex: 2 });
    expect(sendCommandMock).toHaveBeenCalledWith("deleteCorridorRegion", {
      corridorName: "Calle 3", baselineIndex: 0, regionIndex: 2, rebuild: true,
    });
  });

  it("create rejects rebuild:false with corridorSurfaces and forwards styles", async () => {
    const base = { action: "create", name: "C", alignmentName: "A", profileName: "P", assemblyName: "X" };
    expect(actions.create.inputSchema.safeParse({ ...base, rebuild: false, corridorSurfaces: [{ name: "S" }] }).success).toBe(false);
    expect(actions.create.inputSchema.safeParse({ ...base, rebuild: false }).success).toBe(true);
    await actions.create.execute({ ...base, style: "Basic", codeSetStyle: "All Codes" });
    expect(sendCommandMock).toHaveBeenCalledWith("createCorridor", expect.objectContaining({
      style: "Basic", codeSetStyle: "All Codes", rebuild: true,
    }));
  });
});
