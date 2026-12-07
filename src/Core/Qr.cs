using System;
using System.Text;

namespace ForestFocus.Core
{
    /// <summary>
    /// Makes a QR code from a short text, on this PC (nothing is sent anywhere): byte mode, versions 1 to 13
    /// (21 to 69 modules a side). Forest Focus draws its codes with error level M; the other three levels exist so
    /// the maker can be compared with codes published elsewhere.
    /// </summary>
    public static class Qr
    {
        public const int L = 0, M = 1, Q = 2, H = 3;
        public const int MaxVersion = 13;

        // From the standard's tables, per version 1..13.
        private static readonly int[] Codewords = { 26, 44, 70, 100, 134, 172, 196, 242, 292, 346, 404, 466, 532 };
        private static readonly int[][] EcPerBlock =
        {
            new[] { 7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26 },
            new[] { 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22 },
            new[] { 13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24 },
            new[] { 17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22 },
        };
        private static readonly int[][] BlockCount =
        {
            new[] { 1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4 },
            new[] { 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9 },
            new[] { 1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12 },
            new[] { 1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16 },
        };
        private static readonly int[][] AlignAt =
        {
            new int[0], new[] { 6, 18 }, new[] { 6, 22 }, new[] { 6, 26 }, new[] { 6, 30 }, new[] { 6, 34 }, new[] { 6, 22, 38 },
            new[] { 6, 24, 42 }, new[] { 6, 26, 46 }, new[] { 6, 28, 50 }, new[] { 6, 30, 54 }, new[] { 6, 32, 58 }, new[] { 6, 34, 62 },
        };
        private static readonly int[] LevelBits = { 1, 0, 3, 2 }; // L, M, Q, H as the format information spells them

        /// <summary>Modules along one side of a code of this version.</summary>
        public static int Size(int version) { return 17 + 4 * version; }

        /// <summary>Data codewords (bytes before error correction) of a version at a level.</summary>
        public static int DataCodewords(int version, int level)
        {
            return Codewords[version - 1] - EcPerBlock[level][version - 1] * BlockCount[level][version - 1];
        }

        /// <summary>The most bytes of text a version holds at a level.</summary>
        public static int Capacity(int version, int level)
        {
            return (DataCodewords(version, level) * 8 - 4 - (version < 10 ? 8 : 16)) / 8;
        }

        /// <summary>The smallest version (from <paramref name="from"/> up) that holds this many bytes; 0 = none does.</summary>
        public static int VersionFor(int bytes, int level, int from)
        {
            for (int v = Math.Max(1, from); v <= MaxVersion; v++) if (bytes <= Capacity(v, level)) return v;
            return 0;
        }

        /// <summary>True when Forest Focus can show this text as a code (it is not empty and short enough).</summary>
        public static bool Fits(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > Capacity(MaxVersion, M)) return false;
            return VersionFor(Encoding.UTF8.GetByteCount(text), M, 1) > 0;
        }

        /// <summary>The code for a text as Forest Focus draws it (level M, the smallest version that fits); null = too long.</summary>
        public static bool[,] Make(string text)
        {
            return Fits(text) ? Encode(Encoding.UTF8.GetBytes(text), M, 1, -1) : null;
        }

        /// <summary>
        /// The finished code, [row, column], true = dark. <paramref name="minVersion"/> asks for at least that version;
        /// <paramref name="mask"/> 0..7 forces a mask pattern, -1 picks the one the standard's scoring likes best.
        /// Null when the bytes do not fit.
        /// </summary>
        public static bool[,] Encode(byte[] data, int level, int minVersion, int mask)
        {
            if (data == null || level < L || level > H || mask > 7) return null;
            int version = VersionFor(data.Length, level, minVersion);
            if (version == 0) return null;
            byte[] all = WithErrorCorrection(DataBytes(data, version, level), version, level);
            int n = Size(version);
            var dark = new bool[n, n];
            var fixedAt = new bool[n, n];
            DrawFunctionPatterns(dark, fixedAt, version);
            PlaceCodewords(dark, fixedAt, all);
            if (mask < 0)
            {
                int best = int.MaxValue;
                for (int m = 0; m < 8; m++)
                {
                    ApplyMask(dark, fixedAt, m);
                    DrawFormat(dark, fixedAt, level, m);
                    int p = Penalty(dark);
                    if (p < best) { best = p; mask = m; }
                    ApplyMask(dark, fixedAt, m); // the same mask again takes it off
                }
            }
            ApplyMask(dark, fixedAt, mask);
            DrawFormat(dark, fixedAt, level, mask);
            return dark;
        }

        // ------------------------------------------------------------ the bytes

        /// <summary>Mode, length, the text and the padding: exactly as many bytes as the version holds at the level.</summary>
        public static byte[] DataBytes(byte[] data, int version, int level)
        {
            int capacity = DataCodewords(version, level);
            var bytes = new byte[capacity];
            int bit = 0;
            Put(bytes, ref bit, 4, 4);                                  // 0100 = byte mode
            Put(bytes, ref bit, data.Length, version < 10 ? 8 : 16);
            foreach (byte b in data) Put(bytes, ref bit, b, 8);
            // the terminator (up to four zero bits) and the zero bits up to a whole byte are already there
            bit = Math.Min(capacity * 8, bit + 4);
            int at = (bit + 7) / 8;
            for (int pad = 0xEC; at < capacity; at++, pad ^= 0xEC ^ 0x11) bytes[at] = (byte)pad;
            return bytes;
        }

        private static void Put(byte[] bytes, ref int bit, int value, int count)
        {
            for (int i = count - 1; i >= 0; i--, bit++)
                if (((value >> i) & 1) != 0) bytes[bit >> 3] |= (byte)(0x80 >> (bit & 7));
        }

        /// <summary>Splits the data into blocks, gives each its error correction bytes and weaves them together.</summary>
        public static byte[] WithErrorCorrection(byte[] data, int version, int level)
        {
            int blocks = BlockCount[level][version - 1], ec = EcPerBlock[level][version - 1];
            int total = Codewords[version - 1];
            int shortLen = data.Length / blocks, longBlocks = data.Length % blocks; // the last blocks are one byte longer
            byte[] divisor = Generator(ec);
            var dataBlocks = new byte[blocks][];
            var ecBlocks = new byte[blocks][];
            for (int b = 0, at = 0; b < blocks; b++)
            {
                int len = shortLen + (b >= blocks - longBlocks ? 1 : 0);
                dataBlocks[b] = new byte[len];
                Array.Copy(data, at, dataBlocks[b], 0, len);
                at += len;
                ecBlocks[b] = Remainder(dataBlocks[b], divisor);
            }
            var all = new byte[total];
            int o = 0;
            for (int i = 0; i <= shortLen; i++)
                for (int b = 0; b < blocks; b++)
                    if (i < dataBlocks[b].Length) all[o++] = dataBlocks[b][i];
            for (int i = 0; i < ec; i++)
                for (int b = 0; b < blocks; b++) all[o++] = ecBlocks[b][i];
            return all;
        }

        // Reed-Solomon over GF(256) with the polynomial x^8 + x^4 + x^3 + x^2 + 1.
        private static int Times(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return z;
        }

        /// <summary>The generator polynomial for this many error correction bytes (highest power first, leading 1 left out).</summary>
        private static byte[] Generator(int degree)
        {
            var g = new byte[degree];
            g[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    g[j] = (byte)Times(g[j], root);
                    if (j + 1 < degree) g[j] ^= g[j + 1];
                }
                root = Times(root, 2);
            }
            return g;
        }

        private static byte[] Remainder(byte[] data, byte[] divisor)
        {
            var r = new byte[divisor.Length];
            foreach (byte b in data)
            {
                int factor = b ^ r[0];
                Array.Copy(r, 1, r, 0, r.Length - 1);
                r[r.Length - 1] = 0;
                for (int i = 0; i < r.Length; i++) r[i] ^= (byte)Times(divisor[i], factor);
            }
            return r;
        }

        // ------------------------------------------------------------ the picture

        private static void Fix(bool[,] dark, bool[,] fixedAt, int row, int col, bool on)
        {
            dark[row, col] = on;
            fixedAt[row, col] = true;
        }

        private static void DrawFunctionPatterns(bool[,] dark, bool[,] fixedAt, int version)
        {
            int n = dark.GetLength(0);
            for (int i = 0; i < n; i++)
            {
                Fix(dark, fixedAt, 6, i, i % 2 == 0); // the two timing lines
                Fix(dark, fixedAt, i, 6, i % 2 == 0);
            }
            DrawFinder(dark, fixedAt, 3, 3);
            DrawFinder(dark, fixedAt, 3, n - 4);
            DrawFinder(dark, fixedAt, n - 4, 3);
            int[] at = AlignAt[version - 1];
            for (int i = 0; i < at.Length; i++)
                for (int j = 0; j < at.Length; j++)
                {
                    // not where a finder already sits
                    if ((i == 0 && j == 0) || (i == 0 && j == at.Length - 1) || (i == at.Length - 1 && j == 0)) continue;
                    for (int dr = -2; dr <= 2; dr++)
                        for (int dc = -2; dc <= 2; dc++)
                            Fix(dark, fixedAt, at[i] + dr, at[j] + dc, Math.Max(Math.Abs(dr), Math.Abs(dc)) != 1);
                }
            DrawFormat(dark, fixedAt, 0, 0); // keeps the places free; the real bits come with the mask
            if (version >= 7)
            {
                int rem = version;
                for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
                int bits = (version << 12) | rem;
                for (int i = 0; i < 18; i++)
                {
                    bool on = ((bits >> i) & 1) != 0;
                    int a = n - 11 + i % 3, b = i / 3;
                    Fix(dark, fixedAt, b, a, on);
                    Fix(dark, fixedAt, a, b, on);
                }
            }
        }

        /// <summary>A finder (7 x 7) with the light line around it, centred on a module.</summary>
        private static void DrawFinder(bool[,] dark, bool[,] fixedAt, int row, int col)
        {
            int n = dark.GetLength(0);
            for (int dr = -4; dr <= 4; dr++)
                for (int dc = -4; dc <= 4; dc++)
                {
                    int r = row + dr, c = col + dc;
                    if (r < 0 || r >= n || c < 0 || c >= n) continue;
                    int ring = Math.Max(Math.Abs(dr), Math.Abs(dc));
                    Fix(dark, fixedAt, r, c, ring != 2 && ring != 4);
                }
        }

        /// <summary>The 15 format bits (level and mask, protected and scrambled as the standard says), written twice.</summary>
        private static void DrawFormat(bool[,] dark, bool[,] fixedAt, int level, int mask)
        {
            int n = dark.GetLength(0);
            int data = (LevelBits[level] << 3) | mask;
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = ((data << 10) | rem) ^ 0x5412;
            // around the top left finder
            for (int i = 0; i <= 5; i++) Fix(dark, fixedAt, i, 8, Bit(bits, i));
            Fix(dark, fixedAt, 7, 8, Bit(bits, 6));
            Fix(dark, fixedAt, 8, 8, Bit(bits, 7));
            Fix(dark, fixedAt, 8, 7, Bit(bits, 8));
            for (int i = 9; i < 15; i++) Fix(dark, fixedAt, 8, 14 - i, Bit(bits, i));
            // split between the other two finders
            for (int i = 0; i < 8; i++) Fix(dark, fixedAt, 8, n - 1 - i, Bit(bits, i));
            for (int i = 8; i < 15; i++) Fix(dark, fixedAt, n - 15 + i, 8, Bit(bits, i));
            Fix(dark, fixedAt, n - 8, 8, true); // the module that is always dark
        }

        private static bool Bit(int value, int i) { return ((value >> i) & 1) != 0; }

        /// <summary>The bytes go in from the bottom right, two columns at a time, up and down, around everything that is fixed.</summary>
        private static void PlaceCodewords(bool[,] dark, bool[,] fixedAt, byte[] bytes)
        {
            int n = dark.GetLength(0), i = 0;
            for (int right = n - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5; // the upright timing line is not a data column
                bool upward = ((right + 1) & 2) == 0;
                for (int step = 0; step < n; step++)
                {
                    int row = upward ? n - 1 - step : step;
                    for (int j = 0; j < 2; j++)
                    {
                        int col = right - j;
                        if (fixedAt[row, col] || i >= bytes.Length * 8) continue;
                        dark[row, col] = ((bytes[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                        i++;
                    }
                }
            }
        }

        private static void ApplyMask(bool[,] dark, bool[,] fixedAt, int mask)
        {
            int n = dark.GetLength(0);
            for (int r = 0; r < n; r++)
                for (int c = 0; c < n; c++)
                    if (!fixedAt[r, c] && MaskAt(mask, r, c)) dark[r, c] = !dark[r, c];
        }

        /// <summary>True where a mask pattern flips a module.</summary>
        public static bool MaskAt(int mask, int row, int col)
        {
            switch (mask)
            {
                case 0: return (row + col) % 2 == 0;
                case 1: return row % 2 == 0;
                case 2: return col % 3 == 0;
                case 3: return (row + col) % 3 == 0;
                case 4: return (row / 2 + col / 3) % 2 == 0;
                case 5: return row * col % 2 + row * col % 3 == 0;
                case 6: return (row * col % 2 + row * col % 3) % 2 == 0;
                default: return ((row + col) % 2 + row * col % 3) % 2 == 0;
            }
        }

        /// <summary>The standard's four ways of scoring how hard a finished code is to read (lower is better).</summary>
        public static int Penalty(bool[,] dark)
        {
            int n = dark.GetLength(0), score = 0, darkCount = 0;
            for (int a = 0; a < n; a++)
            {
                // rule 1: five or more in a line of one colour; rule 3: something that looks like a finder
                for (int dir = 0; dir < 2; dir++)
                {
                    int run = 1, window = 0;
                    for (int b = 0; b < n; b++)
                    {
                        bool on = dir == 0 ? dark[a, b] : dark[b, a];
                        if (b > 0)
                        {
                            bool before = dir == 0 ? dark[a, b - 1] : dark[b - 1, a];
                            if (on == before) run++;
                            else { if (run >= 5) score += run - 2; run = 1; }
                        }
                        window = ((window << 1) | (on ? 1 : 0)) & 0x7FF;
                        if (b >= 10 && (window == 0x5D0 || window == 0x05D)) score += 40;
                    }
                    if (run >= 5) score += run - 2;
                }
                for (int b = 0; b < n; b++) if (dark[a, b]) darkCount++;
            }
            // rule 2: blocks of 2 x 2 in one colour
            for (int r = 0; r + 1 < n; r++)
                for (int c = 0; c + 1 < n; c++)
                    if (dark[r, c] == dark[r, c + 1] && dark[r, c] == dark[r + 1, c] && dark[r, c] == dark[r + 1, c + 1]) score += 3;
            // rule 4: far from half dark, half light
            int total = n * n;
            int fifths = (Math.Abs(darkCount * 20 - total * 10) + total - 1) / total - 1;
            return score + Math.Max(0, fifths) * 10;
        }
    }
}
