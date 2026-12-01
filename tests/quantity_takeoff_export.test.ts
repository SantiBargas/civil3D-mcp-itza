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

import { QUANTITY_TAKEOFF_DOMAIN_DEFINITION, buildQtyExportToCsvPayload } from "../src/tools/domains/quantityTakeoffDomain.js";

const exportToCsv = QUANTITY_TAKEOFF_DOMAIN_DEFINITION.actions.export_to_csv;

describe("civil3d_quantity_takeoff export_to_csv", () => {
  beforeEach(() => {
    sendCommandMock.mockReset();
    sendCommandMock.mockResolvedValue({ rowsWritten: 1 });
  });

  it("maps the TS flags to the keys QtyExportToCsvAsync reads", async () => {
    const args = exportToCsv.inputSchema.parse({
      action: "export_to_csv",
      outputPath: "C:\\tmp\\qto.csv",
      includeAlignmentLengths: false,
      includeSurfaceVolumes: true,
      includePipeNetworks: true,
      includeParcelAreas: true,
      includePointGroups: true,
      filterNames: ["EG"],
    });
    await exportToCsv.execute(args, {} as never);

    expect(sendCommandMock).toHaveBeenCalledWith("qtyExportToCsv", {
      outputPath: "C:\\tmp\\qto.csv",
      overwrite: false,
      includeAlignments: false,
      includeSurfaces: true,
      includePipeNetworks: true,
      includeParcelAreas: true,
      includePointGroups: true,
      filterNames: ["EG"],
    });
  });

  it("keeps the plugin default (alignments only) when no section flag is given", () => {
    const payload = buildQtyExportToCsvPayload({ action: "export_to_csv", outputPath: "a.csv" });
    expect(payload).toMatchObject({ includeAlignments: true, includeSurfaces: false, includePipeNetworks: false, includeParcelAreas: false, includePointGroups: false });
  });

  it("does not add alignments when another section is requested", () => {
    const payload = buildQtyExportToCsvPayload({ action: "export_to_csv", outputPath: "a.csv", includeParcelAreas: true });
    expect(payload).toMatchObject({ includeAlignments: false, includeParcelAreas: true });
  });

  it("never sends keys the plugin ignores", () => {
    const payload = buildQtyExportToCsvPayload({ action: "export_to_csv", outputPath: "a.csv", includeSurfaceVolumes: true });
    expect(Object.keys(payload).sort()).toEqual(["filterNames", "includeAlignments", "includeParcelAreas", "includePipeNetworks", "includePointGroups", "includeSurfaces", "outputPath", "overwrite"]);
  });

  it("rejects corridor volumes and pressure networks instead of silently dropping them", () => {
    expect(() => buildQtyExportToCsvPayload({ action: "export_to_csv", outputPath: "a.csv", includeCorridorVolumes: true })).toThrow(/includeCorridorVolumes/);
    expect(() => buildQtyExportToCsvPayload({ action: "export_to_csv", outputPath: "a.csv", includePressureNetworks: true })).toThrow(/includePressureNetworks/);
  });
});
