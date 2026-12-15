#nullable enable

using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SilverpineMods.QOLNPCSelector;

public sealed partial class Plugin
{
    private static List<GameObject> DrawToolList(List<ListUIItem> items,
        GameObject root, GenericListUI? list = null)
    {
        var rows = (list ?? GenericListUI.Instance).DrawIntoRoot(items, root);
        // DrawIntoRoot appends the new rows and queues the old ones for
        // destruction at frame end. Exclude the latter from layout immediately.
        if (rows.Count != 0)
        {
            int first = rows[0].transform.GetSiblingIndex();
            for (int i = 0; i < first; i++)
                root.transform.GetChild(i).gameObject.SetActive(false);
            rows[0].AddComponent<EditorMenuScrollReset>();
        }
        return rows;
    }

    private sealed class SearchState
    {
        internal string Query = "";
    }

    private sealed class SearchableList
    {
        private readonly SearchState state;
        private readonly List<(ListUIItem item, string text, Action? openNpc)> entries = new();
        private ListUIItem? empty;
        private Action? singleMatch;
        internal string Query => state.Query;

        internal SearchableList(SearchState state) => this.state = state;

        internal ListUIItem Input(string label, bool enterToEdit = false) =>
            new PlainInput(label, state.Query, value =>
            {
                if (value == state.Query) return;
                state.Query = value;
                Apply();
            }, enterToEdit ? () => singleMatch?.Invoke() : null)
            {
                tooltip = enterToEdit ? "Filter by NPC name or filename. Press Enter to edit a single matching NPC." : null
            };

        internal void Track(ListUIItem item, string text, Action? openNpc = null) =>
            entries.Add((item, text, openNpc));

        internal void AddEmptyMessage(List<ListUIItem> items, string message)
        {
            empty = new ListUIItem_Label(message);
            // Leave native navigation and actions visible even with zero matches.
            int last = items.FindLastIndex(item => item is ListUIItem_Generic row
                && row.name == "Back" && string.IsNullOrEmpty(row.suffix));
            items.Insert(last < 0 ? items.Count : last, empty);
        }

        internal void Apply()
        {
            var terms = Query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            bool any = false;
            singleMatch = null;
            int npcCount = 0;
            foreach (var (item, text, openNpc) in entries)
            {
                bool show = true;
                foreach (string term in terms)
                {
                    if (text.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    show = false;
                    break;
                }
                if (show && openNpc != null && terms.Length > 0)
                    singleMatch = ++npcCount == 1 ? openNpc : null;
                any |= show;
                SetVisible(item.instantiated, show);
            }
            if (empty != null) SetVisible(empty.instantiated, !any);
        }

        private static void SetVisible(GameObject row, bool visible)
        {
            if (row != null && row.activeSelf != visible)
                row.SetActive(visible);
        }
    }

    // The native None constraint adds a second space after every typed space.
    // Keep the native prefab and use TMP's raw text for searches and filenames.
    private sealed class PlainInput : ListUIItem
    {
        private readonly string label, initial;
        private readonly Action<string> changed;
        private readonly Action? submit;

        internal PlainInput(string label, string initial, Action<string> changed, Action? submit = null)
        {
            this.label = label;
            this.initial = initial;
            this.changed = changed;
            this.submit = submit;
        }

        public override string PrefabName => "ListUIItemPrefab_SmallInputField";

        public override void HandleInstantiated(GameObject row)
        {
            row.GetComponentInChildren<TextMeshProUGUI>(true).text = label;
            var input = row.GetComponentInChildren<TMP_InputField>(true);
            input.onValueChanged = new TMP_InputField.OnChangeEvent();
            input.characterLimit = 255;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.SetTextWithoutNotify(initial);
            input.onValueChanged.AddListener(value => changed(value));
            if (submit != null)
                input.onSubmit.AddListener(_ =>
                {
                    if (row.activeInHierarchy && !input.wasCanceled) submit();
                });
        }
    }
}

// The row owns the reset. It disappears with the page, independently of
// Silverpine's short-lived BepInEx host. Start runs after row construction.
internal sealed class EditorMenuScrollReset : MonoBehaviour
{
    private void Start()
    {
        var scroll = GetComponentInParent<ScrollRect>();
        if (scroll == null || scroll.content == null || !transform.IsChildOf(scroll.content))
            return;

        LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
        scroll.StopMovement();
        scroll.verticalNormalizedPosition = 1f;
    }
}
