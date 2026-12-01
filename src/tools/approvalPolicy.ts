import { AsyncLocalStorage } from "node:async_hooks";
import { createHash, randomUUID } from "node:crypto";
import { withApplicationConnection } from "../utils/ConnectionManager.js";
import type { ToolCapability } from "./toolMetadata.js";

type JsonObject = Record<string, unknown>;

export interface ApprovalTarget {
  toolName: string;
  action: string;
  capabilities: ToolCapability[];
  safeForRetry: boolean;
  requiresActiveDrawing?: boolean;
  approvalRisk?: boolean;
}

interface PreauthorizedStep {
  toolName: string;
  action: string;
  parametersHash: string;
  consumed: boolean;
}

interface ApprovalGrant {
  toolName: string;
  action: string;
  parametersHash: string;
  drawingFingerprint: string;
  expiresAt: number;
}

export interface ApprovalReceipt {
  approvalToken: string;
  expiresAt: string;
  drawingFingerprint: string;
}

// Own codes: without them the runtime guessed CONFLICT (no token) or INTERNAL_ERROR (bad token) from the message.
export class ApprovalRequiredError extends Error {
  readonly code = "CIVIL3D.APPROVAL_REQUIRED";
  readonly rpcCode = -32009;
}

export class ApprovalValidationError extends Error {
  readonly code = "CIVIL3D.APPROVAL_INVALID";
  readonly rpcCode = -32009;
}

const REQUEST_NEW_APPROVAL = "Call civil3d_request_approval again with the same toolName, action and parameters (tokens are single-use, last 5 minutes and are tied to the active drawing), then retry right away with the new approvalToken.";

export type DrawingFingerprintProvider = () => Promise<string>;

const APPROVAL_TOKEN_TTL_MS = 5 * 60 * 1000;
const NO_ACTIVE_DRAWING_FINGERPRINT = "no-active-drawing";
const MUTATING_CAPABILITIES = new Set<ToolCapability>([
  "create",
  "edit",
  "delete",
  "manage",
  "import",
  "export",
]);
const EXPLICIT_APPROVAL_ACTION = /(?:^|_)(?:delete|remove|import|export|save|new|undo|redo|overwrite|replace|publish|promote|sync|fix|remediate)(?:_|$)/i;

export function stableJson(value: unknown): string {
  if (Array.isArray(value)) {
    return `[${value.map((item) => stableJson(item)).join(",")}]`;
  }

  if (value && typeof value === "object") {
    const object = value as Record<string, unknown>;
    return `{${Object.keys(object)
      .sort()
      .map((key) => `${JSON.stringify(key)}:${stableJson(object[key])}`)
      .join(",")}}`;
  }

  return JSON.stringify(value);
}

function hashParameters(parameters: JsonObject): string {
  const normalized = { ...parameters };
  delete normalized.approvalToken;
  delete normalized.idempotencyKey;
  return createHash("sha256").update(stableJson(normalized)).digest("hex");
}

export function isApprovalRequired(target: ApprovalTarget): boolean {
  if (process.env.CIVIL3D_APPROVAL_MODE === "disabled") {
    return false;
  }

  return hasApprovalRisk(target);
}

export function hasApprovalRisk(target: ApprovalTarget): boolean {
  if (target.approvalRisk !== undefined) {
    return target.approvalRisk;
  }

  const mutatesState = target.capabilities.some((capability) => MUTATING_CAPABILITIES.has(capability));
  return (
    target.capabilities.some((capability) => ["delete", "import", "export"].includes(capability)) ||
    EXPLICIT_APPROVAL_ACTION.test(target.action) ||
    (!target.safeForRetry && mutatesState)
  );
}

export async function getActiveDrawingFingerprint(): Promise<string> {
  const drawingInfo = await withApplicationConnection((client) => client.sendCommand("getDrawingInfo", {}));
  return createHash("sha256").update(stableJson(drawingInfo)).digest("hex");
}

export function isNoActiveDrawingError(error: unknown): boolean {
  const code = error && typeof error === "object" && "code" in error
    ? String(error.code)
    : "";
  const message = error instanceof Error ? error.message : String(error);
  return code === "CIVIL3D.NO_DRAWING" || code === "CIVIL3D.NO_ACTIVE_DRAWING" ||
    /no active (?:civil 3d )?drawing|no active (?:civil 3d )?document/i.test(message);
}

export class ApprovalPolicyService {
  private readonly grants = new Map<string, ApprovalGrant>();
  private readonly preauthorizedStep = new AsyncLocalStorage<PreauthorizedStep>();

  public constructor(
    private readonly drawingFingerprint: DrawingFingerprintProvider = getActiveDrawingFingerprint,
    private readonly now: () => number = () => Date.now(),
  ) {}

  private async fingerprintFor(target: ApprovalTarget): Promise<string> {
    try {
      return await this.drawingFingerprint();
    } catch (error) {
      if (target.requiresActiveDrawing === false && isNoActiveDrawingError(error)) {
        return NO_ACTIVE_DRAWING_FINGERPRINT;
      }
      throw error;
    }
  }

  public async requestApproval(
    target: ApprovalTarget,
    parameters: JsonObject,
    ttlMs = APPROVAL_TOKEN_TTL_MS,
  ): Promise<ApprovalReceipt> {
    if (!isApprovalRequired(target)) {
      throw new ApprovalValidationError(
        `'${target.toolName}' action '${target.action}' does not require approval. Execute it directly.`,
      );
    }

    const drawingFingerprint = await this.fingerprintFor(target);
    const expiresAt = this.now() + ttlMs;
    const approvalToken = randomUUID();
    this.grants.set(approvalToken, {
      toolName: target.toolName,
      action: target.action,
      parametersHash: hashParameters(parameters),
      drawingFingerprint,
      expiresAt,
    });

    return {
      approvalToken,
      expiresAt: new Date(expiresAt).toISOString(),
      drawingFingerprint,
    };
  }

  // Only civil3d_batch calls this, after enforcing the batch token that covers this exact step.
  // The step skips the drawing check: earlier steps of the same batch are expected to change it.
  public async runPreauthorizedStep<T>(
    target: ApprovalTarget,
    parameters: JsonObject,
    run: () => Promise<T>,
  ): Promise<T> {
    return await this.preauthorizedStep.run({
      toolName: target.toolName,
      action: target.action,
      parametersHash: hashParameters(parameters),
      consumed: false,
    }, run);
  }

  public async enforce(target: ApprovalTarget, parameters: JsonObject): Promise<void> {
    if (!isApprovalRequired(target)) {
      return;
    }

    const step = this.preauthorizedStep.getStore();
    if (step) {
      if (
        step.consumed ||
        step.toolName !== target.toolName ||
        step.action !== target.action ||
        step.parametersHash !== hashParameters(parameters)
      ) {
        throw new ApprovalValidationError("This call does not match the approved batch step.");
      }
      step.consumed = true;
      return;
    }

    const approvalToken = typeof parameters.approvalToken === "string" ? parameters.approvalToken : undefined;
    if (!approvalToken) {
      throw new ApprovalRequiredError(
        `Approval required for '${target.toolName}' action '${target.action}'. ` +
        "Call civil3d_request_approval with the same toolName, action, and parameters, then retry with approvalToken.",
      );
    }

    const grant = this.grants.get(approvalToken);
    if (!grant) {
      throw new ApprovalValidationError(`Approval token is unknown, expired, or has already been used. ${REQUEST_NEW_APPROVAL}`);
    }

    this.grants.delete(approvalToken);

    if (grant.expiresAt <= this.now()) {
      throw new ApprovalValidationError(`Approval token has expired. ${REQUEST_NEW_APPROVAL}`);
    }

    if (
      grant.toolName !== target.toolName ||
      grant.action !== target.action ||
      grant.parametersHash !== hashParameters(parameters)
    ) {
      throw new ApprovalValidationError(
        "Approval token does not match this tool action and its parameters: the approved parameters (including action) must be identical to this call's. " +
        REQUEST_NEW_APPROVAL,
      );
    }

    const activeDrawingFingerprint = await this.fingerprintFor(target);
    if (grant.drawingFingerprint !== activeDrawingFingerprint) {
      throw new ApprovalValidationError(`The active drawing changed after approval (another action or a drawing switch ran in between). ${REQUEST_NEW_APPROVAL}`);
    }
  }
}

export const approvalPolicy = new ApprovalPolicyService();
