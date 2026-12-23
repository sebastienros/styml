// Copyright (c) Sébastien Ros. Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Yaml.Serialization;
using System.Text.Yaml.Serialization.Metadata;
using System.Threading.Tasks;
using Xunit;

namespace System.Text.Yaml.Tests
{
    public class CacheBoundsTests
    {
        private class KeyLengthPoco
        {
            public string? Value { get; set; }
        }

        private class ExtensionDataPoco
        {
            [YamlExtensionData]
            public Dictionary<string, YamlElement>? Data { get; set; }
        }

        [Flags]
        private enum BlockCacheFlags
        {
            First = 1,
            Second = 2,
        }

        [Fact]
        public void YamlDocument_LargeBlockMappingFollowedByEscapedKeyMapping()
        {
            const int propertyCount = 10_001;
            var sb = new StringBuilder(propertyCount * 16 + 64);
            sb.AppendLine("-");
            for (int i = 0; i < propertyCount; i++)
            {
                sb.Append("  k").Append(i).AppendLine(": 1");
            }
            sb.AppendLine("-");
            sb.AppendLine("""  "\u0061": 1""");

            var options = new YamlDocumentOptions { DuplicateKeyHandling = YamlDuplicateKeyHandling.Error };
            using YamlDocument doc = YamlDocument.Parse(sb.ToString(), options);
            Assert.Equal(2, doc.RootElement.GetArrayLength());
            Assert.Equal(1, doc.RootElement[1].GetProperty("a").GetInt32());

            // And a duplicate with an escaped key after a large block mapping is still rejected.
            sb.AppendLine("  a: 2");
            Assert.Throws<YamlException>(() => YamlDocument.Parse(sb.ToString(), options));
        }

        [Theory]
        [InlineData(255, false, true)]
        [InlineData(256, false, true)]
        [InlineData(257, false, false)]
        [InlineData(255, true, true)]
        [InlineData(256, true, true)]
        [InlineData(257, true, false)]
        public void PropertyCache_LongUnmappedBlockKeys_AreBounded(int nameLength, bool caseInsensitive, bool expectedCached)
        {
            YamlSerializerOptions options = CreateOptions(nameof(KeyLengthPoco.Value), caseInsensitive);
            string unmappedName = new('b', nameLength);
            string yaml = $"Value: \"42\"\n{unmappedName}: ignored\n";

            KeyLengthPoco result = YamlSerializer.Deserialize<KeyLengthPoco>(yaml, options)!;
            Assert.Equal("42", result.Value);
            Assert.Equal(expectedCached ? 2 : 1, GetUtf8PropertyCache(options.GetTypeInfo(typeof(KeyLengthPoco))).Length);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void PropertyCache_LongUnmappedBlockKeys_DoNotAccumulate(bool caseInsensitive)
        {
            YamlSerializerOptions options = CreateOptions(nameof(KeyLengthPoco.Value), caseInsensitive);
            string prefix = new('a', 509);

            for (int i = 0; i < 100; i++)
            {
                string unmappedName = prefix + i.ToString("D3");
                string yaml = $"Value: \"42\"\n{unmappedName}: ignored\n";

                Assert.Equal("42", YamlSerializer.Deserialize<KeyLengthPoco>(yaml, options)!.Value);
            }

            Assert.Single(GetUtf8PropertyCache(options.GetTypeInfo(typeof(KeyLengthPoco))).Cast<object>());
        }

        [Theory]
        [InlineData('b', 255, true)]
        [InlineData('b', 256, true)]
        [InlineData('b', 257, false)]
        [InlineData('\u00E9', 127, true)]
        [InlineData('\u00E9', 128, true)]
        [InlineData('\u00E9', 129, false)]
        public void PropertyCache_UnmappedBlockKeyBound_UsesUnescapedUtf8Length(char character, int charCount, bool expectedCached)
        {
            YamlSerializerOptions options = CreateOptions(nameof(KeyLengthPoco.Value), caseInsensitive: false);
            string unmappedName = new(character, charCount);
            string yaml = $"{unmappedName}: \"42\"\n";

            Assert.Null(YamlSerializer.Deserialize<KeyLengthPoco>(yaml, options)!.Value);
            Assert.Equal(expectedCached ? 1 : 0, GetUtf8PropertyCache(options.GetTypeInfo(typeof(KeyLengthPoco))).Length);
        }

        [Theory]
        [InlineData(256, true)]
        [InlineData(257, false)]
        public void PropertyCache_DoubleQuotedEscapedBlockKeyBound_UsesUnescapedUtf8Length(int unescapedLength, bool expectedCached)
        {
            YamlSerializerOptions options = CreateOptions(nameof(KeyLengthPoco.Value), caseInsensitive: false);
            // Each "\t" escape is 2 raw bytes in YAML but 1 unescaped UTF-8 byte.
            string escapedKey = string.Concat(Enumerable.Repeat("\\t", unescapedLength));
            string yaml = $"\"{escapedKey}\": \"42\"\n";

            Assert.Null(YamlSerializer.Deserialize<KeyLengthPoco>(yaml, options)!.Value);
            Assert.Equal(expectedCached ? 1 : 0, GetUtf8PropertyCache(options.GetTypeInfo(typeof(KeyLengthPoco))).Length);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void PropertyCache_LongDeclaredBlockKey_IsNotCapped(bool caseInsensitive)
        {
            string declaredName = new('a', 512);
            string incomingName = caseInsensitive ? declaredName.ToUpperInvariant() : declaredName;
            YamlSerializerOptions options = CreateOptions(declaredName, caseInsensitive);
            string yaml = $"{incomingName}: \"42\"\n";

            Assert.Equal("42", YamlSerializer.Deserialize<KeyLengthPoco>(yaml, options)!.Value);
            Assert.Single(GetUtf8PropertyCache(options.GetTypeInfo(typeof(KeyLengthPoco))).Cast<object>());
            Assert.Equal("42", YamlSerializer.Deserialize<KeyLengthPoco>(yaml, options)!.Value);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task PropertyCache_LongUnmappedBlockKey_PreservesExtensionData(bool asyncRead)
        {
            string propertyName = new('a', 1024);
            string yaml = $"{propertyName}: 42\n";
            var options = new YamlSerializerOptions
            {
                DefaultBufferSize = 16,
                TypeInfoResolver = new DefaultYamlTypeInfoResolver(),
            };

            ExtensionDataPoco result;
            if (asyncRead)
            {
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(yaml));
                result = (await YamlSerializer.DeserializeAsync<ExtensionDataPoco>(stream, options))!;
            }
            else
            {
                result = YamlSerializer.Deserialize<ExtensionDataPoco>(yaml, options)!;
            }

            Assert.Equal(42, result.Data![propertyName].GetInt32());
            Assert.Empty(GetUtf8PropertyCache(options.GetTypeInfo(typeof(ExtensionDataPoco))).Cast<object>());
        }

        [Fact]
        public void PropertyCache_LongUnmappedBlockKey_PreservesErrorPath()
        {
            string propertyName = new('a', 1024);
            string yaml = $"{propertyName}: 42\n";
            var options = new YamlSerializerOptions
            {
                UnmappedMemberHandling = YamlUnmappedMemberHandling.Disallow,
                TypeInfoResolver = new DefaultYamlTypeInfoResolver(),
            };

            YamlException ex = Assert.Throws<YamlException>(() => YamlSerializer.Deserialize<KeyLengthPoco>(yaml, options));
            Assert.Equal("$." + propertyName, ex.Path);
            Assert.Contains(propertyName, ex.Message);
        }

        [Theory]
        [InlineData(1023, false, true)]
        [InlineData(1024, false, true)]
        [InlineData(1025, false, false)]
        [InlineData(1024, true, true)]
        [InlineData(1025, true, false)]
        public void EnumCache_LongCompositeNames_InBlockYaml_AreBounded(int nameLength, bool quoted, bool expectedCached)
        {
            var options = new YamlSerializerOptions { TypeInfoResolver = new DefaultYamlTypeInfoResolver() };
            options.Converters.Add(new YamlStringEnumConverter<BlockCacheFlags>());
            options.MakeReadOnly();

            string name = nameof(BlockCacheFlags.First) + "," +
                new string(' ', nameLength - nameof(BlockCacheFlags.First).Length - nameof(BlockCacheFlags.Second).Length - 1) +
                nameof(BlockCacheFlags.Second);
            string yaml = quoted ? $"\"{name}\"\n" : $"{name}\n";

            YamlConverter converter = options.GetConverter(typeof(BlockCacheFlags));
            FieldInfo? cacheField = converter.GetType().GetField("_nameCacheForReading", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(cacheField);
            var cache = Assert.IsType<ConcurrentDictionary<string, ulong>>(cacheField!.GetValue(converter));

            for (int i = 0; i < 2; i++)
            {
                Assert.Equal(BlockCacheFlags.First | BlockCacheFlags.Second, YamlSerializer.Deserialize<BlockCacheFlags>(yaml, options));
                Assert.Equal(expectedCached, cache.ContainsKey(name));
            }
        }

        private static YamlSerializerOptions CreateOptions(string propertyName, bool caseInsensitive)
            => new()
            {
                PropertyNameCaseInsensitive = caseInsensitive,
                TypeInfoResolver = new DefaultYamlTypeInfoResolver
                {
                    Modifiers =
                    {
                        typeInfo =>
                        {
                            if (typeInfo.Type == typeof(KeyLengthPoco))
                            {
                                typeInfo.Properties[0].Name = propertyName;
                            }
                        }
                    }
                }
            };

        private static Array GetUtf8PropertyCache(YamlTypeInfo typeInfo)
        {
            FieldInfo? cacheField = typeof(YamlTypeInfo).GetField("_utf8PropertyCache", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(cacheField);
            return (Array)cacheField!.GetValue(typeInfo)!;
        }
    }
}
