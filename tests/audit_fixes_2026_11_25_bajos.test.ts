import { describe, it, expect } from "vitest";
import { z } from "zod";
import { captureDomainToolHandlers, type DomainToolDefinition } from "../src/tools/domainRuntime.js";
import { getToolHandler } from "../src/tools/toolHandlerRegistry.js";
import { findToolCatalogEntry } from "../src/orchestration/ToolCatalog.js";
import { POINT_DOMAIN_DEFINITION } from "../src/tools/domains/pointDomain.js";
import { GRADING_DOMAIN_DEFINITION } from "../src/tools/domains/gradingDomain.js";
import { ASSEMBLY_DOMAIN_DEFINITION } from "../src/tools/domains/assemblyDomain.js";

type ToolResult = { content: { type: string; text: string }[]; isError?: boolean; errorCode?: string };

const FAKE_DOMAIN = {
  domain: "plugin",
  actions: {
    echo: {
      action: "echo",
      inputSchema: z.object({ action: z.literal("echo"), count: z.number().int(), label: z.string() }),
      responseSchema: z.object({ ok: z.boolean() }),
      capabilities: ["query"],
      requiresActiveDrawing: false,
      safeForRetry: true,
      execute: async (args: Record<string, unknown>) => (args.label === "bad-response" ? { ok: "yes" } : { ok: true }),
    },
  },
  exposures: [{
    toolName: "test_bajos_echo",
    displayName: "Test echo",
    description: "Test only.",
    inputShape: { action: z.enum(["echo"]), count: z.number().optional(), label: z.string().optional() },
    supportedActions: ["echo"],
    resolveAction: (rawArgs: Record<string, unknown>) => ({ action: "echo", args: rawArgs }),
  }],
} as unknown as DomainToolDefinition;

async function callEcho(args: Record<string, unknown>): Promise<ToolResult> {
  captureDomainToolHandlers(FAKE_DOMAIN);
  const handler = getToolHandler("test_bajos_echo");
  if (!handler) throw new Error("handler not registered");
  return await handler({ action: "echo", ...args }, {} as never) as ToolResult;
}

describe("tool error text", () => {
  it("formats argument validation errors on one line with the code visible", async () => {
    const result = await callEcho({ count: 1.5 });
    expect(result.isError).toBe(true);
    expect(result.errorCode).toBe("CIVIL3D.INVALID_INPUT");
    const text = result.content[0].text;
    expect(text).toContain("[CIVIL3D.INVALID_INPUT]");
    expect(text).toMatch(/count: .+; label: /);
    expect(text).not.toContain("\n");
  });

  it("reports a response that breaks its schema as an internal tool bug", async () => {
    const result = await callEcho({ count: 1, label: "bad-response" });
    expect(result.errorCode).toBe("CIVIL3D.INTERNAL_ERROR");
    expect(result.content[0].text).toMatch(/\[CIVIL3D\.INTERNAL_ERROR\].*tool bug.*ok:/);
  });
});

describe("orchestrate catalog for single-action tools", () => {
  it("finds civil3d_slope_analysis geometry_calculate and civil3d_health health", () => {
    expect(findToolCatalogEntry("civil3d_slope_analysis", "geometry_calculate")?.action).toBe("geometry_calculate");
    expect(findToolCatalogEntry("civil3d_health", "health")?.toolName).toBe("civil3d_health");
    expect(findToolCatalogEntry("civil3d_health", "nonsense")).toBeUndefined();
  });
});

describe("bounded lists", () => {
  it("point list caps limit at 5000", () => {
    const schema = POINT_DOMAIN_DEFINITION.actions.list.inputSchema;
    expect(schema.safeParse({ action: "list", limit: 5000 }).success).toBe(true);
    expect(schema.safeParse({ action: "list", limit: 5001 }).success).toBe(false);
  });

  it("feature_line_get takes maxVertices", () => {
    const schema = GRADING_DOMAIN_DEFINITION.actions.feature_line_get.inputSchema;
    expect(schema.safeParse({ action: "feature_line_get", name: "FL", maxVertices: 200 }).success).toBe(true);
    expect(schema.safeParse({ action: "feature_line_get", name: "FL", maxVertices: 20001 }).success).toBe(false);
  });
});

describe("create_subassembly without the stock catalog", () => {
  it("skipCatalogValidation reaches the plugin with an off-catalog class", async () => {
    const action = ASSEMBLY_DOMAIN_DEFINITION.actions.create_subassembly;
    const args = { action: "create_subassembly", assemblyName: "A", subassemblyType: "MyCompany.CustomLane", side: "Right", skipCatalogValidation: true };
    expect(action.inputSchema.safeParse(args).success).toBe(true);
    const alias = ASSEMBLY_DOMAIN_DEFINITION.exposures.find((exposure) => exposure.toolName === "civil3d_subassembly_create");
    expect(alias?.inputShape).toHaveProperty("skipCatalogValidation");
    expect(alias?.inputShape).toHaveProperty("version");
  });
});
