import { withApplicationConnection } from "../utils/ConnectionManager.js";
import { isNoActiveDrawingError } from "../tools/approvalPolicy.js";

export interface ProjectContext {
  drawingInfo: unknown | null;
  objectTypes: string[];
  selectedObjects: unknown[];
}

export async function getProjectContext(selectedObjectLimit = 25): Promise<ProjectContext> {
  let context: Partial<ProjectContext>;
  try {
    context = await withApplicationConnection(async (appClient) =>
      appClient.sendCommand("getProjectContext", { selectedObjectLimit }),
    ) as Partial<ProjectContext>;
  } catch (error) {
    // Without a drawing the request may be exactly "open/create a drawing": plan it instead of failing.
    if (!isNoActiveDrawingError(error)) throw error;
    context = {};
  }

  return {
    drawingInfo: context.drawingInfo ?? null,
    objectTypes: Array.isArray(context.objectTypes) ? context.objectTypes : [],
    selectedObjects: Array.isArray(context.selectedObjects) ? context.selectedObjects : [],
  };
}
