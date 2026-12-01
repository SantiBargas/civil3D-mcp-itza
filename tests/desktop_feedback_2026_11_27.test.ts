import { describe, expect, it } from "vitest";
import { resolveActionCall } from "../src/tools/batchPlan.js";
import { applyParamAliases } from "../src/tools/paramAliases.js";

describe("Claude Desktop feedback (2026-11-27)", () => {
  it("fills parameters.action from the requested action (request_approval / preview_action)", () => {
    const call = resolveActionCall({ toolName: "civil3d_parcel", action: "create_site", parameters: { siteName: "S" } });
    expect(call.target.action).toBe("create_site");
    expect(call.parsedArgs.siteName).toBe("S");
  });

  it("accepts name as an alias of siteName in create_site", () => {
    const call = resolveActionCall({ toolName: "civil3d_parcel", action: "create_site", parameters: { name: "S" } });
    expect(call.parsedArgs.siteName).toBe("S");
  });

  it("never overrides the canonical parameter and ignores other actions", () => {
    const aliases = { style_create: [["name", "newName"]] as Array<[string, string]> };
    expect(applyParamAliases({ action: "style_create", name: "A", newName: "B" }, aliases).newName).toBe("B");
    expect(applyParamAliases({ action: "style_edit", name: "A" }, aliases)).toEqual({ action: "style_edit", name: "A" });
  });

  it("still rejects a parameters.action that contradicts the requested action", () => {
    expect(() => resolveActionCall({ toolName: "civil3d_parcel", action: "create_site", parameters: { action: "list", siteName: "S" } }))
      .toThrow("but the requested action is");
  });
});
