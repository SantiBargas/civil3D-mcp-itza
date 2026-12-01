import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { z } from "zod";
import {
  ApprovalRequiredError,
  ApprovalValidationError,
  approvalPolicy,
  type ApprovalPolicyService,
} from "./approvalPolicy.js";
import { captureToolHandler, getToolHandler } from "./toolHandlerRegistry.js";
import {
  BATCH_TOOL_NAME,
  BatchStepSchema,
  MAX_BATCH_STEPS,
  resolveBatchPlan,
  type ResolvedBatchStep,
} from "./batchPlan.js";

type JsonObject = Record<string, unknown>;
type StepHandler = NonNullable<ReturnType<typeof getToolHandler>>;
type StepResult = Awaited<ReturnType<StepHandler>>;

const batchInputShape = {
  steps: z.array(BatchStepSchema).min(1).max(MAX_BATCH_STEPS),
  approvalToken: z.string().min(1).optional(),
};
const BatchInputSchema = z.object(batchInputShape);

const StepSummarySchema = z.object({
  index: z.number().int(),
  toolName: z.string(),
  action: z.string(),
});

const BatchReportSchema = z.object({
  status: z.enum(["completed", "failed"]),
  totalSteps: z.number().int(),
  completed: z.array(StepSummarySchema.extend({ result: z.unknown() })),
  failed: StepSummarySchema.extend({ error: z.string() }).optional(),
  notExecuted: z.array(StepSummarySchema),
  warnings: z.array(z.string()).optional(),
});

export type BatchReport = z.infer<typeof BatchReportSchema>;
type StepSummary = z.infer<typeof StepSummarySchema>;

export interface BatchDependencies {
  policy: ApprovalPolicyService;
  findHandler: (toolName: string) => StepHandler | undefined;
}

const defaultDependencies: BatchDependencies = {
  policy: approvalPolicy,
  findHandler: getToolHandler,
};

function summarize(step: ResolvedBatchStep): StepSummary {
  return { index: step.index + 1, toolName: step.target.toolName, action: step.target.action };
}

function stepPayload(result: StepResult): unknown {
  const structured = result.structuredContent;
  if (structured && "result" in structured) return structured.result;
  if (structured) return structured;
  return result.content?.[0]?.text;
}

function withWarnings(report: BatchReport, warnings: string[]): BatchReport {
  return warnings.length > 0 ? { ...report, warnings } : report;
}

export async function executeBatch(
  rawArgs: JsonObject,
  dependencies: BatchDependencies = defaultDependencies,
): Promise<BatchReport> {
  const args = BatchInputSchema.parse(rawArgs);
  const plan = resolveBatchPlan(args.steps);
  const handlers = plan.steps.map((step) => {
    const handler = dependencies.findHandler(step.target.toolName);
    if (!handler) {
      throw new Error(`Step ${step.index + 1}: tool '${step.target.toolName}' is not registered.`);
    }
    return handler;
  });

  await dependencies.policy.enforce(plan.target, {
    ...plan.approvalParameters,
    approvalToken: args.approvalToken,
  });

  const completed: BatchReport["completed"] = [];
  for (const [position, step] of plan.steps.entries()) {
    let error: string | undefined;
    try {
      const result = await dependencies.policy.runPreauthorizedStep(
        step.target,
        step.parsedArgs,
        async () => await handlers[position](step.input.parameters, {}),
      );
      if (result.isError) {
        error = result.content?.[0]?.text ?? "The step returned an error.";
      } else {
        completed.push({ ...summarize(step), result: stepPayload(result) });
      }
    } catch (caught) {
      error = caught instanceof Error ? caught.message : String(caught);
    }

    if (error !== undefined) {
      return withWarnings({
        status: "failed",
        totalSteps: plan.steps.length,
        completed,
        failed: { ...summarize(step), error },
        notExecuted: plan.steps.slice(position + 1).map(summarize),
      }, plan.warnings);
    }
  }

  return withWarnings({
    status: "completed",
    totalSteps: plan.steps.length,
    completed,
    notExecuted: [],
  }, plan.warnings);
}

function describeFailure(report: BatchReport): string {
  const failed = report.failed;
  const done = report.completed.map((step) => step.index).join(", ") || "none";
  return `civil3d_batch stopped at step ${failed?.index} (${failed?.toolName} '${failed?.action}'): ${failed?.error} ` +
    `Completed steps: ${done}. Steps after the failure were not executed. Report: ${JSON.stringify(report)}`;
}

export function registerBatchTool(server: McpServer): void {
  const handler = async (rawArgs: JsonObject) => {
    try {
      const report = await executeBatch(rawArgs);
      const structuredContent: JsonObject = { ...report };
      if (report.status === "failed") {
        return {
          content: [{ type: "text" as const, text: describeFailure(report) }],
          structuredContent,
          isError: true,
        };
      }
      return {
        content: [{ type: "text" as const, text: JSON.stringify(report) }],
        structuredContent,
      };
    } catch (error) {
      const message = error instanceof Error ? error.message : String(error);
      const code = error instanceof ApprovalRequiredError || error instanceof ApprovalValidationError ? ` [${error.code}]` : "";
      return {
        content: [{ type: "text" as const, text: `${BATCH_TOOL_NAME} failed before running any step${code}: ${message}` }],
        isError: true,
      };
    }
  };

  captureToolHandler(BATCH_TOOL_NAME, handler);

  server.registerTool(
    BATCH_TOOL_NAME,
    {
      title: "Run Civil 3D Batch",
      description: "Runs an ordered list of Civil 3D tool actions with a single approval. " +
        "First call civil3d_request_approval with toolName 'civil3d_batch', action 'run' and parameters { steps }, " +
        "then call this tool with the identical steps and the approvalToken. Steps run in order and stop at the first failure; " +
        "the report lists completed, failed and not-executed steps. Steps that need no approval may run without a token.",
      inputSchema: batchInputShape,
      outputSchema: BatchReportSchema,
      annotations: {
        title: "Run Civil 3D Batch",
        readOnlyHint: false,
        destructiveHint: true,
        idempotentHint: false,
        openWorldHint: false,
      },
    },
    handler,
  );
}
