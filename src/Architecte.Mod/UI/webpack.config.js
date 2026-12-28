// CS2 Gameface UI module build. Layout follows Road Builder's webpack config (MIT, see THIRD_PARTY_NOTICES.md),
// but the output goes to a LOCAL folder (UI/build/), never to the game's Mods folder. The mod csproj copies
// build/Architecte.mjs, build/Architecte.css and build/images/ next to Architecte.dll.
const path = require("path");
const MOD = require("./mod.json");
const MiniCssExtractPlugin = require("mini-css-extract-plugin");
const TerserPlugin = require("terser-webpack-plugin");
const { CSSPresencePlugin } = require("./tools/css-presence");

const OUTPUT_DIR = path.resolve(__dirname, "build");

const banner = `
 * Cities: Skylines II UI Module
 *
 * Id: ${MOD.id}
 * Author: ${MOD.author}
 * Version: ${MOD.version}
 * Dependencies: ${MOD.dependencies.join(",")}
`;

module.exports = {
  mode: "production",
  stats: "errors-warnings",
  entry: { [MOD.id]: "./src/index.tsx" },
  // The game provides these at runtime on `window`.
  externalsType: "window",
  externals: {
    react: "React",
    "react-dom": "ReactDOM",
    "cs2/modding": "cs2/modding",
    "cs2/api": "cs2/api",
    "cs2/bindings": "cs2/bindings",
    "cs2/l10n": "cs2/l10n",
    "cs2/ui": "cs2/ui",
    "cs2/input": "cs2/input",
    "cs2/utils": "cs2/utils",
    "cohtml/cohtml": "cohtml/cohtml",
  },
  module: {
    rules: [
      { test: /\.tsx?$/, use: "ts-loader", exclude: /node_modules/ },
      {
        test: /\.s?css$/,
        include: path.join(__dirname, "src"),
        use: [
          MiniCssExtractPlugin.loader,
          {
            loader: "css-loader",
            options: {
              url: true,
              importLoaders: 1,
              modules: {
                auto: true,
                namedExport: false,
                exportLocalsConvention: "camelCase",
                localIdentName: "arch_[local]_[hash:base64:3]",
              },
            },
          },
          "sass-loader",
        ],
      },
      {
        test: /\.(png|jpe?g|gif|svg)$/i,
        type: "asset/resource",
        // Prefixed: coui://ui-mods/ is shared by every UI mod.
        generator: { filename: "images/Architecte_[name][ext][query]" },
      },
    ],
  },
  resolve: {
    extensions: [".tsx", ".ts", ".js"],
    modules: ["node_modules", path.join(__dirname, "src")],
    alias: { "mod.json": path.resolve(__dirname, "mod.json") },
  },
  output: {
    path: OUTPUT_DIR,
    filename: "[name].mjs",
    library: { type: "module" },
    publicPath: "coui://ui-mods/",
    clean: true,
  },
  optimization: {
    minimize: true,
    minimizer: [new TerserPlugin({ extractComments: { banner: () => banner } })],
  },
  experiments: { outputModule: true },
  performance: { hints: false },
  plugins: [new MiniCssExtractPlugin({ filename: "[name].css" }), new CSSPresencePlugin()],
};
