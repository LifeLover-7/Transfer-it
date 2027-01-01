using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace Pol;

/// <summary>
/// Minimal QR Code encoder: byte mode, error correction level L, versions 1-10
/// (up to ~270 bytes, far more than "pol://192.168.100.100:47820" needs).
/// Used by the Windows app to show the pairing address so the phone can scan it.
/// No third-party code: the matrix is built here and drawn with System.Drawing.
/// </summary>
static class QrCode
{
    // Tables for error correction level L, indexed by version (1..10).
    static readonly int[] EccPerBlock = { 0, 7, 10, 15, 20, 26, 18, 20, 24, 30, 18 };
    static readonly int[] DataCodewords = { 0, 19, 34, 55, 80, 108, 136, 156, 194, 232, 274 };
    static readonly int[] TotalCodewords = { 0, 26, 44, 70, 100, 134, 172, 196, 242, 292, 346 };
    static readonly int[] BlockCount = { 0, 1, 1, 1, 1, 1, 2, 2, 2, 2, 4 };

    // Alignment pattern centre coordinates per version.
    static readonly int[][] Align = {
        new int[0],
        new int[0],
        new[] { 6, 18 },
        new[] { 6, 22 },
        new[] { 6, 26 },
        new[] { 6, 30 },
        new[] { 6, 34 },
        new[] { 6, 22, 38 },
        new[] { 6, 24, 42 },
        new[] { 6, 26, 46 },
        new[] { 6, 28, 50 },
    };

    static readonly byte[] Exp = new byte[512];
    static readonly byte[] Log = new byte[256];

    static QrCode()
    {
        int x = 1;
        for (int i = 0; i < 255; i++)
        {
            Exp[i] = (byte)x;
            Log[x] = (byte)i;
            x <<= 1;
            if (x >= 256) x ^= 0x11D;
        }
        for (int i = 255; i < 512; i++) Exp[i] = Exp[i - 255];
    }

    static byte Mul(byte a, byte b) => (a == 0 || b == 0) ? (byte)0 : Exp[Log[a] + Log[b]];

    /* ------------------------------------------------------------- Public */

    /// <summary>Returns the QR matrix (true = dark module), including quiet zone = 0.</summary>
    public static bool[,] Encode(string text)
    {
        byte[] data = Encoding.UTF8.GetBytes(text);
        int version = 0;
        for (int v = 1; v <= 10; v++)
        {
            // Byte-mode character count is 8 bits for versions 1-9 and 16 bits from version 10.
            int countBits = v <= 9 ? 8 : 16;
            if (4 + countBits + 8 * data.Length <= 8 * DataCodewords[v] - 4)
            {
                version = v;
                break;
            }
        }
        if (version == 0) throw new ArgumentException("QR text too long");
        return BuildMatrix(version, data);
    }

    /// <summary>Renders a QR bitmap of roughly <paramref name="pixelSize"/> square pixels.</summary>
    public static Bitmap Render(string text, int pixelSize)
    {
        var m = Encode(text);
        int n = m.GetLength(0);
        int quiet = 4;
        int total = n + quiet * 2;
        int scale = Math.Max(1, pixelSize / total);
        int side = total * scale;
        var bmp = new Bitmap(side, side);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            using var brush = new SolidBrush(Color.FromArgb(14, 27, 44));
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    if (m[y, x]) g.FillRectangle(brush, (x + quiet) * scale, (y + quiet) * scale, scale, scale);
        }
        return bmp;
    }

    /* ----------------------------------------------------------- Encoding */

    static bool[,] BuildMatrix(int version, byte[] data)
    {
        int size = 17 + 4 * version;
        int dataCw = DataCodewords[version];

        // Bit stream: mode 0100, 8-bit length, data, terminator, byte align.
        var bits = new List<bool>(dataCw * 8);
        void Put(int value, int count)
        {
            for (int i = count - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
        }
        Put(4, 4);
        Put(data.Length, version <= 9 ? 8 : 16);
        foreach (byte b in data) Put(b, 8);
        for (int i = 0; i < 4 && bits.Count < dataCw * 8; i++) bits.Add(false);
        while (bits.Count % 8 != 0) bits.Add(false);

        var codewords = new List<byte>(TotalCodewords[version]);
        for (int i = 0; i < bits.Count; i += 8)
        {
            int v = 0;
            for (int j = 0; j < 8; j++) v = (v << 1) | (bits[i + j] ? 1 : 0);
            codewords.Add((byte)v);
        }
        for (int pad = 0; codewords.Count < dataCw; pad++)
            codewords.Add((byte)(pad % 2 == 0 ? 0xEC : 0x11));

        // Split into blocks, compute Reed-Solomon parity, interleave.
        int blocks = BlockCount[version];
        int eccLen = EccPerBlock[version];
        int shortLen = dataCw / blocks;
        int longCount = dataCw % blocks;
        var dataBlocks = new List<byte[]>();
        var eccBlocks = new List<byte[]>();
        int pos = 0;
        for (int b = 0; b < blocks; b++)
        {
            int len = shortLen + (b >= blocks - longCount ? 1 : 0);
            var block = new byte[len];
            Array.Copy(codewords.ToArray(), pos, block, 0, len);
            pos += len;
            dataBlocks.Add(block);
            eccBlocks.Add(ReedSolomon(block, eccLen));
        }
        var final = new List<byte>(TotalCodewords[version]);
        int maxLen = shortLen + (longCount > 0 ? 1 : 0);
        for (int i = 0; i < maxLen; i++)
            foreach (var block in dataBlocks)
                if (i < block.Length) final.Add(block[i]);
        for (int i = 0; i < eccLen; i++)
            foreach (var ecc in eccBlocks) final.Add(ecc[i]);

        // Matrix skeleton: function patterns.
        var modules = new bool[size, size];
        var isFunction = new bool[size, size];
        void Set(int x, int y, bool dark)
        {
            modules[y, x] = dark;
            isFunction[y, x] = true;
        }

        // Timing patterns.
        for (int i = 0; i < size; i++)
        {
            Set(6, i, i % 2 == 0);
            Set(i, 6, i % 2 == 0);
        }
        // Finder patterns (with separators).
        foreach (var (cx, cy) in new[] { (3, 3), (size - 4, 3), (3, size - 4) })
        {
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int x = cx + dx, y = cy + dy;
                    if (x < 0 || x >= size || y < 0 || y >= size) continue;
                    int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    Set(x, y, dist != 2 && dist != 4);
                }
        }
        // Alignment patterns.
        var align = Align[version];
        for (int i = 0; i < align.Length; i++)
            for (int j = 0; j < align.Length; j++)
            {
                if ((i == 0 && j == 0) || (i == 0 && j == align.Length - 1) || (i == align.Length - 1 && j == 0)) continue;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                        Set(align[i] + dx, align[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }

        // Reserve format bits (dummy mask 0), then version info.
        DrawFormat(Set, size, 0);
        if (version >= 7)
        {
            int rem = version;
            for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            int vbits = (version << 12) | rem;
            for (int i = 0; i < 18; i++)
            {
                bool bit = ((vbits >> i) & 1) != 0;
                int a = size - 11 + i % 3, b = i / 3;
                Set(a, b, bit);
                Set(b, a, bit);
            }
        }

        // Place data bits in the zigzag pattern.
        int bitIndex = 0;
        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vert = 0; vert < size; vert++)
            {
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j;
                    bool upward = ((right + 1) & 2) == 0;
                    int y = upward ? size - 1 - vert : vert;
                    if (isFunction[y, x]) continue;
                    if (bitIndex < final.Count * 8)
                        modules[y, x] = ((final[bitIndex >> 3] >> (7 - (bitIndex & 7))) & 1) != 0;
                    bitIndex++;
                }
            }
        }

        // Try all 8 masks, keep the one with the lowest penalty.
        bool[,] best = null;
        int bestPenalty = int.MaxValue;
        for (int mask = 0; mask < 8; mask++)
        {
            var candidate = (bool[,])modules.Clone();
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    if (!isFunction[y, x] && MaskBit(mask, x, y))
                        candidate[y, x] = !candidate[y, x];
            DrawFormat((x, y, dark) => candidate[y, x] = dark, size, mask);
            int penalty = Penalty(candidate, size);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                best = candidate;
            }
        }
        return best;
    }

    static void DrawFormat(Action<int, int, bool> set, int size, int mask)
    {
        int data = (1 << 3) | mask; // ECC level L = 01
        int rem = data;
        for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        int bits = ((data << 10) | rem) ^ 0x5412;
        bool Bit(int i) => ((bits >> i) & 1) != 0;
        for (int i = 0; i <= 5; i++) set(8, i, Bit(i));
        set(8, 7, Bit(6));
        set(8, 8, Bit(7));
        set(7, 8, Bit(8));
        for (int i = 9; i < 15; i++) set(14 - i, 8, Bit(i));
        for (int i = 0; i < 8; i++) set(size - 1 - i, 8, Bit(i));
        for (int i = 8; i < 15; i++) set(8, size - 15 + i, Bit(i));
        set(8, size - 8, true);
    }

    static bool MaskBit(int mask, int x, int y)
    {
        switch (mask)
        {
            case 0: return (x + y) % 2 == 0;
            case 1: return y % 2 == 0;
            case 2: return x % 3 == 0;
            case 3: return (x + y) % 3 == 0;
            case 4: return (x / 3 + y / 2) % 2 == 0;
            case 5: return x * y % 2 + x * y % 3 == 0;
            case 6: return (x * y % 2 + x * y % 3) % 2 == 0;
            default: return ((x + y) % 2 + x * y % 3) % 2 == 0;
        }
    }

    static int Penalty(bool[,] m, int size)
    {
        int score = 0;
        // Rule 1: runs of 5+ same-colour modules.
        for (int y = 0; y < size; y++)
        {
            int run = 1;
            for (int x = 1; x <= size; x++)
            {
                if (x < size && m[y, x] == m[y, x - 1]) { run++; continue; }
                if (run >= 5) score += 3 + (run - 5);
                run = 1;
            }
        }
        for (int x = 0; x < size; x++)
        {
            int run = 1;
            for (int y = 1; y <= size; y++)
            {
                if (y < size && m[y, x] == m[y - 1, x]) { run++; continue; }
                if (run >= 5) score += 3 + (run - 5);
                run = 1;
            }
        }
        // Rule 2: 2x2 blocks of the same colour.
        for (int y = 0; y < size - 1; y++)
            for (int x = 0; x < size - 1; x++)
                if (m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1])
                    score += 3;
        // Rule 3: finder-like pattern 1011101 with 4 light modules on a side.
        for (int y = 0; y < size; y++)
            for (int x = 0; x + 11 <= size; x++)
            {
                if (MatchesFinder(m, x, y, true) || MatchesFinder(m, x, y, false)) score += 40;
            }
        for (int x = 0; x < size; x++)
            for (int y = 0; y + 11 <= size; y++)
            {
                if (MatchesFinderCol(m, x, y, true) || MatchesFinderCol(m, x, y, false)) score += 40;
            }
        // Rule 4: dark/light balance.
        int dark = 0;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (m[y, x]) dark++;
        int total = size * size;
        int k = Math.Abs(dark * 100 / total - 50) / 5;
        score += k * 10;
        return score;
    }

    static readonly int[] FinderPattern = { 1, 0, 1, 1, 1, 0, 1 };

    // 0000 1011101 (lightBefore) or 1011101 0000, horizontal.
    static bool MatchesFinder(bool[,] m, int x, int y, bool lightBefore)
    {
        for (int i = 0; i < 11; i++)
        {
            int pi = lightBefore ? i - 4 : i;
            bool wantDark = pi >= 0 && pi < 7 && FinderPattern[pi] == 1;
            if (m[y, x + i] != wantDark) return false;
        }
        return true;
    }

    static bool MatchesFinderCol(bool[,] m, int x, int y, bool lightBefore)
    {
        for (int i = 0; i < 11; i++)
        {
            int pi = lightBefore ? i - 4 : i;
            bool wantDark = pi >= 0 && pi < 7 && FinderPattern[pi] == 1;
            if (m[y + i, x] != wantDark) return false;
        }
        return true;
    }

    /* ------------------------------------------------------- Reed-Solomon */

    static byte[] ReedSolomon(byte[] data, int ecLen)
    {
        var divisor = new byte[ecLen];
        divisor[ecLen - 1] = 1;
        int root = 1;
        for (int i = 0; i < ecLen; i++)
        {
            for (int j = 0; j < ecLen; j++)
            {
                divisor[j] = Mul(divisor[j], (byte)root);
                if (j + 1 < ecLen) divisor[j] ^= divisor[j + 1];
            }
            root = Mul((byte)root, 2);
        }
        var rem = new byte[ecLen];
        foreach (byte b in data)
        {
            int factor = b ^ rem[0];
            Array.Copy(rem, 1, rem, 0, ecLen - 1);
            rem[ecLen - 1] = 0;
            for (int i = 0; i < ecLen; i++) rem[i] ^= Mul(divisor[i], (byte)factor);
        }
        return rem;
    }
}
