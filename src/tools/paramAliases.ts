type RawArgs = Record<string, unknown>;

// Claude guesses the "obvious" name (name instead of siteName/newName...), which failed the strict
// schema. Copies alias -> canonical for the listed actions only, never overriding a value given.
export function applyParamAliases(
  rawArgs: RawArgs,
  aliases: Record<string, Array<[alias: string, canonical: string]>>,
): RawArgs {
  const action = String(rawArgs.action ?? "");
  const pairs = aliases[action];
  if (!pairs) return rawArgs;
  const args: RawArgs = { ...rawArgs };
  for (const [alias, canonical] of pairs) {
    if (args[canonical] === undefined && args[alias] !== undefined) {
      args[canonical] = args[alias];
      delete args[alias];
    }
  }
  return args;
}
