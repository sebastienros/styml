// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.IO;
using System.IO.Pipelines;
using System.Text.Yaml.Serialization.Converters;
using System.Threading;
using System.Threading.Tasks;

namespace System.Text.Yaml.Serialization.Metadata
{
    public partial class YamlTypeInfo<T>
    {
        // This section provides helper methods guiding root-level serialization
        // of values corresponding according to the current YamlTypeInfo configuration.

        // Root serialization method for sync, non-streaming serialization
        internal void Serialize(
            Utf8YamlWriter writer,
            in T? rootValue,
            object? rootValueBoxed = null)
        {
            Debug.Assert(IsConfigured);
            Debug.Assert(rootValueBoxed is null || rootValueBoxed is T);

            if (CanUseSerializeHandler)
            {
                // Short-circuit calls into SerializeHandler, if supported.
                // Even though this is already handled by YamlMetadataServicesConverter,
                // this avoids creating a WriteStack and calling into the converter infrastructure.

                Debug.Assert(SerializeHandler is not null);
                Debug.Assert(Converter is YamlMetadataServicesConverter<T>);

                SerializeHandler(writer, rootValue!);
                writer.Flush();
            }
            else if (
#if NET
                !typeof(T).IsValueType &&
#endif
                Converter.CanBePolymorphic &&
                rootValue is not null &&
                Options.TryGetPolymorphicTypeInfoForRootType(rootValue, out YamlTypeInfo? derivedTypeInfo))
            {
                Debug.Assert(typeof(T) == typeof(object));
                derivedTypeInfo.SerializeAsObject(writer, rootValue);
                // NB flushing is handled by the derived type's serialization method.
            }
            else
            {
                WriteStack state = default;
                state.Initialize(this, rootValueBoxed);

                bool success = EffectiveConverter.WriteCore(writer, rootValue, Options, ref state);
                Debug.Assert(success);
                writer.Flush();
            }
        }

        internal Task SerializeAsync(Stream utf8Yaml,
            T? rootValue,
            CancellationToken cancellationToken,
            object? rootValueBoxed = null)
        {
            PooledByteBufferWriter writer = new PooledByteBufferWriter(Options.DefaultBufferSize, utf8Yaml);
            // Value chosen as 90% of the default buffer used in PooledByteBufferWriter.
            // This is a tradeoff between likelihood of needing to grow the array vs. utilizing most of the buffer
            int flushThreshold = (int)(writer.Capacity * YamlSerializer.FlushThreshold);
            return SerializeAsync(writer, rootValue, flushThreshold, cancellationToken, rootValueBoxed);
        }

        internal Task SerializeAsync(PipeWriter utf8Yaml,
            T? rootValue,
            CancellationToken cancellationToken,
            object? rootValueBoxed = null)
        {
            // Value chosen as 90% of 4 buffer segments in Pipes. This is semi-arbitrarily chosen and may be changed in future iterations.
            int flushThreshold = (int)(4 * PipeOptions.Default.MinimumSegmentSize * YamlSerializer.FlushThreshold);
            return SerializeAsync(utf8Yaml, rootValue, flushThreshold, cancellationToken, rootValueBoxed);
        }

        // Root serialization method for async streaming serialization.
        internal async Task<FlushResult> SerializeAsync(
            PipeWriter pipeWriter,
            T? rootValue,
            int flushThreshold,
            CancellationToken cancellationToken,
            object? rootValueBoxed = null,
            Utf8YamlWriter? yamlLineWriter = null)
        {
            Debug.Assert(IsConfigured);
            Debug.Assert(rootValueBoxed is null || rootValueBoxed is T);

            if (CanUseSerializeHandlerInStreaming)
            {
                // Short-circuit calls into SerializeHandler, if the `CanUseSerializeHandlerInStreaming` heuristic allows it.

                Debug.Assert(SerializeHandler is not null);
                Debug.Assert(CanUseSerializeHandler);
                Debug.Assert(Converter is YamlMetadataServicesConverter<T>);

                Utf8YamlWriter writer = yamlLineWriter ?? Utf8YamlWriterCache.RentWriter(Options, pipeWriter);

                try
                {
                    try
                    {
                        SerializeHandler(writer, rootValue!);
                        writer.Flush();
                        if (yamlLineWriter is not null && !yamlLineWriter.IsBlockStyle)
                        {
                            WriteYamlLineTerminator(pipeWriter);
                        }
                    }
                    finally
                    {
                        // Record the serialization size in both successful and failed operations,
                        // since we want to immediately opt out of the fast path if it exceeds the threshold.
                        OnRootLevelAsyncSerializationCompleted(writer.BytesCommitted + writer.BytesPending);

                        if (yamlLineWriter is null)
                        {
                            Utf8YamlWriterCache.ReturnWriter(writer);
                        }
                    }

                    FlushResult result = await pipeWriter.FlushAsync(cancellationToken).ConfigureAwait(false);
                    if (result.IsCanceled)
                    {
                        ThrowHelper.ThrowOperationCanceledException_PipeWriteCanceled();
                    }

                    return result;
                }
                finally
                {
                    if (yamlLineWriter is null && pipeWriter is PooledByteBufferWriter disposable)
                    {
                        disposable.Dispose();
                    }
                }
            }
            else if (
#if NET
                !typeof(T).IsValueType &&
#endif
                Converter.CanBePolymorphic &&
                rootValue is not null &&
                Options.TryGetPolymorphicTypeInfoForRootType(rootValue, out YamlTypeInfo? derivedTypeInfo))
            {
                Debug.Assert(typeof(T) == typeof(object));
                return await derivedTypeInfo.SerializeAsObjectAsync(pipeWriter, rootValue, flushThreshold, cancellationToken, yamlLineWriter).ConfigureAwait(false);
            }
            else
            {
                bool isFinalBlock;
                bool disposePendingDisposablesOnException = true;
                FlushResult result = default;
                WriteStack state = default;
                state.Initialize(this,
                    rootValueBoxed,
                    supportContinuation: true,
                    supportAsync: true);

                if (!pipeWriter.CanGetUnflushedBytes)
                {
                    ThrowHelper.ThrowInvalidOperationException_PipeWriterDoesNotImplementUnflushedBytes(pipeWriter);
                }
                state.PipeWriter = pipeWriter;
                state.CancellationToken = cancellationToken;

                Utf8YamlWriter writer = yamlLineWriter ?? new Utf8YamlWriter(pipeWriter, Options.GetWriterOptions());

                try
                {
                    state.FlushThreshold = flushThreshold;

                    do
                    {
                        try
                        {
                            isFinalBlock = EffectiveConverter.WriteCore(writer, rootValue, Options, ref state);

                            if (state.SuppressFlush)
                            {
                                Debug.Assert(!isFinalBlock);
                                Debug.Assert(state.PendingTask is not null);
                                state.SuppressFlush = false;
                            }
                            else
                            {
                                writer.Flush();
                                if (isFinalBlock && yamlLineWriter is not null && !yamlLineWriter.IsBlockStyle)
                                {
                                    // In block style the value's last line break is the writer's own.
                                    WriteYamlLineTerminator(pipeWriter);
                                }

                                result = await pipeWriter.FlushAsync(cancellationToken).ConfigureAwait(false);
                                if (result.IsCanceled || result.IsCompleted)
                                {
                                    if (result.IsCanceled)
                                    {
                                        ThrowHelper.ThrowOperationCanceledException_PipeWriteCanceled();
                                    }

                                    // Pipe is completed, no one is reading so no point in continuing serialization
                                    break;
                                }
                            }
                        }
                        finally
                        {
                            // Await any pending resumable converter tasks (currently these can only be IAsyncEnumerator.MoveNextAsync() or DisposeAsync() tasks).
                            // Note that pending tasks are always awaited, even if an exception has been thrown or the cancellation token has fired.
                            if (state.PendingTask is not null)
                            {
                                // Exceptions should only be propagated by the resuming converter
#if NET
                                await state.PendingTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
#else
                                try
                                {
                                    await state.PendingTask.ConfigureAwait(false);
                                }
                                catch { }
#endif
                            }
                        }

                    } while (!isFinalBlock);

                    if (result.IsCompleted)
                    {
                        if (state.PendingTask is not null)
                        {
                            await state.PendingTask.ConfigureAwait(false);
                        }

                        disposePendingDisposablesOnException = false;
                        await state.DisposePendingDisposablesAsync().ConfigureAwait(false);
                        return result;
                    }

                    if (CanUseSerializeHandler)
                    {
                        // On successful serialization, record the serialization size
                        // to determine potential suitability of the type for
                        // fast-path serialization in streaming methods.
                        Debug.Assert(writer.BytesPending == 0);
                        OnRootLevelAsyncSerializationCompleted(writer.BytesCommitted);
                    }

                    return result;
                }
                catch
                {
                    if (yamlLineWriter is null)
                    {
                        // Reset the writer in exception cases as we don't want the writer.Dispose() call to flush any pending bytes.
                        writer.Reset();
                        writer.Dispose();
                    }

                    if (disposePendingDisposablesOnException)
                    {
                        // On exception, walk the WriteStack for any orphaned disposables and try to dispose them.
                        await state.DisposePendingDisposablesAsync().ConfigureAwait(false);
                    }
                    throw;
                }
                finally
                {
                    if (yamlLineWriter is null)
                    {
                        writer.Dispose();
                        if (pipeWriter is PooledByteBufferWriter disposable)
                        {
                            disposable.Dispose();
                        }
                    }
                }
            }

            static void WriteYamlLineTerminator(PipeWriter pipeWriter)
            {
                // The JSON Lines spec mandates a single line-feed character as the line separator,
                // independently of any platform-specific or user-configured newline preference.
                Span<byte> destination = pipeWriter.GetSpan(1);
                destination[0] = (byte)'\n';
                pipeWriter.Advance(1);
            }
        }

        // Root serialization method for non-async streaming serialization
        internal void Serialize(
            Stream utf8Yaml,
            in T? rootValue,
            object? rootValueBoxed = null)
        {
            Debug.Assert(IsConfigured);
            Debug.Assert(rootValueBoxed is null || rootValueBoxed is T);

            if (CanUseSerializeHandlerInStreaming)
            {
                // Short-circuit calls into SerializeHandler, if the `CanUseSerializeHandlerInStreaming` heuristic allows it.

                Debug.Assert(SerializeHandler is not null);
                Debug.Assert(CanUseSerializeHandler);
                Debug.Assert(Converter is YamlMetadataServicesConverter<T>);

                Utf8YamlWriter writer = Utf8YamlWriterCache.RentWriterAndBuffer(Options, out PooledByteBufferWriter bufferWriter);
                try
                {
                    SerializeHandler(writer, rootValue!);
                    writer.Flush();
                    bufferWriter.WriteToStream(utf8Yaml);
                }
                finally
                {
                    // Record the serialization size in both successful and failed operations,
                    // since we want to immediately opt out of the fast path if it exceeds the threshold.
                    OnRootLevelAsyncSerializationCompleted(writer.BytesCommitted + writer.BytesPending);

                    Utf8YamlWriterCache.ReturnWriterAndBuffer(writer, bufferWriter);
                }
            }
            else if (
#if NET
                !typeof(T).IsValueType &&
#endif
                Converter.CanBePolymorphic &&
                rootValue is not null &&
                Options.TryGetPolymorphicTypeInfoForRootType(rootValue, out YamlTypeInfo? polymorphicTypeInfo))
            {
                Debug.Assert(typeof(T) == typeof(object));
                polymorphicTypeInfo.SerializeAsObject(utf8Yaml, rootValue);
            }
            else
            {
                WriteStack state = default;
                state.Initialize(this,
                    rootValueBoxed,
                    supportContinuation: false,
                    supportAsync: false);

                StreamBufferWriter bufferWriter = StreamBufferWriter.Rent(utf8Yaml, Options.DefaultBufferSize);
                Utf8YamlWriter writer = Utf8YamlWriterCache.RentWriter(Options, bufferWriter);

                try
                {
                    // Respect CanUseSerializeHandlerInStreaming for the root value (matches upstream heuristic and
                    // ShouldUseFastPathOnSmallPayloads) while still running without continuation overhead via StreamBufferWriter.
                    YamlConverter<T> converter = EffectiveConverter is YamlMetadataServicesConverter<T> metadataConverter
                        ? metadataConverter.Converter
                        : EffectiveConverter;

                    bool isFinalBlock = converter.WriteCore(writer, rootValue, Options, ref state);
                    Debug.Assert(isFinalBlock);
                    Debug.Assert(state.PendingTask is null);
                    writer.Flush();
                    bufferWriter.FlushToStream();

                    if (CanUseSerializeHandler)
                    {
                        // On successful serialization, record the serialization size
                        // to determine potential suitability of the type for
                        // fast-path serialization in streaming methods.
                        Debug.Assert(writer.BytesPending == 0);
                        OnRootLevelAsyncSerializationCompleted(writer.BytesCommitted);
                    }
                }
                finally
                {
                    Utf8YamlWriterCache.ReturnWriter(writer);
                    StreamBufferWriter.Return(bufferWriter);
                }
            }
        }

        internal sealed override void SerializeAsObject(Utf8YamlWriter writer, object? rootValue)
            => Serialize(writer, YamlSerializer.UnboxOnWrite<T>(rootValue), rootValue);

        internal sealed override Task<FlushResult> SerializeAsObjectAsync(PipeWriter pipeWriter, object? rootValue, int flushThreshold, CancellationToken cancellationToken, Utf8YamlWriter? yamlLineWriter = null)
            => SerializeAsync(pipeWriter, YamlSerializer.UnboxOnWrite<T>(rootValue), flushThreshold, cancellationToken, rootValue, yamlLineWriter);

        internal sealed override Task SerializeAsObjectAsync(Stream utf8Yaml, object? rootValue, CancellationToken cancellationToken)
            => SerializeAsync(utf8Yaml, YamlSerializer.UnboxOnWrite<T>(rootValue), cancellationToken, rootValue);

        internal sealed override Task SerializeAsObjectAsync(PipeWriter utf8Yaml, object? rootValue, CancellationToken cancellationToken)
            => SerializeAsync(utf8Yaml, YamlSerializer.UnboxOnWrite<T>(rootValue), cancellationToken, rootValue);

        internal sealed override void SerializeAsObject(Stream utf8Yaml, object? rootValue)
            => Serialize(utf8Yaml, YamlSerializer.UnboxOnWrite<T>(rootValue), rootValue);

        // Fast-path serialization in source gen has not been designed with streaming in mind.
        // Even though it's not used in streaming by default, we can sometimes try to turn it on
        // assuming that the current type is known to produce small enough JSON payloads.
        // The `CanUseSerializeHandlerInStreaming` flag returns true iff:
        //  * The type has been used in at least `MinSerializationsSampleSize` streaming serializations AND
        //  * No serialization size exceeding YamlSerializerOptions.DefaultBufferSize / 2 has been recorded so far.
        private bool CanUseSerializeHandlerInStreaming => _canUseSerializeHandlerInStreamingState == 1;
        private volatile int _canUseSerializeHandlerInStreamingState; // 0: unspecified, 1: allowed, 2: forbidden

        private const int MinSerializationsSampleSize = 10;
        private volatile int _serializationCount;

        // Samples the latest serialization size for the current type to determine
        // if the fast-path SerializeHandler is appropriate for streaming serialization.
        private void OnRootLevelAsyncSerializationCompleted(long serializationSize)
        {
            Debug.Assert(CanUseSerializeHandler);

            if (_canUseSerializeHandlerInStreamingState != 2)
            {
                if ((ulong)serializationSize > (ulong)(Options.DefaultBufferSize / 2))
                {
                    // We have a serialization that exceeds the buffer size --
                    // forbid any use future use of the fast-path handler.
                    _canUseSerializeHandlerInStreamingState = 2;
                }
                else if ((uint)_serializationCount < MinSerializationsSampleSize)
                {
                    if (Interlocked.Increment(ref _serializationCount) == MinSerializationsSampleSize)
                    {
                        // We have the minimum number of serializations needed to flag the type as safe for fast-path.
                        // Use CMPXCHG to avoid racing with threads reporting a large serialization.
                        Interlocked.CompareExchange(ref _canUseSerializeHandlerInStreamingState, 1, 0);
                    }
                }
            }
        }
    }
}
