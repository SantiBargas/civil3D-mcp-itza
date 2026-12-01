import { describe, expect, it } from "vitest";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { Client } from "@modelcontextprotocol/sdk/client/index.js";
import { InMemoryTransport } from "@modelcontextprotocol/sdk/inMemory.js";
import { registerTools } from "../src/tools/register.js";

function findTupleItems(node: unknown, path: string, found: string[]): void {
  if (Array.isArray(node)) {
    node.forEach((child, i) => findTupleItems(child, `${path}[${i}]`, found));
    return;
  }
  if (node === null || typeof node !== "object") return;
  for (const [key, value] of Object.entries(node)) {
    if (key === "items" && Array.isArray(value)) found.push(path);
    findTupleItems(value, `${path}.${key}`, found);
  }
}

describe("tool schemas accepted by Claude Desktop", () => {
  it("never use draft-07 tuple items (Claude Desktop drops the tool)", async () => {
    const server = new McpServer({ name: "schema-test", version: "0.0.0" });
    await registerTools(server);
    const [clientTransport, serverTransport] = InMemoryTransport.createLinkedPair();
    const client = new Client({ name: "schema-test", version: "0.0.0" });
    await server.connect(serverTransport);
    await client.connect(clientTransport);
    const { tools } = await client.listTools();
    await client.close();
    await server.close();

    const found: string[] = [];
    for (const tool of tools) findTupleItems(tool.inputSchema, tool.name, found);

    expect(tools.length).toBeGreaterThan(0);
    expect(found).toEqual([]);
  });
});
