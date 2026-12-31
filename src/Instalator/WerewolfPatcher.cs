// Werewolf: The Apocalypse - Heart of the Forest: wgrywanie polskiego tekstu z latka.json.
//
// Odpowiednik skryptow pakowacz_ink.py i pakowacz_ui.py z polonizacje_program, ale bez Pythona
// i bez oryginalnego tekstu gry w paczce: kazdy wpis ma SHA-1 napisu, ktory zastepuje.
// Gdy chociaz jeden napis sie nie zgadza (inna wersja gry), nic nie jest zapisywane.
//
//   Ink  : TextAsset "wod01" i "wod01-credits" w resources.assets - JSON skryptu Ink,
//          podmiana napisow pod wskazanymi sciezkami.
//   UI   : pola tekstowe MonoBehaviour (TextMeshPro) w level1, level2, sharedassets2.assets.
//   Kod  : napisy zapisane w Managed/Assembly-CSharp.dll (Mono.Cecil): literaly ldstr w podanych
//          metodach oraz string.Replace przed zapisem pol z tekstem pobieranym z serwera.
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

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
        var dll = latka["dll"]?.AsObject();
        var fonty = latka["czcionki"]?.AsObject();
        var paczki = latka["paczki"]?.AsArray();
        var steps = 2 + (dll == null ? 0 : 1) + (fonty == null ? 0 : 1) + (paczki == null ? 0 : 1);
        var step = 0;

        // Kod najpierw: sprawdza tylko jeden plik, a niezgodna wersja gry wychodzi zanim cokolwiek sie zmieni.
        if (dll != null)
        {
            Console.WriteLine($"[{++step}/{steps}] Napisy w kodzie gry: {dll["zmiany"]!.AsArray().Count}...");
            var rd = PatchDll(data, dll);
            if (rd != 0) return rd;
        }

        if (fonty != null)
        {
            Console.WriteLine($"[{++step}/{steps}] Polskie litery w krojach ozdobnych: {fonty["kroje"]!.AsArray().Count}...");
            var rf = PatchFonts(data, managed, fonty);
            if (rf != 0) return rf;
        }

        if (paczki != null)
        {
            Console.WriteLine($"[{++step}/{steps}] Tytuly rozdzialow: {paczki.Count} paczek scen...");
            var rb = PatchBundles(data, managed, paczki);
            if (rb != 0) return rb;
        }

        Console.WriteLine($"[{++step}/{steps}] Dialogi (Ink): {ink.Count} kwestii...");
        var r = PatchInk(data, managed, ink);
        if (r != 0) return r;

        Console.WriteLine($"[{++step}/{steps}] Interfejs: {ui.Count} napisow...");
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

    static int PatchDll(string data, JsonObject spec)
    {
        var path = Path.Combine(data, spec["plik"]!.GetValue<string>().Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path)) return Mismatch($"brak pliku {spec["plik"]}");
        var fileSha1 = Convert.ToHexString(SHA1.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        if (fileSha1 != spec["sha1_pliku"]!.GetValue<string>())
            return Mismatch($"inna wersja pliku {spec["plik"]}");

        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        using (var module = ModuleDefinition.ReadModule(path, new ReaderParameters { InMemory = true, AssemblyResolver = resolver }))
        {
            foreach (var z in spec["zmiany"]!.AsArray())
            {
                var typ = z!["typ"]!.GetValue<string>();
                var metoda = z["metoda"]!.GetValue<string>();
                var sha = z["sha1"]!.GetValue<string>();
                var hits = Methods(module, typ, metoda)
                    .SelectMany(m => m.Body.Instructions)
                    .Where(i => i.OpCode == OpCodes.Ldstr && Sha1((string)i.Operand) == sha).ToList();
                if (hits.Count != z["ile"]!.GetValue<int>())
                    return Mismatch($"{typ}.{metoda}: {hits.Count} wystapien napisu zamiast {z["ile"]}");
                foreach (var i in hits) i.Operand = z["tekst"]!.GetValue<string>();
            }

            var str = module.TypeSystem.String;
            var replace = new MethodReference("Replace", str, str) { HasThis = true };
            replace.Parameters.Add(new ParameterDefinition(str));
            replace.Parameters.Add(new ParameterDefinition(str));
            foreach (var w in spec["wstawki"]?.AsArray() ?? new JsonArray())
            {
                var typ = w!["typ"]!.GetValue<string>();
                var metoda = w["metoda"]!.GetValue<string>();
                var pole = w["pole"]!.GetValue<string>();
                var pairs = w["zamiany"]!.AsArray().Select(p => (p![0]!.GetValue<string>(), p[1]!.GetValue<string>())).ToList();
                var done = 0;
                foreach (var m in Methods(module, typ, metoda))
                {
                    var targets = m.Body.Instructions.Where(i => i.OpCode == OpCodes.Stfld && ((FieldReference)i.Operand).Name == pole).ToList();
                    if (targets.Count == 0) continue;
                    m.Body.SimplifyMacros();
                    var il = m.Body.GetILProcessor();
                    foreach (var t in targets)
                    {
                        // Skoki do zapisu pola maja trafic na poczatek wstawki: pierwsza instrukcja
                        // wstawki zajmuje miejsce stfld, a stfld idzie na koniec.
                        var field = (FieldReference)t.Operand;
                        var seq = new List<Instruction>();
                        foreach (var (a, b) in pairs)
                        {
                            seq.Add(il.Create(OpCodes.Ldstr, a));
                            seq.Add(il.Create(OpCodes.Ldstr, b));
                            seq.Add(il.Create(OpCodes.Callvirt, replace));
                        }
                        seq.Add(il.Create(OpCodes.Stfld, field));
                        t.OpCode = seq[0].OpCode;
                        t.Operand = seq[0].Operand;
                        var prev = t;
                        foreach (var ins in seq.Skip(1)) { il.InsertAfter(prev, ins); prev = ins; }
                        done++;
                    }
                    m.Body.OptimizeMacros();
                }
                if (done != 1) return Mismatch($"{typ}.{metoda}: {done} zapisow pola {pole} zamiast 1");
            }
            module.Write(tmp);
        }
        if (!File.Exists(path + ".bak")) File.Copy(path, path + ".bak");
        File.Move(tmp, path, true);
        Console.WriteLine($"  {spec["plik"]}: {spec["zmiany"]!.AsArray().Count} napisow");
        return 0;
    }

    // Kroje TextMeshPro bez polskich liter: glify zlozone w TTF (TtfPolish) + wiekszy atlas, zeby
    // gra miala gdzie dorysowac nowe litery (atlas dynamiczny 1024x1024 jest pelny).
    static int PatchFonts(string data, string managed, JsonObject spec)
    {
        var path = Path.Combine(data, spec["plik"]!.GetValue<string>());
        if (!File.Exists(path)) return Mismatch($"brak pliku {spec["plik"]}");
        int size = spec["atlas"]!.GetValue<int>();
        var manager = CreateManager(managed);
        try
        {
            var inst = manager.LoadAssetsFile(path, true);
            var fields = new Dictionary<long, AssetTypeValueField>();
            AssetTypeValueField? Get(long id)
            {
                if (fields.TryGetValue(id, out var f)) return f;
                var info = inst.file.GetAssetInfo(id);
                if (info == null) return null;
                return fields[id] = manager.GetBaseField(inst, info);
            }

            foreach (var k in spec["kroje"]!.AsArray())
            {
                var nazwa = k!["nazwa"]!.GetValue<string>();
                var font = Get(k["font"]!.GetValue<long>());
                var fa = Get(k["font_asset"]!.GetValue<long>());
                var tex = Get(k["atlas"]!.GetValue<long>());
                var mat = Get(k["material"]!.GetValue<long>());
                if (font == null || fa == null || tex == null || mat == null) return Mismatch($"{nazwa}: brak obiektu");
                if (font["m_Name"].AsString != nazwa || fa["m_Name"].AsString != nazwa + " SDF")
                    return Mismatch($"{nazwa}: inna nazwa kroju");

                var fontData = font["m_FontData"]["Array"];
                var bytes = ReadBytes(fontData);
                if (Convert.ToHexString(SHA1.HashData(bytes)).ToLowerInvariant() != k["sha1"]!.GetValue<string>())
                    return Mismatch($"{nazwa}: inny plik kroju");
                byte[]? nowy;
                string dodane;
                if (k["roznica"] is JsonArray roznica)
                {
                    nowy = ZlozRoznice(bytes, roznica);
                    dodane = "ąćęńśźżĄĆĘŃŚŹŻ";
                    if (Convert.ToHexString(SHA1.HashData(nowy)).ToLowerInvariant() != k["sha1_nowy"]!.GetValue<string>()) nowy = null;
                }
                else nowy = TtfPolish.Dodaj(bytes, out dodane);
                if (nowy == null) return Mismatch($"{nazwa}: nie udalo sie zlozyc liter");
                WriteBytes(fontData, nowy);

                int old = fa["m_AtlasWidth"].AsInt;
                if (old != fa["m_AtlasHeight"].AsInt || old >= size) return Mismatch($"{nazwa}: nieoczekiwany rozmiar atlasu {old}");
                if (tex["m_TextureFormat"].AsInt != 1 || tex["m_Width"].AsInt != old || tex["m_StreamData"]["size"].AsUInt != 0)
                    return Mismatch($"{nazwa}: nieoczekiwany format atlasu");
                var img = ReadBytes(tex["image data"]);
                if (img.Length != old * old) return Mismatch($"{nazwa}: nieoczekiwany rozmiar danych atlasu");
                var big = new byte[size * size];
                for (int y = 0; y < old; y++) Buffer.BlockCopy(img, y * old, big, y * size, old);
                WriteBytes(tex["image data"], big);
                tex["m_Width"].AsInt = size;
                tex["m_Height"].AsInt = size;
                tex["m_CompleteImageSize"].AsInt = size * size;

                fa["m_AtlasWidth"].AsInt = size;
                fa["m_AtlasHeight"].AsInt = size;
                var free = fa["m_FreeGlyphRects"]["Array"];
                foreach (var (x, y, w, h) in new[] { (old, 0, size - old, size), (0, old, old, size - old) })
                {
                    var r = ValueBuilder.DefaultValueFieldFromArrayTemplate(free);
                    r["m_X"].AsInt = x; r["m_Y"].AsInt = y; r["m_Width"].AsInt = w; r["m_Height"].AsInt = h;
                    free.Children.Add(r);
                }

                foreach (var p in mat["m_SavedProperties"]["m_Floats"]["Array"].Children)
                    if (p["first"].AsString is "_TextureWidth" or "_TextureHeight") p["second"].AsFloat = size;

                Console.WriteLine($"  {nazwa}: +{dodane}, atlas {old} -> {size}");
            }

            var replacers = fields.Select(kv => (AssetsReplacer)new AssetsReplacerFromMemory(inst.file, inst.file.GetAssetInfo(kv.Key), kv.Value)).ToList();
            WriteAssets(manager, inst.file, replacers, path);
        }
        finally { manager.UnloadAll(true); }
        return 0;
    }

    // Kroj CFF: [od, ile] kopiuje z oryginalu, tekst (base64) wstawia. Nowe litery to odwolania, bez ksztaltow.
    static byte[] ZlozRoznice(byte[] stare, JsonArray roznica)
    {
        var nowe = new MemoryStream();
        foreach (var x in roznica)
        {
            if (x is JsonArray kopiuj) nowe.Write(stare, kopiuj[0]!.GetValue<int>(), kopiuj[1]!.GetValue<int>());
            else nowe.Write(Convert.FromBase64String(x!.GetValue<string>()));
        }
        return nowe.ToArray();
    }

    // Paczki scen (AssetBundle, LZMA): podmiana napisow w MonoBehaviour, zapis jako LZ4.
    static int PatchBundles(string data, string managed, JsonArray paczki)
    {
        foreach (var p in paczki)
        {
            var rel = p!["plik"]!.GetValue<string>();
            var path = Path.Combine(data, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) return Mismatch($"brak pliku {rel}");
            var manager = CreateManager(managed);
            var tmpRaw = path + ".raw.tmp";
            var tmp = path + ".tmp";
            try
            {
                var bun = manager.LoadBundleFile(path, true);
                AssetsFileInstance? inst = null;
                var changes = p["zmiany"]!.AsArray();
                var firstId = changes[0]!["path_id"]!.GetValue<long>();
                for (int i = 0; i < bun.file.BlockAndDirInfo.DirectoryInfos.Length; i++)
                {
                    if (!bun.file.IsAssetsFile(i)) continue;
                    var cand = manager.LoadAssetsFileFromBundle(bun, i, false);
                    if (cand.file.GetAssetInfo(firstId) != null) { inst = cand; break; }
                }
                if (inst == null) return Mismatch($"{rel}: brak obiektu {firstId}");

                var fields = new Dictionary<long, AssetTypeValueField>();
                foreach (var z in changes)
                {
                    var id = z!["path_id"]!.GetValue<long>();
                    if (!fields.TryGetValue(id, out var bf))
                    {
                        var info = inst.file.GetAssetInfo(id);
                        if (info == null) return Mismatch($"{rel}: brak obiektu {id}");
                        fields[id] = bf = manager.GetBaseField(inst, info);
                    }
                    var f = FieldByPath(bf, z["pole"]!.GetValue<string>());
                    if (f == null || f.IsDummy) return Mismatch($"{rel}/{id}: brak pola {z["pole"]}");
                    if (Sha1(f.AsString) != z["sha1"]!.GetValue<string>()) return Mismatch($"{rel}/{id}: inny tekst w polu {z["pole"]}");
                    f.AsString = z["tekst"]!.GetValue<string>();
                }

                var replacers = fields.Select(kv => (AssetsReplacer)new AssetsReplacerFromMemory(inst.file, inst.file.GetAssetInfo(kv.Key), kv.Value)).ToList();
                using (var w = new AssetsFileWriter(tmpRaw))
                    bun.file.Write(w, new List<BundleReplacer> { new BundleReplacerFromAssets(inst.name, null, inst.file, replacers) });
                manager.UnloadAll(true);
                var raw = new AssetBundleFile();
                using (var r = new AssetsFileReader(File.OpenRead(tmpRaw)))
                {
                    raw.Read(r);
                    using var w = new AssetsFileWriter(tmp);
                    raw.Pack(raw.Reader, w, AssetBundleCompressionType.LZ4);
                    raw.Close();
                }
                if (!File.Exists(path + ".bak")) File.Copy(path, path + ".bak");
                File.Move(tmp, path, true);
                Console.WriteLine($"  {Path.GetFileName(path)}: {changes.Count} napisow");
            }
            finally
            {
                manager.UnloadAll(true);
                if (File.Exists(tmpRaw)) File.Delete(tmpRaw);
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }
        return 0;
    }

    // "variants[0].chapterTitle.chapterName" -> pole
    static AssetTypeValueField? FieldByPath(AssetTypeValueField bf, string path)
    {
        var f = bf;
        foreach (var part in path.Split('.'))
        {
            var name = part; int idx = -1;
            var br = part.IndexOf('[');
            if (br >= 0) { name = part[..br]; idx = int.Parse(part[(br + 1)..^1]); }
            f = f[name];
            if (f.IsDummy) return null;
            if (idx >= 0)
            {
                var arr = f["Array"];
                if (arr.IsDummy || idx >= arr.Children.Count) return null;
                f = arr.Children[idx];
            }
        }
        return f;
    }

    // Tablica bajtow: albo pole TypelessData (ByteArray), albo vector<char> z elementami-polami.
    static byte[] ReadBytes(AssetTypeValueField f)
    {
        if (f.Value?.ValueType == AssetValueType.ByteArray) return f.AsByteArray;
        return f.Children.Select(c => unchecked((byte)c.AsInt)).ToArray();
    }

    static void WriteBytes(AssetTypeValueField f, byte[] data)
    {
        if (f.Value?.ValueType == AssetValueType.ByteArray) { f.AsByteArray = data; return; }
        var children = new List<AssetTypeValueField>(data.Length);
        foreach (var b in data)
        {
            var e = ValueBuilder.DefaultValueFieldFromArrayTemplate(f);
            if (e.Value!.ValueType == AssetValueType.Int8) e.AsSByte = unchecked((sbyte)b); else e.AsByte = b;
            children.Add(e);
        }
        f.Children = children;
        f.AsArray = new AssetTypeArrayInfo(data.Length);
    }

    // Metody typu najwyzszego poziomu "typ" (z zagniezdzonymi, np. iteratory "<Nazwa>d__N.MoveNext").
    static IEnumerable<MethodDefinition> Methods(ModuleDefinition module, string typ, string metoda)
    {
        IEnumerable<TypeDefinition> All(TypeDefinition t) => new[] { t }.Concat(t.NestedTypes.SelectMany(All));
        return module.Types.Where(t => t.Name == typ).SelectMany(All).SelectMany(t => t.Methods
            .Where(m => m.HasBody && (metoda == "*" || m.Name == metoda || t.Name.StartsWith("<" + metoda + ">"))));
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
