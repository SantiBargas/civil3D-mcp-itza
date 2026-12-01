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

const {
  style_create: styleCreate,
  style_edit: styleEdit,
  style_import: styleImport,
  label_style_create: labelStyleCreate,
  label_style_edit: labelStyleEdit,
} = STANDARDS_DOMAIN_DEFINITION.actions;

function needsApproval(action: string, definition: { capabilities: Parameters<typeof isApprovalRequired>[0]["capabilities"]; safeForRetry: boolean }): boolean {
  return isApprovalRequired({ toolName: "civil3d_standards", action, capabilities: definition.capabilities, safeForRetry: definition.safeForRetry, requiresActiveDrawing: true });
}

describe("object and label style editing", () => {
  beforeEach(() => {
    sendCommandMock.mockReset();
    sendCommandMock.mockResolvedValue({});
  });

  it("requires approval for create, edit and import", () => {
    expect(needsApproval("style_create", styleCreate)).toBe(true);
    expect(needsApproval("style_edit", styleEdit)).toBe(true);
    expect(needsApproval("style_import", styleImport)).toBe(true);
  });

  it("copies a style and applies display edits in one createStyle command", async () => {
    const display = [
      { view: "plan", component: "MajorContour", color: 1, lineweight: 35, layer: "C-TOPO-MAYR" },
      { view: "plan", component: "Points,Triangles", visible: false },
    ];
    await styleCreate.execute(styleCreate.inputSchema.parse({
      action: "style_create",
      objectType: "surface",
      baseStyle: "Contours 1m and 5m (Background)",
      newName: "ITZA Curvas 1-5",
      display,
      createLayers: true,
    }));
    expect(sendCommandMock).toHaveBeenCalledTimes(1);
    expect(sendCommandMock).toHaveBeenCalledWith("createStyle", {
      objectType: "surface",
      baseStyle: "Contours 1m and 5m (Background)",
      newName: "ITZA Curvas 1-5",
      description: undefined,
      display,
      createLayers: true,
    });
  });

  it("rejects invalid colors, lineweights, views, names and empty edits", () => {
    const base = { action: "style_edit", objectType: "alignment", styleName: "ITZA Eje" };
    const parse = (display: unknown[]): boolean => styleEdit.inputSchema.safeParse({ ...base, display }).success;
    expect(parse([{ view: "plan", component: "Line", color: "ByLayer" }])).toBe(true);
    expect(parse([{ view: "plan", component: "Line", color: "255,128,0" }])).toBe(true);
    expect(parse([{ view: "plan", component: "Line", color: 300 }])).toBe(false);
    expect(parse([{ view: "plan", component: "Line", color: "rojo" }])).toBe(false);
    expect(parse([{ view: "plan", component: "Line", lineweight: 33 }])).toBe(false);
    expect(parse([{ view: "plan", component: "Line", lineweight: -1 }])).toBe(true);
    expect(parse([{ view: "elevation", component: "Line", visible: true }])).toBe(false);
    expect(parse([{ view: "plan", component: "Line" }])).toBe(false);
    expect(styleEdit.inputSchema.safeParse(base).success).toBe(false);
    expect(styleEdit.inputSchema.safeParse({ ...base, description: "Ejes ITZA" }).success).toBe(true);
    expect(styleCreate.inputSchema.safeParse({ action: "style_create", objectType: "profile", baseStyle: "Basic", newName: " ITZA" }).success).toBe(false);
    expect(styleCreate.inputSchema.safeParse({ action: "style_create", objectType: "label", baseStyle: "Basic", newName: "ITZA" }).success).toBe(false);
  });

  it("edits in place with editStyle and defaults createLayers to false", async () => {
    await styleEdit.execute(styleEdit.inputSchema.parse({
      action: "style_edit",
      objectType: "corridor",
      styleName: "Basic",
      display: [{ view: "plan", component: "*", visible: false }],
    }));
    expect(sendCommandMock).toHaveBeenCalledWith("editStyle", {
      objectType: "corridor",
      styleName: "Basic",
      description: undefined,
      display: [{ view: "plan", component: "*", visible: false }],
      createLayers: false,
    });
  });

  it("imports object or label styles from a dwg, never both at once", async () => {
    const parse = (args: Record<string, unknown>): boolean => styleImport.inputSchema.safeParse({ action: "style_import", sourcePath: "C:/ITZA/estilos.dwt", styleNames: ["ITZA Lote"], ...args }).success;
    expect(parse({ kind: "parcel_area" })).toBe(true);
    expect(parse({ objectType: "surface" })).toBe(true);
    expect(parse({})).toBe(false);
    expect(parse({ kind: "parcel_area", objectType: "surface" })).toBe(false);
    expect(styleImport.inputSchema.safeParse({ action: "style_import", sourcePath: "C:/ITZA/estilos.txt", objectType: "surface", styleNames: ["X"] }).success).toBe(false);
    expect(styleImport.inputSchema.safeParse({ action: "style_import", sourcePath: "C:/ITZA/estilos.dwg", objectType: "surface", styleNames: [] }).success).toBe(false);

    await styleImport.execute(styleImport.inputSchema.parse({ action: "style_import", sourcePath: "C:/ITZA/estilos.dwt", kind: "surface_contour", styleNames: ["ITZA Curva"] }));
    expect(sendCommandMock).toHaveBeenCalledWith("importStyles", {
      sourcePath: "C:/ITZA/estilos.dwt",
      objectType: undefined,
      kind: "surface_contour",
      styleNames: ["ITZA Curva"],
      conflict: "skip",
    });
  });

  it("adds, removes and recolors label style components and sets layer and text style", async () => {
    expect(labelStyleEdit.inputSchema.safeParse({ action: "label_style_edit", kind: "pipe", styleName: "X" }).success).toBe(false);
    expect(labelStyleEdit.inputSchema.safeParse({ action: "label_style_edit", kind: "pipe", styleName: "X", layer: "C-ETIQ" }).success).toBe(true);
    expect(labelStyleEdit.inputSchema.safeParse({ action: "label_style_edit", kind: "pipe", styleName: "X", addComponents: [{ name: "T", type: "hatch" }] }).success).toBe(false);

    const args = {
      action: "label_style_edit",
      kind: "alignment_major_station",
      styleName: "ITZA Progresiva",
      addComponents: [{ name: "Prog", type: "text" }],
      removeComponents: ["Station"],
      components: [{ name: "Prog", contents: "<[Station Value(Um|FS|P0|RN|AP|Sn|TP|B3|EN|W0|OF)]>", color: 7, lineweight: 18 }],
      layer: "C-ETIQ-EJE",
      textStyle: "ITZA",
    };
    await labelStyleEdit.execute(labelStyleEdit.inputSchema.parse(args));
    const { action: _action, ...sent } = args;
    expect(sendCommandMock).toHaveBeenCalledWith("editLabelStyle", sent);

    await labelStyleCreate.execute(labelStyleCreate.inputSchema.parse({ action: "label_style_create", kind: "surface_spot_elevation", baseStyle: "Standard", newName: "ITZA Cota", textStyle: "ITZA" }));
    expect(sendCommandMock).toHaveBeenLastCalledWith("createLabelStyle", expect.objectContaining({ kind: "surface_spot_elevation", newName: "ITZA Cota", textStyle: "ITZA", components: [] }));
  });
});
