// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Text.Yaml.Nodes;
using System.Text.Yaml.Serialization.Metadata;
using System.Text.Yaml.Serialization.Tests;
using Xunit;

namespace System.Text.Yaml.Schema.Tests
{
    public sealed class YamlSchemaExporterTests_Reflection() : YamlSchemaExporterTests(YamlSerializerWrapper.StringSerializer)
    {
        [Theory]
        [InlineData(false, """{"type":["object","null"],"properties":{"Name":{"type":["string","null"]},"ReadOnlyProperty":{"type":"integer"},"ReadOnlyCollectionProperty":{"type":"array","items":{"type":"integer"}}}}""")]
        [InlineData(true, """{"type":["object","null"],"properties":{"Name":{"type":["string","null"]},"ReadOnlyCollectionProperty":{"type":"array","items":{"type":"integer"}}}}""")]
        public void IgnoreReadOnlyProperties_ReturnsExpectedSchema(bool ignoreReadOnlyProperties, string expectedYamlSchema)
        {
            var options = new YamlSerializerOptions(Serializer.DefaultOptions)
            {
                IgnoreReadOnlyProperties = ignoreReadOnlyProperties,
            };

            YamlNode schema = options.GetYamlSchemaAsNode(typeof(PocoWithReadOnlyProperties));
            AssertValidYamlSchema(typeof(PocoWithReadOnlyProperties), expectedYamlSchema, schema);
        }

        [Theory]
        [InlineData(false, """{"type":["object","null"],"properties":{"Value":{"type":"integer"},"ReadOnlyValue":{"type":"integer"}}}""")]
        [InlineData(true, """{"type":["object","null"],"properties":{"Value":{"type":"integer"}}}""")]
        public void IgnoreReadOnlyFields_ReturnsExpectedSchema(bool ignoreReadOnlyFields, string expectedYamlSchema)
        {
            var options = new YamlSerializerOptions(Serializer.DefaultOptions)
            {
                IncludeFields = true,
                IgnoreReadOnlyFields = ignoreReadOnlyFields,
            };

            YamlNode schema = options.GetYamlSchemaAsNode(typeof(PocoWithReadOnlyField));
            AssertValidYamlSchema(typeof(PocoWithReadOnlyField), expectedYamlSchema, schema);
        }

        [Fact]
        [Trait("category", "jsonoutput")]
        public void ContractCustomizerRemovingGetterAndSetter_PropertyExcludedFromSchema()
        {
            var options = new YamlSerializerOptions(Serializer.DefaultOptions)
            {
                TypeInfoResolver = new DefaultYamlTypeInfoResolver
                {
                    Modifiers =
                    {
                        static typeInfo =>
                        {
                            foreach (YamlPropertyInfo property in typeInfo.Properties)
                            {
                                if (property.Name == nameof(PocoWithCustomizedProperties.Name))
                                {
                                    property.Get = null;
                                    property.Set = null;
                                }
                            }
                        }
                    }
                }
            };

            YamlNode schema = options.GetYamlSchemaAsNode(typeof(PocoWithCustomizedProperties));
            AssertValidYamlSchema(typeof(PocoWithCustomizedProperties), """{"type":["object","null"],"properties":{"Age":{"type":"integer"}}}""", schema);

            // The schema should be consistent with the serializer, which also omits the property.
            string yaml = YamlSerializer.Serialize(new PocoWithCustomizedProperties { Name = "name", Age = 42 }, options);
            Assert.Equal("""{"Age":42}""", yaml);
        }

        [Theory]
        [InlineData(false, """{"type":["object","null"],"properties":{"Name":{"type":["string","null"]},"Age":{"type":"integer"}}}""")]
        [InlineData(true, """{"type":["object","null"],"properties":{"Age":{"type":"integer"}}}""")]
        public void ContractCustomizerRemovingSetter_RespectsIgnoreReadOnlyProperties(bool ignoreReadOnlyProperties, string expectedYamlSchema)
        {
            var options = new YamlSerializerOptions(Serializer.DefaultOptions)
            {
                IgnoreReadOnlyProperties = ignoreReadOnlyProperties,
                TypeInfoResolver = new DefaultYamlTypeInfoResolver
                {
                    Modifiers =
                    {
                        static typeInfo =>
                        {
                            foreach (YamlPropertyInfo property in typeInfo.Properties)
                            {
                                if (property.Name == nameof(PocoWithCustomizedProperties.Name))
                                {
                                    property.Set = null;
                                }
                            }
                        }
                    }
                }
            };

            YamlNode schema = options.GetYamlSchemaAsNode(typeof(PocoWithCustomizedProperties));
            AssertValidYamlSchema(typeof(PocoWithCustomizedProperties), expectedYamlSchema, schema);
        }

        public class PocoWithCustomizedProperties
        {
            public string? Name { get; set; }
            public int Age { get; set; }
        }

        public class PocoWithReadOnlyProperties
        {
            public string? Name { get; set; }
            public int ReadOnlyProperty => 42;
            public List<int> ReadOnlyCollectionProperty { get; } = new();
        }

        public class PocoWithReadOnlyField
        {
            public int Value;
            public readonly int ReadOnlyValue = 42;
        }
    }
}
