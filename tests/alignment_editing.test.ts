import { describe, it, expect } from "vitest";
import { ALIGNMENT_DOMAIN_DEFINITION } from "../src/tools/domains/alignmentDomain.js";
import { PROFILE_DOMAIN_DEFINITION } from "../src/tools/domains/profileDomain.js";

const alignment = ALIGNMENT_DOMAIN_DEFINITION.actions;
const profile = PROFILE_DOMAIN_DEFINITION.actions;

function accepts(schema: { safeParse: (value: unknown) => { success: boolean } }, value: unknown): boolean {
  return schema.safeParse(value).success;
}

describe("alignment add_tangent schema", () => {
  const schema = alignment.add_tangent.inputSchema;
  const valid = { action: "add_tangent", name: "Road A", startX: 0, startY: 0, endX: 100, endY: 0 };

  it("accepts valid args", () => {
    expect(accepts(schema, valid)).toBe(true);
  });

  it("rejects a missing name", () => {
    const { name: _name, ...withoutName } = valid;
    expect(accepts(schema, withoutName)).toBe(false);
  });

  it("rejects non-numeric coordinates", () => {
    expect(accepts(schema, { ...valid, startX: "0" })).toBe(false);
  });
});

describe("alignment delete_entity schema", () => {
  const schema = alignment.delete_entity.inputSchema;

  it("accepts index 0", () => {
    expect(accepts(schema, { action: "delete_entity", name: "Road A", entityIndex: 0 })).toBe(true);
  });

  it("rejects negative and fractional indices", () => {
    expect(accepts(schema, { action: "delete_entity", name: "Road A", entityIndex: -1 })).toBe(false);
    expect(accepts(schema, { action: "delete_entity", name: "Road A", entityIndex: 1.5 })).toBe(false);
  });
});

describe("alignment set_station_equation schema", () => {
  const schema = alignment.set_station_equation.inputSchema;

  it("accepts an equation with a negative nominal station", () => {
    expect(accepts(schema, { action: "set_station_equation", name: "Road A", rawStation: 100, nominalStation: -50 })).toBe(true);
  });

  it("rejects an unknown direction", () => {
    expect(accepts(schema, { action: "set_station_equation", name: "Road A", rawStation: 100, nominalStation: 0, direction: "up" })).toBe(false);
  });
});

describe("alignment offset_create schema", () => {
  const schema = alignment.offset_create.inputSchema;
  const valid = { action: "offset_create", name: "Road A", offsetName: "Road A - R", offset: 3.5 };

  it("accepts right and left offsets", () => {
    expect(accepts(schema, valid)).toBe(true);
    expect(accepts(schema, { ...valid, offset: -3.5 })).toBe(true);
  });

  it("rejects a missing offset", () => {
    const { offset: _offset, ...withoutOffset } = valid;
    expect(accepts(schema, withoutOffset)).toBe(false);
  });
});

describe("profile add_pvi / delete_pvi / get_elevation schemas", () => {
  it("add_pvi accepts zero elevation and requires profileName", () => {
    const schema = profile.add_pvi.inputSchema;
    expect(accepts(schema, { action: "add_pvi", alignmentName: "A", profileName: "P", station: 50, elevation: 0 })).toBe(true);
    expect(accepts(schema, { action: "add_pvi", alignmentName: "A", station: 50, elevation: 0 })).toBe(false);
  });

  it("delete_pvi rejects a negative tolerance", () => {
    const schema = profile.delete_pvi.inputSchema;
    expect(accepts(schema, { action: "delete_pvi", alignmentName: "A", profileName: "P", station: 50 })).toBe(true);
    expect(accepts(schema, { action: "delete_pvi", alignmentName: "A", profileName: "P", station: 50, tolerance: -1 })).toBe(false);
  });

  it("get_elevation requires a station", () => {
    const schema = profile.get_elevation.inputSchema;
    expect(accepts(schema, { action: "get_elevation", alignmentName: "A", profileName: "P", station: 10 })).toBe(true);
    expect(accepts(schema, { action: "get_elevation", alignmentName: "A", profileName: "P" })).toBe(false);
  });
});

describe("profile add_curve schema", () => {
  const schema = profile.add_curve.inputSchema;
  const base = { action: "add_curve", alignmentName: "A", profileName: "P", pviStation: 100 };

  it("accepts a length or a K value", () => {
    expect(accepts(schema, { ...base, length: 60 })).toBe(true);
    expect(accepts(schema, { ...base, k: 20 })).toBe(true);
  });

  it("rejects a zero length and the removed asymmetric curve type", () => {
    expect(accepts(schema, { ...base, length: 0 })).toBe(false);
    expect(accepts(schema, { ...base, length: 60, curveType: "asymmetric_parabola" })).toBe(false);
  });
});

describe("removed alignment/profile actions stay removed", () => {
  it("add_spiral, get_station_offset, widen_transition and set_grade are not domain actions", () => {
    const names = [...Object.keys(alignment), ...Object.keys(profile)];
    for (const removed of ["add_spiral", "get_station_offset", "widen_transition", "set_grade"]) {
      expect(names).not.toContain(removed);
    }
  });
});
