// Adapted from Road Builder (https://github.com/JadHajjar/RoadBuilder-CSII, MIT, (c) 2024 JadHajjar), see
// THIRD_PARTY_NOTICES.md. The CS2 UI loader reads the `hasCSS` export of the module to decide whether to load
// the sibling .css file.
const { RawSource } = require("webpack").sources;

exports.CSSPresencePlugin = class CSSPresencePlugin {
  apply(compiler) {
    compiler.hooks.compilation.tap("CSSPresencePlugin", (compilation) => {
      compilation.hooks.processAssets.tap(
        { name: "CSSPresencePlugin", stage: compilation.PROCESS_ASSETS_STAGE_ADDITIONS },
        () => {
          const hasCSS = Object.keys(compilation.assets).some((a) => a.endsWith(".css"));
          for (const chunk of compilation.chunks) {
            for (const file of chunk.files) {
              if (!file.endsWith(".mjs")) continue;
              const source = compilation.getAsset(file).source.source().toString();
              const updated = source.replace("export {", `const hasCSS = ${hasCSS}; export { hasCSS, `);
              compilation.updateAsset(file, new RawSource(updated));
            }
          }
        }
      );
    });
  }
};
