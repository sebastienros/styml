// Copyright (c) Sébastien Ros. Licensed under the MIT license.

using System.Buffers;
using System.Diagnostics;
using System.IO;

namespace System.Text.Yaml
{
    /// <summary>
    /// A thread-static pooled <see cref="IBufferWriter{T}"/> that flushes directly to a synchronous
    /// <see cref="Stream"/> whenever its buffer reaches the configured target size, keeping peak memory bounded
    /// without requiring continuation state in synchronous <see cref="YamlSerializer.Serialize(Stream, object?, Type, YamlSerializerOptions?)"/>.
    /// </summary>
    internal sealed class StreamBufferWriter : IBufferWriter<byte>
    {
        private const int MinimumBufferSize = 256;

        [ThreadStatic]
        private static StreamBufferWriter? t_cached;

        private Stream? _stream;
        private byte[]? _buffer;
        private int _written;
        private int _maxWritten;
        private int _targetSize;

        private StreamBufferWriter()
        {
        }

        public static StreamBufferWriter Rent(Stream stream, int defaultBufferSize)
        {
            StreamBufferWriter? writer = t_cached;
            if (writer is not null)
            {
                t_cached = null;
            }
            else
            {
                writer = new StreamBufferWriter();
            }

            writer.Initialize(stream, defaultBufferSize);
            return writer;
        }

        public static void Return(StreamBufferWriter writer)
        {
            writer.ClearAndReturnBuffer();
            t_cached ??= writer;
        }

        private void Initialize(Stream stream, int defaultBufferSize)
        {
            Debug.Assert(_buffer is null);
            _stream = stream;
            _targetSize = Math.Max(defaultBufferSize, MinimumBufferSize);
            _buffer = ArrayPool<byte>.Shared.Rent(_targetSize);
            _written = 0;
            _maxWritten = 0;
        }

        public void Advance(int count)
        {
            Debug.Assert(_buffer is not null);
            Debug.Assert(count >= 0 && count <= _buffer.Length - _written);

            _written += count;
            if (_written > _maxWritten)
            {
                _maxWritten = _written;
            }
        }

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            EnsureSpace(sizeHint);
            int limit = _buffer!.Length;
            if (limit > _targetSize && sizeHint <= _targetSize - _written)
            {
                limit = _targetSize;
            }

            return _buffer.AsMemory(_written, limit - _written);
        }

        public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;

        private void EnsureSpace(int sizeHint)
        {
            Debug.Assert(_buffer is not null);
            if (sizeHint <= 0)
            {
                sizeHint = 1;
            }

            int effectiveCap = _buffer.Length > _targetSize ? _targetSize : _buffer.Length;
            if (_written > 0 && effectiveCap - _written < sizeHint)
            {
                FlushToStream();
            }

            if (_buffer.Length - _written < sizeHint)
            {
                byte[] old = _buffer;
                _buffer = ArrayPool<byte>.Shared.Rent(sizeHint);
                if (_maxWritten > 0)
                {
                    old.AsSpan(0, _maxWritten).Clear();
                }

                ArrayPool<byte>.Shared.Return(old);
                _maxWritten = 0;
            }
        }

        public void FlushToStream()
        {
            if (_written > 0)
            {
                Debug.Assert(_stream is not null && _buffer is not null);
#if NET
                _stream.Write(_buffer.AsSpan(0, _written));
#else
                _stream.Write(_buffer, 0, _written);
#endif
                _written = 0;
            }
        }

        private void ClearAndReturnBuffer()
        {
            byte[]? buffer = _buffer;
            if (buffer is not null)
            {
                if (_maxWritten > 0)
                {
                    buffer.AsSpan(0, _maxWritten).Clear();
                }

                _buffer = null;
                ArrayPool<byte>.Shared.Return(buffer);
            }

            _stream = null;
            _written = 0;
            _maxWritten = 0;
            _targetSize = 0;
        }
    }
}
