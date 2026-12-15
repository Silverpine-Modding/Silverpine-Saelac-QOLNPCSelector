#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace SilverpineMods.QOLNPCSelector;

internal static class PresetReader
{
    // Unity's JsonUtility substitutes defaults for missing and mistyped fields.
    // Validate the actual JSON tokens before an exact-set import can disable NPCs.
    internal static HashSet<string> Read(string json)
    {
        ValidateDelimiters(json);
        using var reader = JsonReaderWriterFactory.CreateJsonReader(
            Encoding.UTF8.GetBytes(json), new XmlDictionaryReaderQuotas());
        var root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
        var version = root.Elements("formatVersion").SingleOrDefault();
        var names = root.Elements("enabledNpcs").SingleOrDefault();
        if ((string?)root.Attribute("type") != "object"
            || (string?)version?.Attribute("type") != "number" || version!.Value != "1")
            throw new InvalidDataException("Expected an NPC preset with formatVersion 1.");
        if ((string?)names?.Attribute("type") != "array")
            throw new InvalidDataException("Expected an enabledNpcs array. Use [] to disable all NPCs.");

        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names!.Elements())
        {
            if ((string?)name.Attribute("type") != "string" || string.IsNullOrWhiteSpace(name.Value))
                throw new InvalidDataException("Every enabledNpcs entry must be a nonempty name.");
            result.Add(name.Value.Trim());
        }
        return result;
    }

    // Mono's JSON reader accepts dangling commas and synthesizes closing
    // tokens at EOF. Do not let a truncated array become a valid empty set.
    private static void ValidateDelimiters(string json)
    {
        var stack = new Stack<char>();
        bool quoted = false;
        char previous = '\0';
        for (int i = 0; i < json.Length; i++)
        {
            char c = json[i];
            if (quoted)
            {
                if (c == '\\') i++;
                else if (c == '"') quoted = false;
                else if (c < ' ') throw new InvalidDataException("Invalid JSON string.");
                continue;
            }
            if (c is ' ' or '\n' or '\r' or '\t') continue;
            if (stack.Count == 0 && (previous != '\0' || c != '{'))
                throw new InvalidDataException("Expected one JSON object.");
            if (c == '"') quoted = true;
            else if (c is '{' or '[') stack.Push(c == '{' ? '}' : ']');
            else if ((c is '}' or ']') && (previous == ',' || stack.Pop() != c))
                throw new InvalidDataException("Invalid JSON delimiter or trailing comma.");
            previous = c;
        }
        if (stack.Count != 0 || previous != '}')
            throw new InvalidDataException("Expected a complete JSON preset.");
    }
}
