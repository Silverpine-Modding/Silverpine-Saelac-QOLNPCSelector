#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using UnityEngine;

namespace SilverpineMods.QOLNPCSelector;

public sealed partial class Plugin
{
    private const string DefaultEnabledListName = "enabled-npcs";

    private static string EnabledListDirectory =>
        Path.Combine(Paths.ConfigPath, PluginName, "Lists");

    [Serializable]
    private sealed class EnabledNpcListDocument
    {
        public int formatVersion = 1;
        public string exportedAtUtc = "";
        public List<string> enabledNpcs = new();
    }

    private static void AddSelectionToolsButton(
        GeneralCustomContentEditorUI editor,
        List<ListUIItem> items)
    {
        try
        {
            var item = new ListUIItem_Generic(
                "NPC Selection Tools",
                null,
                "Import / Export / Randomize",
                () => ShowSelectionTools(editor))
            {
                tooltip =
                    "Open enabled-NPC list import, export, and random "
                    + "selection tools."
            };

            items.Add(item);
        }
        catch (Exception exception)
        {
            Log.LogError(
                "Could not add the NPC Selection Tools button.\n"
                + exception);
        }
    }

    private static void ShowSelectionTools(
        GeneralCustomContentEditorUI editor)
    {
        GameObject? root = EditorRootField?.GetValue(editor) as GameObject;
        if (root == null || GenericListUI.Instance == null)
        {
            Log.LogError(
                "Could not open NPC Selection Tools because the custom "
                + "content editor is unavailable.");
            return;
        }

        int enabledCount = CountEnabledDefinitions();
        int listCount = GetEnabledListPaths(sort: false).Count;

        var items = new List<ListUIItem>
        {
            new ListUIItem_Label(
                "Manage the exact set of enabled NPC definitions. Import "
                + "and random selection use the same validation-free "
                + "Enabled-only save path as the list checkboxes."),
            new ListUIItem_Generic(
                "Export Enabled NPC List",
                null,
                $"{enabledCount} enabled",
                () => ShowExportNameInput(editor))
            {
                tooltip =
                    "Prompts for a JSON filename, then exports the exact "
                    + "set of enabled NPC definitions to:\n"
                    + EnabledListDirectory
            },
            new ListUIItem_Generic(
                "Import Enabled NPC List",
                null,
                listCount == 1 ? "1 JSON list" : $"{listCount} JSON lists",
                () => ShowImportLists(editor))
            {
                tooltip =
                    "Choose a named JSON list from:\n"
                    + EnabledListDirectory
            },
            new ListUIItem_Generic(
                "Randomize Enabled NPCs",
                null,
                $"{CustomContentDefinition_NPC.loaded.Count} available",
                () => ShowRandomizeInput(editor))
            {
                tooltip =
                    "Choose a count, disable every loaded NPC definition, "
                    + "then enable that many definitions at random."
            },
            new ListUIItem_Line(),
            new ListUIItem_Generic(
                "Back",
                null,
                "",
                () => ShowLoadedDefinitions(editor))
        };

        DrawToolList(items, root);
    }

    private static void ShowExportNameInput(
        GeneralCustomContentEditorUI editor,
        string initialName = DefaultEnabledListName)
    {
        GameObject? root = EditorRootField?.GetValue(editor) as GameObject;
        if (root == null || GenericListUI.Instance == null)
        {
            Log.LogError(
                "Could not open the export-name input because the custom "
                + "content editor is unavailable.");
            return;
        }

        string requestedName = initialName;
        var items = new List<ListUIItem>
        {
            new ListUIItem_Label(
                "Name this enabled-NPC JSON preset. Add .json yourself or "
                + "leave it off; the extension is added automatically. "
                + "Spaces and any other characters valid in a Windows "
                + "filename are allowed. An existing preset with the same "
                + "name is replaced."),
            new PlainInput("JSON Filename", requestedName, value => requestedName = value),
            new ListUIItem_Generic(
                "Export",
                null,
                "Save named JSON",
                () => ExportEnabledList(editor, requestedName)),
            new ListUIItem_Generic(
                "Back",
                null,
                "",
                () => ShowSelectionTools(editor))
        };

        DrawToolList(items, root);
    }

    private static void ExportEnabledList(
        GeneralCustomContentEditorUI editor,
        string requestedName)
    {
        if (!TryResolveEnabledListPath(
                requestedName,
                out string path,
                out string filename,
                out string error))
        {
            ShowToolMessage(
                editor,
                error,
                () => ShowExportNameInput(editor, requestedName));
            return;
        }

        try
        {
            var document = new EnabledNpcListDocument
            {
                exportedAtUtc = DateTime.UtcNow.ToString("O")
            };

            foreach (var definition in CustomContentDefinition_NPC.loaded.Values)
            {
                if (definition.enabled)
                    document.enabledNpcs.Add(definition.customContentName);
            }

            document.enabledNpcs.Sort(StringComparer.OrdinalIgnoreCase);
            Directory.CreateDirectory(EnabledListDirectory);
            using var batch = new FileBatch(message => Log.LogWarning(message));
            batch.Export(path, Encoding.UTF8.GetBytes(JsonUtility.ToJson(document, prettyPrint: true)));
            batch.Commit();

            Log.LogInfo(
                $"Exported {document.enabledNpcs.Count} enabled NPC "
                + $"definition(s) to {path}");
            ShowToolMessage(
                editor,
                $"Exported {document.enabledNpcs.Count} enabled NPC "
                + "definition"
                + (document.enabledNpcs.Count == 1 ? "" : "s")
                + " to:\n\n" + filename,
                () => ShowSelectionTools(editor));
        }
        catch (Exception exception)
        {
            Log.LogError("Could not export the enabled NPC list.\n" + exception);
            ShowToolMessage(
                editor,
                "Failed to export the enabled NPC list:\n\n"
                + exception.Message,
                () => ShowExportNameInput(editor, requestedName));
        }
    }

    private static void ShowImportLists(
        GeneralCustomContentEditorUI editor)
    {
        GameObject? root = EditorRootField?.GetValue(editor) as GameObject;
        if (root == null || GenericListUI.Instance == null)
        {
            Log.LogError(
                "Could not open the named JSON list picker because the "
                + "custom content editor is unavailable.");
            return;
        }

        List<string> paths = GetEnabledListPaths();
        var items = new List<ListUIItem>
        {
            new ListUIItem_Label(
                "Choose a named enabled-NPC JSON preset to import. The "
                + "preset becomes the exact enabled set among definitions "
                + "that are currently loaded.\n\n" + EnabledListDirectory)
        };

        if (paths.Count == 0)
        {
            items.Add(new ListUIItem_Label(
                "No JSON presets have been exported or copied into the "
                + "folder yet."));
        }
        else
        {
            foreach (string path in paths)
            {
                string capturedPath = path;
                items.Add(new ListUIItem_Generic(
                    Path.GetFileNameWithoutExtension(path),
                    null,
                    "Import",
                    () => ImportEnabledList(editor, capturedPath))
                {
                    tooltip = Path.GetFileName(path)
                });
            }
        }

        items.Add(new ListUIItem_Line());
        items.Add(new ListUIItem_Generic(
            "Refresh",
            null,
            "",
            () => ShowImportLists(editor)));
        items.Add(new ListUIItem_Generic(
            "Back",
            null,
            "",
            () => ShowSelectionTools(editor)));
        DrawToolList(items, root);
    }

    private static void ImportEnabledList(
        GeneralCustomContentEditorUI editor,
        string path)
    {
        try
        {
            var enabledNames = PresetReader.Read(File.ReadAllText(path, new UTF8Encoding(false, true)));
            var missing = new HashSet<string>(enabledNames, StringComparer.OrdinalIgnoreCase);
            missing.ExceptWith(CustomContentDefinition_NPC.loaded.Keys);
            var missingNames = new List<string>(missing);
            string filename = Path.GetFileName(path);
            missingNames.Sort(StringComparer.OrdinalIgnoreCase);
            if (missingNames.Count > 0)
            {
                Log.LogWarning(
                    "[Import Warning] \"" + filename + "\" ignored "
                    + missingNames.Count
                    + " NPC name(s) that are not currently loaded: "
                    + string.Join(", ", missingNames));
            }

            if (!TryApplyEnabledSet(
                    editor,
                    enabledNames,
                    "Imported enabled NPC list \"" + filename + "\"",
                    out int enabledCount))
            {
                return;
            }

            string missingNotice = missingNames.Count == 0
                ? ""
                : "\n\nIgnored " + missingNames.Count
                    + " missing NPC name"
                    + (missingNames.Count == 1 ? "" : "s")
                    + "; a warning was written to the BepInEx console.";
            ShowToolMessage(
                editor,
                "Imported \"" + filename + "\". " + enabledCount
                + " NPC definition"
                + (enabledCount == 1 ? " is" : "s are")
                + " enabled."
                + missingNotice,
                () => ShowSelectionTools(editor));
        }
        catch (Exception exception)
        {
            Log.LogError(
                "Could not import enabled NPC list \""
                + Path.GetFileName(path) + "\".\n" + exception);
            ShowToolMessage(
                editor,
                "Failed to import \"" + Path.GetFileName(path)
                + "\":\n\n" + exception.Message,
                () => ShowImportLists(editor));
        }
    }

    private static List<string> GetEnabledListPaths(bool sort = true)
    {
        var paths = new List<string>();
        try
        {
            if (!Directory.Exists(EnabledListDirectory))
                return paths;

            paths.AddRange(Directory.GetFiles(
                EnabledListDirectory,
                "*.json",
                SearchOption.TopDirectoryOnly));
            if (sort) paths.Sort(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception exception)
        {
            Log.LogError(
                "Could not enumerate enabled-NPC JSON presets in "
                + EnabledListDirectory + ".\n" + exception);
        }

        return paths;
    }

    private static bool TryResolveEnabledListPath(
        string requestedName,
        out string path,
        out string filename,
        out string error)
    {
        path = "";
        filename = requestedName.Trim();
        error = "";

        if (filename.Length == 0)
        {
            error = "Enter a JSON filename.";
            return false;
        }

        if (!filename.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            filename += ".json";

        string stem = filename.Split('.')[0].TrimEnd().ToUpperInvariant();
        bool reserved = stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal)
                || stem.StartsWith("LPT", StringComparison.Ordinal)) && "123456789¹²³".Contains(stem[3]));
        if (reserved || filename.Length > 255
            || filename.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || string.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(filename)))
        {
            error =
                "Enter a valid Windows filename of up to 255 characters including .json.";
            return false;
        }

        try
        {
            string directory = Path.GetFullPath(EnabledListDirectory);
            path = Path.GetFullPath(Path.Combine(directory, filename));
            if (!string.Equals(
                    Path.GetDirectoryName(path),
                    directory,
                    StringComparison.OrdinalIgnoreCase))
            {
                error = "The JSON filename must stay inside the list folder.";
                path = "";
                return false;
            }
        }
        catch (Exception exception)
        {
            error = "Invalid JSON filename: " + exception.Message;
            path = "";
            return false;
        }

        return true;
    }

    private static void ShowRandomizeInput(
        GeneralCustomContentEditorUI editor)
    {
        GameObject? root = EditorRootField?.GetValue(editor) as GameObject;
        if (root == null || GenericListUI.Instance == null)
        {
            Log.LogError(
                "Could not open the random NPC count input because the "
                + "custom content editor is unavailable.");
            return;
        }

        int availableCount = CustomContentDefinition_NPC.loaded.Count;
        string requestedCount = Math.Min(1, availableCount).ToString();
        var items = new List<ListUIItem>
        {
            new ListUIItem_Label(
                "Enter how many NPC definitions should be enabled. No "
                + "changes are made until Apply Random Selection is "
                + "pressed. A value above the available count enables all "
                + "available NPCs; zero disables all of them."),
            new ListUIItem_SmallInputField(
                "Number of NPCs",
                InputFieldConstraint.ConstraintType.PositiveNumber,
                5,
                requestedCount,
                (_, value) => requestedCount = value),
            new ListUIItem_Generic(
                "Apply Random Selection",
                null,
                $"{availableCount} available",
                () => ApplyRandomSelection(
                    editor,
                    requestedCount,
                    availableCount)),
            new ListUIItem_Generic(
                "Back",
                null,
                "",
                () => ShowSelectionTools(editor))
        };

        DrawToolList(items, root);
    }

    private static void ApplyRandomSelection(
        GeneralCustomContentEditorUI editor,
        string requestedCount,
        int displayedAvailableCount)
    {
        if (!int.TryParse(requestedCount, out int count) || count < 0)
        {
            ShowToolMessage(
                editor,
                "Enter a non-negative whole number.",
                () => ShowRandomizeInput(editor));
            return;
        }

        var definitions = new List<string>(CustomContentDefinition_NPC.loaded.Keys);
        int selectedCount = Math.Min(count, definitions.Count);
        var random = new System.Random(Guid.NewGuid().GetHashCode());
        var enabledNames = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < selectedCount; i++)
        {
            int pick = random.Next(i, definitions.Count);
            enabledNames.Add(definitions[pick]);
            definitions[pick] = definitions[i];
        }

        if (!TryApplyEnabledSet(
                editor,
                enabledNames,
                "Randomized enabled NPCs",
                out int enabledCount))
        {
            return;
        }

        string availabilityNotice = displayedAvailableCount == definitions.Count
            ? ""
            : "\nThe loaded NPC count changed while the input was open.";
        ShowToolMessage(
            editor,
            $"Random selection complete. {enabledCount} of "
            + $"{definitions.Count} NPC definition"
            + $"{(definitions.Count == 1 ? "" : "s")} "
            + $"{(enabledCount == 1 ? "is" : "are")} enabled."
            + availabilityNotice,
            () => ShowSelectionTools(editor));
    }

    private static bool TryApplyEnabledSet(
        GeneralCustomContentEditorUI editor,
        ISet<string> enabledNames,
        string operation,
        out int enabledCount)
    {
        var changes = new List<(CustomContentDefinition_NPC, bool)>();
        enabledCount = 0;
        foreach (var definition in CustomContentDefinition_NPC.loaded.Values)
        {
            bool desired = enabledNames.Contains(definition.customContentName);
            if (desired) enabledCount++;
            if (definition.enabled != desired) changes.Add((definition, desired));
        }

        try
        {
            SaveFlags(changes);
            Log.LogInfo(operation + ": changed " + changes.Count
                + " definition(s), " + enabledCount + " enabled.");
            return true;
        }
        catch (Exception exception)
        {
            Log.LogError(operation + " failed. Loaded flags are unchanged.\n" + exception);
            ShowToolMessage(editor, operation + " failed:\n\n" + exception.Message,
                () => ShowSelectionTools(editor));
            enabledCount = CountEnabledDefinitions();
            return false;
        }
    }

    private static void SaveFlags(IReadOnlyList<(CustomContentDefinition_NPC npc, bool value)> changes)
    {
        if (changes.Count == 0) return;
        using var batch = new FileBatch(message => Log.LogWarning(message));
        string directory = DefinitionsDirectory;
        foreach (var (npc, value) in changes)
        {
            string name = npc.customContentName;
            if (string.IsNullOrWhiteSpace(name) || name.Contains('_')
                || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || !CustomContentDefinition_NPC.loaded.TryGetValue(name, out var registered)
                || !ReferenceEquals(registered, npc))
                throw new InvalidOperationException("NPC is no longer available. Refresh the list: " + name);
            string file = "NPC_" + name + ".silc";
            batch.Stage(Path.Combine(directory, file),
                original => new NpcArchive(original, file).WithEnabled(value));
        }
        batch.Commit();
        foreach (var (npc, value) in changes) npc.enabled = value;
    }

    private static int CountEnabledDefinitions()
    {
        int count = 0;
        foreach (CustomContentDefinition_NPC definition
                 in CustomContentDefinition_NPC.loaded.Values)
        {
            if (definition != null && definition.enabled)
                count++;
        }

        return count;
    }

    private static void ShowLoadedDefinitions(
        GeneralCustomContentEditorUI editor)
    {
        try
        {
            ShowLoadedDefinitionsMethod?.Invoke(editor, null);
        }
        catch (Exception exception)
        {
            Log.LogError(
                "Could not return to the loaded custom-content list.\n"
                + exception);
        }
    }

    private static void ShowToolMessage(
        GeneralCustomContentEditorUI editor,
        string message,
        Action callback)
    {
        if (DisplayMessageMethod == null)
        {
            Log.LogWarning(message);
            callback();
            return;
        }

        try
        {
            DisplayMessageMethod.Invoke(
                editor,
                new object?[] { message, callback });
        }
        catch (Exception exception)
        {
            Log.LogError(
                "Could not display an NPC Selection Tools message.\n"
                + exception);
            callback();
        }
    }
}
