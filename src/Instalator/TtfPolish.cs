// Dokladanie polskich liter (a c e n s z z z kreska/kropka/ogonkiem, male i wielkie) do czcionki TrueType
// jako glifow ZLOZONYCH: kazdy nowy glif to odwolanie do istniejacej litery i istniejacego akcentu
// z przesunieciem. Paczka nie niesie zadnych danych czcionki - wszystko powstaje z pliku gracza.
//
// Obslugiwane: czcionki z tabela 'glyf' (TrueType). CFF nie jest obslugiwany (zwraca null).
using System.Buffers.Binary;
using System.Text;

static class TtfPolish
{
    // znak -> (litera bazowa, rodzaj akcentu)
    static readonly (char ch, char bazowa, char akcent)[] Zestaw =
    {
        ('ą','a','o'),('ć','c','a'),('ę','e','o'),('ń','n','a'),('ś','s','a'),('ź','z','a'),('ż','z','d'),
        ('Ą','A','o'),('Ć','C','a'),('Ę','E','o'),('Ń','N','a'),('Ś','S','a'),('Ź','Z','a'),('Ż','Z','d'),
    };

    sealed record Bbox(short XMin, short YMin, short XMax, short YMax);

    public static byte[]? Dodaj(byte[] font, out string dodane)
    {
        dodane = "";
        var tables = ReadTables(font);
        if (!tables.ContainsKey("glyf") || !tables.ContainsKey("loca")) return null;

        var head = (byte[])tables["head"].Clone();
        var maxp = (byte[])tables["maxp"].Clone();
        var hhea = (byte[])tables["hhea"].Clone();
        int numGlyphs = U16(maxp, 4);
        bool longLoca = S16(head, 50) == 1;
        var loca = tables["loca"];
        var glyf = tables["glyf"];
        var offsets = new int[numGlyphs + 1];
        for (int i = 0; i <= numGlyphs; i++)
            offsets[i] = longLoca ? (int)U32(loca, i * 4) : U16(loca, i * 2) * 2;

        int nHm = U16(hhea, 34);
        var hmtx = tables["hmtx"];
        var adv = new ushort[numGlyphs];
        var lsb = new short[numGlyphs];
        for (int i = 0; i < numGlyphs; i++)
        {
            if (i < nHm) { adv[i] = (ushort)U16(hmtx, i * 4); lsb[i] = S16(hmtx, i * 4 + 2); }
            else { adv[i] = adv[nHm - 1]; lsb[i] = S16(hmtx, nHm * 4 + (i - nHm) * 2); }
        }

        var cmap = ReadCmap(tables["cmap"]);

        Bbox? Box(int gid)
        {
            if (gid <= 0 || gid >= numGlyphs || offsets[gid + 1] <= offsets[gid]) return null;
            int o = offsets[gid];
            return new Bbox(S16(glyf, o + 2), S16(glyf, o + 4), S16(glyf, o + 6), S16(glyf, o + 8));
        }
        int G(char c) => cmap.TryGetValue(c, out var g) ? g : 0;

        int acute = G('´'), dot = G('˙'), ogonek = G('˛'), cedilla = G('¸');
        var bx = Box(G('x')); var bH = Box(G('H'));
        if (bx == null || bH == null) return null;
        var be = Box(G('é')); var bE = Box(G('É'));
        int dyCap = (be != null && bE != null) ? bE.YMax - be.YMax : bH.YMax - bx.YMax;

        var nowe = new List<(char ch, byte[] glyph, int baseGid)>();
        foreach (var (ch, bazowa, akcent) in Zestaw)
        {
            if (cmap.ContainsKey(ch)) continue;
            int b = G(bazowa); var bb = Box(b);
            if (bb == null) continue;
            int acc; bool flip = false; double tx; int dy = 0;
            if (akcent == 'o')
            {
                acc = ogonek != 0 && Box(ogonek) != null ? ogonek : cedilla;
                var ab = Box(acc); if (ab == null) continue;
                flip = acc == cedilla;
                if (flip) { double w = ab.XMax - ab.XMin; tx = bb.XMax - w * 0.35 + ab.XMin + w; }
                else tx = bb.XMax - ab.XMax;
            }
            else
            {
                acc = akcent == 'a' ? acute : dot;
                var ab = Box(acc); if (ab == null) continue;
                if (char.IsUpper(bazowa)) dy = dyCap;
                tx = (bb.XMin + bb.XMax) / 2.0 - (ab.XMin + ab.XMax) / 2.0;
                if (akcent == 'a') tx += (ab.XMax - ab.XMin) * 0.1;
            }
            var abx = Box(acc)!;
            int itx = (int)Math.Round(tx);
            // obrys zlozenia: suma prostokatow litery i (przesunietego/odbitego) akcentu
            int axMin = flip ? itx - abx.XMax : itx + abx.XMin, axMax = flip ? itx - abx.XMin : itx + abx.XMax;
            var box = new Bbox((short)Math.Min(bb.XMin, axMin), (short)Math.Min(bb.YMin, abx.YMin + dy),
                               (short)Math.Max(bb.XMax, axMax), (short)Math.Max(bb.YMax, abx.YMax + dy));
            nowe.Add((ch, Composite(box, b, acc, itx, dy, flip), b));
        }
        if (nowe.Count == 0) return null;

        // glyf + loca (zawsze dlugie)
        int total = numGlyphs + nowe.Count;
        var newGlyf = new MemoryStream();
        newGlyf.Write(glyf, 0, offsets[numGlyphs]);
        var newOffsets = offsets.Take(numGlyphs + 1).ToList();
        foreach (var n in nowe)
        {
            while (newGlyf.Length % 4 != 0) newGlyf.WriteByte(0);
            newOffsets[^1] = (int)newGlyf.Length;
            newGlyf.Write(n.glyph);
            newOffsets.Add((int)newGlyf.Length);
        }
        while (newGlyf.Length % 4 != 0) newGlyf.WriteByte(0);
        newOffsets[^1] = (int)newGlyf.Length;
        var newLoca = new byte[(total + 1) * 4];
        for (int i = 0; i <= total; i++) BinaryPrimitives.WriteUInt32BigEndian(newLoca.AsSpan(i * 4), (uint)newOffsets[i]);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), 1);

        // hmtx: pelne metryki dla kazdego glifu
        var newHmtx = new byte[total * 4];
        for (int i = 0; i < total; i++)
        {
            ushort a = i < numGlyphs ? adv[i] : adv[nowe[i - numGlyphs].baseGid];
            short l = i < numGlyphs ? lsb[i] : S16(nowe[i - numGlyphs].glyph, 2);
            BinaryPrimitives.WriteUInt16BigEndian(newHmtx.AsSpan(i * 4), a);
            BinaryPrimitives.WriteInt16BigEndian(newHmtx.AsSpan(i * 4 + 2), l);
        }
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34), (ushort)total);

        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4), (ushort)total);
        if (U32(maxp, 0) == 0x00010000 && maxp.Length >= 32)
        {
            if (U16(maxp, 28) < 2) BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(28), 2); // maxComponentElements
            if (U16(maxp, 30) < 1) BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(30), 1); // maxComponentDepth
        }

        foreach (var n in nowe) cmap[n.ch] = numGlyphs + nowe.IndexOf(n);

        var post = (byte[])tables["post"].Clone();
        var newPost = new byte[32];
        Array.Copy(post, newPost, 32);
        BinaryPrimitives.WriteUInt32BigEndian(newPost, 0x00030000); // bez nazw glifow

        tables["glyf"] = newGlyf.ToArray();
        tables["loca"] = newLoca;
        tables["hmtx"] = newHmtx;
        tables["hhea"] = hhea;
        tables["maxp"] = maxp;
        tables["head"] = head;
        tables["cmap"] = BuildCmap(cmap);
        tables["post"] = newPost;
        // tabele zalezne od liczby glifow, zbedne dla FreeType
        tables.Remove("hdmx"); tables.Remove("LTSH"); tables.Remove("DSIG");

        dodane = new string(nowe.Select(n => n.ch).ToArray());
        return WriteFont(tables, U32(font, 0));
    }

    static byte[] Composite(Bbox box, int baseGid, int accGid, int tx, int dy, bool flip)
    {
        var ms = new MemoryStream();
        void W16(int v) { ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }
        W16(-1); W16(box.XMin); W16(box.YMin); W16(box.XMax); W16(box.YMax);
        const int Words = 0x1, XY = 0x2, Round = 0x4, More = 0x20, XYScale = 0x40, MyMetrics = 0x200;
        W16(Words | XY | Round | More | MyMetrics); W16(baseGid); W16(0); W16(0);
        W16(Words | XY | Round | (flip ? XYScale : 0)); W16(accGid); W16(tx); W16(dy);
        if (flip) { W16(unchecked((short)0xC000)); W16(0x4000); } // F2Dot14: -1.0, 1.0
        return ms.ToArray();
    }

    // ---- cmap ----
    static Dictionary<int, int> ReadCmap(byte[] t)
    {
        var map = new Dictionary<int, int>();
        int n = U16(t, 2);
        int best = -1, bestFmt = 0;
        for (int i = 0; i < n; i++)
        {
            int pid = U16(t, 4 + i * 8), eid = U16(t, 6 + i * 8); int off = (int)U32(t, 8 + i * 8);
            int fmt = U16(t, off);
            bool uni = pid == 0 || (pid == 3 && (eid == 1 || eid == 10));
            if (uni && (fmt == 4 || fmt == 12) && (best < 0 || fmt == 12 && bestFmt == 4)) { best = off; bestFmt = fmt; }
        }
        if (best < 0) return map;
        if (bestFmt == 4)
        {
            int segX2 = U16(t, best + 6), seg = segX2 / 2;
            int ends = best + 14, starts = ends + segX2 + 2, deltas = starts + segX2, ranges = deltas + segX2;
            for (int s = 0; s < seg; s++)
            {
                int end = U16(t, ends + s * 2), start = U16(t, starts + s * 2);
                short delta = S16(t, deltas + s * 2); int ro = U16(t, ranges + s * 2);
                for (int c = start; c <= end && c != 0xFFFF; c++)
                {
                    int gid;
                    if (ro == 0) gid = (c + delta) & 0xFFFF;
                    else
                    {
                        int p = ranges + s * 2 + ro + (c - start) * 2;
                        gid = U16(t, p); if (gid != 0) gid = (gid + delta) & 0xFFFF;
                    }
                    if (gid != 0) map[c] = gid;
                }
            }
        }
        else
        {
            int groups = (int)U32(t, best + 12);
            for (int g = 0; g < groups; g++)
            {
                int p = best + 16 + g * 12; uint s = U32(t, p), e = U32(t, p + 4), sg = U32(t, p + 8);
                for (uint c = s; c <= e; c++) map[(int)c] = (int)(sg + c - s);
            }
        }
        return map;
    }

    // Jedna podtabela (3,1) formatu 4, segment na kazdy ciagly przedzial znakow i glifow (idDelta).
    static byte[] BuildCmap(Dictionary<int, int> map)
    {
        var keys = map.Keys.Where(k => k < 0xFFFF).OrderBy(k => k).ToList();
        var segs = new List<(int start, int end, int delta)>();
        foreach (var k in keys)
        {
            int d = (map[k] - k) & 0xFFFF;
            if (segs.Count > 0 && segs[^1].end == k - 1 && segs[^1].delta == d) segs[^1] = (segs[^1].start, k, d);
            else segs.Add((k, k, d));
        }
        segs.Add((0xFFFF, 0xFFFF, 1));
        int segCount = segs.Count;
        int searchRange = 2 * (1 << (int)Math.Floor(Math.Log2(segCount)));
        int entrySelector = (int)Math.Floor(Math.Log2(segCount));
        var sub = new MemoryStream();
        void W(int v) { sub.WriteByte((byte)(v >> 8)); sub.WriteByte((byte)v); }
        int len = 16 + segCount * 8;
        W(4); W(len); W(0); W(segCount * 2); W(searchRange); W(entrySelector); W(segCount * 2 - searchRange);
        foreach (var s in segs) W(s.end);
        W(0);
        foreach (var s in segs) W(s.start);
        foreach (var s in segs) W(s.delta);
        foreach (var _ in segs) W(0);
        var body = sub.ToArray();
        var t = new byte[4 + 8 + body.Length];
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(4), 3);
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(6), 1);
        BinaryPrimitives.WriteUInt32BigEndian(t.AsSpan(8), 12);
        body.CopyTo(t, 12);
        return t;
    }

    // ---- plik ----
    static Dictionary<string, byte[]> ReadTables(byte[] f)
    {
        int n = U16(f, 4);
        var d = new Dictionary<string, byte[]>();
        for (int i = 0; i < n; i++)
        {
            int r = 12 + i * 16;
            var tag = Encoding.ASCII.GetString(f, r, 4);
            int off = (int)U32(f, r + 8), len = (int)U32(f, r + 12);
            d[tag] = f.AsSpan(off, len).ToArray();
        }
        return d;
    }

    static byte[] WriteFont(Dictionary<string, byte[]> tables, uint sfntVersion)
    {
        var tags = tables.Keys.OrderBy(t => t, StringComparer.Ordinal).ToList();
        int n = tags.Count;
        int es = (int)Math.Floor(Math.Log2(n)); int sr = (1 << es) * 16;
        var head = tables["head"]; BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(8), 0);
        var ms = new MemoryStream();
        var hdr = new byte[12 + n * 16];
        BinaryPrimitives.WriteUInt32BigEndian(hdr, sfntVersion);
        BinaryPrimitives.WriteUInt16BigEndian(hdr.AsSpan(4), (ushort)n);
        BinaryPrimitives.WriteUInt16BigEndian(hdr.AsSpan(6), (ushort)sr);
        BinaryPrimitives.WriteUInt16BigEndian(hdr.AsSpan(8), (ushort)es);
        BinaryPrimitives.WriteUInt16BigEndian(hdr.AsSpan(10), (ushort)(n * 16 - sr));
        ms.Write(hdr);
        int headOffset = 0;
        for (int i = 0; i < n; i++)
        {
            var data = tables[tags[i]];
            int off = (int)ms.Length;
            if (tags[i] == "head") headOffset = off;
            ms.Write(data);
            while (ms.Length % 4 != 0) ms.WriteByte(0);
            int r = 12 + i * 16;
            Encoding.ASCII.GetBytes(tags[i]).CopyTo(hdr, r);
            BinaryPrimitives.WriteUInt32BigEndian(hdr.AsSpan(r + 4), Checksum(data));
            BinaryPrimitives.WriteUInt32BigEndian(hdr.AsSpan(r + 8), (uint)off);
            BinaryPrimitives.WriteUInt32BigEndian(hdr.AsSpan(r + 12), (uint)data.Length);
        }
        var result = ms.ToArray();
        hdr.CopyTo(result, 0);
        uint adj = unchecked(0xB1B0AFBA - Checksum(result));
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(headOffset + 8), adj);
        return result;
    }

    static uint Checksum(byte[] d)
    {
        uint sum = 0;
        for (int i = 0; i < d.Length; i += 4)
        {
            uint v = 0;
            for (int j = 0; j < 4; j++) v = (v << 8) | (i + j < d.Length ? d[i + j] : 0u);
            sum = unchecked(sum + v);
        }
        return sum;
    }

    static int U16(byte[] b, int o) => BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(o));
    static short S16(byte[] b, int o) => BinaryPrimitives.ReadInt16BigEndian(b.AsSpan(o));
    static uint U32(byte[] b, int o) => BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(o));
}
