#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SilverpineMods.QOLNPCSelector;

public sealed partial class Plugin
{
    private enum DefinitionFileKind
    {
        Npc,
        PlayerCharacter
    }

    private sealed class DefinitionFileEntry
    {
        internal string Name = "";
        internal string FileName = "";
        internal string Path = "";
        internal bool IsEnabled;
        internal DefinitionFileKind Kind;
        internal string PlayerCharacterName = "";
        internal string DependencyReadError = "";

        internal string KindLabel => Kind == DefinitionFileKind.Npc
            ? "NPC"
            : "Player Character";

        internal (long length, DateTime written) Stamp;
    }

    private sealed class FileMoveRecord
    {
        internal DefinitionFileEntry Entry = null!;
        internal string Source = "";
        internal string Destination = "";
    }

    private sealed class RuntimeDefinitionRecord
    {
        internal DefinitionFileEntry Entry = null!;
        internal CustomContentDefinition Definition = null!;
    }

    private static string DefinitionsDirectory =>
        System.IO.Path.Combine(Application.persistentDataPath, "Definitions");

    private static string DisabledDefinitionsDirectory =>
        System.IO.Path.Combine(DefinitionsDirectory, "Disabled");

    private static void AddDefinitionFileButtons(
        GeneralCustomContentEditorUI editor,
        List<ListUIItem> items)
    {
        try
        {
            var singular = new ListUIItem_Generic(
                "Enable / Disable One SILC",
                null,
                "Selected file only",
                () => ShowDefinitionFilePicker(
                    editor,
                    includeConnected: false))
            {
                tooltip =
                    "Move exactly one selected NPC or Player Character SILC "
                    + "between Definitions and Definitions/Disabled."
            };
            var connected = new ListUIItem_Generic(
                "Enable / Disable Connected SILCs",
                null,
                "Dependency group",
                () => ShowDefinitionFilePicker(
                    editor,
                    includeConnected: true))
            {
                tooltip =
                    "Move the selected SILC and every connected NPC / "
                    + "Player Character dependency as one transaction."
            };

            items.Add(singular);
            items.Add(connected);
        }
        catch (Exception exception)
        {
            Log.LogError(
                "Could not add the definition-file enable/disable buttons.\n"
                + exception);
        }
    }

    private static void ShowDefinitionFilePicker(
        GeneralCustomContentEditorUI editor,
        bool includeConnected,
        string initialSearch = "",
        bool refresh = false)
    {
        GameObject? root = EditorRootField?.GetValue(editor) as GameObject;
        if (root == null || GenericListUI.Instance == null)
        {
            Log.LogError(
                "Could not open the definition-file picker because the "
                + "custom content editor is unavailable.");
            return;
        }

        List<DefinitionFileEntry> entries;
        try
        {
            entries = ScanDefinitionFiles(refresh);
        }
        catch (Exception exception)
        {
            Log.LogError(
                "Could not scan enabled and disabled SILC files.\n"
                + exception);
            ShowToolMessage(
                editor,
                "Could not scan definition files:\n\n" + exception.Message,
                () => ShowLoadedDefinitions(editor));
            return;
        }

        string modeDescription = includeConnected
            ? "Selecting a row toggles the entire connected dependency "
                + "group. NPC-to-Player-Character links are followed in "
                + "both directions, including sibling NPCs that use the "
                + "same Player Character SILC."
            : "Selecting a row force-toggles only that one SILC. This mode "
                + "does not move dependencies; use the connected mode to "
                + "keep linked NPC and Player Character files together.";
        var search = new SearchableList(new SearchState { Query = initialSearch });
        var items = new List<ListUIItem>
        {
            new ListUIItem_Label(
                modeDescription + "\n\nEnabled: " + DefinitionsDirectory
                + "\nDisabled: " + DisabledDefinitionsDirectory),
            search.Input("Search SILCs")
        };

        if (entries.Count == 0)
        {
            items.Add(new ListUIItem_Label(
                "No NPC or Player Character SILC files were found."));
        }
        else
        {
            foreach (DefinitionFileEntry entry in entries)
            {
                DefinitionFileEntry captured = entry;
                string action = entry.IsEnabled ? "Disable " : "Enable ";
                string dependency = entry.Kind == DefinitionFileKind.Npc
                    && entry.PlayerCharacterName.Length > 0
                    ? "\nUses Player Character: "
                        + entry.PlayerCharacterName
                    : "";
                string readError = entry.DependencyReadError.Length == 0
                    ? ""
                    : "\nDependency inspection failed: "
                        + entry.DependencyReadError;
                var item = new ListUIItem_Generic(
                    action + entry.Name,
                    null,
                    (entry.IsEnabled ? "Enabled · " : "Disabled · ") + entry.KindLabel,
                    () => ToggleDefinitionFiles(editor, captured, includeConnected, search.Query))
                {
                    tooltip = entry.Path + dependency + readError
                };
                items.Add(item);
                search.Track(item, entry.FileName + "\n" + entry.KindLabel + "\n"
                    + (entry.IsEnabled ? "enabled" : "disabled") + "\n" + entry.PlayerCharacterName);
            }
        }

        if (entries.Count > 0) search.AddEmptyMessage(items, "No matching SILCs.");
        items.Add(new ListUIItem_Line());
        items.Add(new ListUIItem_Generic(
            "Refresh",
            null,
            "",
            () => ShowDefinitionFilePicker(
                editor,
                includeConnected,
                search.Query, refresh: true)));
        items.Add(new ListUIItem_Generic(
            "Back",
            null,
            "",
            () => ShowLoadedDefinitions(editor)));
        DrawToolList(items, root);
        search.Apply();
    }

    private static void ToggleDefinitionFiles(
        GeneralCustomContentEditorUI editor,
        DefinitionFileEntry selected,
        bool includeConnected,
        string searchText,
        string? confirmedWarnings = null)
    {
        try
        {
            List<DefinitionFileEntry> entries = ScanDefinitionFiles(sort: false);
            DefinitionFileEntry? current = FindMatchingEntry(entries, selected);
            if (current == null)
            {
                throw new FileNotFoundException(
                    "The selected SILC moved or disappeared. Refresh the "
                    + "list and try again.",
                    selected.Path);
            }

            if (current.Stamp != selected.Stamp)
                throw new IOException("The selected SILC changed. Review the refreshed list and retry.");
            if (includeConnected && current.DependencyReadError.Length != 0)
                throw new InvalidDataException("Cannot identify this NPC's player link. "
                    + current.DependencyReadError);

            bool targetEnabled = !current.IsEnabled;
            List<DefinitionFileEntry> group = includeConnected
                ? GetConnectedEntries(current, entries)
                : new List<DefinitionFileEntry> { current };
            var toMove = new List<DefinitionFileEntry>();
            foreach (DefinitionFileEntry entry in group)
            {
                if (entry.IsEnabled != targetEnabled)
                    toMove.Add(entry);
            }

            if (toMove.Count == 0)
            {
                ShowToolMessage(
                    editor,
                    "Every selected definition is already "
                    + (targetEnabled ? "enabled." : "disabled."),
                    () => ShowDefinitionFilePicker(
                        editor,
                        includeConnected,
                        searchText));
                return;
            }

            List<string> warnings = GetDependencyWarnings(
                current,
                entries,
                group,
                targetEnabled,
                includeConnected);
            if (includeConnected && targetEnabled)
                CheckRequiredPlayer(group);

            if (!includeConnected
                && !targetEnabled
                && warnings.Count > 0
                && confirmedWarnings != string.Join("\n", warnings))
            {
                ShowSingleDisableDependencyWarning(
                    editor,
                    current,
                    warnings,
                    searchText);
                return;
            }

            ExecuteDefinitionFileTransition(toMove, targetEnabled);

            string scope = includeConnected ? "connected " : "";
            string warningText = warnings.Count == 0
                ? ""
                : "\n\nWarning:\n" + string.Join("\n", warnings);
            string destination = targetEnabled
                ? DefinitionsDirectory
                : DisabledDefinitionsDirectory;
            Log.LogInfo(
                $"{(targetEnabled ? "Enabled" : "Disabled")} "
                + $"{toMove.Count} {scope}SILC file(s). Destination: "
                + destination);
            foreach (string warning in warnings)
                Log.LogWarning("[Dependency Warning] " + warning);

            ShowToolMessage(
                editor,
                $"{(targetEnabled ? "Enabled" : "Disabled")} "
                + $"{toMove.Count} {scope}SILC file"
                + (toMove.Count == 1 ? "." : "s.")
                + "\n\n" + destination
                + warningText
                + "\n\nReload an already-open save before relying on "
                + "world NPC spawn/despawn changes.",
                () => ShowDefinitionFilePicker(
                    editor,
                    includeConnected,
                    searchText));
        }
        catch (Exception exception)
        {
            Log.LogError(
                "Definition-file enable/disable operation failed.\n"
                + exception);
            ShowToolMessage(
                editor,
                "Definition-file operation failed. Any completed moves "
                + "were rolled back when possible:\n\n"
                + exception.Message,
                () => ShowDefinitionFilePicker(
                    editor,
                    includeConnected,
                    searchText));
        }
    }

    private static void ShowSingleDisableDependencyWarning(
        GeneralCustomContentEditorUI editor,
        DefinitionFileEntry selected,
        List<string> warnings,
        string searchText)
    {
        GameObject? root = EditorRootField?.GetValue(editor) as GameObject;
        if (root == null || GenericListUI.Instance == null)
        {
            Log.LogError(
                "Could not show the single-SILC dependency warning because "
                + "the custom content editor is unavailable.");
            return;
        }

        string warningText = "Disabling only \"" + selected.Name
            + "\" may leave broken dependencies:\n\n• "
            + string.Join("\n• ", warnings)
            + "\n\nUse Connected SILCs instead to disable linked files "
            + "together, or continue only if this broken state is intended.";
        var items = new List<ListUIItem>
        {
            new ListUIItem_Label(warningText),
            new ListUIItem_Generic(
                "Disable Anyway",
                null,
                selected.FileName,
                () => ToggleDefinitionFiles(
                    editor,
                    selected,
                    includeConnected: false,
                    searchText,
                    confirmedWarnings: string.Join("\n", warnings))),
            new ListUIItem_Generic(
                "Cancel",
                null,
                "Keep this SILC enabled",
                () => ShowDefinitionFilePicker(
                    editor,
                    includeConnected: false,
                    searchText))
        };

        DrawToolList(items, root);
    }

    private static void ExecuteDefinitionFileTransition(
        List<DefinitionFileEntry> entries,
        bool targetEnabled)
    {
        if (targetEnabled && MainMenuUI.Instance == null)
        {
            throw new InvalidOperationException(
                "The main menu is unavailable, so definitions cannot be "
                + "loaded safely right now.");
        }

        string destinationDirectory = targetEnabled
            ? DefinitionsDirectory
            : DisabledDefinitionsDirectory;
        Directory.CreateDirectory(destinationDirectory);

        var moves = new List<FileMoveRecord>();
        foreach (DefinitionFileEntry entry in entries)
        {
            string destination = System.IO.Path.Combine(
                destinationDirectory,
                entry.FileName);
            var file = new FileInfo(entry.Path);
            if (!file.Exists)
            {
                throw new FileNotFoundException(
                    "Source SILC no longer exists.",
                    entry.Path);
            }
            if (entry.Stamp != (file.Length, file.LastWriteTimeUtc))
                throw new IOException("File changed during selection: " + entry.FileName);
            if (File.Exists(destination) || Directory.Exists(destination))
            {
                throw new IOException(
                    "A SILC with the same filename already exists at the "
                    + "destination: " + destination);
            }

            moves.Add(new FileMoveRecord
            {
                Entry = entry,
                Source = entry.Path,
                Destination = destination
            });
        }

        SortForRuntimeOrder(moves, enabling: targetEnabled);
        bool releaseSprites = false;
        try
        {
            if (targetEnabled)
            {
                releaseSprites = moves.Exists(m => m.Entry.Kind == DefinitionFileKind.PlayerCharacter);
                EnableDefinitionFiles(moves);
                releaseSprites = false;
            }
            else
            {
                DisableDefinitionFiles(moves);
                releaseSprites = moves.Exists(m => m.Entry.Kind == DefinitionFileKind.PlayerCharacter);
            }
        }
        finally
        {
            // Wait for rollback before releasing portraits. Restored players still own theirs.
            if (releaseSprites)
            {
                try { CustomPlayerCharacterDefinitionSpriteLoader.DestroyOrphaned(); }
                catch (Exception ex) { Log.LogWarning("Could not release unused character sprites. " + ex); }
            }
        }
    }

    private static void DisableDefinitionFiles(
        List<FileMoveRecord> moves)
    {
        var unloaded = new List<RuntimeDefinitionRecord>();
        var completedMoves = new List<FileMoveRecord>();
        try
        {
            // Moves are sorted NPC-first for disabling so dependents leave
            // the runtime dictionaries before their Player Character.
            foreach (FileMoveRecord move in moves)
            {
                CustomContentDefinition? definition =
                    FindLoadedDefinition(move.Entry);
                if (definition == null)
                    continue;

                var runtimeRecord = new RuntimeDefinitionRecord
                {
                    Entry = move.Entry,
                    Definition = definition
                };
                try
                {
                    definition.Unload();
                    if (ReferenceEquals(FindLoadedDefinition(move.Entry), definition))
                        throw new InvalidOperationException("Definition is still registered: " + move.Entry.Name);
                    unloaded.Add(runtimeRecord);
                }
                catch
                {
                    // Silverpine's Player Character Unload removes the
                    // runtime object before it notifies selection listeners.
                    // A listener can therefore throw after the unload has
                    // already happened. Track that partial success so the
                    // transaction can reload it during rollback.
                    if (!ReferenceEquals(
                            FindLoadedDefinition(move.Entry),
                            definition))
                    {
                        unloaded.Add(runtimeRecord);
                    }

                    throw;
                }
            }

            foreach (FileMoveRecord move in moves)
            {
                File.Move(move.Source, move.Destination);
                completedMoves.Add(move);
            }
        }
        catch (Exception exception)
        {
            var rollbackErrors = new List<string>();
            RollBackMoves(completedMoves, rollbackErrors);
            ReloadDefinitions(unloaded, rollbackErrors);
            throw BuildTransitionException(
                "Disabling SILC files failed",
                exception,
                rollbackErrors);
        }
    }

    private static void EnableDefinitionFiles(
        List<FileMoveRecord> moves)
    {
        var completedMoves = new List<FileMoveRecord>();
        var loaded = new List<RuntimeDefinitionRecord>();
        try
        {
            // File identities on Windows are case-insensitive, even though the
            // native dictionaries use exact keys for Load and Unload.
            var npcNames = new HashSet<string>(CustomContentDefinition_NPC.loaded.Keys,
                StringComparer.OrdinalIgnoreCase);
            var playerNames = new HashSet<string>(CustomContentDefinition_PlayerCharacter.loaded.Keys,
                StringComparer.OrdinalIgnoreCase);
            foreach (FileMoveRecord move in moves)
            {
                var names = move.Entry.Kind == DefinitionFileKind.Npc ? npcNames : playerNames;
                if (!names.Add(move.Entry.Name))
                    throw new InvalidOperationException("Already loaded: " + move.Entry.Name
                        + ". Restart Silverpine to reconcile files moved outside the game.");
            }

            // Moves are sorted Player-Character-first for enabling so every
            // NPC dependency is registered before its NPC definition.
            foreach (FileMoveRecord move in moves)
            {
                File.Move(move.Source, move.Destination);
                completedMoves.Add(move);
            }

            foreach (FileMoveRecord move in moves)
            {
                CustomContentDefinition definition =
                    LoadDefinitionFromActivePath(move);
                loaded.Add(new RuntimeDefinitionRecord
                {
                    Entry = move.Entry,
                    Definition = definition
                });
            }
        }
        catch (Exception exception)
        {
            var rollbackErrors = new List<string>();
            UnloadDefinitions(loaded, rollbackErrors);
            RollBackMoves(completedMoves, rollbackErrors);
            throw BuildTransitionException(
                "Enabling SILC files failed",
                exception,
                rollbackErrors);
        }
    }

    private static CustomContentDefinition LoadDefinitionFromActivePath(
        FileMoveRecord move)
    {
        CustomContentDefinition definition =
            SILCFile.LoadFromPath(move.Destination).GetDefinition();
        if (definition == null || definition.customContentName != move.Entry.Name
            || (move.Entry.Kind == DefinitionFileKind.Npc
                ? definition is not CustomContentDefinition_NPC
                : definition is not CustomContentDefinition_PlayerCharacter))
            throw new InvalidDataException("Definition type or name does not match " + move.Entry.FileName);
        if (definition is CustomContentDefinition_NPC npc
            && move.Entry.DependencyReadError.Length == 0
            && (npc.customPlayerCharacterDefinitionName ?? "") != move.Entry.PlayerCharacterName)
            throw new IOException("NPC player link changed. Refresh the list before enabling this file.");

        if (definition is CustomContentDefinition_PlayerCharacter player)
        {
            SwitchSelectionUI selection =
                MainMenuUI.Instance.characterSelectionUI;
            player.characterFieldGameObject =
                selection.transform.GetChild(0).gameObject;
            player.characterSelectionUI = selection;
        }

        LoadRuntimeDefinition(definition);
        return definition;
    }

    private static void LoadRuntimeDefinition(CustomContentDefinition definition)
    {
        DefinitionRegistrationGuard.Load(
            definition,
            definition.customContentName,
            () => FindLoadedDefinition(definition),
            candidate => candidate.Load(),
            candidate => candidate.Unload());
    }

    private static void RollBackMoves(
        List<FileMoveRecord> completedMoves,
        List<string> errors)
    {
        for (int index = completedMoves.Count - 1; index >= 0; index--)
        {
            FileMoveRecord move = completedMoves[index];
            try
            {
                // Never overwrite another file or silently claim a missing move was restored.
                File.Move(move.Destination, move.Source);
            }
            catch (Exception exception)
            {
                errors.Add(
                    "Could not restore " + move.Entry.FileName + ": "
                    + exception.Message);
            }
        }
    }

    private static void ReloadDefinitions(
        List<RuntimeDefinitionRecord> definitions,
        List<string> errors)
    {
        definitions.Sort((left, right) =>
            RuntimeOrder(left.Entry, enabling: true)
                .CompareTo(RuntimeOrder(right.Entry, enabling: true)));
        foreach (RuntimeDefinitionRecord record in definitions)
        {
            try
            {
                LoadRuntimeDefinition(record.Definition);
            }
            catch (Exception exception)
            {
                errors.Add(
                    "Could not reload " + record.Entry.FileName + ": "
                    + exception.Message);
            }
        }
    }

    private static void UnloadDefinitions(
        List<RuntimeDefinitionRecord> definitions,
        List<string> errors)
    {
        for (int index = definitions.Count - 1; index >= 0; index--)
        {
            RuntimeDefinitionRecord record = definitions[index];
            try
            {
                DefinitionRegistrationGuard.UnloadOwned(
                    record.Definition,
                    record.Definition.customContentName,
                    () => FindLoadedDefinition(record.Definition),
                    candidate => candidate.Unload());
            }
            catch (Exception exception)
            {
                errors.Add(
                    "Could not unload " + record.Entry.FileName + ": "
                    + exception.Message);
            }
        }
    }

    private static Exception BuildTransitionException(
        string message,
        Exception cause,
        List<string> rollbackErrors)
    {
        string causeDetails = string.IsNullOrWhiteSpace(cause.Message)
            ? cause.GetType().Name
            : cause.GetType().Name + ": " + cause.Message;
        if (cause is AggregateException)
            rollbackErrors.Add("Runtime registration cleanup failed. Check the BepInEx log.");
        string rollback = rollbackErrors.Count == 0
            ? "Rollback completed."
            : "Rollback problems: " + string.Join("; ", rollbackErrors);
        return new InvalidOperationException(
            message + " (" + causeDetails + "). " + rollback,
            cause);
    }

    private static Dictionary<string, ((long, DateTime) stamp, string player)> links =
        new(StringComparer.OrdinalIgnoreCase);

    private static List<DefinitionFileEntry> ScanDefinitionFiles(bool refresh = false, bool sort = true)
    {
        var entries = new List<DefinitionFileEntry>();
        AddDefinitionFilesFromDirectory(entries, DefinitionsDirectory, isEnabled: true);
        AddDefinitionFilesFromDirectory(entries, DisabledDefinitionsDirectory, isEnabled: false);

        // Retain only successful metadata for files that still exist. Never use
        // an active registration to inspect a different file in Disabled.
        var next = new Dictionary<string, ((long, DateTime), string)>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (entry.Kind != DefinitionFileKind.Npc) continue;
            if (entry.IsEnabled && CustomContentDefinition_NPC.loaded.TryGetValue(entry.Name, out var npc))
            {
                entry.PlayerCharacterName = npc.customPlayerCharacterDefinitionName ?? "";
                continue;
            }

            try
            {
                entry.PlayerCharacterName = !refresh && links.TryGetValue(entry.Path, out var cached)
                    && cached.stamp == entry.Stamp
                    ? cached.player
                    : new NpcArchive(File.ReadAllBytes(entry.Path), entry.FileName).PlayerName;
                next.Add(entry.Path, (entry.Stamp, entry.PlayerCharacterName));
            }
            catch (Exception exception)
            {
                entry.DependencyReadError = string.IsNullOrEmpty(exception.Message)
                    ? exception.GetType().Name : exception.Message;
                Log.LogWarning("Could not inspect NPC dependency for " + entry.Path
                    + ": " + entry.DependencyReadError);
            }
        }
        links = next;
        if (sort) entries.Sort(CompareDefinitionEntries);
        return entries;
    }

    private static void AddDefinitionFilesFromDirectory(
        List<DefinitionFileEntry> entries,
        string directory,
        bool isEnabled)
    {
        if (!Directory.Exists(directory))
            return;

        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.silc"))
        {
            string fileName = file.Name;
            if (!TryParseDefinitionFilename(
                    fileName,
                    out DefinitionFileKind kind,
                    out string name))
            {
                continue;
            }

            entries.Add(new DefinitionFileEntry
            {
                Name = name,
                FileName = fileName,
                Path = file.FullName,
                Stamp = (file.Length, file.LastWriteTimeUtc),
                IsEnabled = isEnabled,
                Kind = kind
            });
        }
    }

    private static bool TryParseDefinitionFilename(
        string fileName,
        out DefinitionFileKind kind,
        out string name)
    {
        const string npcPrefix = "NPC_";
        const string playerPrefix = "PlayerCharacter_";
        string baseName = System.IO.Path.GetFileNameWithoutExtension(fileName);
        if (baseName.StartsWith(npcPrefix, StringComparison.OrdinalIgnoreCase))
        {
            kind = DefinitionFileKind.Npc;
            name = baseName.Substring(npcPrefix.Length);
            return name.Length > 0;
        }
        if (baseName.StartsWith(
                playerPrefix,
                StringComparison.OrdinalIgnoreCase))
        {
            kind = DefinitionFileKind.PlayerCharacter;
            name = baseName.Substring(playerPrefix.Length);
            return name.Length > 0;
        }

        kind = default;
        name = "";
        return false;
    }

    private static List<DefinitionFileEntry> GetConnectedEntries(
        DefinitionFileEntry selected,
        List<DefinitionFileEntry> entries)
    {
        // Each NPC has at most one Player Character. A connected component
        // consists of that player and all NPCs pointing to it.
        string player = selected.Kind == DefinitionFileKind.Npc
            ? selected.PlayerCharacterName : selected.Name;
        if (player.Length == 0 || FindPlayerCharacterEntry(entries, player) == null)
            return new List<DefinitionFileEntry> { selected };

        return entries.FindAll(entry => string.Equals(
            entry.Kind == DefinitionFileKind.Npc ? entry.PlayerCharacterName : entry.Name,
            player, StringComparison.OrdinalIgnoreCase));
    }

    private static List<string> GetDependencyWarnings(
        DefinitionFileEntry selected,
        List<DefinitionFileEntry> allEntries,
        List<DefinitionFileEntry> group,
        bool targetEnabled,
        bool includeConnected)
    {
        var warnings = new List<string>();
        if (group.Exists(e => e.Kind == DefinitionFileKind.PlayerCharacter))
        {
            foreach (var entry in allEntries)
            {
                if (entry.IsEnabled != targetEnabled && entry.DependencyReadError.Length != 0)
                    warnings.Add("Could not check the player link for " + entry.FileName + ".");
            }
        }
        warnings.Sort(StringComparer.OrdinalIgnoreCase);
        if (includeConnected) return warnings;

        if (!targetEnabled
            && selected.Kind == DefinitionFileKind.PlayerCharacter)
        {
            var dependents = new List<string>();
            foreach (DefinitionFileEntry entry in allEntries)
            {
                if (entry.IsEnabled
                    && entry.Kind == DefinitionFileKind.Npc
                    && string.Equals(
                        entry.PlayerCharacterName,
                        selected.Name,
                        StringComparison.OrdinalIgnoreCase))
                {
                    dependents.Add(entry.Name);
                }
            }

            if (dependents.Count > 0)
            {
                dependents.Sort(StringComparer.OrdinalIgnoreCase);
                warnings.Add(
                    "Enabled NPC SILCs still depend on this Player "
                    + "Character: " + string.Join(", ", dependents));
            }
        }
        else if (targetEnabled
                 && selected.Kind == DefinitionFileKind.Npc
                 && selected.PlayerCharacterName.Length > 0)
        {
            DefinitionFileEntry? player = FindPlayerCharacterEntry(
                allEntries,
                selected.PlayerCharacterName);
            if (player == null || !player.IsEnabled
                || !CustomContentDefinition_PlayerCharacter.loaded.ContainsKey(selected.PlayerCharacterName))
            {
                warnings.Add(
                    "This NPC depends on disabled or missing Player "
                    + "Character SILC \""
                    + selected.PlayerCharacterName + "\".");
            }
        }

        return warnings;
    }

    private static void CheckRequiredPlayer(List<DefinitionFileEntry> group)
    {
        var player = group.Find(e => e.Kind == DefinitionFileKind.PlayerCharacter);
        foreach (var entry in group)
        {
            if (entry.Kind != DefinitionFileKind.Npc || entry.PlayerCharacterName.Length == 0)
                continue;
            // Native NPC spawning uses exact dictionary keys.
            if (player == null || player.Name != entry.PlayerCharacterName
                || (player.IsEnabled && !CustomContentDefinition_PlayerCharacter.loaded.ContainsKey(player.Name)))
                throw new InvalidOperationException("Required Player Character is missing, misnamed or "
                    + "not loaded: " + entry.PlayerCharacterName + " (used by " + entry.Name + ").");
        }
    }

    private static DefinitionFileEntry? FindPlayerCharacterEntry(
        List<DefinitionFileEntry> entries,
        string name)
    {
        foreach (DefinitionFileEntry entry in entries)
        {
            if (entry.Kind == DefinitionFileKind.PlayerCharacter
                && string.Equals(
                    entry.Name,
                    name,
                    StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }

        return null;
    }

    private static DefinitionFileEntry? FindMatchingEntry(
        List<DefinitionFileEntry> entries,
        DefinitionFileEntry selected)
    {
        foreach (DefinitionFileEntry entry in entries)
        {
            if (entry.IsEnabled == selected.IsEnabled
                && entry.Kind == selected.Kind
                && string.Equals(
                    entry.Name,
                    selected.Name,
                    StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }

        return null;
    }

    private static CustomContentDefinition? FindLoadedDefinition(
        DefinitionFileEntry entry)
    {
        return entry.Kind == DefinitionFileKind.Npc
            ? FindLoadedNpc(entry.Name)
            : FindLoadedPlayerCharacter(entry.Name);
    }

    private static CustomContentDefinition? FindLoadedDefinition(
        CustomContentDefinition definition)
    {
        // Resolve by the actual deserialized type and name, not only the
        // filename, before allowing name-based native Load/Unload calls.
        if (definition is CustomContentDefinition_NPC)
            return FindLoadedNpc(definition.customContentName);
        if (definition is CustomContentDefinition_PlayerCharacter)
            return FindLoadedPlayerCharacter(definition.customContentName);

        throw new InvalidDataException(
            "Only NPC and Player Character SILCs can be enabled here.");
    }

    private static CustomContentDefinition_NPC? FindLoadedNpc(string name) =>
        CustomContentDefinition_NPC.loaded.TryGetValue(name, out var npc) ? npc : null;

    private static CustomContentDefinition_PlayerCharacter? FindLoadedPlayerCharacter(string name) =>
        CustomContentDefinition_PlayerCharacter.loaded.TryGetValue(name, out var player) ? player : null;

    private static int CompareDefinitionEntries(
        DefinitionFileEntry left,
        DefinitionFileEntry right)
    {
        int name = StringComparer.OrdinalIgnoreCase.Compare(
            left.Name,
            right.Name);
        if (name != 0)
            return name;

        int kind = left.Kind.CompareTo(right.Kind);
        if (kind != 0)
            return kind;
        return right.IsEnabled.CompareTo(left.IsEnabled);
    }

    private static void SortForRuntimeOrder(
        List<FileMoveRecord> moves,
        bool enabling)
    {
        moves.Sort((left, right) =>
        {
            int order = RuntimeOrder(left.Entry, enabling)
                .CompareTo(RuntimeOrder(right.Entry, enabling));
            return order != 0
                ? order
                : StringComparer.OrdinalIgnoreCase.Compare(
                    left.Entry.Name,
                    right.Entry.Name);
        });
    }

    private static int RuntimeOrder(
        DefinitionFileEntry entry,
        bool enabling)
    {
        bool player = entry.Kind == DefinitionFileKind.PlayerCharacter;
        if (enabling)
            return player ? 0 : 1;
        return player ? 1 : 0;
    }
}
