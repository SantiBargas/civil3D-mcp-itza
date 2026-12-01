import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { afterAll, describe, expect, it } from "vitest";
import {
  filterCatalog,
  findCatalogSubassembly,
  loadCatalogFromDir,
  parseAtcCatalog,
  resolveRoadCatalogDir,
  suggestCatalogSubassemblies,
} from "../src/tools/subassemblyCatalog.js";

const FIXTURE = `<Category>
\t<Tools>
\t\t<Tool>
\t\t\t<Properties>
\t\t\t\t<Keywords>_Channel subassembly</Keywords>
\t\t\t</Properties>
\t\t\t<Data>
\t\t\t\t<AeccDbSubassembly>
\t\t\t\t<DotNetClass Assembly="%AECCCONTENT_DIR%\\C3DStockSubassemblies.dll">Subassembly.Channel</DotNetClass>
\t\t\t\t\t<Params>
\t\t\t\t\t\t<Version DataType="String" DisplayName="8103" Description="8104">R2019</Version>
\t\t\t\t\t\t<Depth          DataType="Double" TypeInfo="16" DisplayName="8105" Description="8106">2.0</Depth>
\t\t\t\t\t\t<Sideslope      DataType="Double" TypeInfo="10" DisplayName="8109" Description="8110">1.0</Sideslope>
\t\t\t\t\t\t<LeftMarkedPoint  DataType="String" DisplayName="8113" Description="8114">None</LeftMarkedPoint>
\t\t\t\t\t</Params>
\t\t\t\t</AeccDbSubassembly>
\t\t\t</Data>
\t\t</Tool>\t\t<Tool>
\t\t\t<Data>
\t\t\t\t<DotNetClass Assembly="x.dll">Subassembly.Ditch</DotNetClass>
\t\t\t\t\t<Params>
\t\t\t\t\t\t<Side DataType="Long" DisplayName="10505" Description="10506">0
\t\t                    <Enum>
\t\t\t\t\t\t\t\t<Right DisplayName="10507">0</Right>
\t\t\t\t\t\t\t\t<Left DisplayName="10508">1</Left>
\t\t\t\t\t\t\t</Enum>
\t\t\t\t\t\t</Side>
\t\t\t\t\t\t<DitchWidth     DataType="Double" TypeInfo="16" DisplayName="10521" Description="10522">1</DitchWidth>
\t\t\t\t\t\t<Empty DataType="String" DisplayName="1"/>
\t\t\t\t\t</Params>
\t\t\t</Data>
\t\t</Tool>
\t\t<Tool><Data><Other/></Data></Tool>
\t</Tools>
</Category>`;

describe("subassembly .atc catalog parser", () => {
  const entries = parseAtcCatalog(FIXTURE, "ChannelAndTrenchPipe");

  it("reads class names, defaults and skips tools without a .NET class", () => {
    expect(entries.map((e) => e.className)).toEqual(["Subassembly.Channel", "Subassembly.Ditch"]);
    const channel = entries[0];
    expect(channel.keywords).toBe("Channel subassembly");
    expect(channel.hasSide).toBe(false);
    expect(channel.parameters).toEqual([
      { key: "Depth", type: "Double", default: 2 },
      { key: "Sideslope", type: "Double", default: 1 },
      { key: "LeftMarkedPoint", type: "String", default: "None" },
    ]);
  });

  it("reads Long enums and does not take enum members as parameters", () => {
    const ditch = entries[1];
    expect(ditch.hasSide).toBe(true);
    expect(ditch.parameters.map((p) => p.key)).toEqual(["Side", "DitchWidth", "Empty"]);
    expect(ditch.parameters[0]).toEqual({ key: "Side", type: "Long", default: 0, enum: { Right: 0, Left: 1 } });
    expect(ditch.parameters[2]).toEqual({ key: "Empty", type: "String", default: "" });
  });

  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "atc-"));
  afterAll(() => fs.rmSync(dir, { recursive: true, force: true }));

  it("loads only metric non-VBA catalogs from a folder and finds by short name", () => {
    fs.writeFileSync(path.join(dir, "C3D Metric ChannelAndTrenchPipe Subassembly Catalog.atc"), FIXTURE);
    fs.writeFileSync(path.join(dir, "C3D Metric VBA Basic Subassembly Catalog.atc"), FIXTURE.replace(/Subassembly\.Channel/g, "Subassembly.VbaOnly"));
    fs.writeFileSync(path.join(dir, "C3D Imperial Basic Subassembly Catalog.atc"), FIXTURE.replace(/Subassembly\.Channel/g, "Subassembly.ImperialOnly"));
    const catalog = loadCatalogFromDir(dir, "2026");
    expect(catalog.subassemblies.map((e) => e.className)).toEqual(["Subassembly.Channel", "Subassembly.Ditch"]);
    expect(catalog.subassemblies[0].catalog).toBe("ChannelAndTrenchPipe");
    expect(findCatalogSubassembly(catalog, "channel")?.className).toBe("Subassembly.Channel");
    expect(findCatalogSubassembly(catalog, "Subassembly.Nope")).toBeUndefined();
    expect(suggestCatalogSubassemblies(catalog, "Chanel")).toContain("Subassembly.Channel");
    expect(filterCatalog(catalog, "ditch").map((e) => e.className)).toEqual(["Subassembly.Ditch"]);
  });

  it("honours a configured folder and resolves a version folder under ProgramData", () => {
    expect(resolveRoadCatalogDir({ configuredDir: dir })?.directory).toBe(dir);
    const programData = fs.mkdtempSync(path.join(os.tmpdir(), "pd-"));
    const road = path.join(programData, "Autodesk", "C3D 2027", "esp", "Tool Catalogs", "Road Catalog");
    fs.mkdirSync(road, { recursive: true });
    expect(resolveRoadCatalogDir({ programData, version: "2027", configuredDir: "" })).toEqual({ directory: road, version: "2027" });
    expect(resolveRoadCatalogDir({ programData, version: "2026", configuredDir: "" })).toBeNull();
    fs.rmSync(programData, { recursive: true, force: true });
  });

  const installed = resolveRoadCatalogDir({ configuredDir: "" });
  it.skipIf(!installed)("parses the installed metric Road Catalog", () => {
    const catalog = loadCatalogFromDir(installed!.directory, installed!.version);
    expect(catalog.subassemblies.length).toBeGreaterThan(100);
    const channel = findCatalogSubassembly(catalog, "Subassembly.Channel");
    expect(channel?.hasSide).toBe(false);
    expect(channel?.parameters.map((p) => p.key)).toEqual(expect.arrayContaining(["Depth", "BottomWidth", "Sideslope", "LiningDepth"]));
    expect(findCatalogSubassembly(catalog, "TrenchPipe1")).toBeDefined();
    expect(findCatalogSubassembly(catalog, "BasicLane")?.hasSide).toBe(true);
  });
});
