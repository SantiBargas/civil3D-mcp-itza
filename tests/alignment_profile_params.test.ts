import { beforeEach, describe, expect, it, vi } from "vitest";

const { sendCommandMock } = vi.hoisted(() => ({
  sendCommandMock: vi.fn(),
}));

vi.mock("../src/utils/ConnectionManager.js", () => ({
  withApplicationConnection: async <T>(
    operation: (client: { sendCommand: typeof sendCommandMock }) => Promise<T>,
  ) => await operation({ sendCommand: sendCommandMock }),
}));

import { PROFILE_DOMAIN_DEFINITION } from "../src/tools/domains/profileDomain.js";
import { ALIGNMENT_DOMAIN_DEFINITION } from "../src/tools/domains/alignmentDomain.js";
import { GENERATED_TOOL_CATALOG_ENTRIES } from "../src/tools/toolManifest.js";

const profile = PROFILE_DOMAIN_DEFINITION.actions;
const alignment = ALIGNMENT_DOMAIN_DEFINITION.actions;

function lastCall(): [string, Record<string, unknown>] {
  return sendCommandMock.mock.calls.at(-1) as [string, Record<string, unknown>];
}

describe("civil3d_profile parameter mapping", () => {
  beforeEach(() => {
    sendCommandMock.mockReset();
    sendCommandMock.mockResolvedValue({});
  });

  it("sends PVIs with curveLength or k for create_layout", async () => {
    const args = {
      action: "create_layout",
      alignmentName: "Eje",
      profileName: "Rasante",
      pvis: [
        { station: 0, elevation: 100 },
        { station: 100, elevation: 102, curveLength: 40 },
        { station: 200, elevation: 101, k: 12 },
        { station: 300, elevation: 101.5 },
      ],
    };
    expect(profile.create_layout.inputSchema.safeParse(args).success).toBe(true);
    await profile.create_layout.execute(args);
    expect(lastCall()).toEqual(["createLayoutProfile", expect.objectContaining({ pvis: args.pvis })]);
  });

  it("keeps create_layout without curves working and rejects curveLength + k on one PVI", async () => {
    const base = { action: "create_layout", alignmentName: "Eje", profileName: "R" };
    await profile.create_layout.execute(base);
    expect(lastCall()[1].pvis).toEqual([]);
    expect(profile.create_layout.inputSchema.safeParse({
      ...base,
      pvis: [{ station: 10, elevation: 1, curveLength: 20, k: 5 }],
    }).success).toBe(false);
  });

  it("rejects a zero or negative sampling interval", () => {
    const base = { action: "sample_elevations", alignmentName: "Eje", profileName: "R" };
    expect(profile.sample_elevations.inputSchema.safeParse({ ...base, interval: 0 }).success).toBe(false);
    expect(profile.sample_elevations.inputSchema.safeParse({ ...base, interval: -5 }).success).toBe(false);
    expect(profile.sample_elevations.inputSchema.safeParse({ ...base, interval: 10 }).success).toBe(true);
  });

  it("sends the PVI tolerance for delete_pvi", async () => {
    await profile.delete_pvi.execute({ action: "delete_pvi", alignmentName: "Eje", profileName: "R", station: 150, tolerance: 0.5 });
    expect(lastCall()).toEqual(["profileDeletePvi", expect.objectContaining({ station: 150, tolerance: 0.5 })]);
  });

  it("requires exactly one of length or k for add_curve", async () => {
    const base = { action: "add_curve", alignmentName: "Eje", profileName: "R", pviStation: 100 };
    expect(profile.add_curve.inputSchema.safeParse(base).success).toBe(false);
    expect(profile.add_curve.inputSchema.safeParse({ ...base, length: 40, k: 10 }).success).toBe(false);
    const parsed = profile.add_curve.inputSchema.parse({ ...base, k: 10 });
    await profile.add_curve.execute(parsed);
    expect(lastCall()).toEqual(["profileAddCurve", expect.objectContaining({ k: 10, length: undefined })]);
  });

  it("sends explicit K minimums for check_k_values and allows omitting designSpeed then", async () => {
    const base = { action: "check_k_values", alignmentName: "Eje", profileName: "R" };
    expect(profile.check_k_values.inputSchema.safeParse(base).success).toBe(false);
    expect(profile.check_k_values.inputSchema.safeParse({ ...base, kCrestMin: 20 }).success).toBe(false);
    await profile.check_k_values.execute({ ...base, kCrestMin: 20, kSagMin: 25 });
    expect(lastCall()).toEqual(["profileCheckKValues", expect.objectContaining({ kCrestMin: 20, kSagMin: 25 })]);
  });

  it("accepts bandSetName as an alias of bandSet in view_create and sends ranges and band profiles", async () => {
    const args = {
      action: "view_create",
      alignmentName: "Eje",
      profileViewName: "PV",
      bandSetName: "Guitarra ITZA",
      stationStart: 0,
      stationEnd: 250,
      elevationMin: 95,
      elevationMax: 110,
      bandProfiles: { profile1: "TN", profile2: "Rasante" },
    };
    expect(profile.view_create.inputSchema.safeParse(args).success).toBe(true);
    await profile.view_create.execute(args);
    expect(lastCall()).toEqual(["profileViewCreate", expect.objectContaining({
      bandSet: "Guitarra ITZA",
      stationStart: 0,
      stationEnd: 250,
      elevationMin: 95,
      elevationMax: 110,
      bandProfiles: { profile1: "TN", profile2: "Rasante" },
    })]);
    expect(profile.view_create.inputSchema.safeParse({ ...args, bandSet: "Otro" }).success).toBe(false);
  });

  it("lets view_band_set change only the band profiles", async () => {
    const args = { action: "view_band_set", profileViewName: "PV", bandProfiles: { profile1: "TN" } };
    expect(profile.view_band_set.inputSchema.safeParse(args).success).toBe(true);
    expect(profile.view_band_set.inputSchema.safeParse({ action: "view_band_set", profileViewName: "PV" }).success).toBe(false);
    await profile.view_band_set.execute(args);
    expect(lastCall()).toEqual(["profileViewBandSet", { profileViewName: "PV", bandSetName: undefined, bandProfiles: { profile1: "TN" } }]);
  });

  it("maps edit_pvi and needs at least one change", async () => {
    const base = { action: "edit_pvi", alignmentName: "Eje", profileName: "R", station: 100 };
    expect(profile.edit_pvi.inputSchema.safeParse(base).success).toBe(false);
    await profile.edit_pvi.execute({ ...base, elevation: 101.2, k: 15 });
    expect(lastCall()).toEqual(["profileEditPvi", expect.objectContaining({ station: 100, elevation: 101.2, k: 15 })]);
  });

  it("sends offset for create_from_surface and force for delete", async () => {
    await profile.create_from_surface.execute({ action: "create_from_surface", alignmentName: "Eje", profileName: "TN izq", surfaceName: "TN", offset: -7.5 });
    expect(lastCall()[1].offset).toBe(-7.5);
    await profile.delete.execute({ action: "delete", alignmentName: "Eje", profileName: "R", force: true });
    expect(lastCall()).toEqual(["deleteProfile", { alignmentName: "Eje", profileName: "R", force: true }]);
  });

  it("advertises edit_pvi and the view actions, not set_grade", () => {
    const entry = GENERATED_TOOL_CATALOG_ENTRIES.find((item) => item.toolName === "civil3d_profile");
    expect(entry!.operations).toEqual(expect.arrayContaining(["edit_pvi", "view_list", "view_delete"]));
    expect(entry!.operations).not.toContain("set_grade");
  });
});

describe("civil3d_alignment parameter mapping", () => {
  beforeEach(() => {
    sendCommandMock.mockReset();
    sendCommandMock.mockResolvedValue({});
  });

  it("sends radius and spirals per PI and no longer sends type", async () => {
    const args = {
      action: "create",
      name: "Calle 1",
      points: [
        { x: 0, y: 0 },
        { x: 100, y: 0, radius: 50, spiralIn: 10, spiralOut: 10 },
        { x: 150, y: 80 },
      ],
    };
    expect(alignment.create.inputSchema.safeParse(args).success).toBe(true);
    await alignment.create.execute(args);
    const [method, params] = lastCall();
    expect(method).toBe("createAlignment");
    expect(params.points).toEqual(args.points);
    expect(params).not.toHaveProperty("type");
  });

  it("rejects radius on the first or last point and spirals without radius", () => {
    const base = { action: "create", name: "A" };
    expect(alignment.create.inputSchema.safeParse({ ...base, points: [{ x: 0, y: 0, radius: 10 }, { x: 1, y: 1 }] }).success).toBe(false);
    expect(alignment.create.inputSchema.safeParse({
      ...base,
      points: [{ x: 0, y: 0 }, { x: 10, y: 0, spiralIn: 5 }, { x: 20, y: 5 }],
    }).success).toBe(false);
  });

  it("creates from a polyline handle instead of points", async () => {
    const base = { action: "create", name: "A" };
    expect(alignment.create.inputSchema.safeParse(base).success).toBe(false);
    expect(alignment.create.inputSchema.safeParse({ ...base, polylineHandle: "2F1", points: [{ x: 0, y: 0 }, { x: 1, y: 1 }] }).success).toBe(false);
    await alignment.create.execute({ ...base, polylineHandle: "2F1" });
    expect(lastCall()[1]).toEqual(expect.objectContaining({ polylineHandle: "2F1", points: undefined }));
  });

  it("maps set_station_equation direction, delete_station_equation, edit and set_design_speed", async () => {
    await alignment.set_station_equation.execute({ action: "set_station_equation", name: "A", rawStation: 100, nominalStation: 80, direction: "increasing" });
    expect(lastCall()).toEqual(["alignmentSetStationEquation", { alignmentName: "A", rawStation: 100, nominalStation: 80, direction: "increasing" }]);

    await alignment.delete_station_equation.execute({ action: "delete_station_equation", name: "A", rawStation: 100 });
    expect(lastCall()[0]).toBe("alignmentDeleteStationEquation");

    expect(alignment.edit.inputSchema.safeParse({ action: "edit", name: "A" }).success).toBe(false);
    await alignment.edit.execute({ action: "edit", name: "A", startStation: 1000, labelSet: "Progresivas 20 m" });
    expect(lastCall()).toEqual(["alignmentEdit", expect.objectContaining({ alignmentName: "A", startStation: 1000, labelSet: "Progresivas 20 m" })]);

    await alignment.set_design_speed.execute({ action: "set_design_speed", name: "A", designSpeeds: [{ station: 0, speed: 60 }] });
    expect(lastCall()).toEqual(["alignmentSetDesignSpeed", { alignmentName: "A", designSpeeds: [{ station: 0, speed: 60 }], replace: undefined }]);
  });

  it("sends a partial range for offset_create and requires both ends", async () => {
    const base = { action: "offset_create", name: "A", offsetName: "LM izq", offset: -10 };
    expect(alignment.offset_create.inputSchema.safeParse({ ...base, startStation: 0 }).success).toBe(false);
    await alignment.offset_create.execute({ ...base, startStation: 20, endStation: 80 });
    expect(lastCall()).toEqual(["alignmentOffsetCreate", expect.objectContaining({ offset: -10, startStation: 20, endStation: 80 })]);
  });

  it("drops always-failing and duplicate actions from the public tool", () => {
    const entry = GENERATED_TOOL_CATALOG_ENTRIES.find((item) => item.toolName === "civil3d_alignment");
    for (const removed of ["add_spiral", "widen_transition", "get_station_offset", "add_curve"]) {
      expect(entry!.operations).not.toContain(removed);
    }
    expect(entry!.operations).toEqual(expect.arrayContaining(["edit", "set_design_speed", "delete_station_equation"]));
  });
});
