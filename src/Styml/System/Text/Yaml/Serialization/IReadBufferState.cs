// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Threading;
using System.Threading.Tasks;

namespace System.Text.Yaml.Serialization
{
    internal interface IReadBufferState<TReadBufferState, TStream> : IDisposable
        where TReadBufferState : struct, IReadBufferState<TReadBufferState, TStream>
    {
        public abstract bool IsFinalBlock { get; }

        // Used for Debug.Assert's, and for the M5b anchor table's store.
        public abstract ReadOnlySequence<byte> Bytes { get; }

        public abstract ValueTask<TReadBufferState> ReadAsync(
            TStream utf8Yaml,
            CancellationToken cancellationToken,
            bool fillBuffer = true);

        public abstract void Read(TStream utf8Yaml);

        public abstract void Advance(long bytesConsumed);

        public abstract Utf8YamlReader GetReader(YamlReaderState yamlReaderState);
    }
}
