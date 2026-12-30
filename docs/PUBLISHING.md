# Publishing Architecte on Paradox Mods

## What the official toolchain does

The in-game Modding Toolchain (Options → Modding) installs
`Cities2_Data/Content/Game/.ModdingToolchain/` with `Mod.props`, `Mod.targets`, a project template
(`ColossalOrder.ModTemplate.1.0.0.nupkg`) and **ModPublisher**. A template project publishes from Visual Studio
or Rider with one of three publish profiles (`Properties/PublishProfiles/*.pubxml`):

| Profile | ModPublisher command | Use |
|---|---|---|
| PublishNewMod | `Publish` | first upload; `ModId` must be empty or 0 |
| PublishNewVersion | `NewVersion` | new version of a published mod; needs `ModId` and `ChangeLog` |
| UpdatePublishedConfiguration | `Update` | change the page text, images and tags only, no new files; needs `ModId` |

`Mod.targets` then runs:

```
ModPublisher.exe <Command> "<project>/Properties/PublishConfiguration.xml" -c "<LocalMods>/<ModName>" -v
```

Architecte doesn't import `Mod.props`/`Mod.targets` (it builds on Linux against the game DLLs, see the csproj),
so those profiles aren't wired up. Run ModPublisher yourself with the same arguments. The content folder is the
staged mod from `tools/deploy.sh`. The toolchain's ModPostProcessor step only matters for Burst code, and
Architecte has none.

What ModPublisher checks (decompiled from the November 2026 version that ships with game 1.7):
- Required: `DisplayName`, `ShortDescription`, `LongDescription`, `Thumbnail`, `ModVersion`, `GameVersion`, at
  least one `Tag` (it always adds `Code Mod` itself). `NewVersion` also requires `ModId` and `ChangeLog`.
- `Disclosure` (AI disclosure text) is limited to 1000 characters. `AiTag` values are checked against Paradox's
  server list, and an unknown value prints the allowed ones. No other length limits are checked on your machine;
  the site may still apply its own.
- Paths (`Thumbnail`, `Screenshot`) are resolved against the **current directory**, so run it from
  `src/Architecte.Mod`.
- A missing thumbnail falls back to a built-in 950 × 500 placeholder. Ours is a 512 × 512 PNG
  (`src/Architecte.Mod/Properties/Thumbnail.png`, made by `tools/make-thumbnail.sh`). Other CS2 mods use square
  thumbnails, but the exact size the site recommends is not stated anywhere I could find.

## Quick way

In your own terminal (it prompts for your Paradox email and password):

```
tools/publish.sh            # first upload (Publish)
tools/publish.sh NewVersion # later versions
tools/publish.sh Update     # page text, screenshots or tags only
```

It syncs the listing, builds the release and runs ModPublisher natively with a temporary login file that is
deleted afterwards.

`NewVersion` uploads the files and the changelog only: the page's description, screenshots and tags are left as
they were. When those changed too, run `tools/publish.sh Update` afterwards. The `kernel32` DllNotFound error at
the end (ModPublisher's Windows-only temp-folder cleanup) is harmless on Linux.

## Steps

1. **Write the listing** in `docs/LISTING.md` (short and long description, changelog; check tags and screenshots).
2. **Generate the config:** `tools/sync-listing.sh` writes `src/Architecte.Mod/Properties/PublishConfiguration.xml`.
   It refuses while a block still says TODO or a screenshot is missing. `--check` only validates.
3. **Build and stage:** `tools/deploy.sh` (no flags). This builds Release and stages `artifacts/deploy/Architecte`,
   the files that get uploaded: the DLLs, UI, images and licence notices.
4. **Check the staged folder in game first** (`tools/deploy.sh --install` with the game closed), then **remove the local
   copy** (`tools/deploy.sh --uninstall`) before you subscribe to the published version. Otherwise both load.
5. **Publish** (pick one of the options below):
   ```
   cd src/Architecte.Mod
   <ModPublisher> Publish Properties/PublishConfiguration.xml -c ../../artifacts/deploy/Architecte -v
   ```
   It prints `Mod published with Id=NNNNN`. Put that number in the `ModId` block of `docs/LISTING.md` and run
   `tools/sync-listing.sh` again, then commit.
6. **Later versions:** bump `<Version>` in `Directory.Build.props` (and `UI/mod.json`, `UI/package.json`), write the
   changelog, run steps 2–3, then `NewVersion` instead of `Publish`. Text or screenshots only: `Update`.

### A safe offline test

`Update` with an empty `ModId` stops at argument validation, before any login or network call. It shows that
the XML parses and lists any missing field:

```
cd src/Architecte.Mod
DOTNET_ROLL_FORWARD=Major ~/.dotnet/dotnet "<toolchain>/ModPublisher/ModPublisher.dll" Update Properties/PublishConfiguration.xml -c ../../artifacts/deploy/Architecte -v
# expected: "ModId must be set in configuration" and nothing else
```

This was tested on this machine: ModPublisher runs on Linux under the installed .NET 8 runtime with
`DOTNET_ROLL_FORWARD=Major`, because it is a framework-dependent .NET 6 app.

## Linux / Proton

The toolchain is made for Windows: the profiles call `ModPublisher.exe` and `Mod.targets` uses Windows user
environment variables. ModPublisher itself is portable .NET (`ModPublisher.dll`), so the options are:

**A. Run it natively with dotnet (worth trying first).**
`<toolchain>` = `~/.local/share/Steam/steamapps/common/Cities Skylines II/Cities2_Data/Content/Game/.ModdingToolchain`.

```
DOTNET_ROOT=$HOME/.dotnet DOTNET_ROLL_FORWARD=Major ~/.dotnet/dotnet "<toolchain>/ModPublisher/ModPublisher.dll" \
  Publish Properties/PublishConfiguration.xml -c ../../artifacts/deploy/Architecte -v
```

Login: by default ModPublisher reuses the game's own Paradox login. It looks for it in
`<LocalApplicationData>/../LocalLow/Colossal Order/Cities Skylines II/.pdxsdk`. On Linux that resolves to
`~/.local/LocalLow/...`, which doesn't exist, because the game's copy lives in the Proton prefix
(`~/.local/share/Steam/steamapps/compatdata/949230/pfx/drive_c/users/steamuser/AppData/LocalLow/Colossal Order/Cities Skylines II`).
The `CSII_PDXCACHEPATH` / `CSII_PDXMODSPATH` overrides are read as *Windows user* variables, which .NET ignores
on Linux. Two ways around that:
- Log in explicitly: `--noAutoLogin -e <email> -p <password>`, or `-l <file>` with the email and password on two
  lines. Keep that file outside the repo and delete it afterwards. ModPublisher then keeps its session cache in
  `~/.local/LocalLow/Colossal Order/Cities Skylines II/.pdxsdk`, outside the game.
- Or point `~/.local/LocalLow/Colossal Order/Cities Skylines II` at the prefix folder with a symlink, so the
  in-game login is reused. Untested: the SDK might store that session in a Windows-only way.

None of this was run against the live service (no login or upload was attempted), so the first real run is the
test. If it fails at login or upload, use B or C.

**B. Under Proton/Wine.** `ModPublisher.exe` needs a Windows .NET 6 (or later) runtime installed *inside* a
Wine prefix. The game's prefix doesn't have one, and installing it there means changing the game's prefix, so use
a separate prefix. More setup than A, for the same result.

**C. On Windows (most reliable).** Install the toolchain from the game (Options → Modding), copy
`artifacts/deploy/Architecte`, `src/Architecte.Mod/Properties/` and `docs/screenshots/` keeping the same
relative layout, then run the same `ModPublisher.exe Publish …` command from `src\Architecte.Mod`.

## Before the first upload

- [ ] `docs/LISTING.md`: descriptions, changelog, tags, screenshot list, links, AI disclosure decision
- [ ] `tools/sync-listing.sh` passes without `--allow-todo`
- [ ] Versions agree: `Directory.Build.props` `<Version>`, `UI/mod.json`, `UI/package.json` (the script copies
      ModVersion from Directory.Build.props)
- [ ] `tools/deploy.sh` succeeds; staged folder tested in game with a new city and an existing save
- [ ] No `ModsData/Architecte/autotest.json` or `dev.flag` on the test machine (they enable developer mode)
- [ ] Local copy removed (`tools/deploy.sh --uninstall`) before subscribing to the published mod
