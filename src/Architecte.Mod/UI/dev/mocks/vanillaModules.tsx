// Harness stand-ins for vanilla modules the UI looks up in the module registry. None are needed at the moment
// (missing entries resolve to undefined and the UI falls back to its own components); in game the real modules are used.
export const vanillaModules = new Map<string, any>([]);
