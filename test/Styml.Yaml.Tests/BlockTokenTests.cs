// Copyright (c) Sébastien Ros. Licensed under the MIT license.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace System.Text.Yaml.Tests
{
    /// <summary>
    /// The direct way to the common tokens of a block collection (Utf8YamlReader.Yaml.BlockTokens.cs) against the grammar
    /// it stands in for. A multi-segment sequence never takes it, so the same input read both ways must give the same
    /// tokens, positions, internal positions and error.
    /// </summary>
    public class BlockTokenTests
    {
        private static readonly YamlReaderOptions s_options = new() { AllowMultipleValues = true, MaxDepth = 256 };

        public static IEnumerable<object[]> BenchDocuments() =>
            Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "BenchCorpus"), "*.yaml").Select(f => new object[] { Path.GetFileName(f) });

        [Theory]
        [MemberData(nameof(BenchDocuments))]
        public void BenchDocument(string file)
        {
            string text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "BenchCorpus", file));
            AssertSameAsGrammar(text);
            AssertSameAsGrammar(text.Replace("\n", "\r\n"));
        }

        [Theory]
        // A marker is not a key, at column 0 only.
        [InlineData("a: 1\n... : x\n")]
        [InlineData("a: 1\n...\nb: 2\n")]
        [InlineData("a:\n  ... : x\n")]
        [InlineData("a: 1\n--- : x\n")]
        [InlineData("- 1\n---\n- 2\n")]
        [InlineData("a:\n- 1\n--- x\n")]
        // What ends a plain scalar, and what does not.
        [InlineData("a: b: c\n")]
        [InlineData("a: b\n  c\nd: e\n")]
        [InlineData("a: b\n\n  c\nd: e\n")]
        [InlineData("a: b\n\n\n \nd: e\n")]
        [InlineData("a: b #c\nd: e#f\ng: h:i\n")]
        [InlineData("a: b\n# c\n  d: e\n")]
        [InlineData("a: b\n  # c\nd: e\n")]
        [InlineData("a: b\n\td: e\n")]
        [InlineData("a: b\n  \tc\nd: e\n")]
        [InlineData("a: b\n: c\n")]
        [InlineData("a: b\n  : c\n")]
        // Quoted scalars and what follows them.
        [InlineData("a: \"b\"\n   c: d\n")]
        [InlineData("a: 'b''c'\nd: 'e'\nf: 'g' \nh: 'i' # j\nk: \"l\\n\"\n")]
        [InlineData("- 'a': b\n- \"c\"\n- 'd' : e\n")]
        [InlineData("a: 'b': c\n")]
        // Indentation: too far, too little, a sequence at its key's.
        [InlineData("a: 1\n b: 2\n")]
        [InlineData("a:\n   b: 1\n  c: 2\n")]
        [InlineData("a:\n- 1\n- b: 2\n  c: 3\nd: 4\n")]
        [InlineData("- a:\n  - 1\n  b:\n  -  2\n- 3\n")]
        [InlineData("- a\nb: c\n")]
        [InlineData("a:\n  - 1\n - 2\n")]
        [InlineData("a:\n  - 1\n  b: 2\n")]
        [InlineData("-   a: 1\n    b: 2\n-  c: 3\n   d: 4\n")]
        // Keys that are more than letters.
        [InlineData("a b : c d \n<<: e\n/x/{y}: f\na#b: g\na:b: h\n")]
        // Ends of the input.
        [InlineData("a: b")]
        [InlineData("a: b\n  ")]
        [InlineData("a:")]
        [InlineData("a:\n  ")]
        [InlineData("- a\n-")]
        [InlineData("- a\n- ")]
        [InlineData("a: 'b'")]
        [InlineData("a:\r  b: c\r")]
        public void Example(string text)
        {
            AssertSameAsGrammar(text);
            AssertSameAsGrammar(text.Replace("\n", "\r\n"));
        }

        [Theory]
        [InlineData(17)]
        [InlineData(64)]
        [InlineData(300)]
        public void DeepOrWideNesting(int size)
        {
            // Beyond the levels and the indentation the reader's state holds inline.
            var deep = new StringBuilder();
            for (int i = 0; i < Math.Min(size, 100); i++)
            {
                deep.Append(' ', i).Append("k: ").Append('\n');
            }
            deep.Append(' ', Math.Min(size, 100)).Append("- 1\n").Append("z: 2\n");
            AssertSameAsGrammar(deep.ToString());
            AssertSameAsGrammar("a:\n" + new string(' ', size) + "b: 1\n" + new string(' ', size) + "c: 2\nd: 3\n");
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void MaxDepth(int maxDepth)
        {
            var options = new YamlReaderOptions { AllowMultipleValues = true, MaxDepth = maxDepth };
            AssertSameAsGrammar("a:\n  b:\n    c: 1\n", options);
            AssertSameAsGrammar("- b: 1\n- - c\n", options);
            AssertSameAsGrammar("a:\n- c: 1\n", options);
        }

        private static readonly string[] s_lines =
        [
            "a: 1", "b:", "c: x y", "- d", "- e: f", "-   g: h", "- - i", "-", "- ", "j : k", "l: m: n", "...", "---", "... : o", "--- p: q",
            "# r", "", " ", "\t", "\ts: t", "u: 'v'", "\"w\": x", "- 'y'", "- \"z\": 0", "a: 'b' ", "a: \"b\" # c", "a: b #c", "a: b#c", "a: 'b' c",
            "a: [1, 2]", "- {a: b}", "[a]: b", "a: |", "a: >-", "text", "text: ", "é: ü", "a: é", "&a b: c", "a: &b c", "a: *b", "*b : c", "a: !!str 1",
            "? a", ": b", "? ", ":", "a: ~", "a: true", "- null", "a: 0x1F", "a: -1", "- -1", "a: .5", "a: 1.5e3", "<<: a", "a:  b", "a:b", "a:b: c", "- a:b",
            "a: \"b\\n\"", "a: 'b''c'", "a: 'b", "%x: y", "a: @b", "a: -", "a: - b", "a: ? b",
            "a: \u0001b", "a\u0007: b", "- \u007F", "\uFEFFa: b", "a: \uFEFFb", "a: b\u0085c", "a: \u2028b", "\U0001F600: \U0001F600",
            "a key longer than one vector: a value longer than one vector", "sixteen-bytes-ab: sixteen-bytes-ab", "- fifteen-bytes-a", "http://example.org/a:b#c: d",
        ];

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public void RandomLines(int seed)
        {
            var random = new Random(seed);
            var text = new StringBuilder();
            for (int i = 0; i < 25_000; i++)
            {
                text.Clear();
                string lineBreak = i % 8 == 0 ? "\r\n" : i % 31 == 0 ? "\r" : "\n";
                int lines = random.Next(1, 8);
                for (int line = 0; line < lines; line++)
                {
                    // Mostly well-formed neighbours: small, often equal, indentations.
                    text.Append(' ', random.Next(4) switch { 0 => random.Next(5), 1 => 2, _ => 0 });
                    text.Append(s_lines[random.Next(s_lines.Length)]);
                    if (line < lines - 1 || random.Next(4) != 0)
                    {
                        text.Append(lineBreak);
                    }
                }
                AssertSameAsGrammar(text.ToString());
            }
        }

        private static void AssertSameAsGrammar(string text) => AssertSameAsGrammar(text, s_options);

        private static void AssertSameAsGrammar(string text, YamlReaderOptions options)
        {
            byte[] input = Encoding.UTF8.GetBytes(text);
            if (input.Length < 2)
            {
                return;
            }

            var direct = new Utf8YamlReader(input, isFinalBlock: true, new YamlReaderState(options));
            var grammar = new Utf8YamlReader(SequenceFactory.Split(input, input.Length / 2).Value, isFinalBlock: true, new YamlReaderState(options));
            int count = 0;
            while (true)
            {
                string expected = Next(ref grammar);
                string actual = Next(ref direct);
                count++;
                if (expected != actual)
                {
                    Assert.Fail($"Token {count} of:\n{text}\nexpected {expected}\nactual   {actual}");
                }
                if (expected.Length == 0 || expected[0] == '!')
                {
                    return;
                }
            }
        }

        /// <summary>Everything the next token shows, its position in the source for slices included; "" at the end.</summary>
        private static string Next(ref Utf8YamlReader reader)
        {
            try
            {
                if (!reader.Read())
                {
                    return "";
                }
            }
            catch (YamlException e)
            {
                return "!" + e.Message;
            }

            return ChunkingTests.Describe(ref reader, 0)
                + $"|{reader.YamlRawTokenStart}|{reader.YamlRawTokenLine}|{reader.YamlRawTokenColumn}|{reader.YamlTokenParentIndent}|{reader.IsInArray}";
        }
    }
}
