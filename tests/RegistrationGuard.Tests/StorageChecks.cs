using System.IO.Compression;
using SilverpineMods.QOLNPCSelector;

internal static class StorageChecks
{
    private const string Name = "NPC_Rae.silc";
    private static int passed;

    private static void Check(bool ok, string test)
    {
        if (!ok) throw new Exception(test);
        passed++;
    }

    private static void Reject(Action action, string name)
    {
        try { action(); }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException
            or System.Xml.XmlException or FormatException or OverflowException)
        { passed++; return; }
        throw new Exception("Unexpected success: " + name);
    }

    public static void Run()
    {
        foreach (string invalid in new[] { "", "null", "[]", "{}", "{\"formatVersion\":1}",
            "{\"enabledNpcs\":[]}", "{\"formatVersion\":2,\"enabledNpcs\":[]}",
            "{\"formatVersion\":1,\"enabledNpcs\":[],\"enabledNpcs\":[\"A\"]}",
            "{\"formatVersion\":1,\"enabledNpcs\":[]", "{\"formatVersion\":1,\"enabledNpcs\":[]}junk" })
            Reject(() => PresetReader.Read(invalid), invalid);
        foreach (string value in new[] { "null", "{}", "0", "true", "\"\"", "[null]", "[\" \"]",
            "[1]", "[false]", "[", "[,]", "[\"Rae\",]", "[\"Rae\" \"Solo\"]", "[{}]", "[\"Ana\",null]", "[[\"N\"]]" })
        {
            string invalid = "{\"formatVersion\":1,\"enabledNpcs\":" + value + "}";
            Reject(() => PresetReader.Read(invalid), invalid);
        }
        Check(PresetReader.Read("{\"formatVersion\":1,\"enabledNpcs\":[]}").Count == 0, "explicit empty");
        Check(PresetReader.Read("{\"formatVersion\":1,\"enabledNpcs\":[\"Ána\", \" Rae \", \"rae\"]}")
            .SetEquals(new[] { "Rae", "ána" }), "unicode names and duplicates");

        foreach (bool compressed in new[] { true, false })
        {
            var original = Archive(compressed, true);
            var a = new NpcArchive(original, Name);
            Check(a.PlayerName == "A Player", "link");
            Check(ReferenceEquals(a.WithEnabled(true), original), "no-op");
            byte[] disabled = a.WithEnabled(false);
            Check(Body(disabled, compressed).SequenceEqual(Body(Archive(compressed, false), compressed)),
                "other fields, nested data and unknown bytes preserved");
            Check(Body(new NpcArchive(disabled, Name).WithEnabled(true), compressed)
                .SequenceEqual(Body(original, compressed)), "re-enabled");
            var legacy = new NpcArchive(Archive(compressed, null), Name).WithEnabled(false);
            Check(ReferenceEquals(new NpcArchive(legacy, Name).WithEnabled(false), legacy), "legacy flag added");
            Reject(() => new NpcArchive(original, "NPC_Other.silc"), "renamed");
            Reject(() => new NpcArchive(original[..^9], Name), "truncated");
            Reject(() => new NpcArchive(Archive(compressed, true, "OtherType"), Name), "wrong payload");
            Reject(() => new NpcArchive(Archive(compressed, true, broken: true), Name), "incomplete data");
        }

        var dir = Directory.CreateTempSubdirectory("qolnpc-tests-");
        try
        {
            string a = Path.Combine(dir.FullName, "a"), b = Path.Combine(dir.FullName, "b");
            File.WriteAllText(a, "A"); File.WriteAllText(b, "B");
            using (var batch = new FileBatch(Console.WriteLine))
            {
                batch.Stage(a, _ => new byte[] { 0 });
                batch.Stage(b, _ => new byte[] { 1 });
                File.WriteAllText(b, "external change");
                Reject(batch.Commit, "file changed during commit");
            }
            Check(File.ReadAllText(a) == "A" && File.ReadAllText(b) == "external change",
                "byte-for-byte rollback of published files only");
            using (var batch = new FileBatch(Console.WriteLine))
            {
                batch.Stage(a, _ => new byte[] { 0 });
                Reject(() => batch.Stage(b, _ => throw new IOException("read failure")), "failed stage");
            }
            Check(File.ReadAllText(a) == "A", "stage never published");
            using (var batch = new FileBatch(Console.WriteLine))
            {
                batch.Stage(a, _ => new byte[] { 0 });
                batch.Stage(b, _ => new byte[] { 1 });
                batch.Commit();
            }
            Check(File.ReadAllBytes(a).Single() == 0 && File.ReadAllBytes(b).Single() == 1
                && dir.GetFiles().Length == 2, "commit and cleanup");
        }
        finally { dir.Delete(recursive: true); }
        Console.WriteLine($"{passed} archive, file and preset regression tests passed.");
    }

    private static byte[] Archive(bool compressed, bool? enabled,
        string type = "CustomContentDefinition_NPC", bool broken = false)
    {
        using var body = new MemoryStream();
        using (var w = new BinaryWriter(body, System.Text.Encoding.UTF8, true))
        {
            w.Write(type);
            w.Write((byte)(enabled.HasValue ? 4 : 3));
            w.Write("unknown"); w.Write((byte)3); w.Write(new string('x', 26000));
            w.Write("customPlayerCharacterDefinitionName"); w.Write((byte)3); w.Write("A Player");
            w.Write("nested"); w.Write((byte)7); w.Write(4); w.Write(4444);
            if (enabled.HasValue) { w.Write("enabled"); w.Write((byte)0); w.Write(enabled.Value); }
            w.Write(0xdeadbeef);
        }
        using var data = new MemoryStream();
        if (compressed)
        {
            using var stream = new BrotliStream(data, CompressionLevel.Optimal, leaveOpen: true);
            stream.Write(body.ToArray());
        }
        else data.Write(body.ToArray());
        byte[] bytes = data.ToArray();
        if (broken) bytes = bytes[..^8];
        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        writer.Write((byte)4);
        writer.Write("hash"); writer.Write((byte)2); writer.Write(Name.GetHashCode());
        writer.Write("version"); writer.Write((byte)3); writer.Write(compressed ? "Release 1.7.3" : "Release 1.6.2");
        writer.Write("definition"); writer.Write((byte)7); writer.Write(bytes.Length); writer.Write(bytes);
        writer.Write("tail"); writer.Write((byte)2); writer.Write(822);
        return file.ToArray();
    }

    private static byte[] Body(byte[] archive, bool compressed)
    {
        using var reader = new BinaryReader(new MemoryStream(archive));
        reader.ReadByte(); reader.ReadString(); reader.ReadByte(); reader.ReadInt32();
        reader.ReadString(); reader.ReadByte(); reader.ReadString();
        reader.ReadString(); reader.ReadByte();
        byte[] bytes = reader.ReadBytes(reader.ReadInt32());
        Check(reader.ReadString() == "tail" && reader.ReadByte() == 2 && reader.ReadInt32() == 822,
            "outer data intact");
        if (!compressed) return bytes;
        using var stream = new BrotliStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var output = new MemoryStream();
        stream.CopyTo(output);
        return output.ToArray();
    }
}
