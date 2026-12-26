// Werewolf: The Apocalypse - Heart of the Forest: wgrywanie polskiego tekstu z latka.json.
//
// Odpowiednik skryptow pakowacz_ink.py i pakowacz_ui.py z polonizacje_program, ale bez Pythona
// i bez oryginalnego tekstu gry w paczce: kazdy wpis ma SHA-1 napisu, ktory zastepuje.
// Gdy chociaz jeden napis sie nie zgadza (inna wersja gry), nic nie jest zapisywane.
//
//   Ink  : TextAsset "wod01" i "wod01-credits" w resources.assets - JSON skryptu Ink,
//          podmiana napisow pod wskazanymi sciezkami.
//   UI   : pola tekstowe MonoBehaviour (TextMeshPro) w level1, level2, sharedassets2.assets.
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

static class WerewolfPatcher
{
    public const string DataDirName = "Heart of the Forest_Data";

    public static int Setup(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("Usage: setup-werewolf-pl <game-root>");
            return 1;
        }

        var root = Path.GetFullPath(args[0]);
        var data = Path.Combine(root, DataDirName);
        var managed = Path.Combine(data, "Managed");
        if (!Directory.Exists(data))
        {
            Console.Error.WriteLine($"BLAD: brak katalogu danych gry: {data}");
            return 1;
        }

        var latkaPath = FindResource("translation_work", "werewolf", "latka.json");
        if (latkaPath == null)
        {
            Console.Error.WriteLine("BLAD: brak pliku translation_work/werewolf/latka.json w paczce.");
            return 1;
        }

        var latka = JsonNode.Parse(File.ReadAllText(latkaPath))!.AsObject();
        var ink = latka["ink"]!.AsArray();
        var ui = latka["ui"]!.AsArray();

        Console.WriteLine($"[1/2] Dialogi (Ink): {ink.Count} kwestii...");
        var r = PatchInk(data, managed, ink);
        if (r != 0) return r;

        Console.WriteLine($"[2/2] Interfejs: {ui.Count} napisow...");
        r = PatchUi(data, managed, ui);
        if (r != 0) return r;

        Console.WriteLine("Polski tekst wgrany.");
        return 0;
    }

    static int PatchInk(string data, string managed, JsonArray entries)
    {
        var path = Path.Combine(data, "resources.assets");
        var manager = CreateManager(managed);
        try
        {
            var inst = manager.LoadAssetsFile(path, true);
            var replacers = new List<AssetsReplacer>();
            var jsonRead = new JsonDocumentOptions { MaxDepth = 4096 };
            var jsonWrite = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = 4096 };

            foreach (var group in entries.GroupBy(e => e!["asset"]!.GetValue<long>()))
            {
                var pathId = group.Key;
                var expectedName = group.First()!["nazwa"]!.GetValue<string>();
                var info = inst.file.GetAssetInfo(pathId);
                if (info == null)
                    return Mismatch($"brak assetu {pathId} ({expectedName}) w resources.assets");

                var baseField = manager.GetBaseField(inst, info);
                var name = baseField["m_Name"].AsString;
                if (name != expectedName)
                    return Mismatch($"asset {pathId} nazywa sie \"{name}\", oczekiwano \"{expectedName}\"");

                var script = baseField["m_Script"];
                var tree = JsonNode.Parse(script.AsString, documentOptions: jsonRead)!;
                var applied = 0;
                foreach (var e in group)
                {
                    var steps = e!["sciezka"]!.AsArray();
                    JsonNode? parent = tree;
                    for (var i = 0; i < steps.Count - 1; i++)
                        parent = Step(parent, steps[i]!);
                    var last = steps[^1]!;
                    var current = Step(parent, last);
                    if (current is not JsonValue v || !v.TryGetValue<string>(out var s))
                        return Mismatch($"{expectedName}: pod sciezka {steps.ToJsonString()} nie ma napisu");
                    if (Sha1(s) != e["sha1"]!.GetValue<string>())
                        return Mismatch($"{expectedName}: inny tekst pod sciezka {steps.ToJsonString()}");
                    Set(parent!, last, e["tekst"]!.GetValue<string>());
                    applied++;
                }

                script.AsString = tree.ToJsonString(jsonWrite);
                replacers.Add(new AssetsReplacerFromMemory(inst.file, info, baseField));
                Console.WriteLine($"  {expectedName}: {applied} kwestii");
            }

            WriteAssets(manager, inst.file, replacers, path);
        }
        finally { manager.UnloadAll(true); }
        return 0;
    }

    static int PatchUi(string data, string managed, JsonArray entries)
    {
        foreach (var group in entries.GroupBy(e => e!["plik"]!.GetValue<string>()))
        {
            var path = Path.Combine(data, group.Key);
            if (!File.Exists(path)) return Mismatch($"brak pliku {group.Key}");
            var manager = CreateManager(managed);
            try
            {
                var inst = manager.LoadAssetsFile(path, true);
                var fields = new Dictionary<long, AssetTypeValueField>();
                foreach (var e in group)
                {
                    var pathId = e!["path_id"]!.GetValue<long>();
                    if (!fields.TryGetValue(pathId, out var bf))
                    {
                        var info = inst.file.GetAssetInfo(pathId);
                        if (info == null) return Mismatch($"{group.Key}: brak obiektu {pathId}");
                        bf = manager.GetBaseField(inst, info);
                        fields[pathId] = bf;
                    }
                    var field = bf[e["pole"]!.GetValue<string>()];
                    if (field.IsDummy) return Mismatch($"{group.Key}/{pathId}: brak pola {e["pole"]}");
                    if (Sha1(field.AsString) != e["sha1"]!.GetValue<string>())
                        return Mismatch($"{group.Key}/{pathId}: inny tekst w polu {e["pole"]}");
                    field.AsString = e["tekst"]!.GetValue<string>();
                }
                var replacers = fields.Select(kv => (AssetsReplacer)new AssetsReplacerFromMemory(inst.file, inst.file.GetAssetInfo(kv.Key), kv.Value)).ToList();
                WriteAssets(manager, inst.file, replacers, path);
                Console.WriteLine($"  {group.Key}: {group.Count()} napisow");
            }
            finally { manager.UnloadAll(true); }
        }
        return 0;
    }

    static JsonNode? Step(JsonNode? node, JsonNode step) =>
        step.GetValueKind() == JsonValueKind.Number ? node!.AsArray()[step.GetValue<int>()] : node!.AsObject()[step.GetValue<string>()];

    static void Set(JsonNode parent, JsonNode step, string value)
    {
        if (step.GetValueKind() == JsonValueKind.Number) parent.AsArray()[step.GetValue<int>()] = value;
        else parent.AsObject()[step.GetValue<string>()] = value;
    }

    static void WriteAssets(AssetsManager manager, AssetsFile file, List<AssetsReplacer> replacers, string path)
    {
        if (!File.Exists(path + ".bak")) File.Copy(path, path + ".bak");
        var tmp = path + ".tmp";
        using (var writer = new AssetsFileWriter(tmp))
            file.Write(writer, 0, replacers, manager.ClassDatabase);
        manager.UnloadAll(true);
        File.Move(tmp, path, true);
    }

    static int Mismatch(string what)
    {
        Console.Error.WriteLine("BLAD: pliki gry nie pasuja do tego spolszczenia (" + what + ").");
        Console.Error.WriteLine("To spolszczenie powstalo dla wersji Steam z grudnia 2026. Jesli gra byla");
        Console.Error.WriteLine("aktualizowana albo pochodzi z innego sklepu, zglos problem z plikiem logu.");
        return 1;
    }

    static string Sha1(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

    static AssetsManager CreateManager(string managed)
    {
        var tpk = FindResource(".tools", "uabea", "classdata.tpk") ?? throw new FileNotFoundException("classdata.tpk");
        var m = new AssetsManager();
        using (var s = File.OpenRead(tpk)) m.LoadClassPackage(s);
        m.LoadClassDatabaseFromPackage("2019.4.10f1");
        m.MonoTempGenerator = new MonoCecilTempGenerator(managed);
        return m;
    }

    static string? FindResource(params string[] segments)
    {
        var b = AppContext.BaseDirectory;
        foreach (var root in new[] { b, Path.Combine(b, "dane"), Path.Combine(b, "installer"), Environment.CurrentDirectory, Path.Combine(Environment.CurrentDirectory, "dane") })
        {
            var p = Path.Combine(new[] { root }.Concat(segments).ToArray());
            if (File.Exists(p)) return p;
        }
        return null;
    }
}
