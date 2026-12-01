import { afterEach, describe, expect, it } from "vitest";
import { z } from "zod";
import type { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { ApprovalPolicyService, ApprovalValidationError } from "../src/tools/approvalPolicy.js";
import {
  normalizeCallArguments,
  assertNoDiscardedParameters,
  UnknownParametersError,
  type NormalizableAction,
} from "../src/tools/parameterNormalization.js";
import { registerSelectedDomainTools, type DomainToolDefinition } from "../src/tools/domainRuntime.js";

type JsonObject = Record<string, unknown>;

const createSchema = z.object({
  action: z.literal("create"),
  name: z.string(),
  style: z.string().optional(),
});
const addPointsSchema = z.object({
  action: z.literal("add_points"),
  name: z.string(),
  points: z.array(z.object({ x: z.number(), y: z.number() })),
});

const canonicalExposure = {
  toolName: "civil3d_fake",
  inputShape: {
    action: z.enum(["create", "add_points"]),
    name: z.string().optional(),
    style: z.string().optional(),
    points: z.array(z.object({ x: z.number(), y: z.number() })).optional(),
  },
  resolveAction: (rawArgs: JsonObject) => ({ action: String(rawArgs.action ?? ""), args: rawArgs }),
};

const aliasExposure = {
  toolName: "civil3d_fake_create",
  inputShape: { surfaceName: z.string(), style: z.string().optional() },
  resolveAction: (rawArgs: JsonObject) => ({
    action: "create",
    args: { action: "create", name: rawArgs.surfaceName, style: rawArgs.style },
  }),
};

const actions: Record<string, NormalizableAction> = { create: { inputSchema: createSchema }, add_points: { inputSchema: addPointsSchema } };
const findAction = (name: string): NormalizableAction | undefined => actions[name];

afterEach(() => {
  delete process.env.CIVIL3D_STRICT_PARAMS;
});

describe("parameter normalization", () => {
  it("flags keys the action does not declare and keys outside the tool shape", () => {
    const normalized = normalizeCallArguments(canonicalExposure, {
      action: "create",
      name: "TN",
      points: [{ x: 1, y: 2 }],
      typo: 1,
      approvalToken: "t",
    }, findAction);

    expect(normalized.parsedArgs).toEqual({ action: "create", name: "TN" });
    expect(normalized.ignoredKeys).toEqual(["points"]);
    expect(normalized.unknownKeys).toEqual(["typo"]);
    expect(normalized.warnings).toEqual(["Ignored unknown parameter(s) for action 'create': typo, points."]);
  });

  it("does not flag keys that resolveAction renames", () => {
    const normalized = normalizeCallArguments(aliasExposure, { surfaceName: "TN", style: "Contornos" }, findAction);
    expect(normalized.parsedArgs).toEqual({ action: "create", name: "TN", style: "Contornos" });
    expect(normalized.warnings).toEqual([]);
  });

  it("rejects discarded keys in strict mode, naming them and the valid ones", () => {
    process.env.CIVIL3D_STRICT_PARAMS = "true";
    const normalized = normalizeCallArguments(canonicalExposure, { action: "create", name: "TN", points: [] }, findAction);
    expect(() => assertNoDiscardedParameters(canonicalExposure, normalized, actions.create)).toThrowError(
      new UnknownParametersError(
        "Unknown parameter(s) for civil3d_fake action 'create': points. Valid parameters: action, name, style.",
      ),
    );
  });

  it("gives the approval and the real call the same fingerprint when the approval carries foreign keys", async () => {
    const policy = new ApprovalPolicyService(async () => "drawing-a");
    const target = { toolName: "civil3d_fake", action: "create", capabilities: ["create" as const], safeForRetry: false };
    const approval = normalizeCallArguments(canonicalExposure, { action: "create", name: "TN", notInShape: true }, findAction);
    const call = normalizeCallArguments(canonicalExposure, { action: "create", name: "TN", idempotencyKey: "k" }, findAction);
    const receipt = await policy.requestApproval(target, approval.parsedArgs);

    await expect(policy.enforce(target, { ...call.parsedArgs, approvalToken: receipt.approvalToken })).resolves.toBeUndefined();

    const other = await policy.requestApproval(target, approval.parsedArgs);
    const changed = normalizeCallArguments(canonicalExposure, { action: "create", name: "OTRA" }, findAction);
    await expect(policy.enforce(target, { ...changed.parsedArgs, approvalToken: other.approvalToken }))
      .rejects.toBeInstanceOf(ApprovalValidationError);
  });
});

describe("domain runtime responses", () => {
  type Handler = (args: JsonObject, extra?: unknown) => Promise<{
    content: { type: string; text?: string }[];
    structuredContent?: JsonObject;
  }>;

  function registerFake(): Handler {
    let captured: Handler | undefined;
    const server = {
      registerTool: (_name: string, _config: unknown, handler: Handler) => { captured = handler; },
    } as unknown as McpServer;
    const definition: DomainToolDefinition = {
      domain: "surface",
      actions: {
        create: {
          action: "create",
          inputSchema: createSchema,
          execute: async (args) => ({ created: args.name, rows: [{ a: 1 }, { a: 2 }] }),
          capabilities: ["query"],
          requiresActiveDrawing: false,
          safeForRetry: true,
        },
      },
      exposures: [{ ...canonicalExposure, displayName: "Fake", description: "Fake", supportedActions: ["create"] }],
    };
    registerSelectedDomainTools(server, definition, definition.exposures);
    if (!captured) throw new Error("handler not registered");
    return captured;
  }

  it("returns compact JSON and a warning for ignored keys", async () => {
    const result = await registerFake()({ action: "create", name: "TN", points: [] });
    expect(result.content[0].text).toBe('{"created":"TN","rows":[{"a":1},{"a":2}]}');
    expect(result.content[1].text).toBe("Warning: Ignored unknown parameter(s) for action 'create': points.");
    expect(result.structuredContent?.warnings).toEqual(["Ignored unknown parameter(s) for action 'create': points."]);
  });

  it("omits warnings when every key is used", async () => {
    const result = await registerFake()({ action: "create", name: "TN" });
    expect(result.content).toHaveLength(1);
    expect(result.structuredContent).not.toHaveProperty("warnings");
  });
});
