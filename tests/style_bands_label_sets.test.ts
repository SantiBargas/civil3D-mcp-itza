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

import { STANDARDS_DOMAIN_DEFINITION } from "../src/tools/domains/standardsDomain.js";
import { isApprovalRequired } from "../src/tools/approvalPolicy.js";

const actions = STANDARDS_DOMAIN_DEFINITION.actions;

function action(name: string): (typeof actions)[string] {
  const definition = actions[name];
  if (!definition) throw new Error(`missing action ${name}`);
  return definition;
}

function accepts(name: string, args: Record<string, unknown>): boolean {
  return action(name).inputSchema.safeParse({ action: name, ...args }).success;
}

async function run(name: string, args: Record<string, unknown>): Promise<void> {
  const definition = action(name);
  await definition.execute(definition.inputSchema.parse({ action: name, ...args }));
}

describe("band styles, band sets and label sets", () => {
  beforeEach(() => {
    sendCommandMock.mockReset();
    sendCommandMock.mockResolvedValue({});
  });

  it("requires approval for every write and none for the reads", () => {
    const needs = (name: string): boolean => {
      const definition = action(name);
      return isApprovalRequired({ toolName: "civil3d_standards", action: name, capabilities: definition.capabilities, safeForRetry: definition.safeForRetry, requiresActiveDrawing: true });
    };
    for (const name of ["band_style_create", "band_style_edit", "band_set_create", "band_set_edit", "label_set_create", "label_set_edit", "label_set_apply"]) {
      expect(needs(name), name).toBe(true);
    }
    for (const name of ["band_style_get", "band_set_get", "label_set_get"]) {
      expect(needs(name), name).toBe(false);
    }
    const exposure = STANDARDS_DOMAIN_DEFINITION.exposures.find((candidate) => candidate.toolName === "civil3d_standards");
    expect(exposure?.supportedActions).toEqual(expect.arrayContaining(["band_style_edit", "band_set_create", "label_set_apply"]));
  });

  it("edits a band style: title, height, labels in castellano and decimal comma", async () => {
    await run("band_style_edit", {
      bandType: "profile_data",
      styleName: "ITZA Cotas",
      title: "COTA TERRENO",
      bandHeight: 15,
      decimalSeparator: "comma",
      labels: [{ slot: "major_station", components: [{ name: "Elevation", contents: "<[Profile1 Elevation(Um|P2|RN|AC|Sn|OF|AP)]>" }] }],
    });
    expect(sendCommandMock).toHaveBeenCalledWith("editBandStyle", expect.objectContaining({
      bandType: "profile_data",
      styleName: "ITZA Cotas",
      title: "COTA TERRENO",
      bandHeight: 15,
      decimalSeparator: "comma",
      display: [],
      createLayers: false,
      labels: [{ slot: "major_station", components: [{ name: "Elevation", contents: "<[Profile1 Elevation(Um|P2|RN|AC|Sn|OF|AP)]>" }] }],
    }));
  });

  it("validates band style input", () => {
    expect(accepts("band_style_edit", { bandType: "profile_data", styleName: "X" })).toBe(false);
    expect(accepts("band_style_edit", { bandType: "cant", styleName: "X", title: "A" })).toBe(false);
    expect(accepts("band_style_edit", { bandType: "profile_data", styleName: "X", decimalSeparator: "dot" })).toBe(false);
    expect(accepts("band_style_edit", { bandType: "profile_data", styleName: "X", bandHeight: 0 })).toBe(false);
    expect(accepts("band_style_edit", { bandType: "profile_data", styleName: "X", labels: [{ slot: "title" }] })).toBe(false);
    expect(accepts("band_style_edit", { bandType: "section_data", styleName: "X", titleLocation: "center" })).toBe(true);
    expect(accepts("band_style_create", { bandType: "vertical_geometry", baseStyle: "Basic", newName: "ITZA Geometría" })).toBe(true);
    expect(accepts("band_style_create", { bandType: "vertical_geometry", baseStyle: "Basic", newName: " ITZA" })).toBe(false);
  });

  it("builds band sets per view type and rejects bands from the other view", async () => {
    expect(accepts("band_set_create", { viewType: "profile", newName: "ITZA", bottom: [{ bandType: "section_data", bandStyle: "X" }] })).toBe(false);
    expect(accepts("band_set_create", { viewType: "section", newName: "ITZA", bottom: [{ bandType: "section_data", bandStyle: "X" }] })).toBe(true);
    expect(accepts("band_set_create", { viewType: "profile", newName: "ITZA", top: [{ bandType: "profile_data", bandStyle: "X", majorInterval: 0 }] })).toBe(false);
    expect(accepts("band_set_edit", { viewType: "profile", name: "ITZA" })).toBe(false);

    const bottom = [
      { bandType: "profile_data", bandStyle: "ITZA Cotas", majorInterval: 20, minorInterval: 10 },
      { bandType: "vertical_geometry", bandStyle: "ITZA Geometría", gap: 0 },
    ];
    await run("band_set_create", { viewType: "profile", newName: "ITZA Perfil", baseSet: "Basic", bottom });
    expect(sendCommandMock).toHaveBeenCalledWith("createBandSet", {
      viewType: "profile",
      newName: "ITZA Perfil",
      baseSet: "Basic",
      description: undefined,
      matchIncrementToGridIntervals: undefined,
      top: undefined,
      bottom,
    });

    await run("band_set_edit", { viewType: "profile", name: "ITZA Perfil", itemEdits: [{ location: "bottom", index: 0, majorInterval: 50 }] });
    expect(sendCommandMock).toHaveBeenLastCalledWith("editBandSet", expect.objectContaining({
      name: "ITZA Perfil",
      itemEdits: [{ location: "bottom", index: 0, majorInterval: 50 }],
    }));
  });

  it("validates label set items per set type", () => {
    const create = (setType: string, items: unknown[]): boolean => accepts("label_set_create", { setType, newName: "ITZA", items });
    expect(accepts("label_set_create", { setType: "alignment", newName: "ITZA" })).toBe(false);
    expect(accepts("label_set_create", { setType: "alignment", newName: "ITZA", baseSet: "All Labels" })).toBe(true);
    expect(create("alignment", [{ type: "major_station", labelStyle: "A", increment: 100 }, { type: "minor_station", labelStyle: "B", increment: 20 }])).toBe(true);
    expect(create("alignment", [{ type: "minor_station", labelStyle: "B" }, { type: "major_station", labelStyle: "A" }])).toBe(false);
    expect(create("alignment", [{ type: "line", labelStyle: "A" }])).toBe(false);
    expect(create("profile", [{ type: "line", labelStyle: "A" }, { type: "crest_curve", labelStyle: "C" }])).toBe(true);
    expect(create("alignment", [{ type: "major_station", labelStyle: "A", weeding: 2 }])).toBe(false);
    expect(create("profile", [{ type: "grade_break", labelStyle: "A", increment: 10 }])).toBe(false);
    expect(create("profile", [{ type: "major_station", labelStyle: "A", increment: -5 }])).toBe(false);
    expect(accepts("label_set_edit", { setType: "profile", name: "X", items: [], itemEdits: [] })).toBe(false);
    expect(accepts("label_set_edit", { setType: "profile", name: "X" })).toBe(false);
    expect(accepts("label_set_edit", { setType: "profile", name: "X", itemEdits: [{ index: 0, increment: 50 }] })).toBe(true);
  });

  it("maps label set create and apply", async () => {
    const items = [
      { type: "major_station", labelStyle: "ITZA Progresiva", increment: 100 },
      { type: "minor_station", labelStyle: "ITZA Tick", increment: 20 },
      { type: "geometry_point", labelStyle: "ITZA PC-PT", geometryPoints: ["TanCurve", "CurveTan"] },
    ];
    await run("label_set_create", { setType: "alignment", newName: "ITZA Eje", items });
    expect(sendCommandMock).toHaveBeenCalledWith("createLabelSet", {
      setType: "alignment",
      newName: "ITZA Eje",
      baseSet: undefined,
      description: undefined,
      items,
    });

    expect(accepts("label_set_apply", { setType: "profile", name: "ITZA Rasante", alignmentName: "Calle 3" })).toBe(false);
    await run("label_set_apply", { setType: "profile", name: "ITZA Rasante", alignmentName: "Calle 3", profileName: "Rasante", profileViewName: "PV-1" });
    expect(sendCommandMock).toHaveBeenLastCalledWith("applyLabelSet", {
      setType: "profile",
      name: "ITZA Rasante",
      alignmentName: "Calle 3",
      profileName: "Rasante",
      profileViewName: "PV-1",
      replaceExisting: true,
    });
  });

  it("edits dragged state, leader, borders and decimal separator of label styles", async () => {
    expect(accepts("label_style_edit", { kind: "parcel_area", styleName: "X", draggedState: {} })).toBe(false);
    expect(accepts("label_style_edit", { kind: "parcel_area", styleName: "X", leader: { shape: "curvy" } })).toBe(false);
    expect(accepts("label_style_edit", { kind: "parcel_area", styleName: "X", decimalSeparator: "comma" })).toBe(true);
    expect(accepts("label_style_edit", { kind: "parcel_area", styleName: "X", components: [{ name: "T", border: { type: "hexagon" } }] })).toBe(false);

    const draggedState = { displayAs: "composed", textHeight: 2.5, borderVisible: true, leaderAttachment: "middle" };
    const leader = { visible: true, color: 1, shape: "spline", arrowheadSize: 1.5 };
    const components = [{ name: "Area", border: { visible: true, type: "rounded_rectangular", backgroundMask: true } }];
    await run("label_style_edit", { kind: "parcel_area", styleName: "ITZA Lote", draggedState, leader, components, decimalSeparator: "comma" });
    expect(sendCommandMock).toHaveBeenCalledWith("editLabelStyle", expect.objectContaining({
      kind: "parcel_area",
      styleName: "ITZA Lote",
      components,
      draggedState,
      leader,
      decimalSeparator: "comma",
    }));
  });

  it("returns only changes by default from style_create/style_edit and accepts the new object types", async () => {
    await run("style_edit", { objectType: "band_profile_data", styleName: "ITZA Cotas", display: [{ view: "plan", component: "MajorTicks", color: 1 }], detail: true });
    expect(sendCommandMock).toHaveBeenCalledWith("editStyle", expect.objectContaining({ objectType: "band_profile_data", detail: true }));
    for (const objectType of ["alignment_label_set", "profile_label_set", "profile_view_band_set", "section_view_band_set", "band_section_segment"]) {
      expect(accepts("style_list", { objectType }), objectType).toBe(true);
      expect(accepts("style_import", { sourcePath: "C:/ITZA/estilos.dwt", objectType, styleNames: ["ITZA"] }), objectType).toBe(true);
    }
  });
});
