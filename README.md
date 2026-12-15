# QOLNPCSelector 1.4.0

Open **Show Loaded Custom Content Definitions** in Silverpine 1.7.3.
The two SILC tools, **NPC Selection Tools**, and **Search NPCs** appear
above the definitions each time the screen opens.

- Type part of a name or a filename such as `NPC_Rae.silc`. The filter
  ignores case and matches all words in any order. Clearing it restores
  the full list, including Player Characters.
- Click the NPC's name to edit it, or press **Enter** when a nonempty
  search matches exactly one NPC. **Discard** returns to the top of the
  filtered list. Returning to the editor's main options clears the query.
- Click a checkbox to change only **Enabled**. The plugin updates the
  loaded NPC and its existing SILC without the editor's validation,
  overwrite prompt, or unload and reload sequence.

The change takes effect in the loaded definition immediately. Silverpine
updates spawned NPCs during character creation and save loading. **Reload
an already open save** to apply roster changes in the world.

## NPC Selection Tools

**Export Enabled NPC List** writes the names of the currently enabled
NPCs. Choose a Windows filename with or without the `.json` extension.
Exporting to an existing name replaces that preset.

```text
BepInEx/config/QOLNPCSelector/Lists/<your-filename>.json
```

**Import Enabled NPC List** opens the list of filenames. The plugin reads
a preset when you select it. Import enables every matching NPC and disables
every other loaded NPC. Missing names are ignored and listed in a BepInEx
`[Import Warning]`. If all names are missing, all loaded NPCs are disabled.
Import leaves files in the Disabled folder alone.

Version 1 presets require a numeric `formatVersion` of 1 and an
`enabledNpcs` array of nonempty names. An explicit empty array disables
everyone. Missing, null, or invalid arrays leave the current selection
unchanged.

**Randomize Enabled NPCs** changes the selection only when you press
**Apply Random Selection**. Zero disables every NPC. A count larger than
the roster enables every loaded NPC. Each selected NPC is unique.

Checkboxes, import, and randomization use the same Enabled-only update.
The plugin stages changed files before replacing any originals. If a
write fails, it attempts to restore the original files and keeps the loaded
flags unchanged. Check BepInEx for recovery paths if rollback is incomplete.

## SILC file enable/disable

- **Enable / Disable One SILC** force-moves only the selected file.
- **Enable / Disable Connected SILCs** follows NPC ↔ Player Character
  dependencies in both directions and moves the entire connected group.

Both SILC pickers include a live search field. Search terms match definition
names, filenames, enabled/disabled state, definition type, and linked Player
Character names. Multiple terms can be combined, and the active search is
retained after refreshing or toggling a file. **Refresh** also rereads
cached links from disabled NPCs. Connected enabling requires the exact
Player Character name used by Silverpine's runtime lookup.

Disabling moves files into `Definitions/Disabled`. Enabling moves them back
into Silverpine's top-level `Definitions` folder. Silverpine
only scans that top-level folder, so disabled files are excluded on the next
startup. Silverpine itself recreates the bundled **Alexia** and **Example
Custom Character** definitions at startup. This can put a sample file in
both folders. QOLNPCSelector refuses to overwrite an existing destination.

The plugin also unloads or loads successfully moved definitions in
the current main-menu session. Reload an already-open save before relying on
NPC spawn/despawn changes.

Connected mode recognizes `CustomContentDefinition_NPC` references through
`customPlayerCharacterDefinitionName`. Disabling a Player Character SILC also
disables every NPC using it. Starting from an NPC also includes its Player
Character and sibling NPCs using that same character definition. Enabling uses
the same dependency group in reverse. File moves and runtime registration are
guarded. If a later step fails, the plugin attempts to restore the files
and registrations. Single-file mode warns about broken links and leaves
other definitions in place.

If a SILC being enabled is already registered in memory (for example, after
moving its file outside the game), the entire enable operation stops before
moving files. Existing runtime definitions are preserved. Failed-load cleanup
and transaction rollback also check registration ownership before unloading.
Restart Silverpine to reconcile externally moved files before retrying.

Before single-file mode disables a Player Character that still has enabled NPC
dependents, it displays the broken links and requires an explicit **Disable
Anyway** choice. **Cancel** returns to the filtered picker without changing any
files.

If you use QOLCharSelector, use version 1.0.1 or newer so the character list
can refresh safely when a Player Character unloads. This release was tested
with QOLCharSelector 1.0.2.

## Installation

Close Silverpine and copy `QOLNPCSelector.dll` into the plugin folder.

```text
BepInEx/plugins/QOLNPCSelector
```

No ModdingTools runtime API is needed because this feature extends
Silverpine's native custom-content editor. The plugin follows ModdingTools'
Silverpine lifecycle contract. Harmony patches installed during `Awake`
remain active when Silverpine destroys the bootstrap host before gameplay.
