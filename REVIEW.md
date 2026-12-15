# QOLNPCSelector 1.4.0 review

Reviewed on December 15, 2026 against Silverpine 1.7.3.

## Editor and lifecycle

The Harmony transpiler intercepts the loaded-definition screen's single
native list draw. NPC data rows become toggle rows before instantiation.
This removes the extra generic prefab, component lookups, sibling changes,
and deferred destruction per NPC. Other native actions keep their callbacks.
If the draw site changes, the plugin logs the incompatibility and leaves
the native list in place.

All screens exclude outgoing rows from layout immediately. The first row
owns the layout and scroll reset. Searches filter existing rows on input
without polling each frame or rereading files. Search state is scoped to
the editor, survives Discard and tool navigation, and clears at main options.
Process-lifetime patches survive destruction of Silverpine's bootstrap host.

## Presets and Enabled updates

Preset selection lists filenames without parsing every preset. Export sorts
only enabled names. Randomization uses a partial Fisher–Yates selection.
Both operations avoid repeatedly copying and sorting the full roster.
Import checks the version, JSON structure and array contents before changing
state. Names match case-insensitively. An explicit empty array and a list
containing only missing NPCs each produce an empty enabled set.

The archive reader handles Silverpine's legacy raw and 1.7 Brotli payloads.
It preserves unrelated fields, trailing data, nested blobs and the filename
hash, and adds the Enabled field for legacy NPCs when necessary. Unknown
field types, corrupt or renamed archives, and NPC payloads over 64 MiB fail
closed. Recompression uses Brotli quality 4. A changed definition is staged
beside its original. Updates use same-directory replacement with backup,
and publish loaded flags only after the batch commits. This supports rollback
of ordinary exceptions. A power loss or another process editing files during
a replacement can still interrupt a batch.

## File moves and registration

The picker caches only successful NPC player links by path, length and
last-write time. Refresh bypasses the cache. Disabled copies are inspected
independently of active registrations. Each NPC references at most one player,
so a few linear passes find its player and siblings. Active definitions use
native dictionary lookups. Connected enabling checks exact player keys,
and single-disable confirmations are repeated if the affected names change.

Destination collisions and stale selections stop the move. Native loading
checks definition type, name and registration ownership. Disable unloads
NPCs first, and enable loads players first. A selection callback can throw
after native Unload removes the player. Rollback tracks that partial success,
restores registrations, and reports failed cleanup or file restoration.
Unused character sprites are released after successful player disable or
failed player enable, once rollback is complete.

Silverpine writes its own Alexia and Example Custom Character files at
startup. This mod does not override that behavior. It also does not force
the world spawn routine while a save is running.

## Verification

- Release build against the installed game and BepInEx assemblies with zero
  errors and warnings.
- The standalone test project links production code. Run
  `dotnet run --project tests/RegistrationGuard.Tests -c Release` for
  registration, archive, preset and file rollback checks.
- The separate test-only BepInEx plugin in `tests/Runtime` ran in a marked
  headless game copy with a preloader redirecting persistent data to an
  isolated TestData directory. It exercises the actual editor and game
  callbacks using generated NPCs and Silverpine's bundled examples.
  It captures informational dialogs to avoid waiting for manual input.
- The final run passed 33 checks with ModdingTools 1.15.0, QOLCharSelector
  1.0.2 and Parallel Definition Loader 1.1.0. It includes single and
  multi-match Enter, name clicks, Discard and scroll reset, preset round
  trips, missing and malformed data, zero and oversized random counts,
  stale files, changed dependency warnings, file movement, native reload,
  and injected post-unload and post-registration failures.
- These checks exercise Unity state and UI events. They do not verify
  physical mouse targeting, rendered appearance, or spawning into a live
  world. No player profiles or live definition files were used.
