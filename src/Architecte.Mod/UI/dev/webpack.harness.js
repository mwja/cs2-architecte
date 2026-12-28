// Dev harness build: same loaders as the game build, but React is bundled and cs2/* point at browser mocks.
// `rem` is the game's scaled pixel; in a browser 1rem = 16px, so the harness sets html { font-size: 1px }.
const path = require("path");
const base = require("../webpack.config.js");
const MiniCssExtractPlugin = require("mini-css-extract-plugin");

const root = path.resolve(__dirname, "..");
module.exports = {
  ...base,
  mode: "development",
  devtool: "source-map",
  context: root,
  entry: { harness: "./dev/harness.tsx" },
  externals: {},
  externalsType: undefined,
  experiments: {},
  optimization: { minimize: false },
  output: { path: path.join(root, "build-harness"), filename: "[name].js", publicPath: "", clean: true },
  resolve: {
    ...base.resolve,
    alias: {
      ...base.resolve.alias,
      "cs2/api": path.join(__dirname, "mocks/api.ts"),
      "cs2/ui": path.join(__dirname, "mocks/ui.tsx"),
      "cs2/l10n": path.join(__dirname, "mocks/l10n.ts"),
    },
  },
  module: {
    rules: base.module.rules.map((r) =>
      String(r.test) === String(/\.(png|jpe?g|gif|svg)$/i) ? { ...r, generator: { filename: "images/Architecte_[name][ext]" } } : r
    ),
  },
  plugins: [
    new MiniCssExtractPlugin({ filename: "[name].css" }),
    {
      apply(compiler) {
        compiler.hooks.thisCompilation.tap("HarnessHtml", (compilation) => {
          compilation.hooks.processAssets.tap({ name: "HarnessHtml", stage: compilation.PROCESS_ASSETS_STAGE_ADDITIONAL }, () => {
            const html = `<!doctype html><html><head><meta charset="utf-8"><title>Architecte UI harness</title>
<style>html{font-size:1px}body{margin:0;font-size:14px}.harnessToolOptions{background:rgba(24,38,58,0.92);border-radius:4px;padding:4px 0}.harnessNumber{min-width:70px;text-align:center;color:white}</style><link rel="stylesheet" href="harness.css"></head>
<body><div id="root"></div><script src="harness.js"></script></body></html>`;
            compilation.emitAsset("index.html", new compiler.webpack.sources.RawSource(html));
          });
        });
      },
    },
  ],
};
