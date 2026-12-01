import { describe, it, expect } from "vitest";
import { z } from "zod";
import { pickArgsForTool } from "../src/tools/toolManifest.js";
import { GEOMETRY_DOMAIN_DEFINITION } from "../src/tools/domains/geometryDomain.js";
import { WORKFLOW_DOMAIN_DEFINITION } from "../src/tools/domains/workflowDomain.js";

describe("orchestrate route params under strict mode", () => {
  it("drops route params the target action does not take", () => {
    const picked = pickArgsForTool("civil3d_alignment", {
      action: "list",
      alignmentName: "Calle 3",
      surfaceName: "TN",
      approvalToken: "t",
    });
    expect(picked).toEqual({ action: "list", approvalToken: "t" });
  });

  it("keeps the keys the action takes", () => {
    const picked = pickArgsForTool("civil3d_alignment", { action: "get", name: "Calle 3", surfaceName: "TN" });
    expect(picked).toEqual({ action: "get", name: "Calle 3" });
  });

  it("leaves unknown tools untouched", () => {
    expect(pickArgsForTool("not_a_tool", { a: 1 })).toEqual({ a: 1 });
  });
});

describe("geometry create_3dpolyline through the canonical shape", () => {
  it("keeps z (the SDK parses the shape before the action)", () => {
    const shape = z.object(GEOMETRY_DOMAIN_DEFINITION.exposures[0].inputShape);
    const parsed = shape.parse({ action: "create_3dpolyline", points: [{ x: 0, y: 0, z: 5 }, { x: 1, y: 1, z: 6 }] });
    expect(parsed.points).toEqual([{ x: 0, y: 0, z: 5 }, { x: 1, y: 1, z: 6 }]);
    const action = GEOMETRY_DOMAIN_DEFINITION.actions.create_3dpolyline.inputSchema;
    expect(action.safeParse(parsed).success).toBe(true);
  });
});

describe("workflow grading_surface_volume", () => {
  it("only accepts the TIN method it actually computes", () => {
    const schema = WORKFLOW_DOMAIN_DEFINITION.actions.grading_surface_volume.inputSchema;
    const base = { action: "grading_surface_volume", baseSurface: "TN", comparisonSurface: "Rasante" };
    expect(schema.safeParse({ ...base, method: "tin_volume", cutFactor: 1.1 }).success).toBe(true);
    expect(schema.safeParse({ ...base, method: "prismoidal" }).success).toBe(false);
  });
});
