// Copyright (c) Sébastien Ros. Licensed under the MIT license.

using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;

namespace System.Text.Yaml
{
    public sealed partial class YamlDocument
    {
        // M5b, merge keys (yaml.org/type/merge), opt-in through
        // ResolveMergeKeys. A document whose mappings have a plain '<<' key is written again with each such mapping merged,
        // and that text is what the DOM and the serializer read. In a merged mapping:
        // - merged entries sit at the position of '<<', in the order of their sources;
        // - the mapping's own keys win wherever they appear: an own key before '<<' keeps its place and value, and an
        //   own key after it puts its value at the merged key's place;
        // - an earlier source wins over a later one; a source's own merges apply first.
        // A copy of an aliased mapping's entries writes no anchors (the original keeps them); an inline source, written
        // only here, keeps its anchors. Copied nodes count against MaxAliasExpansion.

        private static ReadOnlySpan<byte> MergeKey => "<<"u8;

        /// <summary>
        /// When <paramref name="options"/> resolves merge keys and the document has one, returns the document read from
        /// its merged text and disposes <paramref name="document"/>; otherwise returns it as is.
        /// </summary>
        internal static YamlDocument ApplyMergeKeys(YamlDocument document, YamlDocumentOptions options)
        {
            if (!options.ResolveMergeKeys || !document.HasAnyMergeKey())
            {
                return document;
            }

            // If writing or parsing the merged text throws, the caller still owns the first document's buffers: it is
            // disposed only once the merged one exists.
            // The merged text is the document's own array, not a pooled one, so the result needs no disposal.
            byte[] merged = document.WriteMerged(options.DuplicateKeyHandling);
            YamlDocument result = ParseUnrented(merged, options.GetReaderOptions(), options.DuplicateKeyHandling, maxAliasExpansion: options.MaxAliasExpansion);
            document.Dispose();
            return result;
        }

        /// <summary>
        /// The merged text of <paramref name="utf8Yaml"/> when it has a merge key, or null (the serializer's pre-pass,
        /// for <c>YamlSerializerOptions.ResolveMergeKeys</c>). The parse keeps repeated keys: the serializer judges them
        /// per consumer, so the rewrite must not make its <c>Error</c> a whole-document check. Only a key repeated inside
        /// one merge source is judged here, with <paramref name="mergeSourceHandling"/>.
        /// </summary>
        internal static PooledByteBufferWriter? RewriteMergeKeysToBuffer(ReadOnlySpan<byte> utf8Yaml, YamlDocumentOptions options, YamlDuplicateKeyHandling mergeSourceHandling)
        {
            if (utf8Yaml.IndexOf(MergeKey) < 0)
            {
                return null;
            }

            options.ResolveMergeKeys = false;
            options.DuplicateKeyHandling = YamlDuplicateKeyHandling.LastWins;
            byte[] rentedInput = ArrayPool<byte>.Shared.Rent(utf8Yaml.Length);
            try
            {
                utf8Yaml.CopyTo(rentedInput);
                using YamlDocument document = Parse(rentedInput.AsMemory(0, utf8Yaml.Length), options);
                return document.HasAnyMergeKey() ? document.WriteMergedToBuffer(mergeSourceHandling) : null;
            }
            finally
            {
                rentedInput.AsSpan(0, utf8Yaml.Length).Clear();
                ArrayPool<byte>.Shared.Return(rentedInput);
            }
        }

        internal static byte[]? RewriteMergeKeys(ReadOnlyMemory<byte> utf8Yaml, YamlDocumentOptions options, YamlDuplicateKeyHandling mergeSourceHandling)
        {
            using PooledByteBufferWriter? buffer = RewriteMergeKeysToBuffer(utf8Yaml.Span, options, mergeSourceHandling);
            return buffer?.WrittenSpan.ToArray();
        }

        /// <summary>The merged text of the value on <paramref name="reader"/>'s next token when it has a merge key, or null.</summary>
        internal static byte[]? RewriteMergeKeysOfValue(Utf8YamlReader reader, YamlDuplicateKeyHandling mergeSourceHandling)
        {
            ReadOnlySequence<byte> sequence = reader.OriginalSequence;
            if ((sequence.IsEmpty ? reader.OriginalSpan : sequence.ToArray()).IndexOf(MergeKey) < 0)
            {
                return null;
            }

            YamlDocument document = ParseValue(ref reader, YamlDuplicateKeyHandling.LastWins);
            try
            {
                return document.HasAnyMergeKey() ? document.WriteMerged(mergeSourceHandling) : null;
            }
            finally
            {
                document.Dispose();
            }
        }

        private bool HasAnyMergeKey()
        {
            for (int i = 0; i < _parsedData.Length; i += DbRow.Size)
            {
                if (IsMergeKey(i))
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsMergeKey(int index)
        {
            DbRow row = _parsedData.Get(index);
            return row.TokenType == YamlTokenType.PropertyName && row.ScalarStyle == YamlScalarStyle.Plain &&
                row.SizeOrLength == 2 && _utf8Yaml.Span.Slice(row.Location, 2).SequenceEqual(MergeKey);
        }

        /// <summary>Whether the mapping at <paramref name="index"/> has a merge key among its own keys.</summary>
        private bool HasMergeKey(int index)
        {
            for (int i = index + DbRow.Size; _parsedData.Get(i).TokenType != YamlTokenType.EndObject;)
            {
                if (IsMergeKey(i))
                {
                    return true;
                }

                int value = ValueRowOf(i);
                i = value + SubtreeRows(value) * DbRow.Size;
            }

            return false;
        }

        private PooledByteBufferWriter WriteMergedToBuffer(YamlDuplicateKeyHandling mergeSourceHandling)
        {
            int initialCapacity = Math.Max(_utf8Yaml.Length, 1024);
            var buffer = new PooledByteBufferWriter(initialCapacity);
            try
            {
                using (var writer = new Utf8YamlWriter(buffer, new YamlWriterOptions { Style = YamlWriterStyle.Block, NewLine = "\n", MaxDepth = Math.Max(TraversalMaxDepth * 2, 64), SkipValidation = true }))
                {
                    var state = new YamlWriteState { RangeStart = 0, RangeEnd = _parsedData.Length, ResolveMerges = true, MergeSourceHandling = mergeSourceHandling };
                    WriteYamlRoot(0, writer, ref state);
                }

                return buffer;
            }
            catch
            {
                buffer.Dispose();
                throw;
            }
        }

        private byte[] WriteMerged(YamlDuplicateKeyHandling mergeSourceHandling)
        {
            using PooledByteBufferWriter buffer = WriteMergedToBuffer(mergeSourceHandling);
            return buffer.WrittenSpan.ToArray();
        }

        private readonly struct MergeEntry
        {
            internal MergeEntry(int keyRow, int valueRow, bool copy, bool suppressAnchors)
            {
                KeyRow = keyRow;
                ValueRow = valueRow;
                Copy = copy;
                SuppressAnchors = suppressAnchors;
            }

            internal int KeyRow { get; }

            // M5e: a collection key's rows sit between its name and its value (ValueRowOf).
            internal int ValueRow { get; }

            /// <summary>The entry comes from a merged source, not from the mapping's own keys.</summary>
            internal bool Copy { get; }

            internal bool SuppressAnchors { get; }
        }

        private readonly struct MergedEntriesCache
        {
            internal MergedEntriesCache(List<MergeEntry> entries, int mergeDepth)
            {
                Entries = entries;
                MergeDepth = mergeDepth;
            }

            internal List<MergeEntry> Entries { get; }

            internal int MergeDepth { get; }
        }

        private const int SmallMergeKeyLimit = 24;

        /// <summary>The entries of the mapping at <paramref name="index"/> after its merges, in the order they are written.</summary>
        private List<MergeEntry> GetMergedEntries(int index, ref YamlWriteState state) =>
            GetMergedEntries(index, ref state, cacheResult: _parsedData.Get(index).HasNodeInfo, out _);

        private List<MergeEntry> GetMergedEntries(int index, ref YamlWriteState state, bool cacheResult, out int mergeDepth)
        {
            if (state.MergedEntries is not null && state.MergedEntries.TryGetValue(index, out MergedEntriesCache cached))
            {
                CheckTraversalDepth(state.Depth + 1 + cached.MergeDepth);
                mergeDepth = cached.MergeDepth;
                return cached.Entries;
            }

            CheckTraversalDepth(++state.Depth);
            int maxChildDepth = -1;
            var entries = new List<MergeEntry>();
            Dictionary<string, int>? positions = HasComplexKeys ? new Dictionary<string, int>(StringComparer.Ordinal) : null;
            for (int i = index + DbRow.Size; _parsedData.Get(i).TokenType != YamlTokenType.EndObject;)
            {
                int value = ValueRowOf(i);
                if (IsMergeKey(i))
                {
                    DbRow valueRow = _parsedData.Get(value);
                    if (valueRow.TokenType == YamlTokenType.StartArray)
                    {
                        for (int j = value + DbRow.Size; _parsedData.Get(j).TokenType != YamlTokenType.EndArray; j += SubtreeRows(j) * DbRow.Size)
                        {
                            (int source, bool suppress) = GetMergeSource(j);
                            MergeSingleSource(source, suppress, entries, ref positions, ref state, ref maxChildDepth);
                        }
                    }
                    else if (valueRow.TokenType == YamlTokenType.Alias && _parsedData.Get(valueRow.SizeOrLength).TokenType == YamlTokenType.StartArray)
                    {
                        int target = valueRow.SizeOrLength;
                        for (int j = target + DbRow.Size; _parsedData.Get(j).TokenType != YamlTokenType.EndArray; j += SubtreeRows(j) * DbRow.Size)
                        {
                            (int source, _) = GetMergeSource(j);
                            MergeSingleSource(source, suppress: true, entries, ref positions, ref state, ref maxChildDepth);
                        }
                    }
                    else
                    {
                        (int source, bool suppress) = GetMergeSource(value);
                        MergeSingleSource(source, suppress, entries, ref positions, ref state, ref maxChildDepth);
                    }
                }
                else
                {
                    if (positions is null)
                    {
                        DbRow keyRow = _parsedData.Get(i);
                        if (!keyRow.HasComplexChildren && entries.Count < SmallMergeKeyLimit)
                        {
                            int position = FindFirstSimpleEntry(entries, _utf8Yaml.Span.Slice(keyRow.Location, keyRow.SizeOrLength));
                            if (position >= 0 && entries[position].Copy)
                            {
                                entries[position] = new MergeEntry(i, value, copy: false, suppressAnchors: false);
                            }
                            else
                            {
                                entries.Add(new MergeEntry(i, value, copy: false, suppressAnchors: false));
                            }

                            i = value + SubtreeRows(value) * DbRow.Size;
                            continue;
                        }

                        UpgradeMergePositions(entries, ref positions);
                    }

                    string name = MergeIndexKey(i);
                    if (positions!.TryGetValue(name, out int pos) && entries[pos].Copy)
                    {
                        // An own key after a merged one: its value takes the merged key's place.
                        entries[pos] = new MergeEntry(i, value, copy: false, suppressAnchors: false);
                    }
                    else
                    {
                        // A repeated own key stays repeated, for the duplicate-key rules to judge.
                        if (!positions.ContainsKey(name))
                        {
                            positions[name] = entries.Count;
                        }

                        entries.Add(new MergeEntry(i, value, copy: false, suppressAnchors: false));
                    }
                }

                i = value + SubtreeRows(value) * DbRow.Size;
            }

            state.Depth--;
            mergeDepth = maxChildDepth + 1;
            if (cacheResult)
            {
                (state.MergedEntries ??= new Dictionary<int, MergedEntriesCache>())[index] = new MergedEntriesCache(entries, mergeDepth);
            }
            return entries;
        }

        private void MergeSingleSource(
            int source,
            bool suppress,
            List<MergeEntry> entries,
            ref Dictionary<string, int>? positions,
            ref YamlWriteState state,
            ref int maxChildDepth)
        {
            List<MergeEntry> sourceEntries = GetMergedEntries(source, ref state, cacheResult: true, out int sourceDepth);
            if (sourceDepth > maxChildDepth)
            {
                maxChildDepth = sourceDepth;
            }

            if (sourceEntries.Count == 0)
            {
                CountMergeWork(1, ref state.Expanded);
                return;
            }

            if (positions is not null)
            {
                MergeSingleSourceWithDictionary(sourceEntries, 0, suppress, entries, positions, inSource: null, ref state);
                return;
            }

            // Bounded linear scan over raw UTF-8 key spans (no string or Dictionary allocations for normal mappings).
            Span<int> sourceKeyRows = stackalloc int[SmallMergeKeyLimit];
            Span<int> sourcePlaced = stackalloc int[SmallMergeKeyLimit];
            int sourceSeen = 0;
            ReadOnlySpan<byte> data = _utf8Yaml.Span;

            for (int k = 0; k < sourceEntries.Count; k++)
            {
                MergeEntry merged = sourceEntries[k];
                DbRow keyRow = _parsedData.Get(merged.KeyRow);
                if (keyRow.HasComplexChildren || entries.Count >= SmallMergeKeyLimit || sourceSeen >= SmallMergeKeyLimit)
                {
                    UpgradeMergePositions(entries, ref positions);
                    Dictionary<string, int> inSource = BuildInSourceMap(sourceKeyRows.Slice(0, sourceSeen), sourcePlaced.Slice(0, sourceSeen));
                    MergeSingleSourceWithDictionary(sourceEntries, k, suppress, entries, positions!, inSource, ref state);
                    return;
                }

                ReadOnlySpan<byte> keyBytes = data.Slice(keyRow.Location, keyRow.SizeOrLength);
                int inSourceIdx = FindSimpleKeyRow(sourceKeyRows.Slice(0, sourceSeen), keyBytes);
                if (inSourceIdx >= 0)
                {
                    ApplyDuplicateMergeSourceEntry(merged, sourcePlaced[inSourceIdx], suppress, entries, ref state);
                    continue;
                }

                int placed = -1;
                if (FindFirstSimpleEntry(entries, keyBytes) < 0)
                {
                    CountMergeCopy(merged.ValueRow, ref state.Expanded);
                    placed = entries.Count;
                    entries.Add(new MergeEntry(merged.KeyRow, merged.ValueRow, copy: true, suppress || merged.SuppressAnchors));
                }
                else
                {
                    CountMergeWork(1, ref state.Expanded);
                }

                sourceKeyRows[sourceSeen] = merged.KeyRow;
                sourcePlaced[sourceSeen++] = placed;
            }
        }

        private void MergeSingleSourceWithDictionary(
            List<MergeEntry> sourceEntries,
            int startIdx,
            bool suppress,
            List<MergeEntry> entries,
            Dictionary<string, int> positions,
            Dictionary<string, int>? inSource,
            ref YamlWriteState state)
        {
            // Dictionary path for large mappings (> 24 keys), escaped keys, or complex keys.
            inSource ??= new Dictionary<string, int>(StringComparer.Ordinal);
            for (int k = startIdx; k < sourceEntries.Count; k++)
            {
                MergeEntry merged = sourceEntries[k];
                string name = MergeIndexKey(merged.KeyRow);
                if (inSource.TryGetValue(name, out int placed))
                {
                    ApplyDuplicateMergeSourceEntry(merged, placed, suppress, entries, ref state);
                    continue;
                }

                if (!positions.ContainsKey(name))
                {
                    CountMergeCopy(merged.ValueRow, ref state.Expanded);
                    positions[name] = entries.Count;
                    inSource[name] = entries.Count;
                    entries.Add(new MergeEntry(merged.KeyRow, merged.ValueRow, copy: true, suppress || merged.SuppressAnchors));
                }
                else
                {
                    CountMergeWork(1, ref state.Expanded);
                    inSource[name] = -1;
                }
            }
        }

        private void ApplyDuplicateMergeSourceEntry(
            MergeEntry merged,
            int placed,
            bool suppress,
            List<MergeEntry> entries,
            ref YamlWriteState state)
        {
            if (state.MergeSourceHandling == YamlDuplicateKeyHandling.Error)
            {
                ThrowHelper.ThrowYamlException_DuplicatePropertyNotAllowed(KeyName(merged.KeyRow));
            }

            if (state.MergeSourceHandling == YamlDuplicateKeyHandling.LastWins && placed >= 0)
            {
                CountMergeCopy(merged.ValueRow, ref state.Expanded);
                entries[placed] = new MergeEntry(merged.KeyRow, merged.ValueRow, copy: true, suppress || merged.SuppressAnchors);
            }
            else
            {
                CountMergeWork(1, ref state.Expanded);
            }
        }

        private Dictionary<string, int> BuildInSourceMap(ReadOnlySpan<int> sourceKeyRows, ReadOnlySpan<int> sourcePlaced)
        {
            var inSource = new Dictionary<string, int>(sourceKeyRows.Length + 4, StringComparer.Ordinal);
            for (int s = 0; s < sourceKeyRows.Length; s++)
            {
                inSource[MergeIndexKey(sourceKeyRows[s])] = sourcePlaced[s];
            }

            return inSource;
        }

        private int FindSimpleKeyRow(ReadOnlySpan<int> keyRows, ReadOnlySpan<byte> keyBytes)
        {
            ReadOnlySpan<byte> data = _utf8Yaml.Span;
            for (int s = 0; s < keyRows.Length; s++)
            {
                DbRow seenRow = _parsedData.Get(keyRows[s]);
                if (seenRow.SizeOrLength == keyBytes.Length && data.Slice(seenRow.Location, seenRow.SizeOrLength).SequenceEqual(keyBytes))
                {
                    return s;
                }
            }

            return -1;
        }

        private int FindFirstSimpleEntry(List<MergeEntry> entries, ReadOnlySpan<byte> keyBytes)
        {
            ReadOnlySpan<byte> data = _utf8Yaml.Span;
            for (int k = 0; k < entries.Count; k++)
            {
                DbRow row = _parsedData.Get(entries[k].KeyRow);
                if (row.SizeOrLength == keyBytes.Length && data.Slice(row.Location, row.SizeOrLength).SequenceEqual(keyBytes))
                {
                    return k;
                }
            }

            return -1;
        }

        private void UpgradeMergePositions(List<MergeEntry> entries, ref Dictionary<string, int>? positions)
        {
            var map = new Dictionary<string, int>(entries.Count + 8, StringComparer.Ordinal);
            for (int k = 0; k < entries.Count; k++)
            {
                string existing = MergeIndexKey(entries[k].KeyRow);
                if (!map.ContainsKey(existing))
                {
                    map[existing] = k;
                }
            }
            positions = map;
        }

        /// <summary>
        /// M5e: the merge index's key for an entry. A scalar key by its decoded text, a collection key by its
        /// canonical form; the first character keeps the two kinds apart.
        /// </summary>
        private string MergeIndexKey(int keyRow) =>
            IsComplexKeyRow(keyRow) ? "c" + GetCanonicalKey(keyRow) : "s" + GetString(keyRow, YamlTokenType.PropertyName);

        private (int Source, bool SuppressAnchors) GetMergeSource(int index)
        {
            DbRow row = _parsedData.Get(index);
            bool alias = row.TokenType == YamlTokenType.Alias;
            if (alias)
            {
                if (IsRecursiveAlias(index))
                {
                    ThrowHelper.ThrowYamlException_RecursiveAliasExpansion(GetAliasName(index));
                }

                index = row.SizeOrLength;
                row = _parsedData.Get(index);
            }

            if (row.TokenType != YamlTokenType.StartObject)
            {
                ThrowHelper.ThrowYamlException_MergeValueNotAMapping();
            }

            return (index, alias);
        }

        private void CountMergeCopy(int valueRow, ref int expanded) =>
            CountMergeWork(1 + SubtreeRows(valueRow), ref expanded);

        private void CountMergeWork(int added, ref int expanded)
        {
            if (System.Threading.Interlocked.Add(ref expanded, added) > AliasExpansionLimit)
            {
                ThrowHelper.ThrowYamlException_AliasExpansionLimit(AliasExpansionLimit);
            }
        }

        private int WriteMergedObject(int index, Utf8YamlWriter writer, ref YamlWriteState state)
        {
            List<MergeEntry> entries = GetMergedEntries(index, ref state);
            writer.WriteStartObject();
            bool outerNoComments = state.NoComments;
            if (!outerNoComments)
            {
                WriteComments(index, CommentPlacement.Start, writer);
            }

            CheckTraversalDepth(++state.Depth);
            bool outer = state.SuppressAnchors;
            foreach (MergeEntry entry in entries)
            {
                state.SuppressAnchors = outer || entry.SuppressAnchors;

                // An entry copied from a merge source writes none of the source's comments.
                state.NoComments = outerNoComments || entry.Copy;
                if (!state.NoComments)
                {
                    WriteComments(entry.KeyRow, CommentPlacement.Leading, writer);
                }

                DbRow key = _parsedData.Get(entry.KeyRow);
                if ((key.ScalarFlags & DbRow.ComplexKeyFlag) != 0)
                {
                    // M5e: a collection key in a merged mapping is written back as one.
                    writer.WriteStartPropertyKey();
                    WriteYamlNode(entry.KeyRow + DbRow.Size, writer, ref state);
                    writer.WriteEndPropertyKey();
                    WriteMergedValue(entry, writer, ref state);
                    continue;
                }

                if (key.HasNodeInfo && _yaml!.TryGet(entry.KeyRow, out NodeInfo keyInfo))
                {
                    if (keyInfo.Anchor is not null && !state.SuppressAnchors)
                    {
                        writer.WriteAnchor(keyInfo.Anchor);
                    }

                    if (keyInfo.Tag is not null)
                    {
                        writer.WriteTag(keyInfo.Tag);
                    }
                }

                WritePropertyName(key, writer);
                WriteMergedValue(entry, writer, ref state);
            }

            state.SuppressAnchors = outer;
            state.NoComments = outerNoComments;
            state.Depth--;
            if (!outerNoComments)
            {
                WriteComments(index, CommentPlacement.End, writer);
            }

            writer.WriteEndObject();
            return index + SubtreeRows(index) * DbRow.Size;
        }

        private void WriteMergedValue(in MergeEntry entry, Utf8YamlWriter writer, ref YamlWriteState state)
        {
            if (!state.NoComments)
            {
                WriteComments(entry.KeyRow, CommentPlacement.AfterKey, writer);
            }

            WriteYamlNode(entry.ValueRow, writer, ref state);
            if (!state.NoComments)
            {
                WriteComments(entry.ValueRow, CommentPlacement.After, writer);
            }
        }
    }
}
