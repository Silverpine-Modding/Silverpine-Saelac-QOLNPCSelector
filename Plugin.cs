#nullable enable

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SilverpineMods.QOLNPCSelector;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed partial class Plugin : BaseUnityPlugin
{
    public const string PluginGuid =
        "renegadex.silverpine.qolnpcselector";
    public const string PluginName = "QOLNPCSelector";
    public const string PluginVersion = "1.4.0";

    private const string TogglePrefabPath =
        "MiscPrefabs/ListUI/ListUIItemPrefab_Toggle";
    private const string InjectedToggleRowName =
        "CustomNPCEnableToggleRow";

    private static readonly FieldInfo? EditorRootField =
        AccessTools.Field(
            typeof(GeneralCustomContentEditorUI),
            "rootGameObject");

    private static readonly MethodInfo? DisplayMessageMethod =
        AccessTools.Method(
            typeof(GeneralCustomContentEditorUI),
            "DisplayMessage",
            new[] { typeof(string), typeof(Action) });

    private static readonly MethodInfo? ShowLoadedDefinitionsMethod =
        AccessTools.Method(
            typeof(GeneralCustomContentEditorUI),
            "ShowLoadedCustomContentDefinitions");

    internal static ManualLogSource Log { get; private set; } = null!;

    private void Awake()
    {
        Log = Logger;

        if (EditorRootField == null
            || ShowLoadedDefinitionsMethod == null)
        {
            Logger.LogError(
                "Could not find the custom-content editor root. The "
                + "installed Silverpine version is incompatible; no "
                + "patches were applied.");
            return;
        }

        try
        {
            Harmony.CreateAndPatchAll(typeof(Plugin).Assembly, PluginGuid);
            Logger.LogInfo(
                $"{PluginName} {PluginVersion} loaded. The loaded custom "
                + "content page now has NPC search and enable checkboxes.");
        }
        catch (Exception exception)
        {
            Logger.LogError(
                "Could not patch the loaded custom-content page. The "
                + "installed Silverpine version may be incompatible.\n"
                + exception);
        }
    }

    private void OnDestroy()
    {
        // Silverpine destroys the initial BepInEx host while transitioning
        // away from the main menu. This is not a dependable plugin-unload
        // event, so the process-lifetime UI patch deliberately remains.
        Logger.LogInfo(
            "Plugin host destroyed during Silverpine bootstrap; the custom "
            + "NPC checkbox patch remains installed for the process "
            + "lifetime.");
    }

    // Carry the query across Discard and the tool screens, but start clean
    // when the editor returns to its main options or the scene is replaced.
    private static readonly ConditionalWeakTable<GeneralCustomContentEditorUI, SearchState>
        Searches = new();

    internal static void ClearSearch(GeneralCustomContentEditorUI editor) =>
        Searches.Remove(editor);

    internal static List<GameObject> DrawLoadedDefinitions(
        GenericListUI list, IEnumerable<ListUIItem> original, GameObject root,
        GeneralCustomContentEditorUI editor)
    {
        var native = original as List<ListUIItem> ?? new List<ListUIItem>(original);
        try
        {
            var search = Searches.GetValue(editor, _ => new SearchState());
            var rows = new SearchableList(search);
            var items = new List<ListUIItem>(native.Count + 5);
            AddDefinitionFileButtons(editor, items);
            AddSelectionToolsButton(editor, items);
            items.Add(rows.Input("Search NPCs", enterToEdit: true));
            bool canToggle = Resources.Load<GameObject>(TogglePrefabPath) != null;

            foreach (ListUIItem item in native)
            {
                if (item is ListUIItem_Generic row && row.suffix == "NPC"
                    && row.callback != null
                    && CustomContentDefinition_NPC.loaded.TryGetValue(row.name, out var npc))
                {
                    ListUIItem result = canToggle
                        ? new NpcToggleItem(editor, npc, row.callback)
                        : row;
                    rows.Track(result, "NPC_" + row.name + ".silc", row.callback);
                    items.Add(result);
                }
                else
                {
                    if (item is ListUIItem_Generic player && player.callback == null
                        && CustomContentDefinition_PlayerCharacter.loaded.ContainsKey(player.name))
                    {
                        rows.Track(player, "Player Character\nPlayerCharacter_" + player.name + ".silc");
                    }
                    items.Add(item);
                }
            }

            rows.AddEmptyMessage(items, "No matching definitions.");
            List<GameObject> resultRows = DrawToolList(items, root, list);
            rows.Apply();
            return resultRows;
        }
        catch (Exception exception)
        {
            Log.LogError("Could not build searchable definitions. Restoring native list.\n"
                + exception);
            return list.DrawIntoRoot(native, root);
        }
    }

    private sealed class NpcToggleItem : ListUIItem
    {
        private readonly GeneralCustomContentEditorUI editor;
        private readonly CustomContentDefinition_NPC npc;
        private readonly Action edit;

        internal NpcToggleItem(GeneralCustomContentEditorUI editor,
            CustomContentDefinition_NPC npc, Action edit)
        {
            this.editor = editor;
            this.npc = npc;
            this.edit = edit;
            tooltip = "Click the name to edit this NPC. The checkbox saves only Enabled. "
                + "Reload an open save to update the spawned NPCs.";
        }

        public override string PrefabName => "ListUIItemPrefab_Toggle";

        public override void HandleInstantiated(GameObject row)
        {
            row.name = InjectedToggleRowName;
            var label = row.GetComponentInChildren<TextMeshProUGUI>(true);
            var toggle = row.GetComponentInChildren<Toggle>(true);
            if (label == null || toggle == null)
                throw new MissingComponentException("Incomplete native toggle row.");

            label.text = npc.customContentName;
            toggle.SetIsOnWithoutNotify(npc.enabled);
            toggle.onValueChanged.AddListener(value => SetEnabled(editor, npc, toggle, value));
            label.raycastTarget = true;
            var button = label.gameObject.AddComponent<Button>();
            button.targetGraphic = label;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => edit());
        }
    }

    private static void SetEnabled(
        GeneralCustomContentEditorUI editor,
        CustomContentDefinition_NPC definition,
        Toggle toggle,
        bool enabled)
    {
        bool previous = definition.enabled;
        if (previous == enabled)
            return;

        try
        {
            SaveFlags(new[] { (definition, enabled) });

            Log.LogInfo(
                $"{(enabled ? "Enabled" : "Disabled")} custom NPC "
                + $"definition \"{definition.customContentName}\" without "
                + "running full editor save validation.");
        }
        catch (Exception exception)
        {
            definition.enabled = previous;
            toggle.SetIsOnWithoutNotify(previous);

            Log.LogError(
                "Could not persist the Enabled state for custom NPC \""
                + definition.customContentName + "\". The in-memory state "
                + "was restored.\n" + exception);
            ShowFailure(editor, definition, exception);
        }
    }

    private static void ShowFailure(
        GeneralCustomContentEditorUI editor,
        CustomContentDefinition_NPC definition,
        Exception exception)
    {
        if (DisplayMessageMethod == null)
            return;

        try
        {
            DisplayMessageMethod.Invoke(
                editor,
                new object?[]
                {
                    "Failed to update Enabled for custom NPC \""
                    + definition.customContentName + "\":\n\n"
                    + exception.Message,
                    null
                });
        }
        catch (Exception displayException)
        {
            Log.LogError(
                "Could not display the custom NPC checkbox failure.\n"
                + displayException);
        }
    }
}

[HarmonyPatch(
    typeof(GeneralCustomContentEditorUI),
    "ShowLoadedCustomContentDefinitions")]
internal static class LoadedCustomContentCheckboxPatch
{
    // Intercept only this editor's draw call. Keeping the original row data
    // preserves Silverpine's own editor callbacks and other mods' actions.
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> DrawOnce(IEnumerable<CodeInstruction> instructions)
    {
        var code = new List<CodeInstruction>(instructions);
        MethodInfo draw = AccessTools.Method(typeof(GenericListUI), nameof(GenericListUI.DrawIntoRoot),
            new[] { typeof(IEnumerable<ListUIItem>), typeof(GameObject) });
        var calls = code.FindAll(i => i.Calls(draw));
        if (calls.Count != 1)
        {
            Plugin.Log.LogError("Unrecognized loaded-definition screen. Keeping the native list.");
            return code;
        }

        CodeInstruction call = calls[0];
        // Keep labels on the original instruction so every branch loads the editor.
        call.opcode = OpCodes.Ldarg_0;
        call.operand = null;
        code.Insert(code.IndexOf(call) + 1, new CodeInstruction(OpCodes.Call,
            AccessTools.Method(typeof(Plugin), nameof(Plugin.DrawLoadedDefinitions))));
        return code;
    }
}

[HarmonyPatch(typeof(GeneralCustomContentEditorUI), "DrawMainOptions")]
internal static class EditorMainOptionsPatch
{
    private static void Prefix(GeneralCustomContentEditorUI __instance) =>
        Plugin.ClearSearch(__instance);
}
