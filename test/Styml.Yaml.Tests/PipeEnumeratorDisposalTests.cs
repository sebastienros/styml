// Copyright (c) Sébastien Ros. Licensed under the MIT license.

using System.Collections.Generic;
using System.IO.Pipelines;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace System.Text.Yaml.Tests
{
    public class PipeEnumeratorDisposalTests
    {
        private static readonly YamlSerializerOptions s_blockOptions = new() { WriteStyle = YamlWriterStyle.Block };

        private sealed class BlockEnvelope
        {
            public string Title { get; set; } = "envelope";
            public IAsyncEnumerable<IAsyncEnumerable<string>>? Groups { get; set; }
        }

        private sealed class TrackingSequence<T> : IAsyncEnumerable<T>, IAsyncEnumerator<T>
        {
            private readonly string _name;
            private readonly List<string> _disposals;

            public TrackingSequence(T value, string name, List<string> disposals)
            {
                Current = value;
                _name = name;
                _disposals = disposals;
            }

            public T Current { get; }
            public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) => this;
            public ValueTask<bool> MoveNextAsync() => new ValueTask<bool>(true);

            public ValueTask DisposeAsync()
            {
                _disposals.Add(_name);
                return default;
            }
        }

        private sealed class ThrowingDisposeSequence : IAsyncEnumerable<string>, IAsyncEnumerator<string>
        {
            public int DisposeCount { get; private set; }
            public string Current => new string('x', PipeOptions.Default.MinimumSegmentSize * 8);
            public IAsyncEnumerator<string> GetAsyncEnumerator(CancellationToken cancellationToken = default) => this;
            public ValueTask<bool> MoveNextAsync() => new ValueTask<bool>(true);

            public ValueTask DisposeAsync()
            {
                DisposeCount++;
                throw new FormatException();
            }
        }

        [Fact]
        public async Task BlockStyle_CompletedReader_DisposesActiveEnumerator()
        {
            Pipe pipe = new();
            await pipe.Reader.CompleteAsync();
            int disposeCount = 0;

            await YamlSerializer.SerializeAsync(pipe.Writer, Items(), s_blockOptions);
            Assert.Equal(1, disposeCount);
            await pipe.Writer.CompleteAsync();

            async IAsyncEnumerable<string> Items()
            {
                try
                {
                    while (true)
                    {
                        yield return new string('x', PipeOptions.Default.MinimumSegmentSize * 8);
                        await Task.Yield();
                    }
                }
                finally
                {
                    disposeCount++;
                }
            }
        }

        [Fact]
        public async Task BlockStyle_CompletedReader_AwaitsPendingMoveNextAndDisposes()
        {
            Pipe pipe = new();
            await pipe.Reader.CompleteAsync();
            TaskCompletionSource<bool> moveNext = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<bool> disposeStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<bool> dispose = new(TaskCreationOptions.RunContinuationsAsynchronously);
            int disposeCount = 0;

            try
            {
                Task serialization = YamlSerializer.SerializeAsync(pipe.Writer, Items(), s_blockOptions);
                Assert.False(serialization.IsCompleted);
                Assert.Equal(0, disposeCount);

                moveNext.SetResult(true);
                Assert.Same(disposeStarted.Task, await Task.WhenAny(disposeStarted.Task, Task.Delay(TimeSpan.FromSeconds(30))));
                Assert.False(serialization.IsCompleted);
                dispose.SetResult(true);
                await serialization;
                Assert.Equal(1, disposeCount);
            }
            finally
            {
                moveNext.TrySetResult(true);
                dispose.TrySetResult(true);
                await pipe.Writer.CompleteAsync();
            }

            async IAsyncEnumerable<string> Items()
            {
                try
                {
                    yield return new string('x', PipeOptions.Default.MinimumSegmentSize * 8);
                    await moveNext.Task;
                    yield return "next";
                }
                finally
                {
                    disposeCount++;
                    disposeStarted.SetResult(true);
                    await dispose.Task;
                }
            }
        }

        [Fact]
        public async Task BlockStyle_CompletedReader_PropagatesPendingMoveNextExceptionAndDisposes()
        {
            Pipe pipe = new();
            await pipe.Reader.CompleteAsync();
            TaskCompletionSource<bool> moveNext = new(TaskCreationOptions.RunContinuationsAsynchronously);
            int disposeCount = 0;

            try
            {
                Task serialization = YamlSerializer.SerializeAsync(pipe.Writer, Items(), s_blockOptions);
                Assert.False(serialization.IsCompleted);
                moveNext.SetException(new FormatException());
                await Assert.ThrowsAsync<FormatException>(() => serialization);
                Assert.Equal(1, disposeCount);
            }
            finally
            {
                moveNext.TrySetResult(true);
                await pipe.Writer.CompleteAsync();
            }

            async IAsyncEnumerable<string> Items()
            {
                try
                {
                    yield return new string('x', PipeOptions.Default.MinimumSegmentSize * 8);
                    await moveNext.Task;
                    yield return "next";
                }
                finally
                {
                    disposeCount++;
                }
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task BlockStyle_CompletedReader_DisposesNestedEnumeratorsInsideBlockMappingInOrder(bool fail)
        {
            Pipe pipe = new();
            await pipe.Reader.CompleteAsync(fail ? new FormatException() : null);
            List<string> disposals = new();

            var inner = new TrackingSequence<string>(new string('x', PipeOptions.Default.MinimumSegmentSize * 8), "inner", disposals);
            var outer = new TrackingSequence<IAsyncEnumerable<string>>(inner, "outer", disposals);
            var envelope = new BlockEnvelope { Groups = outer };

            if (fail)
            {
                await Assert.ThrowsAsync<FormatException>(() => YamlSerializer.SerializeAsync(pipe.Writer, envelope, s_blockOptions));
            }
            else
            {
                await YamlSerializer.SerializeAsync(pipe.Writer, envelope, s_blockOptions);
            }

            Assert.Equal(["inner", "outer"], disposals);
            await pipe.Writer.CompleteAsync();
        }

        [Fact]
        public async Task BlockStyle_CompletedReader_PropagatesDisposalExceptionWithoutDisposingTwice()
        {
            Pipe pipe = new();
            await pipe.Reader.CompleteAsync();
            var sequence = new ThrowingDisposeSequence();

            await Assert.ThrowsAsync<FormatException>(() => YamlSerializer.SerializeAsync(pipe.Writer, (IAsyncEnumerable<string>)sequence, s_blockOptions));
            Assert.Equal(1, sequence.DisposeCount);
            await pipe.Writer.CompleteAsync();
        }
    }
}
