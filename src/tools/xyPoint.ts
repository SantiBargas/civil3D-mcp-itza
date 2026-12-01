import { z } from "zod";

// Not z.tuple: it emits draft-07 tuple `items: [...]`, which Claude Desktop rejects (JSON Schema 2020-12).
export const XyPointSchema = z.array(z.number()).length(2);
