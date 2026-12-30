# Procedural textures

Everything here is generated in code. **No third-party images, photos or texture packs are used**,
so the atlases have no licensing strings attached. (Optional CC0 packs, if they ever arrive, go in
`docs/ASSET_LICENSES.md`.)

## Files

| File | What |
|---|---|
| `TextureImage.cs`, `StandardAtlasLayout.cs` | contracts (lead-owned): RGBA8 image, `SurfaceKind`, 4 x 4 atlas grid |
| `Noise.cs` | deterministic **periodic** value / gradient noise, fBm, Worley (integer-hashed lattices) |
| `TileCanvas.cs` | `Sample` (per-texel material), `TileContext` (metres ↔ texels, AA box/line helpers), `TileRasterizer` (shading, Sobel normals, padding bleed, quantisation) |
| `ThemePalette.cs` | the per-theme knobs: colours, wall material, window sizes, trim/roof kinds |
| `SurfacePainter.cs` | what each `SurfaceKind` tile depicts, drawn in metres like an elevation |
| `ProceduralTextureThemes.cs` | `ITextureThemeGenerator` implementation |
| `../Export/PngWriter.cs`, `PngReader.cs` | PNG encoder (RGBA8, adaptive filters, zlib via `DeflateStream`) and a small verifying decoder |

## Themes

| id | look |
|---|---|
| `vanilla` | CS2-growable feel: warm beige render upper floors, brick ground floor, off-white frames with sills and lintels, Juliet-balcony alt bay, clay pan-tile roof, gravel flat roof |
| `metro-podium` | downtown: light limestone panels, tall dark-bronze framed windows, ribbon window + spandrel alt bay, blue-grey curtain wall with slim dark mullions, membrane roof, slate, large stone paving |
| `metro-terrace` | warm board-marked concrete, brick base, big timber-framed windows, planter-box alt bay with foliage, green-tinted glass, ribbed terracotta trim, shrubby gardens |
| `brick`, `brick-brown`, `brick-dark` | old American main street: brick in common bond (red / brown / dark), segmental brick arches with keystones, stone sills, one-over-one sashes, tall arched alt bay, cast-iron shopfronts with prism transoms and a sign band, striped awnings, corbelled cornice with a cream coping, dark tar roofs |
| `glass` | contemporary glass and concrete: floor-to-ceiling glazing between exposed slab edges and concrete columns, glass balconies (alt bay), curtain walls with concrete slab edges, glass lobby on a dark plinth, light membrane roofs |

Ids equal the style ids (`IBuildingStyle.TextureThemeId`), except for style variants: the brick style draws a design
with `brick`, `brick-brown` or `brick-dark` (`StyleBase.TextureThemeFor`, option `brick.tone`, else from the seed).
Every theme is one atlas (about 4.2 MB of VRAM at BC3 with 256 px tiles); the game creates it only when a design
uses it.

New palette options (`Head`, `CommonBond`, `Shop`, `GlassBalustrade`, `CurtainSlab`, `SlabLines`,
`MembraneMidSheetEdge`, ...) default to the original behaviour, so the older themes stay byte-identical
(`LegacyOutputGoldenTests`). Colours that a later colour-variation mask would tint stay separate palette fields:
walls `Wall`/`Ground` (+`Mortar`), trim and frames `TrimColor`/`Frame`/`Sill`/`Lintel`, roof `RoofColor`.

## Atlas

`StandardAtlasLayout`: 4 x 4 tiles, tile index = `(int)SurfaceKind`, row 0 at the top. The inner
`tileSize - 2 * PaddingPixels` texels map to the tile's UV rectangle and to
`TileWorldSize(kind)` metres (a `WallWindowed` tile is one 3.0 m x 3.2 m bay x storey). The padding
repeats the nearest inner texel in all three maps. Tile content is periodic in x (and in y for tiles
that stack: walls, curtain wall, roofs, ground), so repeated tiles don't seam. `Shopfront`, `Entrance`
and `Trim` only repeat sideways. Tile 14 `Driveway` (road cells: asphalt with a dashed centre line along t at
x = 4 m; x < 3.2 m is left unmarked so junction cells can map that strip) and tile 15 `ParkingBay` (parking
cells: two 4 m bays, aisle at t = 0, dividers and an end line) are mapped per cell with rotated UVs by
`Geometry/SiteGround.cs`.

## Channel conventions (what the game layer receives)

All images are RGBA8, **top row first** (PNG order; Unity's row 0 is the bottom, so flip when uploading).

* **Albedo**: RGB = base colour (authored in sRGB, so import as sRGB). It carries soft baked contact
  shadows and grime but no directional lighting. A = 255.
* **Normal**: tangent space, **OpenGL / Unity convention**: R = +X (increasing U), G = +Y (increasing V,
  "green up"), B = +Z (out of the surface). Encoded as `floor(n * 127.5 + 128)`, so flat is exactly
  `(128, 128, 255)`. A = 255. Not DXT5nm-swizzled: import it as a normal map, linear.
* **Mask** (HDRP-like, linear):
  * R = metallic (0–255).
  * G = ambient occlusion (255 = unoccluded).
  * B = **window / emissive mask**: 255 where a texel is fully covered by glass that could light up at
    night, partial at anti-aliased glass edges, 0 everywhere else. (HDRP's own mask map uses B as a
    detail mask, so the game integration may move this into an emissive map.)
  * A = smoothness (HDRP smoothness = 1 − roughness).

* **Control** (colour variation, only with `Generate(theme, size, colorVariation: true)`, `ColorVariation.cs`):
  RGB = weight of the game's colour channel 0 (walls: `Wall`/`Ground` when the ground floor is the same material,
  brick but not its mortar), 1 (trim and window frames: cornices, slab edges, sills, lintels, frames, mullions) and
  2 (roofs); 0 = untinted (glass, paving, asphalt, grass, mechanical, shopfront paint, sign plates, awnings, mortar,
  railings). A = 255. Half the atlas resolution (512² at 256 px tiles, RGBA32 uncompressed with mips, ~1.3 MB VRAM
  per theme). With it, **Albedo becomes neutral**: old albedo ÷ (default colours mixed by the mask as the GPU samples
  it), in linear space, so `DefaultTints` on the neutral albedo reproduce the old albedo (mean error < 0.1/255; tested
  in `ColorVariationTests`). `LegacyAlbedo` keeps the painted one. The colour pipeline uses `Math.Pow` (sRGB ↔ linear),
  so it is deterministic per runtime, not bit-identical across runtimes like the painted maps.

Glass is drawn as a perfectly flat, recessed plane, so its normals are exactly flat. Blinds and curtains
only tint the colour. Per-pane tint and brightness vary everywhere. Blinds and curtains appear only in
`FarFacade`, which has 16 distinct windows. Near-detail window tiles repeat on every bay, so a blind
there would show up identically on every window.

## Determinism and performance

Same theme id + tile size → byte-identical images. Noise lattices use integer hashing (no
`System.Random`, no transcendental `Math` calls; only `+ - * /`, `Floor`, `Sqrt`), and everything is
single-threaded in a fixed order. Measured on .NET 8 (Release, one thread): about 0.1 s per theme at
tileSize 128 and about 0.3 s at 256. The game should cache the result per theme.

PNG pixel data round-trips exactly. The compressed bytes depend on the runtime's DEFLATE, so compare
decoded pixels, not files.

## Adding a theme

1. Add a factory to `ThemePalette` (copy the closest one and change colours, `UpperWall`/`GroundWall`
   material, `Main`/`Alt` window specs, `AltKind`, `Trim`, `Roof`, paver size…).
2. Add the id constant, the `Ids` entry and the `PaletteFor` case in `ProceduralTextureThemes`.
3. If it needs a new motif (e.g. a new wall material), add an enum value in `ThemePalette.cs` and a
   painter method in `SurfacePainter.cs`. Keep features periodic in the tile: use `TileContext.Period`,
   `RepeatX/RepeatY` and wrap lattice indices with `Noise.Wrap`.
4. Add the id to the theory data in `tests/Architecte.Core.Tests/Textures/ProceduralTextureThemesTests.cs`.
