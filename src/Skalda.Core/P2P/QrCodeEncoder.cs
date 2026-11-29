using System.Text;

namespace Skalda.Core.P2P;

/// <summary>
/// Clean-room QR Code (Model 2, Byte mode, Error Correction Level L) encoder for <c>skalda-p2p://</c> pairing URIs.
/// Produces a square boolean matrix (<c>true</c> = dark module) with zero external dependencies.
/// </summary>
public static class QrCodeEncoder
{
    // Capacity in bytes (EC Level L, Byte mode) for versions 1..10
    private static readonly int[] ByteCapacityL = [0, 17, 32, 53, 78, 106, 134, 154, 192, 230, 271];
    // Total data codewords (EC Level L) for versions 1..10
    private static readonly int[] DataCodewordsL = [0, 19, 34, 55, 80, 108, 136, 156, 194, 232, 274];
    // EC codewords per block (EC Level L) for versions 1..10
    private static readonly int[] EcPerBlockL = [0, 7, 10, 15, 20, 26, 18, 20, 24, 30, 18];
    // Number of blocks (EC Level L) for versions 1..10 (group1 + group2)
    private static readonly int[] NumBlocksG1L = [0, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2];
    private static readonly int[] NumBlocksG2L = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2];

    private static readonly int[][] AlignmentCenters =
    [
        [], [], [6, 18], [6, 22], [6, 26], [6, 30], [6, 34],
        [6, 22, 38], [6, 24, 42], [6, 26, 46], [6, 28, 50]
    ];

    private static readonly byte[] GfExp = new byte[512];
    private static readonly byte[] GfLog = new byte[256];

    static QrCodeEncoder()
    {
        var x = 1;
        for (var i = 0; i < 255; i++)
        {
            GfExp[i] = (byte)x;
            GfLog[x] = (byte)i;
            x <<= 1;
            if ((x & 0x100) != 0) x ^= 0x11D;
        }
        for (var i = 255; i < 512; i++) GfExp[i] = GfExp[i - 255];
    }

    public static bool[,] Encode(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var ver = 1;
        while (ver < ByteCapacityL.Length && bytes.Length > ByteCapacityL[ver]) ver++;
        if (ver >= ByteCapacityL.Length)
            throw new ArgumentException($"Payload too long for QR v1-10 ({bytes.Length} bytes).", nameof(text));

        var totalData = DataCodewordsL[ver];
        var bits = new List<int>(totalData * 8);
        void AppendBits(int val, int len)
        {
            for (var i = len - 1; i >= 0; i--) bits.Add((val >> i) & 1);
        }

        // Byte mode indicator (0100), length (8 bits for v1-9, 16 bits for v10+)
        AppendBits(0b0100, 4);
        AppendBits(bytes.Length, ver >= 10 ? 16 : 8);
        foreach (var b in bytes) AppendBits(b, 8);

        // Terminator & byte padding
        var capBits = totalData * 8;
        var term = Math.Min(4, capBits - bits.Count);
        AppendBits(0, term);
        while (bits.Count % 8 != 0) bits.Add(0);
        var padBytes = new[] { 0xEC, 0x11 };
        for (var i = 0; bits.Count < capBits; i++) AppendBits(padBytes[i & 1], 8);

        var dataBytes = new byte[totalData];
        for (var i = 0; i < totalData; i++)
        {
            var b = 0;
            for (var j = 0; j < 8; j++) b = (b << 1) | bits[i * 8 + j];
            dataBytes[i] = (byte)b;
        }

        var codewords = InterleaveWithEc(dataBytes, ver);
        var size = ver * 4 + 17;
        var modules = new bool[size, size];
        var isFunction = new bool[size, size];

        DrawFunctionPatterns(modules, isFunction, ver, size);
        DrawCodewords(modules, isFunction, codewords, size);

        // Apply best mask (0..7)
        var bestMask = 0;
        var bestPenalty = int.MaxValue;
        for (var m = 0; m < 8; m++)
        {
            var candidate = (bool[,])modules.Clone();
            ApplyMask(candidate, isFunction, m, size);
            DrawFormatBits(candidate, m, size);
            var penalty = ScorePenalty(candidate, size);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                bestMask = m;
            }
        }

        ApplyMask(modules, isFunction, bestMask, size);
        DrawFormatBits(modules, bestMask, size);
        return modules;
    }

    private static byte[] InterleaveWithEc(byte[] data, int ver)
    {
        var g1 = NumBlocksG1L[ver];
        var g2 = NumBlocksG2L[ver];
        var totalBlocks = g1 + g2;
        var ecLen = EcPerBlockL[ver];
        var shortLen = data.Length / totalBlocks;
        var longLen = shortLen + 1;

        var dataBlocks = new byte[totalBlocks][];
        var ecBlocks = new byte[totalBlocks][];
        var gen = RsGenerator(ecLen);
        var offset = 0;
        for (var i = 0; i < totalBlocks; i++)
        {
            var len = i < g1 ? shortLen : longLen;
            var block = new byte[len];
            Array.Copy(data, offset, block, 0, len);
            offset += len;
            dataBlocks[i] = block;
            ecBlocks[i] = RsRemainder(block, gen);
        }

        var result = new List<byte>(data.Length + totalBlocks * ecLen);
        var maxDataLen = g2 > 0 ? longLen : shortLen;
        for (var col = 0; col < maxDataLen; col++)
        {
            for (var b = 0; b < totalBlocks; b++)
                if (col < dataBlocks[b].Length) result.Add(dataBlocks[b][col]);
        }
        for (var col = 0; col < ecLen; col++)
        {
            for (var b = 0; b < totalBlocks; b++)
                result.Add(ecBlocks[b][col]);
        }
        return [.. result];
    }

    private static byte[] RsGenerator(int degree)
    {
        var gen = new byte[degree];
        gen[degree - 1] = 1;
        var root = 1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < degree; j++)
            {
                gen[j] = GfMul(gen[j], (byte)root);
                if (j + 1 < degree) gen[j] ^= gen[j + 1];
            }
            root = GfMul((byte)root, 2);
        }
        return gen;
    }

    private static byte[] RsRemainder(byte[] data, byte[] gen)
    {
        var rem = new byte[gen.Length];
        foreach (var b in data)
        {
            var factor = (byte)(b ^ rem[0]);
            Array.Copy(rem, 1, rem, 0, rem.Length - 1);
            rem[^1] = 0;
            for (var i = 0; i < gen.Length; i++)
                rem[i] ^= GfMul(gen[i], factor);
        }
        return rem;
    }

    private static byte GfMul(byte a, byte b) =>
        a == 0 || b == 0 ? (byte)0 : GfExp[GfLog[a] + GfLog[b]];

    private static void DrawFunctionPatterns(bool[,] m, bool[,] f, int ver, int size)
    {
        void SetFn(int x, int y, bool v) { m[y, x] = v; f[y, x] = true; }

        void Finder(int cx, int cy)
        {
            for (var dy = -4; dy <= 4; dy++)
            for (var dx = -4; dx <= 4; dx++)
            {
                var x = cx + dx;
                var y = cy + dy;
                if (x < 0 || y < 0 || x >= size || y >= size) continue;
                var d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                SetFn(x, y, d != 2 && d != 4);
            }
        }

        Finder(3, 3);
        Finder(size - 4, 3);
        Finder(3, size - 4);

        // Timing patterns
        for (var i = 8; i < size - 8; i++)
        {
            SetFn(i, 6, i % 2 == 0);
            SetFn(6, i, i % 2 == 0);
        }

        // Alignment patterns
        var centers = AlignmentCenters[ver];
        foreach (var cy in centers)
        foreach (var cx in centers)
        {
            if ((cx == 6 && cy == 6) || (cx == 6 && cy == size - 7) || (cx == size - 7 && cy == 6)) continue;
            for (var dy = -2; dy <= 2; dy++)
            for (var dx = -2; dx <= 2; dx++)
                SetFn(cx + dx, cy + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        }

        // Dark module & format reserve
        SetFn(8, size - 8, true);
        for (var i = 0; i < 9; i++)
        {
            if (i != 6) { f[8, i] = true; f[i, 8] = true; }
        }
        for (var i = 0; i < 8; i++)
        {
            f[8, size - 1 - i] = true;
            if (i < 7) f[size - 1 - i, 8] = true;
        }
    }

    private static void DrawCodewords(bool[,] m, bool[,] f, byte[] data, int size)
    {
        var bitIdx = 0;
        var up = true;
        for (var right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (var i = 0; i < size; i++)
            {
                var y = up ? size - 1 - i : i;
                for (var dx = 0; dx < 2; dx++)
                {
                    var x = right - dx;
                    if (f[y, x]) continue;
                    if (bitIdx < data.Length * 8)
                    {
                        m[y, x] = ((data[bitIdx >> 3] >> (7 - (bitIdx & 7))) & 1) != 0;
                        bitIdx++;
                    }
                }
            }
            up = !up;
        }
    }

    private static void ApplyMask(bool[,] m, bool[,] f, int mask, int size)
    {
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            if (f[y, x]) continue;
            var inv = mask switch
            {
                0 => (x + y) % 2 == 0,
                1 => y % 2 == 0,
                2 => x % 3 == 0,
                3 => (x + y) % 3 == 0,
                4 => (y / 2 + x / 3) % 2 == 0,
                5 => (x * y) % 2 + (x * y) % 3 == 0,
                6 => ((x * y) % 2 + (x * y) % 3) % 2 == 0,
                _ => ((x + y) % 2 + (x * y) % 3) % 2 == 0
            };
            if (inv) m[y, x] = !m[y, x];
        }
    }

    private static void DrawFormatBits(bool[,] m, int mask, int size)
    {
        // EC Level L = 01
        var data = (0b01 << 3) | mask;
        var rem = data << 10;
        for (var i = 14; i >= 10; i--)
            if (((rem >> i) & 1) != 0) rem ^= 0b10100110111 << (i - 10);
        var bits = ((data << 10) | rem) ^ 0b101010000010010;

        for (var i = 0; i <= 5; i++) m[8, i] = ((bits >> i) & 1) != 0;
        m[8, 7] = ((bits >> 6) & 1) != 0;
        m[8, 8] = ((bits >> 7) & 1) != 0;
        m[7, 8] = ((bits >> 8) & 1) != 0;
        for (var i = 9; i < 15; i++) m[14 - i, 8] = ((bits >> i) & 1) != 0;

        for (var i = 0; i < 8; i++) m[size - 1 - i, 8] = ((bits >> i) & 1) != 0;
        for (var i = 8; i < 15; i++) m[8, size - 15 + i] = ((bits >> i) & 1) != 0;
    }

    private static int ScorePenalty(bool[,] m, int size)
    {
        var penalty = 0;
        for (var y = 0; y < size; y++)
        {
            var run = 1;
            for (var x = 1; x < size; x++)
            {
                if (m[y, x] == m[y, x - 1]) { run++; if (run == 5) penalty += 3; else if (run > 5) penalty++; }
                else run = 1;
            }
        }
        for (var x = 0; x < size; x++)
        {
            var run = 1;
            for (var y = 1; y < size; y++)
            {
                if (m[y, x] == m[y - 1, x]) { run++; if (run == 5) penalty += 3; else if (run > 5) penalty++; }
                else run = 1;
            }
        }
        return penalty;
    }
}
