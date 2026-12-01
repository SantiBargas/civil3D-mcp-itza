import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { afterAll, beforeEach, describe, expect, it, vi } from "vitest";

const { sendCommandMock } = vi.hoisted(() => ({
  sendCommandMock: vi.fn(),
}));

vi.mock("../src/utils/ConnectionManager.js", () => ({
  withApplicationConnection: async <T>(
    operation: (client: { sendCommand: typeof sendCommandMock }) => Promise<T>,
  ) => await operation({ sendCommand: sendCommandMock }),
}));

import { ASSEMBLY_DOMAIN_DEFINITION, validateSubassemblyRequest } from "../src/tools/domains/assemblyDomain.js";
import { SECTION_DOMAIN_DEFINITION } from "../src/tools/domains/sectionDomain.js";
import type { SubassemblyCatalog } from "../src/tools/subassemblyCatalog.js";

const catalog: SubassemblyCatalog = {
  directory: "fixture",
  version: "2026",
  subassemblies: [
    {
      className: "Subassembly.Channel",
      catalog: "ChannelAndTrenchPipe",
      hasSide: false,
      parameters: [
        { key: "Depth", type: "Double", default: 2 },
        { key: "BottomWidth", type: "Double", default: 2 },
      ],
    },
    {
      className: "Subassembly.BasicLane",
      catalog: "Basic",
      hasSide: true,
      parameters: [
        { key: "Side", type: "Long", default: 0, enum: { Right: 0, Left: 1 } },
        { key: "Width", type: "Double", default: 3.6 },
      ],
    },
  ],
};

const assembly = ASSEMBLY_DOMAIN_DEFINITION.actions;
const section = SECTION_DOMAIN_DEFINITION.actions;

describe("assembly create_subassembly validation against the catalog", () => {
  it("normalizes the short class name and defaults centered subassemblies to side None", () => {
    expect(validateSubassemblyRequest(catalog, "channel", undefined, { Depth: 1.5 }))
      .toEqual({ subassemblyType: "Subassembly.Channel", side: "None" });
    expect(validateSubassemblyRequest(catalog, "Subassembly.BasicLane", "Both", { width: 3 }))
      .toEqual({ subassemblyType: "Subassembly.BasicLane", side: "Both" });
  });

  it("rejects Both on a centered class, a missing side on a sided class and Side inside parameters", () => {
    expect(() => validateSubassemblyRequest(catalog, "Subassembly.Channel", "Both", {})).toThrow(/centered/);
    expect(() => validateSubassemblyRequest(catalog, "Subassembly.BasicLane", undefined, {})).toThrow(/has a Side/);
    expect(() => validateSubassemblyRequest(catalog, "Subassembly.BasicLane", "Left", { Side: 1 })).toThrow(/side argument/);
    expect(() => validateSubassemblyRequest(null, "Subassembly.X", "Left", { side: 0 })).toThrow(/side argument/);
  });

  it("rejects unknown classes with suggestions and unknown parameter keys with the valid list", () => {
    expect(() => validateSubassemblyRequest(catalog, "Chanel", "None", {})).toThrow(/Did you mean: Subassembly\.Channel/);
    expect(() => validateSubassemblyRequest(catalog, "Subassembly.Channel", undefined, { Width: 1 })).toThrow(/Valid keys: Depth, BottomWidth/);
  });

  it("passes the request through when no catalog is readable but still requires side", () => {
    expect(validateSubassemblyRequest(null, "Subassembly.Custom", "Right", { A: 1 }))
      .toEqual({ subassemblyType: "Subassembly.Custom", side: "Right" });
    expect(() => validateSubassemblyRequest(null, "Subassembly.Custom", undefined, {})).toThrow(/side is required/);
  });
});

describe("assembly schemas and aliases", () => {
  beforeEach(() => {
    sendCommandMock.mockReset();
    sendCommandMock.mockResolvedValue({});
  });

  it("get and delete accept assemblyName as an alias of name", async () => {
    expect(assembly.get.inputSchema.safeParse({ action: "get" }).success).toBe(false);
    await assembly.get.execute({ action: "get", assemblyName: "Canal" });
    await assembly.delete.execute({ action: "delete", assemblyName: "Canal" });
    expect(sendCommandMock).toHaveBeenNthCalledWith(1, "getAssembly", { name: "Canal" });
    expect(sendCommandMock).toHaveBeenNthCalledWith(2, "deleteAssembly", { name: "Canal" });
  });

  it("edit rejects name and needs exactly one of parameters / delete", () => {
    const base = { action: "edit", assemblyName: "A", subassemblyName: "S" };
    expect(assembly.edit.inputSchema.safeParse({ ...base, parameters: { Width: 3 } }).success).toBe(true);
    expect(assembly.edit.inputSchema.safeParse({ ...base, delete: true }).success).toBe(true);
    expect(assembly.edit.inputSchema.safeParse(base).success).toBe(false);
    expect(assembly.edit.inputSchema.safeParse({ ...base, delete: true, parameters: { Width: 3 } }).success).toBe(false);
    expect(assembly.edit.inputSchema.safeParse({ ...base, name: "S", delete: true }).success).toBe(false);
  });

  it("keeps plugin fields and any side value in get responses", () => {
    const parsed = assembly.get.responseSchema!.parse({
      name: "A", handle: "1", style: null, usedByCorridors: [], type: "Other", subassemblyCount: 1,
      subassemblies: [{ name: "S", handle: "2", side: "none", className: "Subassembly.Channel", parameters: {} }],
    });
    expect(parsed).toMatchObject({ type: "Other", subassemblyCount: 1, subassemblies: [{ handle: "2" }] });
  });

  it("civil3d_subassembly_create forwards the subassemblyName alias", () => {
    const exposure = ASSEMBLY_DOMAIN_DEFINITION.exposures.find((e) => e.toolName === "civil3d_subassembly_create")!;
    expect(exposure.resolveAction({ assemblyName: "A", subassemblyType: "T", subassemblyName: "Canal" }).args.subassemblyName).toBe("Canal");
  });
});

describe("assembly catalog actions", () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "atc-domain-"));
  const previous = process.env.CIVIL3D_ROAD_CATALOG_DIR;
  fs.writeFileSync(path.join(dir, "C3D Metric ChannelAndTrenchPipe Subassembly Catalog.atc"),
    "<Tools><Tool><Data><DotNetClass>Subassembly.Channel</DotNetClass><Params><Depth DataType=\"Double\">2.0</Depth></Params></Data></Tool></Tools>");
  process.env.CIVIL3D_ROAD_CATALOG_DIR = dir;
  afterAll(() => {
    if (previous === undefined) delete process.env.CIVIL3D_ROAD_CATALOG_DIR;
    else process.env.CIVIL3D_ROAD_CATALOG_DIR = previous;
    fs.rmSync(dir, { recursive: true, force: true });
  });

  it("lists and gets classes from the configured folder without a drawing", async () => {
    expect(assembly.catalog_list.requiresActiveDrawing).toBe(false);
    expect(await assembly.catalog_list.execute({ action: "catalog_list" })).toMatchObject({
      directory: dir,
      count: 1,
      catalogs: [{ name: "ChannelAndTrenchPipe", subassemblies: ["Subassembly.Channel"] }],
      withoutSide: ["Subassembly.Channel"],
    });
    expect(await assembly.catalog_get.execute({ action: "catalog_get", subassemblyType: "Channel" })).toMatchObject({
      className: "Subassembly.Channel",
      parameters: [{ key: "Depth", type: "Double", default: 2 }],
    });
    await expect(assembly.catalog_get.execute({ action: "catalog_get", subassemblyType: "Nope" })).rejects.toThrow(/not found/);
    expect(sendCommandMock).not.toHaveBeenCalled();
  });
});

describe("section parameter mapping", () => {
  beforeEach(() => {
    sendCommandMock.mockReset();
    sendCommandMock.mockResolvedValue({});
  });

  const view = {
    alignmentName: "Canal",
    sampleLineGroupName: "SL",
    insertionPoint: [100, 200] as [number, number],
    leftOffset: 20,
    rightOffset: 20,
  };

  it("view_create accepts symmetric offsets and sends them with production placement fields", async () => {
    expect(section.view_create.inputSchema.safeParse({ action: "view_create", ...view }).success).toBe(true);
    expect(section.view_create.inputSchema.safeParse({ action: "view_create", ...view, leftOffset: -20 }).success).toBe(true);
    expect(section.view_create.inputSchema.safeParse({ action: "view_create", ...view, rightOffset: undefined }).success).toBe(false);
    expect(section.view_create.inputSchema.safeParse({ action: "view_create", ...view, sheetTemplate: "x.dwt" }).success).toBe(false);

    await section.view_create.execute({ action: "view_create", ...view, style: "ITZA" });
    expect(sendCommandMock).toHaveBeenCalledWith("createSectionViews", {
      alignmentName: "Canal",
      sampleLineGroupName: "SL",
      insertionX: 100,
      insertionY: 200,
      style: "ITZA",
      bandSetStyle: null,
      plotStyle: null,
      leftOffset: 20,
      rightOffset: 20,
      stationStart: null,
      stationEnd: null,
      sheetTemplate: null,
      layoutName: null,
    });
  });

  it("view_group_create is an alias with the same options", async () => {
    await section.view_group_create.execute({ action: "view_group_create", ...view, plotStyle: "P" });
    expect(sendCommandMock).toHaveBeenCalledWith("createSectionViewGroup", expect.objectContaining({ leftOffset: 20, plotStyle: "P" }));
  });

  it("get_section_data takes several stations or none", async () => {
    const base = { action: "get_section_data", alignmentName: "Canal", sampleLineGroupName: "SL" };
    expect(section.get_section_data.inputSchema.safeParse(base).success).toBe(true);
    await section.get_section_data.execute({ ...base, stations: [0, 20] });
    expect(sendCommandMock).toHaveBeenCalledWith("getSectionData", {
      alignmentName: "Canal", sampleLineGroupName: "SL", station: null, stations: [0, 20], tolerance: null, surfaces: null,
      maxSections: null, startIndex: null,
    });
    expect(section.get_section_data.inputSchema.safeParse({ ...base, maxSections: 101 }).success).toBe(false);
  });

  it("create_sample_lines validates widths and makes surfaces optional", () => {
    const base = { action: "create_sample_lines", alignmentName: "Canal", groupName: "SL", interval: 20, leftWidth: 20, rightWidth: 20 };
    expect(section.create_sample_lines.inputSchema.safeParse(base).success).toBe(true);
    expect(section.create_sample_lines.inputSchema.safeParse({ ...base, leftWidth: 0 }).success).toBe(false);
    expect(section.create_sample_lines.inputSchema.safeParse({ ...base, interval: -5 }).success).toBe(false);
  });

  it("view_update_style filters by stations instead of applyToAll", async () => {
    await section.view_update_style.execute({ action: "view_update_style", alignmentName: "Canal", sampleLineGroupName: "SL", style: "S", stations: [20] });
    expect(sendCommandMock).toHaveBeenCalledWith("updateSectionViewStyles", {
      alignmentName: "Canal", sampleLineGroupName: "SL", style: "S", bandSetStyle: null, stations: [20],
    });
  });

  it("material_list_create defaults to Earthwork and material_volumes maps the list name", async () => {
    await section.material_list_create.execute({
      action: "material_list_create", alignmentName: "Canal", sampleLineGroupName: "SL", baseSurface: "TN", compareSurface: "Canal - Datum",
    });
    await section.material_volumes.execute({ action: "material_volumes", alignmentName: "Canal", sampleLineGroupName: "SL" });
    expect(sendCommandMock).toHaveBeenNthCalledWith(1, "createSectionMaterialList", {
      alignmentName: "Canal", sampleLineGroupName: "SL", listName: null, materialName: null,
      baseSurface: "TN", compareSurface: "Canal - Datum", quantityType: "Earthwork",
    });
    expect(sendCommandMock).toHaveBeenNthCalledWith(2, "getSectionMaterialVolumes", {
      alignmentName: "Canal", sampleLineGroupName: "SL", listName: null,
    });
  });
});
