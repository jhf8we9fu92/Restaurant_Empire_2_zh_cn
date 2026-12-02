using System.Buffers.Binary;
using System.Text;
using Re2L10nTool.Models;

namespace Re2L10nTool.Codecs;

public sealed record StdSetTableSpec(string Table, string[] KeyCols, string[] Cols, string Category);
public sealed record DbfField(string Name, char Type, int Len, int Pos);
public sealed record DbfTable(
    string Name,
    int DbfOffset,
    int NumRecs,
    int HeaderLen,
    int RecordLen,
    List<DbfField> Fields,
    Dictionary<string, DbfField> FieldMap);

/// <summary>
/// Bit-exact parser &amp; repacker for resource/STD.SET (Enlight ResDb + dBase III .DBF tables).
/// </summary>
public static class StdSetCodec
{
    public static readonly StdSetTableSpec[] Whitelist =
    [
        // --- Core Gameplay & Culinary ---
        new("RECIPCLS",  ["CODE"],                   ["NAME"],                         "core"),
        new("RECIPTYP",  ["CODE"],                   ["NAME"],                         "core"),
        new("BEVERAGE",  ["CODE"],                   ["NAME"],                         "core"),
        new("INGRED",    ["CODE"],                   ["NAME"],                         "core"),
        new("INGREUNI",  ["LONGFORM"],               ["LDISPNA", "SDISPNA"],           "core"),
        new("ITEMCLAS",  ["CODE"],                   ["NAME"],                         "core"),
        new("ITEMTYPE",  ["CLASS", "TYPE"],          ["DISPNAM"],                      "core"),
        new("SETCLASS",  ["CLASSNAME"],              ["DISPNAM"],                      "core"),
        new("SETTYPE",   ["CLASS", "TYPE"],          ["DISPNAM"],                      "core"),
        new("FURNITYP",  ["CODE"],                   ["DISPNAM"],                      "core"),
        new("ROOM",      ["CODE"],                   ["NAME"],                         "core"),
        new("FIRM",      ["CODE"],                   ["DISPNAM"],                      "core"),
        new("CITY",      ["CITY"],                   ["DISPNAM"],                      "core"),
        new("COUNTRY",   ["CODE"],                   ["DISPNAM"],                      "core"),
        new("UNIT",      ["CODE"],                   ["DISPNAM"],                      "core"),
        new("SDATE",     ["DATENAME"],               ["DATENAME"],                     "core"),
        new("ECOND",     ["CLASS", "TITLE_STR"],     ["DISPNAM"],                      "core"),
        new("MESSAGE",   ["TYPECODE", "IMPORTANCE"], ["TITLE"],                        "core"),
        new("TIPSTYPE",  ["CODE"],                   ["NAME"],                         "core"),
        new("TIPS",      ["TYPE"],                   ["DETAIL"],                       "core"),

        // --- Recipes (447 dishes across 4 tables) ---
        new("RECIPE",    ["CODE"],                   ["NAME"],                         "recipes"),
        new("RECIPECF",  ["CODE"],                   ["NAME"],                         "recipes"),
        new("RECIPEDS",  ["CODE"],                   ["NAME"],                         "recipes"),
        new("RECIPEGE",  ["CODE"],                   ["NAME"],                         "recipes"),

        // --- Items, Furniture, Upgrades, Suppliers, Awards ---
        new("ITEM",      ["BAC", "NAME"],            ["DISPNAM"],                      "catalog"),
        new("SET",       ["NAME"],                   ["DISPNAM"],                      "catalog"),
        new("FLOOR_T",   ["TEXT_NAME"],              ["DISPNAM"],                      "catalog"),
        new("WALL_T",    ["TEXT_NAME"],              ["DISPNAM"],                      "catalog"),
        new("FUPGRADE",  ["CODE", "MODELNAME"],      ["DISPNAM"],                      "catalog"),
        new("SUPPLIER",  ["NAME"],                   ["DISPNAM"],                      "catalog"),
        new("SUPPINGR",  ["SUPPLIER", "INGREDIENT"], ["INGRNAM"],                      "catalog"),
        new("FSUPPL",    ["CODE"],                   ["DISPNAM"],                      "catalog"),
        new("MYSITEM",   ["ITEMCODE"],               ["DISPNAME", "DESC", "EFF_DESC"], "catalog"),
        new("AWARD",     ["AWARDNAME"],              ["DISPNAM"],                      "catalog"),
        new("CCNAME",    ["CODE"],                   ["NAME"],                         "catalog"),
        new("PERFGTYP",  ["CODE"],                   ["DISPNAM"],                      "catalog"),
        new("PERFG",     ["CODE"],                   ["PERFNAME"],                     "catalog"),

        // --- World & Optional Names ---
        new("PLACNAME",  ["PLACENAME"],              ["DISPNAM"],                      "world"),
        new("RESTNAME",  ["RESTNAME"],               ["DISPNAME"],                     "world"),
        new("FIRMNAME",  ["FIRMCODE", "CODE"],       ["REST"],                         "world"),
        new("ROADNAME",  ["CODE"],                   ["ROAD"],                         "world"),
        new("CCCOMNAM",  ["CODE"],                   ["NAME"],                         "names"),
        new("NAME",      ["NAME"],                   ["DISPNAME"],                     "names"),
    ];

    public static Dictionary<string, DbfTable> Parse(byte[] buf)
    {
        ushort count = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(0, 2));
        var tables = new Dictionary<string, DbfTable>(count);

        for (int i = 0; i < count; i++)
        {
            int recOff = 2 + i * 13;
            int nul = Array.IndexOf(buf, (byte)0, recOff, 9);
            int nameLen = nul >= 0 ? nul - recOff : 9;
            string name = Encoding.ASCII.GetString(buf, recOff, nameLen);

            int pos = (int)BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(recOff + 9, 4));
            bool hasLenPrefix = !(buf[pos] is 0x03 or 0x83);
            int dbfOff = hasLenPrefix ? pos + 4 : pos;
            if (buf[dbfOff] is not (0x03 or 0x83)) continue;

            int numRecs = (int)BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(dbfOff + 4, 4));
            int hdrLen = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(dbfOff + 8, 2));
            int recLen = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(dbfOff + 10, 2));

            var fields = new List<DbfField>();
            var fieldMap = new Dictionary<string, DbfField>();
            int fOff = dbfOff + 32;
            int colPos = 1; // byte 0 is DBF deletion flag (0x20)
            while (fOff < dbfOff + hdrLen && buf[fOff] != 0x0D)
            {
                int fnNul = Array.IndexOf(buf, (byte)0, fOff, 11);
                int fnLen = fnNul >= 0 ? fnNul - fOff : 11;
                string fn = Encoding.ASCII.GetString(buf, fOff, fnLen);
                char ft = (char)buf[fOff + 11];
                int fl = buf[fOff + 16];
                var field = new DbfField(fn, ft, fl, colPos);
                fields.Add(field);
                fieldMap[fn] = field;
                colPos += fl;
                fOff += 32;
            }

            tables[name] = new DbfTable(name, dbfOff, numRecs, hdrLen, recLen, fields, fieldMap);
        }

        return tables;
    }

    public static StdSetTableJson ExtractTable(byte[] buf, Dictionary<string, DbfTable> tables, StdSetTableSpec spec)
    {
        if (!tables.TryGetValue(spec.Table, out var tbl))
            throw new KeyNotFoundException($"STD.SET table not found: {spec.Table}");

        var colMeta = new Dictionary<string, StdSetColMetaJson>();
        foreach (string col in spec.Cols)
        {
            if (!tbl.FieldMap.TryGetValue(col, out var f))
                throw new KeyNotFoundException($"STD.SET column not found: {spec.Table}.{col}");
            colMeta[col] = new StdSetColMetaJson { MaxBytes = f.Len };
        }

        var entries = new List<StdSetEntryJson>();
        for (int r = 0; r < tbl.NumRecs; r++)
        {
            int rowOff = tbl.DbfOffset + tbl.HeaderLen + r * tbl.RecordLen;
            if (buf[rowOff] == (byte)'*') continue; // deleted record

            var keyParts = new List<string>(spec.KeyCols.Length);
            foreach (string kc in spec.KeyCols)
            {
                if (tbl.FieldMap.TryGetValue(kc, out var kf))
                {
                    string kv = TextEncoding.DecodeCp850(buf.AsSpan(rowOff + kf.Pos, kf.Len)).Trim();
                    if (kv.Length > 0) keyParts.Add(kv);
                }
            }
            string rowKey = keyParts.Count > 0 ? string.Join("|", keyParts) : $"row_{r}";

            foreach (string col in spec.Cols)
            {
                var f = tbl.FieldMap[col];
                string en = TextEncoding.DecodeCp850(buf.AsSpan(rowOff + f.Pos, f.Len)).Trim();
                if (en.Length == 0) continue;

                entries.Add(new StdSetEntryJson
                {
                    Row = r,
                    Col = col,
                    Key = rowKey,
                    MaxBytes = f.Len,
                    En = en,
                    Zh = "",
                });
            }
        }

        return new StdSetTableJson
        {
            Table = spec.Table,
            Category = spec.Category,
            Columns = colMeta,
            Entries = entries,
        };
    }

    public static (byte[] Buffer, List<string> Errors, int PatchedCount) Repack(
        byte[] origBuf,
        IEnumerable<StdSetTableJson> tablePayloads,
        bool sanitizeUntranslated = false,
        bool convertKeysToWin1252 = false)
    {
        var tables = Parse(origBuf);
        byte[] output = (byte[])origBuf.Clone();
        var errors = new List<string>();
        int patchedCount = 0;

        var displayColsByTable = Whitelist.ToDictionary(s => s.Table, s => new HashSet<string>(s.Cols));

        // Pre-convert non-display internal KEY columns from CP850 -> Win1252 so lookups like
        // "Treize \xE0 table" continue to match after dinput8.dll disables runtime 0x8B7AF0.
        if (convertKeysToWin1252)
        {
            foreach (var (tblName, tbl) in tables)
            {
                displayColsByTable.TryGetValue(tblName, out var dispSet);
                foreach (var f in tbl.Fields)
                {
                    if (f.Type != 'C') continue;
                    if (f.Name.EndsWith("_FR", StringComparison.Ordinal) || f.Name.EndsWith("_GE", StringComparison.Ordinal))
                        continue;
                    if (dispSet is not null && dispSet.Contains(f.Name))
                        continue;

                    for (int r = 0; r < tbl.NumRecs; r++)
                    {
                        int cellOff = tbl.DbfOffset + tbl.HeaderLen + r * tbl.RecordLen + f.Pos;
                        TextEncoding.ApplyRe2OemToAnsiInPlace(output, cellOff, f.Len);
                    }
                }
            }
        }

        foreach (var payload in tablePayloads)
        {
            if (!tables.TryGetValue(payload.Table, out var tbl))
            {
                errors.Add($"{payload.Table}: missing table");
                continue;
            }

            foreach (var entry in payload.Entries)
            {
                if (!tbl.FieldMap.TryGetValue(entry.Col, out var f))
                {
                    if (!string.IsNullOrEmpty(entry.Zh))
                        errors.Add($"{payload.Table}.r{entry.Row}.{entry.Col}: missing column");
                    continue;
                }
                if (entry.Row < 0 || entry.Row >= tbl.NumRecs)
                {
                    if (!string.IsNullOrEmpty(entry.Zh))
                        errors.Add($"{payload.Table}.r{entry.Row}.{entry.Col}: row out of bounds");
                    continue;
                }

                int cellOff = tbl.DbfOffset + tbl.HeaderLen + entry.Row * tbl.RecordLen + f.Pos;
                if (string.IsNullOrEmpty(entry.Zh))
                {
                    if (sanitizeUntranslated)
                    {
                        var origSlice = origBuf.AsSpan(cellOff, f.Len);
                        if (TextEncoding.HasNonAsciiBytes(origSlice))
                        {
                            string safeStr = TextEncoding.FoldLatinToAscii(TextEncoding.DecodeCp850(origSlice).Trim());
                            byte[] safeBytes = Encoding.ASCII.GetBytes(safeStr);
                            int copyLen = Math.Min(safeBytes.Length, f.Len);
                            Array.Fill(output, (byte)0x20, cellOff, f.Len);
                            Buffer.BlockCopy(safeBytes, 0, output, cellOff, copyLen);
                        }
                    }
                    continue;
                }

                var enc = TextEncoding.EncodeGbk(entry.Zh);
                if (enc.Errors.Count > 0)
                {
                    errors.Add($"{payload.Table}.r{entry.Row}.{entry.Col} ({entry.Key}): non-GBK chars");
                    continue;
                }
                if (enc.Bytes.Length > f.Len)
                {
                    errors.Add($"{payload.Table}.r{entry.Row}.{entry.Col} ({entry.Key}): {enc.Bytes.Length} > {f.Len} bytes");
                    continue;
                }

                Array.Fill(output, (byte)0x20, cellOff, f.Len); // dBase III space padding
                Buffer.BlockCopy(enc.Bytes, 0, output, cellOff, enc.Bytes.Length);
                patchedCount++;
            }
        }

        return (output, errors, patchedCount);
    }
}
