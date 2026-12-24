using System;
using System.Collections.Generic;
using System.Text;

namespace AdbQrPair
{
    /// <summary>Minimal QR encoder: byte mode, error correction level M, versions 1-6.</summary>
    public static class QrCode
    {
        // Indexed by version - 1. All blocks of a version have the same size in this range.
        static readonly int[] DataCodewords = { 16, 28, 44, 64, 86, 108 };
        static readonly int[] EccPerBlock = { 10, 16, 26, 18, 24, 16 };
        static readonly int[] Blocks = { 1, 1, 1, 2, 2, 4 };

        /// <summary>Returns the modules as [row, column], true = dark. No quiet zone.</summary>
        public static bool[,] Encode(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            int version = 1;
            while (version <= 6 && bytes.Length > DataCodewords[version - 1] - 2) version++;
            if (version > 6) throw new ArgumentException("Text is too long for the QR code.");

            byte[] codewords = AddErrorCorrection(BuildData(bytes, version), version);

            int size = 17 + 4 * version;
            var modules = new bool[size, size];
            var reserved = new bool[size, size];
            DrawFunctionPatterns(modules, reserved, version);
            DrawCodewords(modules, reserved, codewords);

            int bestMask = 0, bestPenalty = int.MaxValue;
            for (int mask = 0; mask < 8; mask++)
            {
                ApplyMask(modules, reserved, mask);
                DrawFormat(modules, reserved, mask);
                int penalty = Penalty(modules);
                if (penalty < bestPenalty) { bestPenalty = penalty; bestMask = mask; }
                ApplyMask(modules, reserved, mask); // XOR again to undo
            }
            ApplyMask(modules, reserved, bestMask);
            DrawFormat(modules, reserved, bestMask);
            return modules;
        }

        static byte[] BuildData(byte[] bytes, int version)
        {
            int capacity = DataCodewords[version - 1];
            var bits = new List<bool>();
            Append(bits, 4, 4);             // byte mode
            Append(bits, bytes.Length, 8);
            foreach (byte b in bytes) Append(bits, b, 8);
            Append(bits, 0, Math.Min(4, capacity * 8 - bits.Count)); // terminator
            while (bits.Count % 8 != 0) bits.Add(false);

            var data = new byte[capacity];
            for (int i = 0; i < bits.Count; i++)
                if (bits[i]) data[i / 8] |= (byte)(0x80 >> (i % 8));
            for (int i = bits.Count / 8, pad = 0; i < capacity; i++, pad++)
                data[i] = (byte)(pad % 2 == 0 ? 0xEC : 0x11);
            return data;
        }

        static void Append(List<bool> bits, int value, int length)
        {
            for (int i = length - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
        }

        static byte[] AddErrorCorrection(byte[] data, int version)
        {
            int blocks = Blocks[version - 1];
            int eccLength = EccPerBlock[version - 1];
            int blockLength = data.Length / blocks;
            byte[] divisor = ReedSolomonDivisor(eccLength);

            var ecc = new byte[blocks][];
            for (int b = 0; b < blocks; b++)
            {
                var block = new byte[blockLength];
                Array.Copy(data, b * blockLength, block, 0, blockLength);
                ecc[b] = ReedSolomonRemainder(block, divisor);
            }

            var result = new List<byte>();
            for (int i = 0; i < blockLength; i++)
                for (int b = 0; b < blocks; b++) result.Add(data[b * blockLength + i]);
            for (int i = 0; i < eccLength; i++)
                for (int b = 0; b < blocks; b++) result.Add(ecc[b][i]);
            return result.ToArray();
        }

        // Multiplication in GF(2^8) modulo 0x11D.
        static byte Multiply(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return (byte)z;
        }

        static byte[] ReedSolomonDivisor(int degree)
        {
            var result = new byte[degree];
            result[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    result[j] = Multiply(result[j], root);
                    if (j + 1 < degree) result[j] ^= result[j + 1];
                }
                root = Multiply(root, 2);
            }
            return result;
        }

        static byte[] ReedSolomonRemainder(byte[] data, byte[] divisor)
        {
            var result = new byte[divisor.Length];
            foreach (byte b in data)
            {
                int factor = b ^ result[0];
                Array.Copy(result, 1, result, 0, result.Length - 1);
                result[result.Length - 1] = 0;
                for (int i = 0; i < result.Length; i++) result[i] ^= Multiply(divisor[i], factor);
            }
            return result;
        }

        static void DrawFunctionPatterns(bool[,] m, bool[,] r, int version)
        {
            int size = m.GetLength(0);
            for (int i = 0; i < size; i++)
            {
                Set(m, r, 6, i, i % 2 == 0);
                Set(m, r, i, 6, i % 2 == 0);
            }

            DrawFinder(m, r, 3, 3);
            DrawFinder(m, r, 3, size - 4);
            DrawFinder(m, r, size - 4, 3);

            if (version > 1) // versions 2-6 have exactly one alignment pattern
            {
                int center = size - 7;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                        Set(m, r, center + dy, center + dx, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }

            DrawFormat(m, r, 0); // reserves the format areas
        }

        static void DrawFinder(bool[,] m, bool[,] r, int row, int column)
        {
            int size = m.GetLength(0);
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int y = row + dy, x = column + dx;
                    if (y < 0 || y >= size || x < 0 || x >= size) continue;
                    int distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    Set(m, r, y, x, distance != 2 && distance != 4);
                }
        }

        static void DrawFormat(bool[,] m, bool[,] r, int mask)
        {
            int data = mask; // level M is encoded as 00
            int remainder = data;
            for (int i = 0; i < 10; i++) remainder = (remainder << 1) ^ ((remainder >> 9) * 0x537);
            int bits = ((data << 10) | remainder) ^ 0x5412;
            int size = m.GetLength(0);
            Func<int, bool> bit = i => ((bits >> i) & 1) != 0;

            for (int i = 0; i <= 5; i++) Set(m, r, i, 8, bit(i));
            Set(m, r, 7, 8, bit(6));
            Set(m, r, 8, 8, bit(7));
            Set(m, r, 8, 7, bit(8));
            for (int i = 9; i < 15; i++) Set(m, r, 8, 14 - i, bit(i));

            for (int i = 0; i < 8; i++) Set(m, r, 8, size - 1 - i, bit(i));
            for (int i = 8; i < 15; i++) Set(m, r, size - 15 + i, 8, bit(i));
            Set(m, r, size - 8, 8, true); // always dark
        }

        static void Set(bool[,] m, bool[,] r, int row, int column, bool dark)
        {
            m[row, column] = dark;
            r[row, column] = true;
        }

        static void DrawCodewords(bool[,] m, bool[,] r, byte[] data)
        {
            int size = m.GetLength(0);
            int i = 0;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5; // skip the vertical timing column
                for (int step = 0; step < size; step++)
                {
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? size - 1 - step : step;
                        if (r[y, x] || i >= data.Length * 8) continue;
                        m[y, x] = ((data[i / 8] >> (7 - i % 8)) & 1) != 0;
                        i++;
                    }
                }
            }
        }

        static void ApplyMask(bool[,] m, bool[,] r, int mask)
        {
            int size = m.GetLength(0);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    if (r[y, x]) continue;
                    bool invert;
                    switch (mask)
                    {
                        case 0: invert = (x + y) % 2 == 0; break;
                        case 1: invert = y % 2 == 0; break;
                        case 2: invert = x % 3 == 0; break;
                        case 3: invert = (x + y) % 3 == 0; break;
                        case 4: invert = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: invert = x * y % 2 + x * y % 3 == 0; break;
                        case 6: invert = (x * y % 2 + x * y % 3) % 2 == 0; break;
                        default: invert = ((x + y) % 2 + x * y % 3) % 2 == 0; break;
                    }
                    if (invert) m[y, x] = !m[y, x];
                }
        }

        static int Penalty(bool[,] m)
        {
            int size = m.GetLength(0);
            int penalty = 0, dark = 0;

            for (int vertical = 0; vertical < 2; vertical++)
                for (int a = 0; a < size; a++)
                {
                    var line = new StringBuilder("0000");
                    for (int b = 0; b < size; b++)
                        line.Append((vertical == 0 ? m[a, b] : m[b, a]) ? '1' : '0');
                    line.Append("0000");
                    string s = line.ToString();

                    int run = 1;
                    for (int b = 5; b < 4 + size; b++)
                    {
                        if (s[b] == s[b - 1]) { run++; if (run == 5) penalty += 3; else if (run > 5) penalty++; }
                        else run = 1;
                    }
                    for (int b = 0; b + 11 <= s.Length; b++)
                    {
                        string window = s.Substring(b, 11);
                        if (window == "10111010000" || window == "00001011101") penalty += 40;
                    }
                }

            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    if (m[y, x]) dark++;
                    if (x + 1 < size && y + 1 < size && m[y, x] == m[y, x + 1] &&
                        m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1])
                        penalty += 3;
                }

            int total = size * size;
            penalty += Math.Abs(dark * 100 / total - 50) / 5 * 10;
            return penalty;
        }
    }
}
