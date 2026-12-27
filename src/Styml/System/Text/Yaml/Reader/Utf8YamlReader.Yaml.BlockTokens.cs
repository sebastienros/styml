// Copyright (c) Sébastien Ros. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace System.Text.Yaml
{
    // The common tokens of a block collection, read in one step.
    //
    // The grammar (Utf8YamlReader.Yaml.Block.cs) passes a cursor, the result of the last scan and the node's properties
    // by reference through several methods, and every token pays for that whatever it is. Most tokens of a block document
    // need none of it: a plain key on its line, a plain or quoted scalar that ends with its line, the start of a nested
    // mapping or sequence, and the end of one. These methods read those from the reader's fields and their own locals.
    //
    // They are only a shorter way to a token the grammar would read. Each returns true with the state the grammar leaves
    // after that token, or false with the reader unchanged, and the grammar then reads it. Anything else is a false:
    // properties, aliases, flow collections, block scalars, comments, tabs, multi-line scalars, document markers, a
    // schema other than the default, every error, and a token that the end of the buffer leaves undecided, so they also
    // serve a reader over non-final data. A multi-segment sequence and CommentHandling.Allow are always read by the
    // grammar, which is what BlockTokenTests compares these methods with.
    public ref partial struct Utf8YamlReader
    {
        /// <summary>
        /// Reads the next token when it is a common one of the innermost open collection, a block collection at
        /// <paramref name="depth"/>, indented <paramref name="delta"/> more than the one around it. Returns false, having
        /// changed nothing, for any other token.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool YamlTryReadBlockToken(int depth, byte delta)
        {
            if (_readerOptions.Schema != YamlSchemaKind.Core || _yaml.Has(YamlParseFlags.ExplicitKeyPending))
            {
                return false;
            }

            if (!_inObject)
            {
                return YamlTryReadBlockEntry(depth, delta);
            }

            return _tokenType == YamlTokenType.PropertyName
                ? YamlTryReadBlockValue(depth)
                : YamlTryReadBlockKey(depth, delta);
        }

        /// <summary>In a block mapping, at its start or after a value: the next key, or the end of the mapping.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool YamlTryReadBlockKey(int depth, byte delta)
        {
            ReadOnlySpan<byte> buffer = _buffer;
            int pos = _consumed;
            if (_tokenType == YamlTokenType.StartObject && _yamlPendingKeyAtPlusOne == pos + 1)
            {
                // The first key was scanned to tell the mapping from a scalar.
                _yamlPendingKeyAtPlusOne = 0;
                YamlCommitBlockKey(buffer, pos, _yamlPendingKeyLength, _yamlPendingKeyColonPos, _lineNumber, _bytePositionInLine);
                return true;
            }

            if (!YamlTryGetNextContent(buffer, out pos, out long line, out long column))
            {
                return false;
            }

            int indent = _yaml.BlockIndent;
            if (column < indent)
            {
                YamlCommitBlockEnd(pos, line, column, depth, delta);
                return true;
            }

            byte b = buffer[pos];
            if (column > indent || !YamlReaderHelper.IsSafeBlockPlainStart(b) || (b == (byte)'.' && column == 0))
            {
                // Column 0 and '.': maybe the '...' marker.
                return false;
            }

            int colon = YamlFindBlockPlainEnd(buffer, pos, out bool isKey);
            if (colon < 0 || !isKey)
            {
                return false;
            }

            YamlCommitBlockKey(buffer, pos, YamlTrimBlanksEnd(buffer, pos, colon) - pos, colon, line, column);
            return true;
        }

        /// <summary>In a block mapping, after 'key:': the value.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool YamlTryReadBlockValue(int depth)
        {
            ReadOnlySpan<byte> buffer = _buffer;
            int pos = _consumed;
            if ((uint)pos >= (uint)buffer.Length)
            {
                return false;
            }

            long line = _lineNumber;
            byte b = buffer[pos];
            if (b == (byte)' ')
            {
                int start = YamlSkipSpaces(buffer, pos + 1);
                return YamlTryReadBlockScalar(buffer, start, line, _bytePositionInLine + (start - pos), depth, inSequence: false);
            }

            if (!YamlIsBreak(b) || !YamlTryFindNextLine(buffer, ref pos, ref line, out int column))
            {
                return false;
            }

            // The value starts on a later line: a nested mapping or sequence.
            int indent = _yaml.BlockIndent;
            b = buffer[pos];
            if (b == (byte)'-')
            {
                return column >= indent
                    && pos + 1 < buffer.Length
                    && YamlIsWhiteSpaceOrBreak(buffer[pos + 1])
                    && YamlTryStartBlockCollection(pos, line, column, depth, isObject: false, lineStart: true);
            }

            if (column <= indent || !YamlReaderHelper.IsSafeBlockPlainStart(b))
            {
                return false;
            }

            int colon = YamlFindBlockPlainEnd(buffer, pos, out bool isKey);
            if (colon < 0 || !isKey || !YamlTryStartBlockCollection(pos, line, column, depth, isObject: true, lineStart: true))
            {
                return false;
            }

            YamlSetPendingBlockKey(buffer, pos, colon);
            return true;
        }

        /// <summary>In a block sequence: the node after the next '-', or the end of the sequence.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool YamlTryReadBlockEntry(int depth, byte delta)
        {
            ReadOnlySpan<byte> buffer = _buffer;
            if (!YamlTryGetNextContent(buffer, out int pos, out long line, out long column) || pos + 1 >= buffer.Length)
            {
                return false;
            }

            int indent = _yaml.BlockIndent;
            byte next = buffer[pos + 1];
            bool isEntry = buffer[pos] == (byte)'-' && YamlIsWhiteSpaceOrBreak(next);
            if (column < indent || (column == indent && !isEntry && delta == 0))
            {
                // A sequence at the indentation of its key (no delta) also ends at the next key.
                YamlCommitBlockEnd(pos, line, column, depth, delta);
                return true;
            }

            if (column > indent || !isEntry || next != (byte)' ')
            {
                return false;
            }

            int start = YamlSkipSpaces(buffer, pos + 2);
            return YamlTryReadBlockScalar(buffer, start, line, column + (start - pos), depth, inSequence: true);
        }

        /// <summary>
        /// The node on the line of its ':' or '-': a scalar that ends with that line, or, after a '-', a mapping that
        /// starts there.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool YamlTryReadBlockScalar(ReadOnlySpan<byte> buffer, int start, long line, long column, int depth, bool inSequence)
        {
            if ((uint)start >= (uint)buffer.Length)
            {
                return false;
            }

            byte b = buffer[start];
            int valueStart = start;
            int valueEnd;
            int consumed;
            int pos;
            YamlScalarStyle style;
            YamlTokenType type;
            if (YamlReaderHelper.IsSafeBlockPlainStart(b))
            {
                pos = YamlFindBlockPlainEnd(buffer, start, out bool isKey);
                if (pos < 0)
                {
                    return false;
                }

                if (isKey)
                {
                    // On the line of a ':' it is an error, which the grammar reports.
                    if (!inSequence || !YamlTryStartBlockCollection(start, line, column, depth, isObject: true, lineStart: false))
                    {
                        return false;
                    }

                    YamlSetPendingBlockKey(buffer, start, pos);
                    return true;
                }

                valueEnd = YamlTrimBlanksEnd(buffer, start, pos);
                consumed = valueEnd;
                style = YamlScalarStyle.Plain;
                type = YamlReaderHelper.ResolveYamlPlainScalar(buffer.Slice(start, valueEnd - start), yaml11: false);
            }
            else if (b is (byte)'"' or (byte)'\'')
            {
                // Closed on its line, with nothing to unescape and nothing after it.
                valueStart = start + 1;
                ReadOnlySpan<byte> rest = buffer.Slice(valueStart);
                int length = b == (byte)'"' ? YamlReaderHelper.IndexOfDoubleQuotedFastStop(rest) : YamlReaderHelper.IndexOfSingleQuotedFastStop(rest);
                if (length < 0)
                {
                    return false;
                }

                valueEnd = valueStart + length;
                pos = valueEnd + 1;
                if (buffer[valueEnd] != b || (uint)pos >= (uint)buffer.Length || !YamlIsBreak(buffer[pos]))
                {
                    return false;
                }

                consumed = pos;
                style = b == (byte)'"' ? YamlScalarStyle.DoubleQuoted : YamlScalarStyle.SingleQuoted;
                type = YamlTokenType.String;
            }
            else
            {
                return false;
            }

            // The next line with content decides whether a plain scalar goes on, and is where the next token is.
            long nextLine = line;
            if (!YamlTryFindNextLine(buffer, ref pos, ref nextLine, out int nextIndent))
            {
                return false;
            }

            if (buffer[pos] != (byte)'#')
            {
                if (style == YamlScalarStyle.Plain && nextIndent > _yaml.BlockIndent)
                {
                    return false;
                }

                _yamlScanHintFromPosPlusOne = consumed + 1;
                _yamlScanHintCursor.Pos = pos;
                _yamlScanHintCursor.Line = nextLine;
                _yamlScanHintCursor.Column = nextIndent;
                _yamlScanHintScan = new YamlScan { LineStart = true, Indent = nextIndent, Moved = true };
            }

            ValueSpan = buffer.Slice(valueStart, valueEnd - valueStart);
            _yamlValueWindowStart = valueStart;
            _yamlParentIndentPlusOne = _yaml.BlockIndentPlusOne;
            YamlCommitBlockToken(type, style, start, line, column, consumed, column + (consumed - start), contentAtLineStart: false);
            return true;
        }

        /// <summary>
        /// Where the next token of the collection starts: known from the scalar before it, or where the reader is, after a
        /// token without width. Returns false when it has to be looked for.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private readonly bool YamlTryGetNextContent(ReadOnlySpan<byte> buffer, out int pos, out long line, out long column)
        {
            if (_yamlScanHintFromPosPlusOne == _consumed + 1)
            {
                pos = _yamlScanHintCursor.Pos;
                line = _yamlScanHintCursor.Line;
                column = _yamlScanHintCursor.Column;
                return !_yamlScanHintScan.AtEnd && !_yamlScanHintScan.TabInIndent;
            }

            pos = _consumed;
            line = _lineNumber;
            column = _bytePositionInLine;
            return _yaml.Has(YamlParseFlags.ContentAtLineStart) && (uint)pos < (uint)buffer.Length;
        }

        /// <summary>
        /// Advances from the line break at <paramref name="pos"/> to the first byte of the next line that is not empty.
        /// Returns false when the buffer ends first, and for a tab or a lone CR.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool YamlTryFindNextLine(ReadOnlySpan<byte> buffer, ref int pos, ref long line, out int indent)
        {
            Debug.Assert(YamlIsBreak(buffer[pos]));
            byte b = buffer[pos];
            do
            {
                pos++;
                if (b == (byte)'\r')
                {
                    if ((uint)pos >= (uint)buffer.Length || buffer[pos] != (byte)'\n')
                    {
                        indent = 0;
                        return false;
                    }
                    pos++;
                }

                line++;
                indent = YamlReaderHelper.CountSpaces(buffer, pos);
                pos += indent;
                if ((uint)pos >= (uint)buffer.Length)
                {
                    return false;
                }

                b = buffer[pos];
            }
            while (YamlIsBreak(b));

            return b != (byte)'\t';
        }

        /// <summary>
        /// From the first byte of a block plain scalar: its line break, or, when <paramref name="isKey"/>, the ':' that
        /// makes it a key. Returns -1 when the buffer does not tell, or a comment ends it.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int YamlFindBlockPlainEnd(ReadOnlySpan<byte> buffer, int start, out bool isKey)
        {
            isKey = false;
            int pos = start;
            while (true)
            {
                int stop = YamlReaderHelper.IndexOfNearBlockPlainStop(buffer.Slice(pos));
                if (stop < 0)
                {
                    return -1;
                }

                pos += stop;
                byte b = buffer[pos];
                if (YamlIsBreak(b))
                {
                    return pos;
                }

                if (b == (byte)':')
                {
                    if (pos + 1 >= buffer.Length)
                    {
                        return -1;
                    }

                    if (YamlIsWhiteSpaceOrBreak(buffer[pos + 1]))
                    {
                        isKey = true;
                        return pos;
                    }
                }
                else if (YamlIsBlank(buffer[pos - 1]))
                {
                    // ' #'. The scalar does not start with '#', so a byte comes before it.
                    return -1;
                }

                pos++;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int YamlSkipSpaces(ReadOnlySpan<byte> buffer, int pos)
        {
            // One space after the indicator is the rule.
            if ((uint)pos < (uint)buffer.Length && buffer[pos] == (byte)' ')
            {
                pos += YamlReaderHelper.CountSpaces(buffer, pos);
            }
            return pos;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void YamlSetPendingBlockKey(ReadOnlySpan<byte> buffer, int start, int colon)
        {
            _yamlPendingKeyAtPlusOne = start + 1;
            _yamlPendingKeyLength = YamlTrimBlanksEnd(buffer, start, colon) - start;
            _yamlPendingKeyColonPos = colon;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void YamlCommitBlockKey(ReadOnlySpan<byte> buffer, int start, int length, int colon, long line, long column)
        {
            ValueSpan = buffer.Slice(start, length);
            _yamlValueWindowStart = start;
            _yamlParentIndentPlusOne = _yaml.BlockIndentPlusOne;
            YamlCommitBlockToken(YamlTokenType.PropertyName, YamlScalarStyle.Plain, start, line, column, colon + 1, column + (colon + 1 - start), contentAtLineStart: false);
        }

        /// <summary>
        /// The start of a block mapping or sequence at <paramref name="pos"/>. Returns false when it is nested too deep,
        /// or indented too far, for the inline levels, or deeper than MaxDepth.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool YamlTryStartBlockCollection(int pos, long line, long column, int depth, bool isObject, bool lineStart)
        {
            int parentIndentPlusOne = _yaml.BlockIndentPlusOne;
            long delta = column + 1 - parentIndentPlusOne;
            if (depth >= YamlParseState.InlineLevels || depth >= _readerOptions.MaxDepth || delta > YamlParseState.MaxInlineDelta)
            {
                return false;
            }

            Debug.Assert(delta > 0 || (delta == 0 && !isObject));
            if (isObject)
            {
                _bitStack.PushTrue();
            }
            else
            {
                _bitStack.PushFalse();
            }

            _inObject = isObject;
            _yaml.PushInlineBlock(depth, (byte)delta);

            // A sequence at the indentation of its key: a reader scoped to it must start just outside.
            _yamlParentIndentPlusOne = delta == 0 ? parentIndentPlusOne - 1 : parentIndentPlusOne;
            ValueSpan = default;
            YamlCommitBlockToken(isObject ? YamlTokenType.StartObject : YamlTokenType.StartArray, YamlScalarStyle.None, pos, line, column, pos, column, lineStart);
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void YamlCommitBlockEnd(int pos, long line, long column, int depth, byte delta)
        {
            Debug.Assert(!YamlIsWhiteSpaceOrBreak(_buffer[pos]) && _buffer[pos] != (byte)'#');
            YamlTokenType type = _inObject ? YamlTokenType.EndObject : YamlTokenType.EndArray;
            _yamlParentIndentPlusOne = _yaml.BlockIndentPlusOne;
            _yaml.BlockIndentPlusOne -= delta;
            _inObject = _bitStack.Pop();
            _yaml.Set(YamlParseFlags.FlowKeyWithoutValue, false);
            if (depth == 1)
            {
                _yaml.Set(YamlParseFlags.RootDone, true);
            }

            ValueSpan = default;
            YamlCommitBlockToken(type, YamlScalarStyle.None, pos, line, column, pos, column, contentAtLineStart: true);
        }

        /// <summary>
        /// Commits a token without properties that lies on one line. The caller sets ValueSpan and the parent's
        /// indentation; the other token fields are those of YamlResetTokenFields.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void YamlCommitBlockToken(YamlTokenType type, YamlScalarStyle style, int start, long line, long column, int consumed, long consumedColumn, bool contentAtLineStart)
        {
            ValueIsEscaped = false;
            _yamlStyle = style;
            _yamlAnchorLength = 0;
            _yamlTagLength = 0;
            _yamlIsFlow = false;
            _yamlIsAlias = false;
            _yamlIsComplexKey = false;
            _yamlNumberNotJson = false;
            _yamlNeedsProcessing = false;

            TokenStartIndex = start;
            _yamlRawStart = start;
            _yamlRawLine = line;
            _yamlRawColumn = column;

            _consumed = consumed;
            _lineNumber = line;
            _bytePositionInLine = consumedColumn;
            _yaml.Set(YamlParseFlags.ContentAtLineStart, contentAtLineStart);
            _tokenType = type;
        }
    }
}
