import fs from "node:fs";
import path from "node:path";

export type CatalogParameterType = "Double" | "Long" | "String" | "Bool";
export type CatalogValue = number | string | boolean;

export interface CatalogParameter {
  key: string;
  type: CatalogParameterType;
  default: CatalogValue | null;
  enum?: Record<string, CatalogValue>;
}

export interface CatalogSubassembly {
  className: string;
  catalog: string;
  keywords?: string;
  hasSide: boolean;
  parameters: CatalogParameter[];
}

export interface SubassemblyCatalog {
  directory: string;
  version?: string;
  subassemblies: CatalogSubassembly[];
}

const METRIC_CATALOG_FILE = /^C3D Metric (?!VBA )(.+?) Subassembly Catalog\.atc$/i;
const SUPPORTED_VERSIONS = ["2026", "2027"];
// Internal format marker of every stock subassembly ("R2019"), not a design input.
const IGNORED_PARAMETERS = new Set(["version"]);

function parseValue(type: CatalogParameterType, raw: string): CatalogValue | null {
  const text = raw.trim();
  if (text === "") return type === "String" ? "" : null;
  if (type === "Double" || type === "Long") {
    const value = type === "Double" ? Number.parseFloat(text) : Number.parseInt(text, 10);
    return Number.isFinite(value) ? value : null;
  }
  if (type === "Bool") return /^(true|1)$/i.test(text);
  return text;
}

function toParameterType(raw: string): CatalogParameterType {
  if (raw === "Double" || raw === "Long" || raw === "Bool") return raw;
  if (raw === "Boolean") return "Bool";
  return "String";
}

export function parseParamsBlock(block: string): CatalogParameter[] {
  const parameters: CatalogParameter[] = [];
  const opener = /<([A-Za-z_][\w.-]*)\s+DataType="(\w+)"[^>]*?(\/?)>/g;
  let match: RegExpExecArray | null;
  while ((match = opener.exec(block)) !== null) {
    const [, key, rawType, selfClosing] = match;
    const type = toParameterType(rawType);
    const afterTag = opener.lastIndex;
    let rawValue = "";
    let enumValues: Record<string, CatalogValue> | undefined;
    if (!selfClosing) {
      const closing = block.indexOf(`</${key}>`, afterTag);
      const body = closing >= 0 ? block.slice(afterTag, closing) : "";
      const textEnd = body.indexOf("<");
      rawValue = textEnd >= 0 ? body.slice(0, textEnd) : body;
      const enumBlock = body.match(/<Enum>([\s\S]*?)<\/Enum>/);
      if (enumBlock) {
        enumValues = {};
        for (const entry of enumBlock[1].matchAll(/<([A-Za-z_][\w.-]*)[^>]*>([^<]*)<\/\1>/g)) {
          const value = parseValue(type, entry[2]);
          if (value !== null) enumValues[entry[1]] = value;
        }
      }
      if (closing >= 0) opener.lastIndex = closing + key.length + 3;
    }
    if (IGNORED_PARAMETERS.has(key.toLowerCase())) continue;
    parameters.push({
      key,
      type,
      default: parseValue(type, rawValue),
      ...(enumValues && Object.keys(enumValues).length > 0 ? { enum: enumValues } : {}),
    });
  }
  return parameters;
}

export function parseAtcCatalog(xml: string, catalog: string): CatalogSubassembly[] {
  const result: CatalogSubassembly[] = [];
  for (const chunk of xml.split(/<Tool>/).slice(1)) {
    const className = chunk.match(/<DotNetClass[^>]*>\s*([^<\s]+)\s*<\/DotNetClass>/)?.[1];
    if (!className) continue;
    const params = chunk.match(/<Params>([\s\S]*?)<\/Params>/)?.[1] ?? "";
    const keywords = chunk.match(/<Keywords>([^<]*)<\/Keywords>/)?.[1]?.trim().replace(/^_/, "");
    const parameters = parseParamsBlock(params);
    result.push({
      className,
      catalog,
      ...(keywords ? { keywords } : {}),
      hasSide: parameters.some((parameter) => parameter.key.toLowerCase() === "side"),
      parameters,
    });
  }
  return result;
}

function roadCatalogDirsFor(programData: string, version: string): string[] {
  const versionRoot = path.join(programData, "Autodesk", `C3D ${version}`);
  if (!fs.existsSync(versionRoot)) return [];
  return fs.readdirSync(versionRoot, { withFileTypes: true })
    .filter((entry) => entry.isDirectory())
    .map((entry) => path.join(versionRoot, entry.name, "Tool Catalogs", "Road Catalog"))
    .filter((dir) => fs.existsSync(dir));
}

export interface CatalogLocationOptions {
  version?: string;
  configuredDir?: string;
  programData?: string;
}

export function resolveRoadCatalogDir(options: CatalogLocationOptions = {}): { directory: string; version?: string } | null {
  const configuredDir = options.configuredDir ?? process.env.CIVIL3D_ROAD_CATALOG_DIR;
  if (configuredDir && !options.version) {
    return fs.existsSync(configuredDir) ? { directory: configuredDir, version: configuredDir.match(/C3D (\d{4})/i)?.[1] } : null;
  }
  const programData = options.programData ?? process.env.ProgramData ?? "C:\\ProgramData";
  const versions = options.version ? [options.version] : SUPPORTED_VERSIONS;
  for (const version of versions) {
    const directory = roadCatalogDirsFor(programData, version)[0];
    if (directory) return { directory, version };
  }
  return null;
}

const cache = new Map<string, { stamp: string; catalog: SubassemblyCatalog }>();

export function loadCatalogFromDir(directory: string, version?: string): SubassemblyCatalog {
  const files = fs.readdirSync(directory).filter((name) => METRIC_CATALOG_FILE.test(name)).sort();
  const stamp = files.map((name) => `${name}:${fs.statSync(path.join(directory, name)).mtimeMs}`).join("|");
  const cached = cache.get(directory);
  if (cached && cached.stamp === stamp) return cached.catalog;

  const seen = new Set<string>();
  const subassemblies: CatalogSubassembly[] = [];
  for (const name of files) {
    const catalogName = name.match(METRIC_CATALOG_FILE)?.[1] ?? name;
    const xml = fs.readFileSync(path.join(directory, name), "utf8").replace(/^\uFEFF/, "");
    for (const entry of parseAtcCatalog(xml, catalogName)) {
      if (seen.has(entry.className.toLowerCase())) continue;
      seen.add(entry.className.toLowerCase());
      subassemblies.push(entry);
    }
  }
  const catalog: SubassemblyCatalog = { directory, ...(version ? { version } : {}), subassemblies };
  cache.set(directory, { stamp, catalog });
  return catalog;
}

export function loadSubassemblyCatalog(options: CatalogLocationOptions = {}): SubassemblyCatalog {
  const location = resolveRoadCatalogDir(options);
  if (!location) {
    const error = new Error(
      `Civil 3D Road Catalog folder not found${options.version ? ` for version ${options.version}` : ""}. ` +
      "Set CIVIL3D_ROAD_CATALOG_DIR to the folder with the 'C3D Metric * Subassembly Catalog.atc' files.",
    ) as Error & { code: string };
    error.code = "CIVIL3D.OBJECT_NOT_FOUND";
    throw error;
  }
  return loadCatalogFromDir(location.directory, location.version);
}

function normalizeClassName(value: string): string {
  return value.trim().toLowerCase().replace(/^subassembly\./, "");
}

export function findCatalogSubassembly(catalog: SubassemblyCatalog, subassemblyType: string): CatalogSubassembly | undefined {
  const wanted = normalizeClassName(subassemblyType);
  return catalog.subassemblies.find((entry) => normalizeClassName(entry.className) === wanted);
}

export function suggestCatalogSubassemblies(catalog: SubassemblyCatalog, subassemblyType: string, limit = 5): string[] {
  const wanted = normalizeClassName(subassemblyType);
  const scored = catalog.subassemblies.map((entry) => {
    const name = normalizeClassName(entry.className);
    const score = name.includes(wanted) || wanted.includes(name)
      ? 0
      : commonPrefixLength(name, wanted) > 2 ? 1 : (entry.keywords?.toLowerCase().includes(wanted) ? 2 : 3);
    return { className: entry.className, score };
  });
  return scored.filter((entry) => entry.score < 3)
    .sort((a, b) => a.score - b.score || a.className.localeCompare(b.className))
    .slice(0, limit)
    .map((entry) => entry.className);
}

function commonPrefixLength(a: string, b: string): number {
  let i = 0;
  while (i < a.length && i < b.length && a[i] === b[i]) i++;
  return i;
}

export function filterCatalog(catalog: SubassemblyCatalog, query?: string, catalogName?: string): CatalogSubassembly[] {
  const text = query?.trim().toLowerCase();
  const group = catalogName?.trim().toLowerCase();
  return catalog.subassemblies.filter((entry) =>
    (!group || entry.catalog.toLowerCase().includes(group))
    && (!text
      || entry.className.toLowerCase().includes(text)
      || (entry.keywords?.toLowerCase().includes(text) ?? false)
      || entry.catalog.toLowerCase().includes(text)));
}
