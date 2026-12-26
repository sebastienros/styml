// Copyright (c) Sébastien Ros. Licensed under the MIT license.

using System.Buffers;
using System.IO;

namespace System.Text.Yaml.Serialization.Metadata
{
    public partial class YamlTypeInfo<T>
    {
        private bool TryDeserializeSeekableStream(Stream utf8Yaml, YamlSerializerOptions options, out T? value)
        {
            int cap = options.DefaultBufferSize >= 4096 ? 1024 * 1024 : options.DefaultBufferSize;
            if (utf8Yaml.GetType() == typeof(MemoryStream) && ((MemoryStream)utf8Yaml).TryGetBuffer(out ArraySegment<byte> msBuffer))
            {
                return TryDeserializeMemoryStream((MemoryStream)utf8Yaml, msBuffer, options, cap, out value);
            }

            return TryDeserializeRentedSeekableStream(utf8Yaml, cap, out value);
        }

        private bool TryDeserializeMemoryStream(MemoryStream ms, ArraySegment<byte> msBuffer, YamlSerializerOptions options, int cap, out T? value)
        {
            long pos = ms.Position;
            long remaining = msBuffer.Count - pos;
            if (remaining <= 0 || (options.DefaultBufferSize < 4096 && remaining > cap))
            {
                value = default;
                return false;
            }

            ms.Position = msBuffer.Count;
            value = DeserializeSpanSkippingBom(msBuffer.AsSpan((int)pos, (int)remaining));
            return true;
        }

        private bool TryDeserializeRentedSeekableStream(Stream utf8Yaml, int cap, out T? value)
        {
            long startPos = utf8Yaml.Position;
            long remaining = utf8Yaml.Length - startPos;
            if (remaining <= 0 || remaining > cap)
            {
                value = default;
                return false;
            }

            int expected = (int)remaining;
            byte[] rented = ArrayPool<byte>.Shared.Rent(expected + 1);
            int totalRead = 0;
            try
            {
                if (ReadToEofBounded(utf8Yaml, rented, expected, out totalRead))
                {
                    value = DeserializeSpanSkippingBom(rented.AsSpan(0, totalRead));
                    return true;
                }

                // Stream grew beyond reported length: rewind and fall back to chunked streaming.
                utf8Yaml.Position = startPos;
                value = default;
                return false;
            }
            finally
            {
                if (totalRead > 0)
                {
                    rented.AsSpan(0, totalRead).Clear();
                }

                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        private static bool ReadToEofBounded(Stream stream, byte[] buffer, int expected, out int totalRead)
        {
            totalRead = 0;
            while (totalRead <= expected)
            {
                int read = stream.Read(
#if NET
                    buffer.AsSpan(totalRead, expected + 1 - totalRead));
#else
                    buffer, totalRead, expected + 1 - totalRead);
#endif
                if (read == 0)
                {
                    return true;
                }

                totalRead += read;
            }

            return false;
        }

        private T? DeserializeSpanSkippingBom(ReadOnlySpan<byte> span)
        {
            if (span.StartsWith(YamlConstants.Utf8Bom))
            {
                span = span.Slice(YamlConstants.Utf8Bom.Length);
            }

            return YamlSerializer.ReadFromSpan(span, this);
        }
    }
}
