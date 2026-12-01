import { beforeEach, describe, expect, it, vi } from "vitest";

const { sendCommandMock, drawingState } = vi.hoisted(() => ({
  sendCommandMock: vi.fn(),
  drawingState: { revision: 0 },
}));

vi.mock("../src/utils/ConnectionManager.js", () => ({
  withApplicationConnection: async <T>(
    operation: (client: { sendCommand: typeof sendCommandMock }) => Promise<T>,
  ) => await operation({
    sendCommand: sendCommandMock,
  }),
}));

import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { ApprovalPolicyService, ApprovalValidationError } from "../src/tools/approvalPolicy.js";
import { executeBatch, type BatchDependencies } from "../src/tools/batchTool.js";
import { resolveBatchPlan, type BatchStepInput } from "../src/tools/batchPlan.js";
import { registerTools } from "../src/tools/register.js";
import { getToolHandler } from "../src/tools/toolHandlerRegistry.js";

type JsonObject = Record<string, unknown>;
type StepHandler = BatchDependencies["findHandler"] extends (name: string) => infer T ? NonNullable<T> : never;

const textStep = (text: string): BatchStepInput => ({
  toolName: "civil3d_geometry",
  action: "create_text",
  parameters: { action: "create_text", text, x: 0, y: 0, height: 2.5 },
});

const blockSteps: BatchStepInput[] = [
  {
    toolName: "civil3d_geometry",
    action: "block_define",
    parameters: { action: "block_define", blockName: "ARBOL", circles: [{ radius: 1 }] },
  },
  {
    toolName: "civil3d_geometry",
    action: "block_insert_many",
    parameters: { action: "block_insert_many", blockName: "ARBOL", items: [{ x: 1, y: 2 }] },
  },
  {
    toolName: "civil3d_geometry",
    action: "block_list",
    parameters: { action: "block_list" },
  },
];

interface FakeHarness {
  policy: ApprovalPolicyService;
  dependencies: BatchDependencies;
  calls: string[];
  clock: { now: number };
}

// Each fake step enforces through the same policy, as the real domain handlers do, and then
// changes the drawing, so later steps see a fingerprint that differs from the approved one.
function createHarness(failingAction?: string): FakeHarness {
  const drawing = { revision: 0 };
  const clock = { now: 1_000 };
  const policy = new ApprovalPolicyService(async () => `drawing-r${drawing.revision}`, () => clock.now);
  const calls: string[] = [];
  const plan = resolveBatchPlan([textStep("probe")]);
  const stepTarget = plan.steps[0].target;

  const handler: StepHandler = async (args: JsonObject) => {
    const action = String(args.action);
    await policy.enforce({ ...stepTarget, action }, args);
    calls.push(action === "create_text" ? String(args.text) : action);
    if (action === failingAction || args.text === failingAction) {
      return { content: [{ type: "text", text: `civil3d_geometry action '${action}' failed: plugin error` }], isError: true };
    }
    drawing.revision += 1;
    return { content: [{ type: "text", text: "{}" }], structuredContent: { action, result: { ok: true } } };
  };

  return { policy, dependencies: { policy, findHandler: () => handler }, calls, clock };
}

async function approve(harness: FakeHarness, steps: BatchStepInput[], ttlMs = 60_000): Promise<string> {
  const plan = resolveBatchPlan(steps);
  const receipt = await harness.policy.requestApproval(plan.target, plan.approvalParameters, ttlMs);
  return receipt.approvalToken;
}

describe("civil3d_batch approval", () => {
  it("runs every step of an approved batch with one token, even as the steps change the drawing", async () => {
    const harness = createHarness();
    const steps = [textStep("A"), textStep("B"), textStep("C")];
    const approvalToken = await approve(harness, steps);

    const report = await executeBatch({ steps, approvalToken }, harness.dependencies);

    expect(report.status).toBe("completed");
    expect(report.completed.map((step) => step.index)).toEqual([1, 2, 3]);
    expect(harness.calls).toEqual(["A", "B", "C"]);
  });

  it("is single-use: the same token cannot replay the batch", async () => {
    const harness = createHarness();
    const steps = [textStep("A")];
    const approvalToken = await approve(harness, steps);
    await executeBatch({ steps, approvalToken }, harness.dependencies);

    await expect(executeBatch({ steps, approvalToken }, harness.dependencies))
      .rejects.toBeInstanceOf(ApprovalValidationError);
    expect(harness.calls).toEqual(["A"]);
  });

  it("rejects steps that differ from what was approved, before running any", async () => {
    const harness = createHarness();
    const approvalToken = await approve(harness, [textStep("A"), textStep("B")]);

    await expect(executeBatch({ steps: [textStep("A"), textStep("X")], approvalToken }, harness.dependencies))
      .rejects.toThrow("does not match");
    expect(harness.calls).toEqual([]);
  });

  it("rejects a reordered batch", async () => {
    const harness = createHarness();
    const approvalToken = await approve(harness, [textStep("A"), textStep("B")]);

    await expect(executeBatch({ steps: [textStep("B"), textStep("A")], approvalToken }, harness.dependencies))
      .rejects.toBeInstanceOf(ApprovalValidationError);
    expect(harness.calls).toEqual([]);
  });

  it("rejects an expired token", async () => {
    const harness = createHarness();
    const steps = [textStep("A")];
    const approvalToken = await approve(harness, steps, 30_000);
    harness.clock.now += 31_000;

    await expect(executeBatch({ steps, approvalToken }, harness.dependencies)).rejects.toThrow("expired");
    expect(harness.calls).toEqual([]);
  });

  it("rejects a mutating batch without a token", async () => {
    const harness = createHarness();

    await expect(executeBatch({ steps: [textStep("A")] }, harness.dependencies)).rejects.toThrow("Approval required");
    expect(harness.calls).toEqual([]);
  });

  it("stops at the first failing step and reports what ran", async () => {
    const harness = createHarness("B");
    const steps = [textStep("A"), textStep("B"), textStep("C")];
    const approvalToken = await approve(harness, steps);

    const report = await executeBatch({ steps, approvalToken }, harness.dependencies);

    expect(report.status).toBe("failed");
    expect(report.completed.map((step) => step.index)).toEqual([1]);
    expect(report.failed).toMatchObject({ index: 2, toolName: "civil3d_geometry", action: "create_text" });
    expect(report.failed?.error).toContain("plugin error");
    expect(report.notExecuted.map((step) => step.index)).toEqual([3]);
    expect(harness.calls).toEqual(["A", "B"]);
  });

  it("does not let a step authorization cover a second protected call", async () => {
    const harness = createHarness();
    const plan = resolveBatchPlan([textStep("A")]);
    const step = plan.steps[0];

    await expect(harness.policy.runPreauthorizedStep(step.target, step.parsedArgs, async () => {
      await harness.policy.enforce(step.target, step.parsedArgs);
      await harness.policy.enforce(step.target, step.parsedArgs);
    })).rejects.toBeInstanceOf(ApprovalValidationError);
  });

  it("fills a step's action into its parameters, with the same fingerprint as when it is repeated", async () => {
    const harness = createHarness();
    const bare = (text: string): BatchStepInput => {
      const { action: _omitted, ...rest } = textStep(text).parameters;
      return { toolName: "civil3d_geometry", action: "create_text", parameters: rest };
    };
    expect(resolveBatchPlan([bare("A")]).approvalParameters).toEqual(resolveBatchPlan([textStep("A")]).approvalParameters);

    const approvalToken = await approve(harness, [bare("A"), bare("B")]);
    const report = await executeBatch({ steps: [textStep("A"), bare("B")], approvalToken }, harness.dependencies);

    expect(report.status).toBe("completed");
    expect(harness.calls).toEqual(["A", "B"]);
    expect(() => resolveBatchPlan([{ ...textStep("A"), parameters: { ...textStep("A").parameters, action: "block_list" } }]))
      .toThrow("but the requested action is");
  });

  it("refuses steps that carry their own token or route through the orchestrator", () => {
    expect(() => resolveBatchPlan([{ ...textStep("A"), parameters: { ...textStep("A").parameters, approvalToken: "x" } }]))
      .toThrow("approvalToken");
    expect(() => resolveBatchPlan([{ toolName: "civil3d_orchestrate", action: "orchestrate", parameters: {} }]))
      .toThrow("cannot run inside civil3d_batch");
    expect(() => resolveBatchPlan([{ toolName: "civil3d_geometry", action: "nope", parameters: { action: "nope" } }]))
      .toThrow("Step 1");
  });
});

describe("civil3d_batch through the registered MCP handlers", () => {
  beforeEach(() => {
    drawingState.revision = 0;
    sendCommandMock.mockReset();
    sendCommandMock.mockImplementation(async (method: string) => {
      if (method === "getDrawingInfo") return { name: "loteo.dwg", revision: drawingState.revision };
      if (method !== "listBlocks") drawingState.revision += 1;
      return { success: true, method };
    });
  });

  it("approves once and runs a mixed batch end to end", async () => {
    await registerTools(new McpServer({ name: "batch-e2e", version: "test" }));
    const approval = getToolHandler("civil3d_request_approval")!;
    const batch = getToolHandler("civil3d_batch")!;

    const approved = await approval({ toolName: "civil3d_batch", action: "run", parameters: { steps: blockSteps } });
    expect(approved.isError).toBeUndefined();
    const approvalToken = String(approved.structuredContent?.approvalToken);

    const result = await batch({ steps: blockSteps, approvalToken });

    expect(result.isError).toBeUndefined();
    expect(result.structuredContent).toMatchObject({ status: "completed", totalSteps: 3 });
    const pluginCalls = sendCommandMock.mock.calls.map(([method]) => method).filter((method) => method !== "getDrawingInfo");
    expect(pluginCalls).toEqual(["defineBlock", "insertBlocks", "listBlocks"]);
    expect(drawingState.revision).toBe(2);
  });

  it("keeps the single-token flow working and still rejects a stale drawing for it", async () => {
    await registerTools(new McpServer({ name: "batch-compat", version: "test" }));
    const approval = getToolHandler("civil3d_request_approval")!;
    const geometry = getToolHandler("civil3d_geometry")!;
    const parameters = textStep("solo").parameters;

    const first = await approval({ toolName: "civil3d_geometry", action: "create_text", parameters });
    const ok = await geometry({ ...parameters, approvalToken: String(first.structuredContent?.approvalToken) });
    expect(ok.isError).toBeUndefined();

    const second = await approval({ toolName: "civil3d_geometry", action: "create_text", parameters });
    drawingState.revision += 1;
    const stale = await geometry({ ...parameters, approvalToken: String(second.structuredContent?.approvalToken) });
    expect(stale.isError).toBe(true);
    expect(stale.content[0].text).toContain("drawing changed");
  });

  it("reports missing and invalid tokens with approval codes and the next step", async () => {
    await registerTools(new McpServer({ name: "batch-codes", version: "test" }));
    const geometry = getToolHandler("civil3d_geometry")!;
    const batch = getToolHandler("civil3d_batch")!;
    const parameters = textStep("codigo").parameters;

    const missing = await geometry({ ...parameters });
    expect(missing).toMatchObject({ isError: true, errorCode: "CIVIL3D.APPROVAL_REQUIRED", rpcCode: -32009 });
    const invalid = await geometry({ ...parameters, approvalToken: "no-existe" });
    expect(invalid).toMatchObject({ isError: true, errorCode: "CIVIL3D.APPROVAL_INVALID", rpcCode: -32009 });
    expect(invalid.content[0].text).toContain("civil3d_request_approval");
    const invalidBatch = await batch({ steps: blockSteps, approvalToken: "no-existe" });
    expect(invalidBatch.content[0].text).toContain("[CIVIL3D.APPROVAL_INVALID]");
  });

  it("reports nothing executed when the batch approval was for other steps", async () => {
    await registerTools(new McpServer({ name: "batch-mismatch", version: "test" }));
    const approval = getToolHandler("civil3d_request_approval")!;
    const batch = getToolHandler("civil3d_batch")!;

    const approved = await approval({ toolName: "civil3d_batch", action: "run", parameters: { steps: blockSteps } });
    const altered = [blockSteps[0], { ...blockSteps[1], parameters: { ...blockSteps[1].parameters, blockName: "OTRO" } }, blockSteps[2]];
    const result = await batch({ steps: altered, approvalToken: String(approved.structuredContent?.approvalToken) });

    expect(result.isError).toBe(true);
    expect(result.content[0].text).toContain("before running any step");
    expect(sendCommandMock.mock.calls.filter(([method]) => method !== "getDrawingInfo")).toEqual([]);
  });
});
