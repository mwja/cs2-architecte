# Paradox Mods listing: Architecte

The Paradox Mods page text lives here. `tools/sync-listing.sh` copies every block between a
`<!-- BEGIN:Name -->` and `<!-- END:Name -->` marker into `src/Architecte.Mod/Properties/PublishConfiguration.xml`
and escapes it for XML. Edit only between the markers; the notes outside them are not copied.

- The script refuses to run while a block still contains `TODO` (use `--allow-todo` for a test run).
- `ModVersion` is not set here: it is read from `<Version>` in `Directory.Build.props` (currently 1.0.1).
- The thumbnail is fixed: `src/Architecte.Mod/Properties/Thumbnail.png` (rebuild it with `tools/make-thumbnail.sh`).
- Publishing steps: [PUBLISHING.md](PUBLISHING.md).

---

## Mod ID

Leave this empty for the first upload ("Publish"). ModPublisher prints `Mod published with Id=NNNNN`:
put that number here before running "NewVersion" or "Update".

<!-- BEGIN:ModId -->
175257
<!-- END:ModId -->

## Display name

The name shown on Paradox Mods and in the in-game mod browser.

<!-- BEGIN:DisplayName -->
Architecte - Design your own buildings
<!-- END:DisplayName -->

## Short description

One line, plain text (line breaks become spaces). It shows under the name in the mod lists.
Required by ModPublisher. Limit: ModPublisher doesn't check one, and I couldn't confirm the site's limit,
so check it. Other mods use one to three sentences (about 100–250 characters).

<!-- BEGIN:ShortDescription -->
Design your own residential, commercial, industrial or service buildings.
<!-- END:ShortDescription -->

## Long description

Required. The mod page body. The template calls the format "a minimal markdown subset". Published
CS2 mods use `#`/`##` headings, `**bold**`, `*italic*`, `-` bullet lists, links and blank-line
paragraphs. Tables, images and HTML have not been checked: avoid them. The text is copied as is,
so keep lines unindented (four leading spaces could turn into a code block).

Facts you may want to cover (all true for 1.0.0):
- Zones menu → Architecte tab: pick a plot size (up to 16 × 12 cells, 128 m × 96 m), place the plot along a
  road, and the plot editor opens.
- Paint cells (building, courtyard, garden, plaza, walkway, parking, road) or let auto layout do it.
- Zone (residential, commercial, office, industrial, mixed use), density, style (Vanilla, Metro podium, Metro
  terrace), massing, floors min/max (levels 1–5 interpolated), surface or underground parking.
- Built buildings level up L1 → L5 with their own geometry, never get abandoned/condemned (plopped-growable
  protection), windows on every facade, props from the game (trees, benches, lamps, rooftop units).
- Design library, share codes (`ARCH1:` …), "Edit design" from the building's info panel; designs are embedded
  in the save, so a save opens on another PC with the mod.
- Options: driveways/parking lanes and props can be switched off (restart needed).
- Uses Harmony (bundled, MIT). No other mod required.

<!-- BEGIN:LongDescription -->
Architecte rethinks the approach to designing your cities. It lets you designate a number of zoned squares, paint the
tiles you want (building, walkway, parking, plaza, garden, etc), choose the zone you want (RICO + police, fire, health,
schools and electricity generation), and get building.

# Key Features
- *Ploppable plots*: Pick a size and plop a plot, for zones up to 16x12 cells.
- *Vanilla simulation*: The buildings use the vanilla upgrade logic and autogenerate models for the upgraded levels.
- *Custom heights*: Pick a min and max height for your building and watch it grow through the levels.
- *Underground + rear parking*: Opt for underground or rear parking, in those dense urban cores (rear parking needs a road behind it).
- *Eight themes*: Vanilla, Metro podium, Metro terrace, Brick (historic), Glass (contemporary), and the street-row styles Haussmann (Paris), Altbau (German) and Georgian (London), with decorated corner buildings.
- *Service buildings*: Police, fire, clinics, schools (elementary to university) and power plants. Paint service bays and the vehicles park on the plot.
- *Protection*: Buildings designed by you can't be condemned or abandoned.

# How To Use
1. Plop a plot
2. Paint/edit the plot (construction area) to your liking, you'll see a small preview and info about the occupancy, etc.
3. Click build
4. Your building will go through the regular vanilla construction

You can plop a zone and come back to it later, if you want a work-in-progress
look. Any designs you make on the construction site stay auto-saved, and will only
appear once you click build.

# Compatibility
Works alongside the major QoL mods: Find It, Move It, Anarchy and Time and Weather Anarchy. Also plays nicely with
other building and road mods like Platter and Road Builder.

# Experimental
This mod is still early in development, and may break at any time. Backup your saves frequently.

It modifies your save by adding the buildings you construct into it.

# Removal
The mod is safe to remove, though related assets will become grey boxes. If you still have the mod installed, you can
remove all Architecte buildings in the options in the settings menu (Options → Architecte → "Remove all Architecte buildings from this city")
<!-- END:LongDescription -->

## Changelog

Used only by "NewVersion" (required there); the first upload ("Publish") ignores it. Same markdown subset.

<!-- BEGIN:ChangeLog -->
- Fixed: the Edit design button disappeared after editing a placed service building.
- Service bays: more bays now give more vehicles (up to 4x the base fleet). Vehicles beyond the normal fleet add upkeep and jobs like the vanilla garage upgrades. The editor shows the vehicle count and the cap.
- Edited service buildings get their new bays in place; cars park there as they return.
- Service buildings: set the number of floors in the editor (Auto keeps the current height).
<!-- END:ChangeLog -->

## Game version

The "recommended game version". `1.7.*` matches any 1.7 patch (the format other CS2 mods use).

<!-- BEGIN:GameVersion -->
1.7.*
<!-- END:GameVersion -->

## Tags

One per line. ModPublisher always adds `Code Mod` itself, and you need at least one tag. Other tags must match
the tags Paradox Mods offers for Cities: Skylines II (the filter list on the site). I couldn't read that list
from here and the toolchain doesn't include it, so check the site before adding more.

<!-- BEGIN:Tags -->
Code Mod
<!-- END:Tags -->

## Screenshots

One path per line, relative to the repository root (the script turns them into paths ModPublisher can
read). Lines starting with `#` are skipped. The script stops if a file is missing: the 01–08 UI-flow shots
may be renamed or retaken, so check this list after a screenshot update. Paradox Mods shows them in this order, and accepts at most 10.

<!-- BEGIN:Screenshots -->
docs/screenshots/02_how_it_works.jpg
docs/screenshots/20_editor_haussmann_decorate_sides.jpg
docs/screenshots/10_hero_courtyard_blocks_day.jpg
docs/screenshots/21_altbau_row.jpg
docs/screenshots/22_haussmann_corner_decorated.jpg
docs/screenshots/23_georgian_corner_decorated.jpg
docs/screenshots/30_clinic_service_bays_ambulances.jpg
docs/screenshots/41_city_mixed_use_corner_block_tram.png
docs/screenshots/16_podium_towers_L5.jpg
docs/screenshots/12_hero_courtyard_blocks_dusk.jpg
<!-- END:Screenshots -->

## Forum link

Optional: a Paradox forum thread for discussion (one URL).

<!-- BEGIN:ForumLink -->
https://forum.paradoxplaza.com/forum/threads/architecte.1958965/
<!-- END:ForumLink -->

## External links

Optional, one per line: `type URL`. Types ModPublisher accepts: discord, github, youtube, twitch, twitter, x,
paypal, patreon, buymeacoffee, kofi, crowdin, gitlab, gofundme, bluesky. The GitHub repository
(github.com/mwja/cs2-architecte) is private as far as this repo knows: only link it once it is public.

<!-- BEGIN:ExternalLinks -->
github https://github.com/mwja/cs2-architecte
<!-- END:ExternalLinks -->

## AI disclosure

This toolchain version (ModPublisher, November 2026) supports Paradox Mods' AI disclosure:
- `AiTags`: one per line. The allowed values come from Paradox's server. Put any value in and run once: an
  unknown value stops ModPublisher with "Available AiTag values: …" before anything is uploaded. Leave the
  block empty to leave the disclosure tags unchanged.
- `Disclosure`: free text, at most 1000 characters (ModPublisher checks this). Leave it empty to skip it.

Decide what to declare for this mod yourself (the code was written with an AI assistant).

<!-- BEGIN:AiTags -->
<!-- END:AiTags -->

<!-- BEGIN:Disclosure -->
AI was used in the development of this mod. I am a senior software developer and this is a personal project. 
<!-- END:Disclosure -->
