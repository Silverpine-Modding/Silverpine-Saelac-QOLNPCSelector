using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BepInEx;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Npc = CustomContentDefinition_NPC;
using PlayerDef = CustomContentDefinition_PlayerCharacter;

// Test-only BepInEx plugin for a marked, persistentDataPath-redirected copy.
[BepInPlugin("local.qolnpcselector.checks", "Isolated NPC checks", "1.0.0")]
[BepInDependency("renegadex.silverpine.qolnpcselector", "1.4.0")]
public sealed class RuntimeChecks : BaseUnityPlugin
{
    private const string PlayerName = "Example Custom Character";
    private static GameObject root;
    private static string report, message;
    private static bool failUnload, failLoad;
    private static string Folder => Path.Combine(Application.persistentDataPath, "Definitions");
    private static GameObject[] Rows => root.transform.Cast<Transform>().Select(t => t.gameObject)
        .Where(row => row.activeSelf).ToArray();
    private static string Label(GameObject row) => row.GetComponentInChildren<TextMeshProUGUI>(true)?.text;
    private static GameObject Row(string label) => Rows.FirstOrDefault(r => Label(r) == label)
        ?? throw new Exception("Missing " + label + " in " + string.Join(" / ", Rows.Select(Label)));
    private static TMP_InputField Input => root.GetComponentInChildren<TMP_InputField>();
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name + " failed. Last message: " + message);
        File.AppendAllText(report, name + "\n");
    }

    private void Awake()
    {
        string game = Paths.GameRootPath;
        if (Path.GetFullPath(Application.persistentDataPath) != Path.Combine(game, "TestData")
            || File.ReadAllText(Path.Combine(game, "quit-to-menu-test.instance")).Trim()
                != "Temporary QOLNPCSelector release validation")
        {
            Application.Quit(4);
            return;
        }
        report = Path.Combine(game, "checks.txt");
        File.WriteAllText(report, "Testing " + Application.version + "\n");
        var h = new Harmony("local.qolnpcselector.checks");
        h.Patch(AccessTools.Method(typeof(InferenceServerSetupHandler), "SetUp"),
            prefix: new HarmonyMethod(typeof(RuntimeChecks), nameof(Skip)));
        h.Patch(AccessTools.Method(typeof(GeneralCustomContentEditorUI), "DisplayMessage"),
            prefix: new HarmonyMethod(typeof(RuntimeChecks), nameof(Capture)));
        h.Patch(AccessTools.Method(typeof(PlayerDef), "Unload"),
            postfix: new HarmonyMethod(typeof(RuntimeChecks), nameof(FailAfterUnload)));
        h.Patch(AccessTools.Method(typeof(Npc), "Load"),
            postfix: new HarmonyMethod(typeof(RuntimeChecks), nameof(FailAfterLoad)));
        Run();
    }

    private static void FailAfterUnload()
    {
        if (!failUnload) return;
        failUnload = false;
        throw new InvalidOperationException("Simulated selection callback failure");
    }
    private static void FailAfterLoad(Npc __instance)
    {
        if (!failLoad || __instance.customContentName != "Sibling") return;
        failLoad = false;
        throw new InvalidOperationException("Simulated NPC load error");
    }

    private static bool Skip() => false;
    private static bool Capture(string text, Action callback)
    {
        message = text;
        callback?.Invoke();
        return false;
    }
    private static async Task Settle()
    {
        await Task.Yield();
        await Task.Yield();
        await Task.Yield();
    }
    private static async Task Click(string label)
    {
        Row(label).GetComponentInChildren<Button>(true).onClick.Invoke();
        await Settle();
    }

    private static async void Run()
    {
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var errors = AccessTools.Field(typeof(MainMenuUI), "customContentErrors");
            while (!MainMenuUI.Instance || !GeneralCustomContentEditorUI.Instance
                || errors.GetValue(MainMenuUI.Instance) != null)
            {
                if (clock.Elapsed.TotalSeconds > 70) throw new TimeoutException("Menu");
                await Task.Yield();
            }
            Check(PlayerDef.loaded.ContainsKey(PlayerName) && Npc.loaded.ContainsKey("Alexia"),
                "Loaded built-in fixtures in isolated profile");
            foreach (string name in new[] { "Rae", "Sibling", "Solo" })
            {
                if (Npc.loaded.TryGetValue(name, out var old)) old.Unload();
                var npc = new Npc { customContentName = name, enabled = true,
                    customPlayerCharacterDefinitionName = name == "Solo" ? "" : PlayerName,
                    occupation = "Scholar" };
                new SILCFile(npc).SaveToDefinitionsFolder();
                npc.Load();
            }
            for (int i = 0; i < 24; i++)
            {
                string name = "Extra" + i;
                if (Npc.loaded.TryGetValue(name, out var old)) old.Unload();
                var npc = new Npc { customContentName = name, enabled = false };
                new SILCFile(npc).SaveToDefinitionsFolder();
                npc.Load();
            }
            var editor = GeneralCustomContentEditorUI.Instance;
            root = (GameObject)AccessTools.Field(editor.GetType(), "rootGameObject").GetValue(editor);
            editor.GetComponent<CallbackWindow>().Open(null);
            await Settle();
            await Click("Show Loaded Custom Content Definitions");
            var scroll = root.GetComponentInParent<ScrollRect>();
            const string one = "Enable / Disable One SILC", group = "Enable / Disable Connected SILCs";
            const string tools = "NPC Selection Tools";
            Check(Rows.Take(4).Select(Label).SequenceEqual(new[] { one, group, tools, "Search NPCs" })
                && Rows.Count(r => r.name == "CustomNPCEnableToggleRow") == Npc.loaded.Count,
                "Tools and search precede exactly one toggle per NPC");
            var rae = Row("Rae");
            Input.text = "no-such-match";
            Check(!rae.activeSelf && Row("Back") && Row(tools) && Row("No matching definitions."),
                "Zero matches retain tools and Back");
            Input.text = "nPc_rAe.SiLc";
            Check(Row("Rae") == rae && Rows.Count(r => r.name == "CustomNPCEnableToggleRow") == 1,
                "Filename filter reuses the matching row");
            var toggle = rae.GetComponentInChildren<Toggle>();
            toggle.isOn = false;
            var disk = (Npc)SILCFile.LoadFromPath(Path.Combine(Folder, "NPC_Rae.silc")).GetDefinition();
            Check(!Npc.loaded["Rae"].enabled && !disk.enabled && disk.occupation == "Scholar"
                && disk.customPlayerCharacterDefinitionName == PlayerName, "Checkbox persisted with other NPC fields intact");
            await Click("Rae");
            Check(Row("Discard") && Row("Name").GetComponentInChildren<TMP_InputField>().text == "Rae",
                "Clicking the filtered name opens the native NPC editor");
            scroll.verticalNormalizedPosition = 0;
            await Click("Discard");
            Check(Input.text == "nPc_rAe.SiLc" && Row("Rae") && Label(Rows[0]) == one, "Discard preserves search and tool order");
            Input.onSubmit.Invoke(Input.text);
            await Settle();
            Check(Row("Discard") && Row("Name").GetComponentInChildren<TMP_InputField>().text == "Rae",
                "Enter opens the sole matching NPC");
            await Click("Discard");
            Input.text = "extra";
            Input.onSubmit.Invoke(Input.text);
            await Settle();
            Check(Label(Rows[0]) == one, "Enter with multiple NPCs keeps the list open");
            Input.text = "";
            await Settle();
            await Click("Solo");
            scroll.verticalNormalizedPosition = 0;
            await Click("Discard");
            Check(scroll.verticalNormalizedPosition > 0.99f && Label(Rows[0]) == one,
                "Discard with a long list returns to the top");
            await Click(tools);
            await Click("Export Enabled NPC List");
            Input.text = "My roster 2";
            await Click("Export");
            string preset = Path.Combine(Paths.ConfigPath, "QOLNPCSelector", "Lists", "My roster 2.json");
            Check(File.ReadAllText(preset).Contains("Sibling"), "Named JSON export");
            await Click("Randomize Enabled NPCs");
            Input.text = "0";
            await Click("Apply Random Selection");
            Check(!Npc.loaded.Values.Any(n => n.enabled), "Randomize zero clears all flags");
            await Click("Randomize Enabled NPCs");
            Input.text = "999";
            await Click("Apply Random Selection");
            Check(Npc.loaded.Values.All(n => n.enabled), "Randomize clamps to available count");
            await Click("Randomize Enabled NPCs");
            Input.text = "2";
            await Click("Apply Random Selection");
            Check(Npc.loaded.Values.Count(n => n.enabled) == 2, "Randomize selected exactly two NPCs");
            await Click("Import Enabled NPC List");
            await Click("My roster 2");
            Check(Npc.loaded["Sibling"].enabled && Npc.loaded["Solo"].enabled && !Npc.loaded["Rae"].enabled
                && message.Contains("Imported"), "Exported preset round trip");
            File.WriteAllText(preset, "{\"formatVersion\":1,\"enabledNpcs\":[\"rae\",\"Missing NPC\"]}");
            await Click("Import Enabled NPC List");
            await Click("My roster 2");
            Check(Npc.loaded.Values.Count(n => n.enabled) == 1 && Npc.loaded["Rae"].enabled
                && message.Contains("Ignored 1"), "Exact-set import ignores missing names");
            File.WriteAllText(preset, "{\"formatVersion\":1}");
            await Click("Import Enabled NPC List");
            await Click("My roster 2");
            Check(message.Contains("Failed") && Npc.loaded["Rae"].enabled, "Invalid preset leaves flags unchanged");
            File.WriteAllText(preset, "{\"formatVersion\":1,\"enabledNpcs\":[]");
            await Click("My roster 2");
            Check(message.Contains("Failed") && Npc.loaded["Rae"].enabled, "Truncated preset rejected");
            File.WriteAllText(preset, "{\"formatVersion\":1,\"enabledNpcs\":[]}");
            await Click("My roster 2");
            Check(!Npc.loaded.Values.Any(n => n.enabled), "Explicit empty list disables all");
            string solo = Path.Combine(Folder, "NPC_Solo.silc");
            string raeFile = Path.Combine(Folder, "NPC_Rae.silc");
            byte[] saved = File.ReadAllBytes(raeFile);
            File.Move(solo, solo + ".test");
            try
            {
                await Click("Randomize Enabled NPCs");
                Input.text = "999";
                await Click("Apply Random Selection");
                Check(!Npc.loaded.Values.Any(n => n.enabled) && File.ReadAllBytes(raeFile).SequenceEqual(saved)
                    && !File.Exists(solo), "Missing file aborts batch without publishing or recreating a definition");
            }
            finally { File.Move(solo + ".test", solo); }
            await Click("Back");
            Row("Rae").GetComponentInChildren<Toggle>().isOn = true;
            await Click(one);
            File.SetLastWriteTimeUtc(solo, File.GetLastWriteTimeUtc(solo).AddMinutes(-2));
            await Click("Disable Solo");
            Check(File.Exists(solo) && Npc.loaded.ContainsKey("Solo") && message.Contains("changed"),
                "Stale selection rejected without unloading");
            await Click("Disable Solo");
            Check(!File.Exists(solo) && !Npc.loaded.ContainsKey("Solo"), "One SILC disable");
            await Click("Enable Solo");
            Check(File.Exists(solo) && Npc.loaded.ContainsKey("Solo"), "One SILC enable");
            Input.text = "example enabled";
            await Click("Disable " + PlayerName);
            Check(Row("Disable Anyway") && Row("Cancel"), "Single-player disable warns before moving");
            var newNpc = new Npc { customContentName = "Later", customPlayerCharacterDefinitionName = PlayerName };
            new SILCFile(newNpc).SaveToDefinitionsFolder();
            newNpc.Load();
            await Click("Disable Anyway");
            Check(Row("Cancel") && PlayerDef.loaded.ContainsKey(PlayerName), "Changed dependents require renewed confirmation");
            await Click("Cancel");
            newNpc.Unload();
            File.Delete(Path.Combine(Folder, "NPC_Later.silc"));
            Check(Input.text == "example enabled" && PlayerDef.loaded.ContainsKey(PlayerName), "Cancel retains filter and player");
            await Click("Back");
            await Click(group);
            var originalPlayer = PlayerDef.loaded[PlayerName];
            var originalRae = Npc.loaded["Rae"];
            failUnload = true;
            await Click("Disable Rae");
            Check(message.Contains("Rollback completed") && ReferenceEquals(PlayerDef.loaded[PlayerName], originalPlayer)
                && ReferenceEquals(Npc.loaded["Rae"], originalRae) && File.Exists(raeFile),
                "Post-unload callback failure restores the player and NPC registrations");
            await Click("Disable Rae");
            Check(!PlayerDef.loaded.ContainsKey(PlayerName) && !Npc.loaded.ContainsKey("Sibling")
                && Npc.loaded.ContainsKey("Solo") && File.Exists(Path.Combine(Folder, "Disabled", "NPC_Rae.silc")),
                "Connected disable moves and unloads linked files only");
            Input.text = "disabled sibling";
            await Click("Refresh");
            Check(Row("Enable Sibling") && Input.text == "disabled sibling", "Refresh retains filter and reloads disabled links");
            failLoad = true;
            await Click("Enable Sibling");
            Check(message.Contains("Rollback completed") && !PlayerDef.loaded.ContainsKey(PlayerName)
                && !Npc.loaded.ContainsKey("Rae") && !Npc.loaded.ContainsKey("Sibling") && !File.Exists(raeFile)
                && File.Exists(Path.Combine(Folder, "Disabled", "NPC_Rae.silc")),
                "Failed sibling load reverses all moves and partial registrations");
            await Click("Enable Sibling");
            Check(PlayerDef.loaded.ContainsKey(PlayerName) && Npc.loaded["Rae"].enabled
                && Npc.loaded.ContainsKey("Sibling") && File.Exists(Path.Combine(Folder, "NPC_Rae.silc")),
                "Connected enable loads player and siblings without restart");
            await Click("Back");
            Input.text = "Solo";
            await Click("Back");
            await Click("Show Loaded Custom Content Definitions");
            Check(Input.text == "" && Row("Rae"), "Main menu clears the old query");
            Check(!Directory.GetFiles(Folder, ".qol-*").Any(), "No staging files remain");
            File.AppendAllText(report, "PASS\n");
            Application.Quit(0);
        }
        catch (Exception e)
        {
            File.AppendAllText(report, e + "\n" + message);
            Application.Quit(3);
        }
    }
}
