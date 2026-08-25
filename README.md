# CK3 Mod Tools

A Windows desktop app for reading, drawing and editing Crusader Kings III **events** — in your own
mod, or in the base game.

Point it at a mod folder or at your CK3 install. It reads every file under `events/`, lists what it
finds, draws the chains as a graph, and lets you edit an event and write the file back without
disturbing a single byte you did not change.

## What it does today

**Collect.** Resolves the three shapes of path people hand CK3 tools — the Steam folder, the `game/`
folder inside it, and a mod folder with a `.mod` descriptor — and reads every event in it. A vanilla
install loads in a couple of seconds.

**Present.** A searchable, filterable list of every event: id, its localised title (not just the
key), how many events it fires, and the file it lives in. Search matches the id, the file name *and*
the rendered title text, so you can find the inheritance event without knowing its number.

**Parse.** A lossless parser for Paradox script. Every comment, blank line and tab is kept as trivia
attached to the node that follows it, so reprinting an untouched file returns it byte for byte. That
is checked, not assumed — see [Why the round trip matters](#why-the-round-trip-matters).

**Visualise.** The chain as a graph: boxes for events, arrows for `trigger_event`. Arrows are
coloured by where they were written (`immediate`, an `option`, `after`) and dashed when the link sits
under an `if`, a `random_list` or anything else that may not run. Delays are labelled. Cycles are
routed as loops rather than hidden. Scroll to zoom, drag to pan, arrow keys to walk the chain.

Three scopes, because "every event in vanilla" is not a picture anyone can read:

| Scope | Shows |
|---|---|
| Chain around selection | The selected event and everything within *n* hops, **in both directions** |
| Whole file | Every event in the same file, and the links between them |
| Whole namespace | The same, for a namespace |

Following links backwards matters as much as forwards: "what fires this?" is the question you cannot
answer by reading one file.

**Edit.** Two editors over the same parse tree. Fields at the top (type, theme, hidden) write single
values straight into it; the text box below replaces the whole event by re-parsing what you typed.
Both are the same edit to the same document — change a field and the source below updates instantly,
so what is on screen is always what would be saved. Nothing touches disk until you press **Save**.

**Harvest.** Reads the identifiers a game folder actually declares — traits, event themes, scripted
effects and triggers, script values, on-actions, event backgrounds — and the modifier terms it uses.
Browsable, filterable, with a use count and the file each was found in.

The harvest exists to serve one rule: **never invent an identifier that has to already exist.** Your
mod can invent event ids and loc keys because it ships them. It cannot invent a trait or a theme,
because those come from the base game and from DLC the player may not own. Hardcoding a list of them
works until the next patch, and then it is wrong silently.

Modifier terms get special treatment: `monthly_income` and friends are engine-side and declared in no
file anywhere, so the only honest way to know they exist is to read what vanilla itself writes. They
are collected from every `modifier = { }` block and from the trait and static-modifier bodies that
write theirs at the top level, then ranked by how often they appear. A high count means well
established; a count of one is worth opening the file and checking.

**Report.** An Issues tab: files that failed to parse, duplicate event ids, and every id that is
fired but not declared in the folder you opened. That last one is *information*, not an error — a
mod firing a vanilla event is correct and common — so it is listed rather than flagged.

## Why the round trip matters

A tool that reformats a 4,000-line vanilla event file to change one `days = 3` is a tool nobody dares
point at their mod.

So the parser keeps the original source of everything it did not need, and `PdxDocument.RoundTrips()`
reprints the untouched tree and compares it to the bytes that were read. Every save path goes through
that check first. If a file fails it, the file is still listed and still browsable — the parse is
good enough to read — but it is marked **read-only**, the Issues tab says which and why, and the
editor refuses to write it. A file we might rewrite in ways nobody asked for is a file we do not
write at all.

Editing a field adds or changes exactly that line. The test suite asserts it: change three fields on
one event and the file grows by exactly the one line that was added, comments on unrelated events
survive untouched, and undoing every change restores the file byte for byte.

## Building and running

Requires the .NET 10 SDK, and Windows to run (WinForms).

```
dotnet build Ck3ModTools.csproj      # the app
dotnet run  --project Ck3ModTools    # start it
```

Both projects take their framework from `Ck3TargetFramework` in `Directory.Build.props`, so changing
runtime is one edit. The app appends `-windows` to it; the tests do not.

### Tests

```
dotnet run --project Ck3ModTools.Tests
```

163 checks over a fixture mod written to look like vanilla rather than like test data: BOMs where
CK3 has them, tabs, comments mid-block, a `random_list`, a `first_valid` description, an event that
fires itself, and a link to an id the mod does not declare. Every one of those broke an earlier draft
of the parser or the link scanner, which is why they are all in one file.

The test project targets the framework without `-windows`, so the core is checked on any machine and
in CI without a Windows runner. It compiles the core sources into itself rather than referencing the
app project, because a `ProjectReference` to a `-windows` project cannot be resolved off Windows.

#### Round-tripping your own files

The fixture covers constructs. Real script is written by people who did not know what this parser
would find hard, which makes it the better test — so point it at a real folder:

```
dotnet run --project Ck3ModTools.Tests -- --corpus "C:\...\Crusader Kings III\game"
```

It round-trips every `.txt`, `.gui` and `.mod` under the path and, for anything that fails, prints
the first byte where the reprint diverged. **Worth doing before you trust the editor on vanilla
files.** Anything it reports is a parser gap; until it is fixed the app marks those files read-only
rather than risking them, so a failure is a limitation rather than a hazard.

CI runs this against [ck3procedural](https://github.com/babylettuce22/ck3procedural)'s
`BaseFilesToCopy` on every push — 87 files, 11,082 nodes, 566 KiB of hand-written and
vanilla-derived script, currently all clean.

## Layout

```
Clausewitz/     Lossless parser for Paradox script. Knows nothing about events.
  PdxNode         One item, with the source around it kept as trivia.
  PdxParser       Lexer plus recursive descent. The whole grammar is ~40 lines.
  PdxDocument     A parsed file. Owns the round-trip check and the BOM.

Game/           Reading a CK3 folder.
  GameRoot        Resolves a path to the folder that holds common/ and events/.
  Localization    The .yml loc format, with a mod layered over the base game.

Events/         The event model, built as a view over the parse tree.
  Ck3Event        Fields read and written straight through to PdxNode.
  EventLink       One trigger_event, and where in the event it was written.
  EventDatabase   Every event under a root, with its documents held open.
  EventGraph      A drawable chain, grown outward from a seed set.
  GraphLayout     Layered layout: back edges, columns, median ordering, straightening.

Vocabulary/     Harvesting identifiers out of an install.

UI/             WinForms. The only part that needs Windows.
  EventGraphView  The canvas: one custom OnPaint over a transform.
  EventInspector  Fields and raw source, both writing to the same tree.
```

## Not done yet

Worth saying plainly, since the app does not:

- **Renaming an event** is refused, because there is no rename-with-references yet and a renamed id
  orphans every `trigger_event` pointing at it.
- **`on_action` entry points** are harvested but not drawn. An event fired from `on_birthday` looks
  like an orphan in the graph.
- **Localisation is read-only.** A missing title key is reported; it cannot be added from here.
- **No undo** beyond reverting the source box before applying it.
- **Scripted effects are not followed.** A `trigger_event` inside a `scripted_effect` called by an
  event is not attributed to that event.
