# Changelog

What changes from one release to the next, newest first. Add each user-visible change under **Unreleased** as it is
made; on release, the section is renamed to the version and becomes the GitHub release notes.

## [Unreleased]

## [1.7.0] - 2026-12-24

### Added

- Tessera's Roll is shown as what it is, a sequencer and a mixer:
  - its audio side is a box of its own, `Roll · Mixer`, taking the sound of every track and giving MAIN: voices end there, effects patched between a Track Out's OUT and IN are its send/returns, and the sequencer is no longer part of a feedback loop;
  - a Track Out, Drum Out or Auto Out shows the track it plays (`Track Out · Bass`), and a voice played by a named track, or whose sound goes back to one, takes its name instead of `Voice 1`;
  - Auto Out's jacks and cable intents name the automation lane (`AUTO 1 · Filter sweep`), Drum Out's jacks the drum (`Snare velocity`);
  - a track's note effects are on its box (`Arpeggiator → Echo`), and the module sheet, tooltips and `modpatch info` list what no cable shows: voices, note effects, modulators, automation and what it moves, levels and sends.
- Web app: while a patch loads, the page is frozen under a cover naming the file being loaded.

### Fixed

- Tessera's Track Out and Roll jacks have the names the modules give them (`IN left`, `Velocity`, `MAIN left`), and the cables carrying their sound are audio, not modulation.

## [1.6.0] - 2026-12-11

### Added

- Atomic rigs: Atomic modules bonded edge to edge are one box per rig side, titled by their members (`CLK · CV×4 · SEQ`), shown even without a cable, with a role from what they hold (sequencer, LFO or envelope, oscillator, waveshaper, mixer…). A SEQ's output is typed from the block it steps (triggers, notes, chords, curves, a sound), CLK's jacks are renamed in its Hz variant, and cables between members stay inside the box. Rig files (`.vcvs`) open in the web app.
- Patches keeping Rack's or Cardinal's default cable colors are recognized: when most cables whose ports say what they carry disagree with their color, the colors are ignored and a diagnostic says so. "Cable colors" option in the web app, `--colors=auto|follow|ignore` on the command line.
- Port names for about 900 more modules (3,348 with ports, up from 2,524): the VCV Library plugins the catalog lacked, ranked by GitHub stars (the Library shows no download counts), from 5 stars up, among them Atomic, RJModules, monome, LunettaModula, TheXOR, Autodafe and the 4ms packs; plus Tessera and Wireworks, now in the neilbgr Cardinal edition.
- Newer versions of plugins Cardinal bundles an older copy of (Stoermelder PackOne, Bidoo, voxglitch, Befaco, JW-Modules, Venom, CVfunk, forsitan…): their recent modules are now known.
- Library names and tags refreshed to the VCV Library of 2026-12-09.

### Fixed

- The catalog keeps the ports of modules a newer plugin version dropped (Bidoo MU and dFUZE, Impromptu Semi-Modular Synth): patches still use them.
- The source scan no longer stops on an enum entry with a negative value (`NO_INPUT = -1`).


## [1.5.0] - 2026-11-09

### Fixed
- An oscillator patched into a control input of an effect or a mixer (a delay's Clock, an FM input…) was treated as
  audio, with a "color says Gate" warning: its cable color now decides, as for any other modulation.
- Modules tagged "Switch" (Bogaudio SWITCH…) were controllers, with their output typed CV: they are now switches, whose
  output carries what they route (pitch in, pitch out). A switch typed before what feeds it no longer keeps a wrong
  type, and its output into a 1V/octave input stays pitch.
- An effect's or an oscillator's output into a utility (a reverb into a min/max…) was CV: it is audio, unless it goes
  into an input named CV.
- With no known cable color, a logic module's inputs (Bogaudio BOOL…) take gates, unless it's also something else
  than logic or clocks (a sample and hold, a switch, a waveshaper…); an envelope follower's input takes audio, a sample
  and hold's takes CV (a noise into it is a random voltage source).
- A cable leaving an insert (stacked under its host) was ordered as if it left the host, which could cross it with
  the host's own cables (the audio output put under what the insert feeds).

### Changed
- Fewer crossings where they hurt: a cable linking two neighbouring boxes is kept clear of crossings before long
  cables on their way further, so a chain (MIDI → keyboard → zones) reads straight, and neighbouring boxes swap
  places when that removes crossings.

## [1.4.1] - 2026-11-04

### Fixed
- A module's panel preview could stay blank for good: one failed load (network, the Library being slow) marked it as
  missing forever. A failure is now remembered for a day only, the old list is dropped, and a broken image is tried again.

## [1.4.0] - 2026-11-04

### Added
- A module patched into itself (an output back into its own FM or feedback input) shows its cable, a tight loop
  from its lowest output just under its box into its lowest input, crossing nothing; such modules count as feedback
  loops (folded boxes hint at them, `inspect` lists them).
- The Info tab lists the patch's feedback loops.
- The **?** menu has a legend of the cable styles: colors by signal, thicker for merged cables, dash-dot for feedback,
  dashes for what a scope watches, a dashed box for an insert.
- The Info tab groups modules of the same kind on one row, with their count; a click on it lists the instances.
- The Info tab links to one VCV Library page with all the patch's modules, as Rack does for missing modules, to add
  them to your account.
- A **Cardinal compatibility** option, on by default, in the Info tab and the Diagram tab's Options: turned off, the
  Info tab's Cardinal column and the module sheet's Cardinal note go away, for Rack-only users. Remembered by the browser.

### Changed
- "Your patch never leaves your browser" stands out on the welcome page and at the top of the **?** menu.
- The sample patch has a scope on its output, to show how scopes and displays are drawn.
- The **?** menu is easier to read: short sections (Explore, Layers, Cables) with more room, and it stays on screen
  on a phone.
- The Modules tab is now the **Catalog** tab: it edits your module catalog, and its old name read as the list of the
  patch's modules (that list is in the Info tab). Links with `?tab=modules` still open it.
- Feedback cables are drawn dash-dot (scope links keep their plain dashes) instead of carrying a "↺ feedback" tag; the
  standalone SVG legend explains it.
- Renamed from VCV Patch Tools to **Modular Patch Tools** (VCV is a trademark of VCV): the repository is now
  github.com/neilbgr/ModularPatchTools, the web app neilbgr.github.io/ModularPatchTools (the old address redirects,
  and what the browser remembered is kept), and the command line `modpatch` instead of `vcvpatch`.

### Fixed
- A module that hears an oscillator and goes back into its FM, sync or CV input is a feedback loop, drawn as such,
  instead of an insert tucked under the oscillator. Inserts still need to return into an input that takes audio.
- In a loop, the cable going back into a modulation input (a mixer's level CV, an oscillator's FM…) is the one drawn
  as feedback, so the signal path keeps reading left to right.
- The audio interface the sound leaves through stays in the last column, even when a loop could pull it back.
- Scopes and displays watching the same signal (a loudness meter and a VU meter on the master) are stacked in the
  order their cables come in, so the cables no longer cross.
- A scope's cables are as thick as the signal and the cables they stand for (an L/R pair is a thick line), still dashed.
- Far fewer modules get a role guessed as "controller" (a forum user's VCV Merge did):
  - VCV Fundamental's Merge, Split, Sum, Mult, Compare, Gates, Push, Rescale and Mid/Side have their role;
  - about 430 modules tagged only "Utility" or "Polyphonic" take the role their VCV Library description points to
    ("Split polyphonic input to 16 outputs" is a router), still reported as a guess, "from its VCV Library description";
  - more tags count (MIDI, Tuner, Panning, Ring modulator, Function generator, Recording, Multiple, Attenuator, and tags
    packed in one string like "Mixer, Utilities"), and more name keywords (Merge, Split, Mute, Count, Chord…), short
    ones only where a word starts ("AutoScale" is no oscillator);
  - a few modules whose description says nothing got their role from their documentation (Qwelk Wrap, JW MinMax…).
- An insert that also feeds another module (a reverb in a filter's insert feeding a detector) no longer has its
  send arrow landing on its own output: the send and the return take the top slot of their side.

## [1.3.1] - 2026-11-04

### Fixed
- Modules tagged with one of Rack's other names for a tag ("Drums", "Percussion", "Clock", "S&H", "EQ"…) take the
  role of that tag instead of a guessed controller; unknown modules named like drums ("Kick", "Snare", "Perc"…) are
  guessed as voices.

### Changed
- Web app: the notes under the diagram fold to one line ("⚠ 3 notes about this patch"), opened by a click, so the
  diagram takes the whole page. The Info tab still lists them in full.

## [1.3.0] - 2026-11-03

### Added
- The top bar shows the version; its menu gives the release date, the build and links to the source, the release notes
  and the command-line tool.

### Fixed
- Modules tab: the editor's buttons follow the dark theme.

### Changed
- Web app: scopes and displays show as boxes next to what they watch by default, instead of hidden. A scope view saved
  in the browser before this change gives way to the new default once.

## [1.2.0] - 2026-11-03

### Added
- Aluminium Fader, Faders2, Faders4 and Buttons: named ports, the Performance role, and listed as bundled with the
  neilbgr edition of Cardinal.
- The ports of Aluminium's Fader, Faders2, Faders4, Buttons and PadX take the label typed on their panel, as the module
  itself names them ("Fader 2" becomes "Cutoff").
- A port tab for a stereo pair reads "L/R send", "L/R Ch 2"… instead of "2 × audio".
- Every module of the VCV Library is known by name and tags, closed-source ones included (NYSTHI, FLAG, Vult…), so its
  role and function are no longer guessed. Its ports are still shown by number.
- Port names for VCV Fundamental's newer modules (Process, Push, Logic, Compare, Gates…) and HoyerHoppes.
- Venom Bay Input / Bay Output / Bay Norm: the wireless links are drawn as the direct cables they stand for, so the
  signal path no longer stops at a bay.
- Info tab: a link to report published modules without port names as a pre-filled GitHub issue.
- Modules tab: describe the modules the catalog doesn't know (your own plugin, one not published yet), with their name,
  role, tags and port names, or import them from the plugin's sources (files or a .zip of the repository), read in the
  browser. Descriptions are kept in the browser, and can be exported and imported as a JSON file; a commented template
  holds an entry for each unknown module of the patch.
- CLI: `--catalog <file>` adds your own module descriptions to `info` and `diagram`; `catalog scan --src <plugin>` writes
  such a file from a plugin's sources.

### Fixed
- Limiters, compressors and low-pass gates (Bogaudio LMTR…) are modifiers, not guessed controllers.
- Modules of a private or not yet published plugin no longer link to a VCV Library page that doesn't exist, and their
  diagnostic says so instead of pointing at the catalog files.
- Diagnostics give one line per module and no longer ask to edit `catalog/roles.json`.
- VCV Fundamental modules use the names of the current release ("ADSR EG"): the copy Cardinal bundles is older.
- A mixer fed by a single voice whose mix goes back into that voice is part of it, not of the bus: a switch picking
  either the oscillators mixed together or one of them at a time (Moog Matriarch style) keeps both paths in the voice.
- A docked expander's outputs (Venom's Mix Aux Send) no longer leave from the same spot as its base's outputs with the
  same port numbers: the send has its own exit, and a send/return loop has its own tabs on its host. The loop is drawn
  square in its own channels, like every other cable, instead of curved.

## [1.1.1] - 2026-10-16

### Fixed
- A single voice going straight to the outputs, with no mixer, keeps its VCA and filter: an envelope passing audio
  through its own VCA (Surge XT EG x VCA) is in the sound path, and only the effects at the end of the chain go to
  "Mix & effects".

## [1.1.0] - 2026-10-16

### Added
- Port catalog: about 2,700 modules (about 1,700 in 1.0.0), with 39 open-source plugins Cardinal doesn't bundle, listed in
  `catalog/extra-sources.txt` at pinned commits (SickoCV, 4ms, FrozenWasteland, Nozoid, TinyTricks, dbRackModules,
  SquinkyLabs, Geodesics…) and fetched by `scripts/fetch-extra-sources.sh`.
- `vcvpatch catalog build` accepts several `--src` folders.
- Surge XT: templated modules (VCOs, effects) and the VCO knob names, read from the Surge engine.
- Source scanner: 4ms MetaModule modules, DHE, Sapphire, mscHack mixers, SquinkyLabs composites, enums of any name,
  ports named in nested loops or with `string::f` (`%d`, `%s`, `%c`), C string escapes.

### Changed
- A MIDI CC learned on a port is typed by the port it drives (gate on a clock input), not by its General MIDI meaning.
- A gate into a router's clock or trigger input reads "steps to the next channel".
- Unnamed ports show as `#1`, `#2`… as in Rack.

## [1.0.0] - 2026-10-14

First release.

- **Diagram**: a patch as a macro block diagram, by role (bands) and signal path (columns), cables typed by what they
  carry, layers, folded overview, intents and diagnostics; exports to interactive HTML, SVG, Graphviz, Mermaid and JSON.
- **Info**: what a patch file is and holds (Rack or Cardinal, format, modules with their role and Cardinal support).
- **Convert**: patches between VCV Rack and Cardinal, with warnings for modules official Cardinal doesn't load.
- Web app (Blazor WebAssembly, runs in the browser) and `vcvpatch` command line for Linux, Windows and macOS.

[Unreleased]: https://github.com/neilbgr/ModularPatchTools/compare/v1.7.0...HEAD
[1.7.0]: https://github.com/neilbgr/ModularPatchTools/compare/v1.6.0...v1.7.0
[1.6.0]: https://github.com/neilbgr/ModularPatchTools/compare/v1.5.0...v1.6.0
[1.5.0]: https://github.com/neilbgr/ModularPatchTools/compare/v1.4.1...v1.5.0
[1.4.1]: https://github.com/neilbgr/ModularPatchTools/compare/v1.4.0...v1.4.1
[1.4.0]: https://github.com/neilbgr/ModularPatchTools/compare/v1.3.1...v1.4.0
[1.3.1]: https://github.com/neilbgr/ModularPatchTools/compare/v1.3.0...v1.3.1
[1.3.0]: https://github.com/neilbgr/ModularPatchTools/compare/v1.2.0...v1.3.0
[1.2.0]: https://github.com/neilbgr/ModularPatchTools/compare/v1.1.1...v1.2.0
[1.1.1]: https://github.com/neilbgr/ModularPatchTools/compare/v1.1.0...v1.1.1
[1.1.0]: https://github.com/neilbgr/ModularPatchTools/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/neilbgr/ModularPatchTools/releases/tag/v1.0.0
