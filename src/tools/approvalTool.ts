import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { z } from "zod";
import { approvalPolicy, isApprovalRequired } from "./approvalPolicy.js";
import { captureToolHandler } from "./toolHandlerRegistry.js";
import type { ApprovalTarget } from "./approvalPolicy.js";
import {
  BATCH_ACTION,
  BATCH_TOOL_NAME,
  BatchStepSchema,
  resolveActionCall,
  resolveBatchPlan,
} from "./batchPlan.js";

type JsonObject = Record<string, unknown>;

const approvalInputShape = {
  toolName: z.string().min(1),
  action: z.string().min(1),
  parameters: z.record(z.unknown()),
  ttlSeconds: z.number().int().min(30).max(600).optional(),
};

const PreviewResponseSchema = z.object({
  status: z.enum(["approval_required", "ready"]),
  toolName: z.string(),
  action: z.string(),
  capabilities: z.array(z.string()),
  safeForRetry: z.boolean(),
  instruction: z.string(),
  warnings: z.array(z.string()).optional(),
});

const ApprovalResponseSchema = z.object({
  status: z.literal("approved"),
  toolName: z.string(),
  action: z.string(),
  approvalToken: z.string(),
  expiresAt: z.string(),
  drawingFingerprint: z.string(),
  instruction: z.string(),
  warnings: z.array(z.string()).optional(),
});

interface ResolvedApproval {
  target: ApprovalTarget;
  parameters: JsonObject;
  warnings: string[];
}

function resolveApprovalTarget(args: { toolName: string; action: string; parameters: JsonObject }): ResolvedApproval {
  if (args.toolName === BATCH_TOOL_NAME) {
    if (args.action !== BATCH_ACTION) {
      throw new Error(`'${BATCH_TOOL_NAME}' only supports action '${BATCH_ACTION}'.`);
    }
    const steps = z.array(BatchStepSchema).parse(args.parameters.steps);
    const plan = resolveBatchPlan(steps);
    return { target: plan.target, parameters: plan.approvalParameters, warnings: plan.warnings };
  }

  const call = resolveActionCall(args);
  return { target: call.target, parameters: call.parsedArgs, warnings: call.warnings };
}

function withWarnings(structuredContent: JsonObject, warnings: string[]): JsonObject {
  return warnings.length > 0 ? { ...structuredContent, warnings } : structuredContent;
}

function successResult(structuredContent: JsonObject) {
  return {
    content: [{
      type: "text" as const,
      text: JSON.stringify(structuredContent),
    }],
    structuredContent,
  };
}

function errorResult(toolName: string, error: unknown) {
  const message = error instanceof Error ? error.message : String(error);
  return {
    content: [{ type: "text" as const, text: `${toolName} failed: ${message}` }],
    isError: true,
  };
}

export function registerApprovalTool(server: McpServer) {
  const previewHandler = async (rawArgs: JsonObject) => {
    try {
      const args = rawArgs as { toolName: string; action: string; parameters: JsonObject };
      const resolved = resolveApprovalTarget(args);
      const requiresApproval = isApprovalRequired(resolved.target);
      return successResult(withWarnings({
        status: requiresApproval ? "approval_required" : "ready",
        toolName: args.toolName,
        action: args.action,
        capabilities: resolved.target.capabilities,
        safeForRetry: resolved.target.safeForRetry,
        instruction: requiresApproval
          ? "Call civil3d_request_approval with the same toolName, action, and parameters before execution."
          : "This action may be executed directly.",
      }, resolved.warnings));
    } catch (error) {
      return errorResult("civil3d_preview_action", error);
    }
  };

  const requestHandler = async (rawArgs: JsonObject) => {
    try {
      const args = rawArgs as {
        toolName: string;
        action: string;
        parameters: JsonObject;
        ttlSeconds?: number;
      };
      const resolved = resolveApprovalTarget(args);
      const receipt = await approvalPolicy.requestApproval(
        resolved.target,
        resolved.parameters,
        (args.ttlSeconds ?? 300) * 1000,
      );

      return successResult(withWarnings({
        status: "approved",
        toolName: args.toolName,
        action: args.action,
        ...receipt,
        instruction: args.toolName === BATCH_TOOL_NAME
          ? "Call civil3d_batch with approvalToken and the identical steps; the token covers every step once, in order."
          : "Retry the approved tool call with approvalToken and the identical parameters.",
      }, resolved.warnings));
    } catch (error) {
      return errorResult("civil3d_request_approval", error);
    }
  };

  captureToolHandler("civil3d_preview_action", previewHandler);
  captureToolHandler("civil3d_request_approval", requestHandler);

  server.registerTool(
    "civil3d_preview_action",
    {
      title: "Preview Civil 3D Action",
      description: "Validates and previews whether a Civil 3D action requires approval before it can execute. This tool never changes the drawing.",
      inputSchema: {
        toolName: approvalInputShape.toolName,
        action: approvalInputShape.action,
        parameters: approvalInputShape.parameters,
      },
      outputSchema: PreviewResponseSchema,
      annotations: {
        title: "Preview Civil 3D Action",
        readOnlyHint: true,
        destructiveHint: false,
        idempotentHint: true,
        openWorldHint: false,
      },
    },
    previewHandler,
  );

  server.registerTool(
    "civil3d_request_approval",
    {
      title: "Request Civil 3D Approval",
      description: "Issues a short-lived, single-use approval token for a specific destructive or ambiguous Civil 3D action in the active drawing. " +
        "For a multi-step order, pass toolName 'civil3d_batch', action 'run' and parameters { steps: [{ toolName, action, parameters }] } to approve the whole list once.",
      inputSchema: approvalInputShape,
      outputSchema: ApprovalResponseSchema,
      annotations: {
        title: "Request Civil 3D Approval",
        readOnlyHint: false,
        destructiveHint: false,
        idempotentHint: false,
        openWorldHint: false,
      },
    },
    requestHandler,
  );
}
