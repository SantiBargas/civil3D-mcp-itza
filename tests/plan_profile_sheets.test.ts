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

import { PLAN_PRODUCTION_DOMAIN_DEFINITION } from "../src/tools/domains/planProductionDomain.js";
import { WORKFLOW_DOMAIN_DEFINITION } from "../src/tools/domains/workflowDomain.js";
import { isApprovalRequired } from "../src/tools/approvalPolicy.js";
import { GENERATED_TOOL_CATALOG_ENTRIES } from "../src/tools/toolManifest.js";

const actions = PLAN_PRODUCTION_DOMAIN_DEFINITION.actions;

function approval(action: keyof typeof actions): boolean {
  const definition = actions[action];
  return isApprovalRequired({
    toolName: "civil3d_plan_production",
    action,
    capabilities: definition.capabilities,
    safeForRetry: definition.safeForRetry,
    requiresActiveDrawing: true,
  });
}

describe("plan/profile sheets and layouts", () => {
  beforeEach(() => {
    sendCommandMock.mockReset();
    sendCommandMock.mockResolvedValue({});
  });

  it("advertises the new actions and drops the plan_profile_sheet_create stub", () => {
    const plan = GENERATED_TOOL_CATALOG_ENTRIES.find((entry) => entry.toolName === "civil3d_plan_production");
    expect(plan!.operations).toEqual(expect.arrayContaining(["layout_get", "layout_title_block", "layout_viewport_add", "plan_profile_sheets_create"]));
    expect(plan!.operations).not.toContain("plan_profile_sheet_create");
    expect(Object.keys(actions)).not.toContain("plan_profile_sheet_create");
  });

  it("writes need approval; layout_get does not", () => {
    expect(approval("layout_title_block")).toBe(true);
    expect(approval("layout_viewport_add")).toBe(true);
    expect(approval("plan_profile_sheets_create")).toBe(true);
    expect(approval("layout_get")).toBe(false);
  });

  it("sends a whole plan/profile series in one createPlanProfileSheets command", async () => {
    const schema = actions.plan_profile_sheets_create.inputSchema;
    const args = schema.parse({
      action: "plan_profile_sheets_create",
      alignmentName: "Calle 3",
      scale: 1000,
      overlap: 10,
      templatePath: "C:\\plantillas\\ITZA-A3.dwt",
      plotStyleTable: "monochrome.ctb",
      planFrozenLayers: ["C-ROAD-ASSM"],
      titleBlock: { blockName: "ROTULO", attributes: { LAMINA: "{sheet}/{sheets}", PROGRESIVAS: "{startStation} a {endStation}" } },
    });
    await actions.plan_profile_sheets_create.execute(args);
    expect(sendCommandMock).toHaveBeenCalledTimes(1);
    expect(sendCommandMock).toHaveBeenCalledWith("createPlanProfileSheets", expect.objectContaining({
      alignmentName: "Calle 3",
      scale: 1000,
      overlap: 10,
      templatePath: "C:\\plantillas\\ITZA-A3.dwt",
      plotStyleTable: "monochrome.ctb",
      planFrozenLayers: ["C-ROAD-ASSM"],
      profileFrozenLayers: [],
      titleBlock: { blockName: "ROTULO", attributes: { LAMINA: "{sheet}/{sheets}", PROGRESIVAS: "{startStation} a {endStation}" } },
    }));
  });

  it("validates plan/profile input", () => {
    const schema = actions.plan_profile_sheets_create.inputSchema;
    expect(schema.safeParse({ action: "plan_profile_sheets_create", alignmentName: "C3" }).success).toBe(false);
    expect(schema.safeParse({ action: "plan_profile_sheets_create", alignmentName: "C3", scale: 0 }).success).toBe(false);
    expect(schema.safeParse({ action: "plan_profile_sheets_create", alignmentName: "C3", scale: 500, startStation: 200, endStation: 100 }).success).toBe(false);
    expect(schema.safeParse({ action: "plan_profile_sheets_create", alignmentName: "C3", scale: 500, maxSheets: 101 }).success).toBe(false);
    expect(schema.safeParse({ action: "plan_profile_sheets_create", alignmentName: "C3", scale: 500, includeProfile: false, profileViewName: "PV" }).success).toBe(false);
    expect(schema.safeParse({ action: "plan_profile_sheets_create", alignmentName: "C3", scale: 500, includeProfile: false }).success).toBe(true);
  });

  it("needs exactly one viewport target and maps it to addLayoutViewport", async () => {
    const schema = actions.layout_viewport_add.inputSchema;
    const base = { action: "layout_viewport_add", layoutName: "L1", x: 210, y: 160, width: 390, height: 230 };
    expect(schema.safeParse(base).success).toBe(false);
    expect(schema.safeParse({ ...base, handle: "1F2", alignmentName: "C3" }).success).toBe(false);
    expect(schema.safeParse({ ...base, handle: "1F2", startStation: 0 }).success).toBe(false);
    expect(schema.safeParse({ ...base, window: { minX: 10, minY: 0, maxX: 5, maxY: 10 } }).success).toBe(false);
    expect(schema.safeParse({ ...base, alignmentName: "C3", twistDegrees: 15 }).success).toBe(false);

    await actions.layout_viewport_add.execute(schema.parse({ ...base, alignmentName: "C3", startStation: 0, endStation: 300 }));
    expect(sendCommandMock).toHaveBeenCalledWith("addLayoutViewport", expect.objectContaining({
      layoutName: "L1",
      alignmentName: "C3",
      startStation: 0,
      endStation: 300,
      handle: undefined,
      scale: undefined,
      frozenLayers: [],
    }));
  });

  it("fills title block attributes through setLayoutTitleBlock", async () => {
    const schema = actions.layout_title_block.inputSchema;
    expect(schema.safeParse({ action: "layout_title_block", layoutName: "L1" }).success).toBe(false);
    expect(schema.safeParse({ action: "layout_title_block", layoutName: "L1", blockName: "ROTULO", scale: 0 }).success).toBe(false);
    await actions.layout_title_block.execute(schema.parse({ action: "layout_title_block", layoutName: "L1", blockName: "ROTULO", attributes: { OBRA: "Loteo" } }));
    expect(sendCommandMock).toHaveBeenCalledWith("setLayoutTitleBlock", expect.objectContaining({ layoutName: "L1", blockName: "ROTULO", attributes: { OBRA: "Loteo" } }));
  });

  it("passes the template and plot style of layout_create, and the overrides of sheet_publish_pdf", async () => {
    await actions.layout_create.execute(actions.layout_create.inputSchema.parse({
      action: "layout_create",
      layoutName: "L1",
      templatePath: "C:\\plantillas\\ITZA.dwt",
      templateLayout: "A3",
      plotStyleTable: "monochrome.ctb",
      viewports: [{ x: 210, y: 150, width: 390, height: 250, viewCenterX: 5000, viewCenterY: 6000, scale: 1000, twistDegrees: 30 }],
    }));
    expect(sendCommandMock).toHaveBeenLastCalledWith("createLayout", expect.objectContaining({
      templatePath: "C:\\plantillas\\ITZA.dwt",
      templateLayout: "A3",
      plotStyleTable: "monochrome.ctb",
      viewports: [expect.objectContaining({ twistDegrees: 30 })],
    }));

    await actions.sheet_publish_pdf.execute(actions.sheet_publish_pdf.inputSchema.parse({ action: "sheet_publish_pdf", layoutNames: ["L1"], outputPath: "C:\\out\\l.pdf", paperSize: "A3", plotStyleTable: "monochrome.ctb" }));
    expect(sendCommandMock).toHaveBeenLastCalledWith("publishSheetPdf", { layoutNames: ["L1"], outputPath: "C:\\out\\l.pdf", overwrite: false, paperSize: "A3", plotStyleTable: "monochrome.ctb" });
  });

  it("forwards overwrite in the publish workflow", async () => {
    const publish = WORKFLOW_DOMAIN_DEFINITION.actions.plan_production_publish;
    await publish.execute(publish.inputSchema.parse({ action: "plan_production_publish", outputPath: "C:\\out\\l.pdf", layoutNames: ["L1"], overwrite: true }));
    expect(sendCommandMock).toHaveBeenLastCalledWith("planProductionPublishWorkflow", expect.objectContaining({ overwrite: true, layoutNames: ["L1"] }));
  });
});
