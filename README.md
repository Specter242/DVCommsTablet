# Comms Tablet for Derail Valley

A Unity Mod Manager mod for Derail Valley. Pick vehicles and paints by
picture, then aim and use the tablet as you would the comms radio. Hold it
or mount it in the cab to follow a route in Track Ahead and monitor brakes,
supplies, and service warnings in Train Status.

Realistic Firing (1.24.0 and newer) and AI Engineer
(0.15.1 and newer) become apps on it (Firing, Engineers) and retire their
own tablets.

- Players: get it from Nexus Mods,
  https://www.nexusmods.com/derailvalley/mods/1845, or through Unity Mod
  Manager. `PLAYER-README.md` is the readme that ships in the zip.
- Changes: `CHANGELOG.md`.
- License: MIT (`LICENSE`). The game's pictures the tablet shows (icons,
  maps) are drawn from the game at run time; none are in this repository.

## Building

Requires the .NET SDK (see `global.json`), Mono for the contract check, and
an installed Derail Valley with Unity Mod Manager; set `DV_INSTALL_DIR` if
the game is not in the default Steam folder on Linux.

- `scripts/build.sh` builds the mod (Release) against the installed game.
- `scripts/check.sh` checks the mod's contract with the game's assemblies
  under Mono, without Unity: the private members it uses, its Harmony
  targets, and its links to Multiplayer, Custom Car Loader, and Realistic
  Firing when those are installed. `PUBLIC_RELEASE=1 scripts/check.sh`
  checks the public build. `scripts/fetch-check-mods.sh` puts DV Car
  Changer 1.5.4's assemblies (its GitHub release, SHA-256 pinned) in
  `.deps/`, and the check then holds the Change page to that version;
  `scripts/package.sh` always fetches them.
- `scripts/package.sh` builds the public release zip in `dist/`.

The in-game self-test the author runs is not part of this repository; the
public release (`-p:PublicRelease=true`) leaves out its hooks.

## Guest apps

Other mods can put an app on the tablet's home screen: publish a static
class named `<YourAssembly>.CommsTabletApp`, and the tablet finds it and
binds its members by reflection, with no reference to `CommsTablet.dll`.
The full contract (version 3), with its members, when each is called, the
screen, the buttons, versioning, and Realistic Firing's and AI Engineer's
working examples, is in [`GUEST-APPS.md`](GUEST-APPS.md). A mod can
also put its give buttons in the tablet's Settings app, with or without an
app, through `<YourAssembly>.CommsTabletSettings` (contract 3, in the same
guide). `src/CommsTablet/Guests/` is the host side.

## Releases

Each release's zip is attached to its GitHub release here, the same bytes
as on Nexus Mods, and listed in `repository.json` once that release exists.

**1.1.1** (2026-12-27) keeps a mounted tablet in place when you miss a button and improves angled VR presses. Grab the frame or back to move it.

**1.1.0** (2026-12-23) adds climb and braking warnings, traffic and signal indications, the JOBS tab, route exclusions, recent spawns, Sticky Pad mounting and rural passenger stops. It includes the 1.0.1 fixes.

**1.0.1**: Track Ahead finds another way when cars come to stand on its
route; fixes to SERVICE, SPOT and the tabs; and Double Track 2.2.0 or later
draws its own switches in the books, so the tablet no longer does.

**1.0.0**: Track Ahead's routes prefer the main line; LINE UP on a job's
cut sets its switches; SPOT keeps the loco end at the left; and station
maps' buttons no longer cover the compass.

**0.1.14**: Train Status has an OVERVIEW tab; Track Ahead shows your next
action, the distance to standing cars and which way each switch is set; the
home button glows at night; and the tablet no longer freezes at its first
take-out in career.

**0.1.13**: Removed the Switches app (use Map for the switch map;
aim-to-switch moved to the SWITCH tab in Tools).

**0.1.12**: Train Status has a SERVICE tab for your locomotive's supplies,
condition and the nearest service; SPOT shows switches and when the train
is clear of them, and warns of a closed coupler. Tools has an ITEMS tab
that spawns the game's items (with the cheat setting).

**0.1.11**: Train Status has a SPOT tab for switching: the distance to
couple in car lengths, and your train's place on the track it's on.

**0.1.10**: the shop shelf shows a tablet with its price tag; with Realistic
Brakes, Train Status reads the brake of a tender that brakes with its
engine.

**0.1.9**: in Multiplayer, a guest can give themselves a tablet when the
Multiplayer mod doesn't share items; Startup, Damage, and buying work
trains are for the host only.

**0.1.8**: Train Status, a new app (each car's brakes, the train's
weight and length, the jobs on each cut; with Realistic Brakes, its
pressures and cut-outs); Track Ahead no longer flashes a route behind a
moving train.

**0.1.7**: in VR, the game's beam presses the button under its dot, and
the buttons take a fingertip sooner; the inventory icon in the game's own
style.

**0.1.6**: no hang at the first take-out; ROUTE explained on screen and
SET SWITCHES on Track Ahead (Dispatcher license); the tablet in the starting
kit in Free Roam and in careers started with the Expanded or Engineer items.

**0.1.5**: Spawn names what it leaves out, and why; performance
improvements and bug fixes.

**0.1.4**: Track Ahead, a new app (the grades, limits, switches, and
times on the line ahead, to a job or a destination you set); a Map app on
the home screen; mods' give buttons under Equipment in the Settings app,
which now always shows, with "Give me a comms tablet"; guest contract 3,
for those buttons.

**0.1.3**: Double Tracked Valley's switches in the switch books (the
route map re-laid, the booklet's yard pages and a hump yard page), for
Double Track 2.1.1 until it draws them itself or its author asks them
removed; the map's switches on another grid; guest contract 2, for apps
that aim at a car.

**0.1.2**: the Workshop's Change page for DV Car Changer 1.5.4: switch a
car's modifications on and off.

**0.1.1**: Spawn and Paint pictures fit every engine to its tile, and show
the doors and handles.

**0.1.0**: the first release.
