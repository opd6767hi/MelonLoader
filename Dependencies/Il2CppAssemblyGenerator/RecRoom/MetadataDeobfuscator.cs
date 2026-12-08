using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

namespace MelonLoader.Il2CppAssemblyGenerator.RecRoom
{
    internal static class MetadataDeobfuscator
    {
        public static bool IsObfuscated(byte[] data)
        {
            return data.Length >= 256 && MetadataDeobfuscator.U32(data, 0) != 4205910959U;
        }

        public static DeobfuscationResult Deobfuscate(byte[] data)
        {
            if (data.Length < 256)
            {
                throw new MetadataDeobfuscationException("file is too small to be global-metadata.dat");
            }
            byte[] buffer = (byte[])data.Clone();
            bool headerRebuilt = false;
            int version;
            if (MetadataDeobfuscator.U32(buffer, 0) != 4205910959U)
            {
                uint[] dwords = new uint[64];
                for (int i = 0; i < 64; i++)
                {
                    dwords[i] = MetadataDeobfuscator.U32(buffer, i * 4);
                }
                int[][] chain = MetadataDeobfuscator.SolveTiling(dwords, (long)buffer.Length);
                if (chain == null)
                {
                    throw new MetadataDeobfuscationException("no valid section tiling of the header exists; this file is not Rec Room's scrambling scheme");
                }
                MetadataDeobfuscator.FieldSolver fieldSolver = new MetadataDeobfuscator.FieldSolver(buffer, chain, dwords);
                int[] assignment = fieldSolver.Solve();
                version = fieldSolver.Version;
                MetadataDeobfuscator.WriteHeader(buffer, assignment, chain, dwords, version);
                headerRebuilt = true;
            }
            else
            {
                version = (int)MetadataDeobfuscator.U32(buffer, 4);
                if (version != 27 && version != 29 && version != 31)
                {
                    DefaultInterpolatedStringHandler defaultInterpolatedStringHandler = new DefaultInterpolatedStringHandler(29, 1);
                    defaultInterpolatedStringHandler.AppendLiteral("unsupported metadata version ");
                    defaultInterpolatedStringHandler.AppendFormatted<int>(version);
                    throw new MetadataDeobfuscationException(defaultInterpolatedStringHandler.ToStringAndClear());
                }
            }
            int moduleNameIndex;
            int repaired = MetadataDeobfuscator.RepairModuleTypeDefs(buffer, out moduleNameIndex);
            return new DeobfuscationResult(buffer, headerRebuilt, repaired, moduleNameIndex, version);
        }

        private static int[][] SolveTiling(uint[] dwords, long fileSize)
        {
            Dictionary<uint, List<int>> byValue = new Dictionary<uint, List<int>>();
            for (int i = 0; i < 64; i++)
            {
                List<int> list;
                if (!byValue.TryGetValue(dwords[i], out list))
                {
                    list = (byValue[dwords[i]] = new List<int>());
                }
                list.Add(i);
            }
            List<int> starts;
            if (!byValue.TryGetValue(256U, out starts))
            {
                return null;
            }
            foreach (int start in starts)
            {
                bool[] used = new bool[64];
                used[start] = true;
                List<int> chain = new List<int> { start };
                if (MetadataDeobfuscator.Extend(256L, used, chain, dwords, byValue, fileSize))
                {
                    int[][] result = new int[31][];
                    for (int p = 0; p < 31; p++)
                    {
                        result[p] = new int[]
                        {
                            chain[p * 2],
                            chain[p * 2 + 1]
                        };
                    }
                    return result;
                }
            }
            return null;
        }

        private static bool Extend(long cur, bool[] used, List<int> chain, uint[] dwords, Dictionary<uint, List<int>> byValue, long fileSize)
        {
            int pair = chain.Count / 2;
            if (pair == 31)
            {
                return cur == fileSize;
            }
            for (int ci = 0; ci < 64; ci++)
            {
                if (!used[ci])
                {
                    long next = cur + (long)((ulong)dwords[ci]);
                    if (next <= fileSize)
                    {
                        List<int> offsets;
                        if (pair == 30)
                        {
                            if (next == fileSize)
                            {
                                used[ci] = true;
                                chain.Add(ci);
                                if (MetadataDeobfuscator.Extend(next, used, chain, dwords, byValue, fileSize))
                                {
                                    return true;
                                }
                                chain.RemoveAt(chain.Count - 1);
                                used[ci] = false;
                            }
                        }
                        else
                        {
                            // newer builds pad some tables (e.g. to 8 bytes), so the next section may start a few bytes later
                            for (int gap = 0; gap < SectionPadding; gap++)
                            {
                                long nextOffset = next + gap;
                                if (nextOffset > fileSize || !byValue.TryGetValue((uint)nextOffset, out offsets))
                                {
                                    continue;
                                }
                                foreach (int oi in offsets)
                                {
                                    if (!used[oi] && oi != ci)
                                    {
                                        used[ci] = true;
                                        used[oi] = true;
                                        chain.Add(ci);
                                        chain.Add(oi);
                                        if (MetadataDeobfuscator.Extend(nextOffset, used, chain, dwords, byValue, fileSize))
                                        {
                                            return true;
                                        }
                                        chain.RemoveRange(chain.Count - 2, 2);
                                        used[ci] = false;
                                        used[oi] = false;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            return false;
        }

        private static void WriteHeader(byte[] buffer, int[] assignment, int[][] chain, uint[] dwords, int version)
        {
            uint[] header = new uint[64];
            header[0] = 4205910959U;
            header[1] = (uint)version;
            for (int field = 0; field < 31; field++)
            {
                int pair = assignment[field];
                header[2 + field * 2] = dwords[chain[pair][0]];
                header[3 + field * 2] = dwords[chain[pair][1]];
            }
            for (int i = 0; i < 64; i++)
            {
                MetadataDeobfuscator.WriteU32(buffer, i * 4, header[i]);
            }
        }

        private static int RepairModuleTypeDefs(byte[] buffer, out int moduleNameIndex)
        {
            int stringOffset = (int)MetadataDeobfuscator.U32(buffer, 24);
            int stringSize = (int)MetadataDeobfuscator.U32(buffer, 28);
            int typeDefOffset = (int)MetadataDeobfuscator.U32(buffer, 160);
            int imageOffset = (int)MetadataDeobfuscator.U32(buffer, 168);
            int imageSize = (int)MetadataDeobfuscator.U32(buffer, 172);
            moduleNameIndex = MetadataDeobfuscator.IndexOf(buffer, MetadataDeobfuscator.ModuleName, stringOffset, stringSize);
            if (moduleNameIndex < 0)
            {
                throw new MetadataDeobfuscationException("'<Module>' is missing from the string table");
            }
            moduleNameIndex -= stringOffset;
            int repaired = 0;
            for (int i = 0; i < imageSize / 40; i++)
            {
                int typeStart = MetadataDeobfuscator.I32(buffer, imageOffset + i * 40 + 8);
                if (typeStart >= 0)
                {
                    int entry = typeDefOffset + typeStart * 88;
                    if (MetadataDeobfuscator.U32(buffer, entry) != (uint)moduleNameIndex || MetadataDeobfuscator.I32(buffer, entry + 24) != -1)
                    {
                        MetadataDeobfuscator.WriteU32(buffer, entry, (uint)moduleNameIndex);
                        MetadataDeobfuscator.WriteU32(buffer, entry + 24, uint.MaxValue);
                        repaired++;
                    }
                }
            }
            return repaired;
        }

        private static int IndexOf(byte[] haystack, byte[] needle, int start, int length)
        {
            int end = Math.Min(haystack.Length, start + length) - needle.Length;
            for (int i = Math.Max(0, start); i <= end; i++)
            {
                bool found = true;
                for (int j = 0; j < needle.Length; j++)
                {
                    if (haystack[i + j] != needle[j])
                    {
                        found = false;
                        break;
                    }
                }
                if (found)
                {
                    return i;
                }
            }
            return -1;
        }

        private static uint U32(byte[] d, int o)
        {
            return (uint)((int)d[o] | ((int)d[o + 1] << 8) | ((int)d[o + 2] << 16) | ((int)d[o + 3] << 24));
        }

        private static int I32(byte[] d, int o)
        {
            return (int)MetadataDeobfuscator.U32(d, o);
        }

        private static int U16(byte[] d, int o)
        {
            return (int)d[o] | ((int)d[o + 1] << 8);
        }

        private static void WriteU32(byte[] d, int o, uint v)
        {
            d[o] = (byte)v;
            d[o + 1] = (byte)(v >> 8);
            d[o + 2] = (byte)(v >> 16);
            d[o + 3] = (byte)(v >> 24);
        }

        public const uint Sanity = 4205910959U;

        public const int VersionV27 = 27;

        public const int VersionV29 = 29;

        private static readonly int[] TokenKinds = new int[]
        {
            1, 2, 4, 6, 8, 14, 20, 23, 27, 32,
            35, 43
        };

        private const int HeaderSize = 256;

        private const int SectionPadding = 16;

        private const int HeaderDwords = 64;

        private const int PairCount = 31;

        private const int BlobPadding = 15;

        private const int TypeDefSize = 88;

        private const int ImageSize = 40;

        private const int AssemblySize = 64;

        private const int FStringLiteral = 0;

        private const int FStringLiteralData = 1;

        private const int FString = 2;

        private const int FEvents = 3;

        private const int FProperties = 4;

        private const int FMethods = 5;

        private const int FParameterDefaultValues = 6;

        private const int FFieldDefaultValues = 7;

        private const int FDefaultValueData = 8;

        private const int FFieldMarshaledSizes = 9;

        private const int FParameters = 10;

        private const int FFields = 11;

        private const int FGenericParameters = 12;

        private const int FGenericParameterConstraints = 13;

        private const int FGenericContainers = 14;

        private const int FNestedTypes = 15;

        private const int FInterfaces = 16;

        private const int FVtableMethods = 17;

        private const int FInterfaceOffsets = 18;

        private const int FTypeDefinitions = 19;

        private const int FImages = 20;

        private const int FAssemblies = 21;

        private const int FFieldRefs = 22;

        private const int FReferencedAssemblies = 23;

        private const int FAttributesInfo = 24;

        private const int FAttributeTypes = 25;

        private const int FAttributeData = 24;

        private const int FAttributeDataRange = 25;

        private const int FUnresolvedTypes = 26;

        private const int FUnresolvedRanges = 27;

        private const int FWinrtTypeNames = 28;

        private const int FWinrtStrings = 29;

        private const int FExportedTypeDefinitions = 30;

        private static readonly byte[] ModuleName = Encoding.ASCII.GetBytes("<Module>\0");

        private sealed class FieldSolver
        {
            public FieldSolver(byte[] data, int[][] chain, uint[] dwords)
            {
                this._d = data;
                this._chain = chain;
                this._dwords = dwords;
                for (int p = 0; p < 31; p++)
                {
                    this._offset[p] = (int)dwords[chain[p][0]];
                    this._size[p] = (int)dwords[chain[p][1]];
                    this._free.Add(p);
                    this._assignment[p] = -1;
                }
            }

            private void Take(int field, int pair, string label)
            {
                if (pair < 0 || !this._free.Remove(pair))
                {
                    throw new MetadataDeobfuscationException("failed to identify the " + label + " table");
                }
                this._assignment[field] = pair;
            }

            private void TakeExact(int field, long bytes, string label)
            {
                List<int> hits = this._free.Where((int p) => (long)this._size[p] == bytes).ToList<int>();
                if (hits.Count != 1)
                {
                    DefaultInterpolatedStringHandler defaultInterpolatedStringHandler = new DefaultInterpolatedStringHandler(45, 3);
                    defaultInterpolatedStringHandler.AppendLiteral("expected exactly one ");
                    defaultInterpolatedStringHandler.AppendFormatted(label);
                    defaultInterpolatedStringHandler.AppendLiteral(" table of ");
                    defaultInterpolatedStringHandler.AppendFormatted<long>(bytes);
                    defaultInterpolatedStringHandler.AppendLiteral(" bytes, found ");
                    defaultInterpolatedStringHandler.AppendFormatted<int>(hits.Count);
                    throw new MetadataDeobfuscationException(defaultInterpolatedStringHandler.ToStringAndClear());
                }
                this.Take(field, hits[0], label);
            }

            private int Read(int pair, int index, int stride, int fieldOffset)
            {
                return MetadataDeobfuscator.I32(this._d, this._offset[pair] + index * stride + fieldOffset);
            }

            public int Version { get; private set; } = 27;

            public int[] Solve()
            {
                int images;
                int assemblies;
                this.AnchorImagesAndAssemblies(out images, out assemblies);
                int typeDefs = this.AnchorTypeDefinitions(images);
                int genericContainerLimit;
                this.ResolveFromTypeDefCounts(typeDefs, out genericContainerLimit);
                this.ResolveDerivedCounts(images, assemblies);
                this.ResolveStringTable(typeDefs);
                this.ResolveGenerics(genericContainerLimit);
                this.ResolveStringLiterals();
                this.ResolveAttributesAndTail();
                if (this._free.Count != 0)
                {
                    DefaultInterpolatedStringHandler defaultInterpolatedStringHandler = new DefaultInterpolatedStringHandler(28, 1);
                    defaultInterpolatedStringHandler.AppendFormatted<int>(this._free.Count);
                    defaultInterpolatedStringHandler.AppendLiteral(" tables were left unassigned");
                    throw new MetadataDeobfuscationException(defaultInterpolatedStringHandler.ToStringAndClear());
                }
                return this._assignment;
            }

            private List<(int PairA, int PairB)> AttributeCandidatesV27()
            {
                List<(int PairA, int PairB)> result = new List<(int, int)>();

                foreach (int p in this._free.Where(q => this._size[q] > 0 && this._size[q] % 12 == 0).ToList())
                {
                    long total = 0L;
                    for (int i = 0; i < this._size[p] / 12; i++)
                    {
                        total += (long)this.Read(p, i, 12, 8);
                    }

                    foreach (int q2 in this._free.Where(q => q != p && (long)this._size[q] == total * 4L))
                    {
                        result.Add((p, q2));
                    }
                }

                return result;
            }

            private List<(int PairA, int PairB)> AttributeCandidatesV29()
            {
                List<(int PairA, int PairB)> result = new List<(int, int)>();

                foreach (int p in this._free.Where(q => this._size[q] > 0 && this._size[q] % 8 == 0).ToList())
                {
                    int count = this._size[p] / 8;
                    bool ok = this.Read(p, 0, 8, 4) == 0;
                    int last = 0;
                    int i = 0;
                    while (i < count && ok)
                    {
                        int start = this.Read(p, i, 8, 4);
                        if (start < last || Array.IndexOf(MetadataDeobfuscator.TokenKinds, (this.Read(p, i, 8, 0) >> 24) & 255) < 0)
                        {
                            ok = false;
                        }
                        last = start;
                        i++;
                    }

                    if (ok)
                    {
                        var candidates =
                            from q in this._free.Where(q => q != p && this._size[q] >= last)
                            orderby this._size[q]
                            select q;

                        foreach (int q2 in candidates)
                        {
                            result.Add((q2, p));
                        }
                    }
                }

                return result;
            }

            private void ResolveAttributesAndTail()
            {
                HashSet<int> freeSnapshot = new HashSet<int>(this._free);
                int[] assignSnapshot = (int[])this._assignment.Clone();
                foreach (ValueTuple<int, ValueTuple<int, int>, ValueTuple<string, string>, List<ValueTuple<int, int>>> attempt in new ValueTuple<int, ValueTuple<int, int>, ValueTuple<string, string>, List<ValueTuple<int, int>>>[]
                {
                    new ValueTuple<int, ValueTuple<int, int>, ValueTuple<string, string>, List<ValueTuple<int, int>>>(27, new ValueTuple<int, int>(24, 25), new ValueTuple<string, string>("attributesInfo", "attributeTypes"), this.AttributeCandidatesV27()),
                    new ValueTuple<int, ValueTuple<int, int>, ValueTuple<string, string>, List<ValueTuple<int, int>>>(29, new ValueTuple<int, int>(24, 25), new ValueTuple<string, string>("attributeData", "attributeDataRange"), this.AttributeCandidatesV29())
                })
                {
                    foreach (ValueTuple<int, int> candidate in attempt.Item4)
                    {
                        this._free.Clear();
                        foreach (int f in freeSnapshot)
                        {
                            this._free.Add(f);
                        }
                        Array.Copy(assignSnapshot, this._assignment, this._assignment.Length);
                        try
                        {
                            this.Take(attempt.Item2.Item1, candidate.Item1, attempt.Item3.Item1);
                            this.Take(attempt.Item2.Item2, candidate.Item2, attempt.Item3.Item2);
                            this.FinishTail();
                        }
                        catch (MetadataDeobfuscationException)
                        {
                            continue;
                        }
                        this.Version = (attempt.Item1 == 29 && this._methodStride == 36) ? 31 : attempt.Item1;
                        return;
                    }
                }
                this._free.Clear();
                foreach (int f2 in freeSnapshot)
                {
                    this._free.Add(f2);
                }
                Array.Copy(assignSnapshot, this._assignment, this._assignment.Length);
                throw new MetadataDeobfuscationException("could not locate the custom attribute tables (neither the v27 nor the v29 layout matched)");
            }

            private void FinishTail()
            {
                this.ResolveUnresolvedVirtualCalls();
                this.ResolveWinrt();
                this.ResolveTail();
            }

            private void AnchorImagesAndAssemblies(out int images, out int assemblies)
            {
                foreach (int pi in this._free.Where(p => this._size[p] > 0 && this._size[p] % 40 == 0).ToList())
                {
                    int count = this._size[pi] / 40;

                    foreach (int pa in this._free.Where(p => p != pi && this._size[p] == count * 64).ToList())
                    {
                        bool ok = true;
                        int i = 0;
                        while (i < count && ok)
                        {
                            if (this.Read(pi, i, 40, 4) != i || this.Read(pa, i, 64, 0) != i)
                            {
                                ok = false;
                            }
                            i++;
                        }
                        if (ok)
                        {
                            images = pi;
                            assemblies = pa;
                            this.Take(20, pi, "images");
                            this.Take(21, pa, "assemblies");
                            return;
                        }
                    }
                }
                throw new MetadataDeobfuscationException("could not anchor the images/assemblies tables");
            }

            private int AnchorTypeDefinitions(int images)
            {
                int count = this._size[this._assignment[20]] / 40;
                List<ValueTuple<int, int>> spans = new List<ValueTuple<int, int>>();
                for (int i = 0; i < count; i++)
                {
                    int start = this.Read(this._assignment[20], i, 40, 8);
                    spans.Add(new ValueTuple<int, int>(start, start + this.Read(this._assignment[20], i, 40, 12)));
                }

                spans.Sort((ValueTuple<int, int> a, ValueTuple<int, int> b) => a.Item1.CompareTo(b.Item1));

                foreach (int p in this._free.Where((int q) => this._size[q] > 0 && this._size[q] % 88 == 0).ToList<int>())
                {
                    int total = this._size[p] / 88;
                    int cursor = 0;
                    bool ok = true;
                    foreach (ValueTuple<int, int> valueTuple in spans)
                    {
                        int start2 = valueTuple.Item1;
                        int end = valueTuple.Item2;
                        if (start2 != cursor || end > total)
                        {
                            ok = false;
                            break;
                        }
                        cursor = end;
                    }
                    if (ok && cursor == total)
                    {
                        this.Take(19, p, "typeDefinitions");
                        return p;
                    }
                }
                throw new MetadataDeobfuscationException("could not anchor the typeDefinitions table");
            }

            private void ResolveFromTypeDefCounts(int typeDefs, out int genericContainerLimit)
            {
                long[] total = new long[8];
                int count = this._size[typeDefs] / 88;
                for (int i = 0; i < count; i++)
                {
                    int entry = this._offset[typeDefs] + i * 88 + 64;
                    for (int j = 0; j < 8; j++)
                    {
                        total[j] += (long)MetadataDeobfuscator.U16(this._d, entry + j * 2);
                    }
                }
                // v27/v29 methods are 32 bytes each, v31 grew them to 36 (added returnParameterToken)
                if (this._free.Any(p => (long)this._size[p] == total[0] * 32L))
                    this._methodStride = 32;
                else if (this._free.Any(p => (long)this._size[p] == total[0] * 36L))
                    this._methodStride = 36;
                this.TakeExact(5, total[0] * this._methodStride, "methods");
                this.TakeExact(4, total[1] * 20L, "properties");
                this.TakeExact(11, total[2] * 12L, "fields");
                this.TakeExact(3, total[3] * 24L, "events");
                this.TakeExact(15, total[4] * 4L, "nestedTypes");
                this.TakeExact(17, total[5] * 4L, "vtableMethods");
                this.TakeExact(16, total[6] * 4L, "interfaces");
                this.TakeExact(18, total[7] * 8L, "interfaceOffsets");
                int methods = this._assignment[5];
                long parameters = 0L;
                genericContainerLimit = 0;
                int gcField = this._methodStride == 36 ? 20 : 16;
                int pcField = this._methodStride == 36 ? 34 : 30;
                for (int k = 0; k < this._size[methods] / this._methodStride; k++)
                {
                    int entry2 = this._offset[methods] + k * this._methodStride;
                    genericContainerLimit = Math.Max(genericContainerLimit, MetadataDeobfuscator.I32(this._d, entry2 + gcField) + 1);
                    parameters += (long)MetadataDeobfuscator.U16(this._d, entry2 + pcField);
                }
                this.TakeExact(10, parameters * 12L, "parameters");
            }

            private void ResolveDerivedCounts(int images, int assemblies)
            {
                long exported = 0L;
                for (int i = 0; i < this._size[this._assignment[20]] / 40; i++)
                {
                    exported += (long)this.Read(this._assignment[20], i, 40, 20);
                }
                this.TakeExact(30, exported * 4L, "exportedTypeDefinitions");
                long referenced = 0L;
                for (int j = 0; j < this._size[this._assignment[21]] / 64; j++)
                {
                    referenced += (long)this.Read(this._assignment[21], j, 64, 12);
                }
                this.TakeExact(23, referenced * 4L, "referencedAssemblies");
            }

            private void ResolveStringTable(int typeDefs)
            {
                int count = this._size[typeDefs] / 88;
                foreach (int p in this._free.ToList<int>())
                {
                    if (this._size[p] != 0 && MetadataDeobfuscator.IndexOf(this._d, MetadataDeobfuscator.ModuleName, this._offset[p], this._size[p]) >= 0)
                    {
                        bool ok = true;
                        int i = 0;
                        while (i < count && ok)
                        {
                            int entry = this._offset[typeDefs] + i * 88;
                            if (MetadataDeobfuscator.U32(this._d, entry) >= (uint)this._size[p] || MetadataDeobfuscator.U32(this._d, entry + 4) >= (uint)this._size[p])
                            {
                                ok = false;
                            }
                            i++;
                        }
                        if (ok)
                        {
                            this.Take(2, p, "string");
                            return;
                        }
                    }
                }
                throw new MetadataDeobfuscationException("could not locate the string table");
            }

            private void ResolveGenerics(int genericContainerLimit)
            {
                using (List<int>.Enumerator enumerator = this._free.Where((int p) => this._size[p] > 0 && this._size[p] % 16 == 0).ToList<int>().GetEnumerator())
                {
                    while (enumerator.MoveNext())
                    {
                        int pgc = enumerator.Current;
                        int count = this._size[pgc] / 16;
                        if (count >= genericContainerLimit)
                        {
                            long argc = 0L;
                            bool ok = true;
                            int i = 0;
                            while (i < count && ok)
                            {
                                int entry = this._offset[pgc] + i * 16;
                                if (MetadataDeobfuscator.U32(this._d, entry + 8) > 1U)
                                {
                                    ok = false;
                                }
                                else
                                {
                                    argc += (long)MetadataDeobfuscator.I32(this._d, entry + 4);
                                }
                                i++;
                            }
                            if (ok)
                            {
                                List<int> hits = this._free.Where((int p) => p != pgc && (long)this._size[p] == argc * 16L).ToList<int>();
                                if (hits.Count == 1)
                                {
                                    this.Take(14, pgc, "genericContainers");
                                    this.Take(12, hits[0], "genericParameters");
                                    long constraints = 0L;
                                    int gp = this._assignment[12];
                                    for (int j = 0; j < this._size[gp] / 16; j++)
                                    {
                                        constraints += (long)MetadataDeobfuscator.U16(this._d, this._offset[gp] + j * 16 + 10);
                                    }
                                    this.TakeExact(13, constraints * 4L, "genericParameterConstraints");
                                    return;
                                }
                            }
                        }
                    }
                }
                throw new MetadataDeobfuscationException("could not locate the genericContainers/genericParameters tables");
            }

            private void ResolveStringLiterals()
            {
                using (List<int>.Enumerator enumerator = this._free.Where((int q) => this._size[q] > 0 && this._size[q] % 8 == 0).ToList<int>().GetEnumerator())
                {
                    while (enumerator.MoveNext())
                    {
                        int p = enumerator.Current;
                        int count = this._size[p] / 8;
                        long total = 0L;
                        for (int i = 0; i < count; i++)
                        {
                            total += (long)((ulong)MetadataDeobfuscator.U32(this._d, this._offset[p] + i * 8));
                        }
                        List<int> hits = (from q in this._free
                                          where q != p && (long)this._size[q] >= total && (long)this._size[q] <= total + 15L
                                          orderby this._size[q]
                                          select q).ToList<int>();
                        if (hits.Count != 0 && (hits.Count <= 1 || this._size[hits[0]] != this._size[hits[1]]))
                        {
                            int blob = hits[0];
                            bool ok = true;
                            int j = 0;
                            while (j < count && ok)
                            {
                                int entry = this._offset[p] + j * 8;
                                if ((ulong)MetadataDeobfuscator.U32(this._d, entry + 4) + (ulong)MetadataDeobfuscator.U32(this._d, entry) > (ulong)((long)this._size[blob]))
                                {
                                    ok = false;
                                }
                                j++;
                            }
                            if (ok)
                            {
                                this.Take(0, p, "stringLiteral");
                                this.Take(1, blob, "stringLiteralData");
                                return;
                            }
                        }
                    }
                }
                throw new MetadataDeobfuscationException("could not locate the stringLiteral/stringLiteralData tables");
            }

            private void ResolveUnresolvedVirtualCalls()
            {
                using (List<int>.Enumerator enumerator = this._free.Where((int q) => this._size[q] > 0 && this._size[q] % 8 == 0).ToList<int>().GetEnumerator())
                {
                    while (enumerator.MoveNext())
                    {
                        int p = enumerator.Current;
                        long total = 0L;
                        for (int i = 0; i < this._size[p] / 8; i++)
                        {
                            total += (long)this.Read(p, i, 8, 4);
                        }
                        List<int> hits = this._free.Where((int q) => q != p && (long)this._size[q] == total * 4L).ToList<int>();
                        if (hits.Count == 1)
                        {
                            this.Take(27, p, "unresolvedVirtualCallParameterRanges");
                            this.Take(26, hits[0], "unresolvedVirtualCallParameterTypes");
                            return;
                        }
                    }
                }
                throw new MetadataDeobfuscationException("could not locate the unresolvedVirtualCallParameter tables");
            }

            private void ResolveWinrt()
            {
                List<int> empty = this._free.Where((int p) => this._size[p] == 0).ToList<int>();
                if (empty.Count < 2)
                {
                    DefaultInterpolatedStringHandler defaultInterpolatedStringHandler = new DefaultInterpolatedStringHandler(48, 1);
                    defaultInterpolatedStringHandler.AppendLiteral("expected two empty windowsRuntime tables, found ");
                    defaultInterpolatedStringHandler.AppendFormatted<int>(empty.Count);
                    throw new MetadataDeobfuscationException(defaultInterpolatedStringHandler.ToStringAndClear());
                }
                this.Take(28, empty[0], "windowsRuntimeTypeNames");
                this.Take(29, empty[1], "windowsRuntimeStrings");
            }

            private void ResolveTail()
            {
                int fieldCount = this._size[this._assignment[11]] / 12;
                int parameterCount = this._size[this._assignment[10]] / 12;
                int[] rest = this._free.OrderBy((int p) => p).ToArray<int>();
                if (rest.Length != 5)
                {
                    DefaultInterpolatedStringHandler defaultInterpolatedStringHandler = new DefaultInterpolatedStringHandler(35, 1);
                    defaultInterpolatedStringHandler.AppendLiteral("expected 5 remaining tables, found ");
                    defaultInterpolatedStringHandler.AppendFormatted<int>(rest.Length);
                    throw new MetadataDeobfuscationException(defaultInterpolatedStringHandler.ToStringAndClear());
                }
                List<int[]> matches = new List<int[]>();
                foreach (int[] candidate in MetadataDeobfuscator.FieldSolver.Permutations(rest))
                {
                    if (this.IsValidTail(candidate, fieldCount, parameterCount))
                    {
                        matches.Add((int[])candidate.Clone());
                    }
                }
                if (matches.Count != 1)
                {
                    DefaultInterpolatedStringHandler defaultInterpolatedStringHandler2 = new DefaultInterpolatedStringHandler(59, 1);
                    defaultInterpolatedStringHandler2.AppendLiteral("the default-value tables are ambiguous (");
                    defaultInterpolatedStringHandler2.AppendFormatted<int>(matches.Count);
                    defaultInterpolatedStringHandler2.AppendLiteral(" valid assignments)");
                    throw new MetadataDeobfuscationException(defaultInterpolatedStringHandler2.ToStringAndClear());
                }
                int[] i = matches[0];
                this.Take(6, i[0], "parameterDefaultValues");
                this.Take(7, i[1], "fieldDefaultValues");
                this.Take(9, i[2], "fieldMarshaledSizes");
                this.Take(22, i[3], "fieldRefs");
                this.Take(8, i[4], "fieldAndParameterDefaultValueData");
            }

            private bool IsValidTail(int[] c, int fieldCount, int parameterCount)
            {
                int pdv = c[0];
                int fdv = c[1];
                int fms = c[2];
                int refs = c[3];
                int blob = c[4];
                if (this._size[refs] % 8 != 0)
                {
                    return false;
                }
                if (this._size[pdv] % 12 != 0 || this._size[fdv] % 12 != 0 || this._size[fms] % 12 != 0)
                {
                    return false;
                }
                if (!this.IndexColumnFits(pdv, parameterCount) || !this.IndexColumnFits(fdv, fieldCount) || !this.IndexColumnFits(fms, fieldCount))
                {
                    return false;
                }
                int blobSize = this._size[blob];
                if (!this.DataColumnFits(pdv, blobSize) || !this.DataColumnFits(fdv, blobSize))
                {
                    return false;
                }
                for (int i = 0; i < this._size[fms] / 12; i++)
                {
                    int v = this.Read(fms, i, 12, 8);
                    if (v < 0 || v >= 65536)
                    {
                        return false;
                    }
                }
                return true;
            }

            private bool IndexColumnFits(int pair, int limit)
            {
                int previous = -1;
                for (int i = 0; i < this._size[pair] / 12; i++)
                {
                    int v = this.Read(pair, i, 12, 0);
                    if (v < 0 || v >= limit || v < previous)
                    {
                        return false;
                    }
                    previous = v;
                }
                return true;
            }

            private bool DataColumnFits(int pair, int blobSize)
            {
                for (int i = 0; i < this._size[pair] / 12; i++)
                {
                    int v = this.Read(pair, i, 12, 8);
                    if (v != -1 && (v < 0 || v >= blobSize))
                    {
                        return false;
                    }
                }
                return true;
            }

            private static IEnumerable<int[]> Permutations(int[] source)
            {
                return MetadataDeobfuscator.FieldSolver.Permute((int[])source.Clone(), 0);
            }

            private static IEnumerable<int[]> Permute(int[] items, int start)
            {
                if (start == items.Length - 1)
                {
                    yield return items;
                    yield break;
                }

                for (int i = start; i < items.Length; i++)
                {
                    Swap(items, start, i);

                    foreach (int[] permutation in Permute(items, start + 1))
                    {
                        yield return permutation;
                    }

                    Swap(items, start, i);
                }
            }

            private static void Swap(int[] array, int i, int j)
            {
                int temp = array[i];
                array[i] = array[j];
                array[j] = temp;
            }

            private int _methodStride = 32;

            private readonly byte[] _d;

            private readonly int[][] _chain;

            private readonly uint[] _dwords;

            private readonly int[] _offset = new int[31];

            private readonly int[] _size = new int[31];

            private readonly int[] _assignment = new int[31];

            private readonly HashSet<int> _free = new HashSet<int>();
        }
    }
}
