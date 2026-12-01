import { z } from "zod";
import { hasApprovalRisk, isApprovalRequired, type ApprovalTarget } from "./approvalPolicy.js";
import { findManifestAction, type ManifestActionMatch } from "./toolManifest.js";
import { assertNoDiscardedParameters, normalizeCallArguments } from "./parameterNormalization.js";
import type { ToolCapability } from "./toolMetadata.js";

type JsonObject = Record<string, unknown>;

export const BATCH_TOOL_NAME = "civil3d_batch";
export const BATCH_ACTION = "run";
export const MAX_BATCH_STEPS = 50;

// Orchestrate dispatches to other handlers itself, so its inner call would not be the approved step.
const NON_BATCHABLE_TOOLS = new Set(["civil3d_orchestrate"]);

export const BatchStepSchema = z.object({
  toolName: z.string().min(1),
  action: z.string().min(1),
  parameters: z.record(z.unknown()),
});

export type BatchStepInput = z.infer<typeof BatchStepSchema>;

export interface ResolvedActionCall {
  match: ManifestActionMatch;
  target: ApprovalTarget;
  parsedArgs: JsonObject;
  warnings: string[];
}

export interface ResolvedBatchStep extends ResolvedActionCall {
  index: number;
  input: BatchStepInput;
  requiresApproval: boolean;
}

export interface ResolvedBatchPlan {
  steps: ResolvedBatchStep[];
  target: ApprovalTarget;
  approvalParameters: JsonObject;
  warnings: string[];
}

export function resolveActionCall(args: BatchStepInput): ResolvedActionCall {
  const match = findManifestAction(args.toolName, args.action);
  if (!match) {
    throw new Error(`Unknown tool action '${args.toolName}' / '${args.action}'.`);
  }

  // The real call carries the action, so filling it in keeps the approval fingerprint identical.
  const parameters: JsonObject = args.parameters.action === undefined && "action" in match.exposure.inputShape
    ? { ...args.parameters, action: args.action }
    : args.parameters;
  const normalized = normalizeCallArguments(
    match.exposure,
    parameters,
    (name) => name === args.action ? match.actionDefinition : undefined,
  );
  if (normalized.action !== args.action) {
    throw new Error(
      `parameters.action is '${String(parameters.action)}' but the requested action is '${args.action}' ` +
      `for tool '${args.toolName}'. Use the same action in both, or leave parameters.action out.`,
    );
  }
  assertNoDiscardedParameters(match.exposure, normalized, match.actionDefinition);

  return {
    match,
    target: {
      toolName: args.toolName,
      action: args.action,
      capabilities: match.actionDefinition.capabilities,
      safeForRetry: match.actionDefinition.safeForRetry,
      requiresActiveDrawing: match.actionDefinition.requiresActiveDrawing,
    },
    parsedArgs: normalized.parsedArgs,
    warnings: normalized.warnings,
  };
}

// The step already names its action; multi-action tools also read it from parameters, so fill it in
// rather than make every step repeat it. Approval and execution both go through here, so they hash the same.
function withStepAction(input: BatchStepInput): BatchStepInput {
  if ("action" in input.parameters) return input;
  const match = findManifestAction(input.toolName, input.action);
  if (!match || !("action" in match.exposure.inputShape)) return input;
  return { ...input, parameters: { action: input.action, ...input.parameters } };
}

export function resolveBatchPlan(steps: BatchStepInput[]): ResolvedBatchPlan {
  if (steps.length === 0) {
    throw new Error("civil3d_batch needs at least one step.");
  }
  if (steps.length > MAX_BATCH_STEPS) {
    throw new Error(`civil3d_batch accepts at most ${MAX_BATCH_STEPS} steps.`);
  }

  const resolved = steps.map((rawInput, index): ResolvedBatchStep => {
    const input = withStepAction(rawInput);
    if (NON_BATCHABLE_TOOLS.has(input.toolName)) {
      throw new Error(`Step ${index + 1}: '${input.toolName}' cannot run inside civil3d_batch; call the target tool directly.`);
    }
    if ("approvalToken" in input.parameters) {
      throw new Error(`Step ${index + 1}: steps must not carry an approvalToken; the batch approval covers them.`);
    }
    try {
      const call = resolveActionCall(input);
      return { ...call, index, input, requiresApproval: isApprovalRequired(call.target) };
    } catch (error) {
      const message = error instanceof Error ? error.message : String(error);
      throw new Error(`Step ${index + 1} (${input.toolName} '${input.action}'): ${message}`);
    }
  });

  const capabilities = [...new Set(resolved.flatMap((step) => step.target.capabilities))] as ToolCapability[];
  return {
    steps: resolved,
    target: {
      toolName: BATCH_TOOL_NAME,
      action: BATCH_ACTION,
      capabilities,
      safeForRetry: resolved.every((step) => step.target.safeForRetry),
      requiresActiveDrawing: resolved[0].target.requiresActiveDrawing,
      approvalRisk: resolved.some((step) => hasApprovalRisk(step.target)),
    },
    approvalParameters: {
      steps: resolved.map((step) => ({
        toolName: step.target.toolName,
        action: step.target.action,
        parameters: step.parsedArgs,
      })),
    },
    warnings: resolved.flatMap((step) => step.warnings.map((warning) => `Step ${step.index + 1}: ${warning}`)),
  };
}
