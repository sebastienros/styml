// Copyright (c) Sébastien Ros. Licensed under the MIT license.

using System.Collections.Generic;
using System.Linq;
using System.Text.Yaml.Serialization;
using System.Text.Yaml.Serialization.Metadata;
using Xunit;

namespace System.Text.Yaml.Tests
{
    public class SetterOnlyCollectionTests
    {
        public class WithSetterOnlyCollections
        {
            private string _name = "";
            private int[] _array = [];
            private List<int> _list = [];
            private Dictionary<string, int> _dictionary = [];
            private IEnumerable<int> _enumerable = [];

            public string Name { set => _name = value; }
            public int[] Array { set => _array = value; }
            public List<int> List { set => _list = value; }
            public Dictionary<string, int> Dictionary { set => _dictionary = value; }
            public IEnumerable<int> Enumerable { set => _enumerable = value; }

            public string GetName() => _name;
            public int[] GetArray() => _array;
            public List<int> GetList() => _list;
            public Dictionary<string, int> GetDictionary() => _dictionary;
            public IEnumerable<int> GetEnumerable() => _enumerable;
        }

        public class WithRequiredSetterOnlyCollections
        {
            private List<int> _list = [];
            private Dictionary<string, int> _dictionary = [];
            private IEnumerable<int> _enumerable = [];

            [YamlRequired]
            public List<int> List { set => _list = value; }

            [YamlRequired]
            public Dictionary<string, int> Dictionary { set => _dictionary = value; }

            [YamlRequired]
            public IEnumerable<int> Enumerable { set => _enumerable = value; }

            public List<int> GetList() => _list;
            public Dictionary<string, int> GetDictionary() => _dictionary;
            public IEnumerable<int> GetEnumerable() => _enumerable;
        }

        public class WithSetterOnlyProperty<T>
        {
            internal T? _value;
            public T? Value { set => _value = value; }
            public T? GetValue() => _value;
        }

        private const string BlockYaml = """
            Name: Hello
            Array:
              - 1
              - 2
            List:
              - 10
              - 20
            Dictionary:
              first: 100
              second: 200
            Enumerable:
              - 7
              - 8
              - 9
            """;

        private const string RequiredBlockYaml = """
            List:
              - 1
            Dictionary:
              key: 2
            Enumerable:
              - 3
            """;

        private const string MissingRequiredBlockYaml = """
            List:
              - 1
            Dictionary:
              key: 2
            """;

        [Fact]
        public void Reflection_DeserializesBlockYamlIntoSetterOnlyCollections()
        {
            WithSetterOnlyCollections result = YamlSerializer.Deserialize<WithSetterOnlyCollections>(BlockYaml)!;

            Assert.Equal("Hello", result.GetName());
            Assert.Equal([1, 2], result.GetArray());
            Assert.Equal([10, 20], result.GetList());
            Assert.Equal(100, result.GetDictionary()["first"]);
            Assert.Equal(200, result.GetDictionary()["second"]);
            Assert.Equal([7, 8, 9], result.GetEnumerable().ToArray());
        }

        [Fact]
        public void SourceGen_DeserializesBlockYamlIntoSetterOnlyCollections()
        {
            WithSetterOnlyCollections result = YamlSerializer.Deserialize(
                BlockYaml,
                SetterOnlyCollectionTestContext.Default.WithSetterOnlyCollections)!;

            Assert.Equal("Hello", result.GetName());
            Assert.Equal([1, 2], result.GetArray());
            Assert.Equal([10, 20], result.GetList());
            Assert.Equal(100, result.GetDictionary()["first"]);
            Assert.Equal(200, result.GetDictionary()["second"]);
            Assert.Equal([7, 8, 9], result.GetEnumerable().ToArray());
        }

        [Fact]
        public void Reflection_RequiredSetterOnlyCollections_FromBlockYaml()
        {
            WithRequiredSetterOnlyCollections result = YamlSerializer.Deserialize<WithRequiredSetterOnlyCollections>(RequiredBlockYaml)!;

            Assert.Equal(1, Assert.Single(result.GetList()));
            Assert.Equal(2, result.GetDictionary()["key"]);
            Assert.Equal(3, Assert.Single(result.GetEnumerable()));

            Assert.Throws<YamlException>(() => YamlSerializer.Deserialize<WithRequiredSetterOnlyCollections>(MissingRequiredBlockYaml));
        }

        [Fact]
        public void SourceGen_RequiredSetterOnlyCollections_FromBlockYaml()
        {
            WithRequiredSetterOnlyCollections result = YamlSerializer.Deserialize(
                RequiredBlockYaml,
                SetterOnlyCollectionTestContext.Default.WithRequiredSetterOnlyCollections)!;

            Assert.Equal(1, Assert.Single(result.GetList()));
            Assert.Equal(2, result.GetDictionary()["key"]);
            Assert.Equal(3, Assert.Single(result.GetEnumerable()));

            Assert.Throws<YamlException>(() => YamlSerializer.Deserialize(
                MissingRequiredBlockYaml,
                SetterOnlyCollectionTestContext.Default.WithRequiredSetterOnlyCollections));
        }

        [Fact]
        public void SetterOnlyCollection_EmptyAndNullBlockValues()
        {
            const string yaml = """
                Name: Empty
                Array: []
                List:
                Dictionary: {}
                Enumerable: []
                """;

            WithSetterOnlyCollections result = YamlSerializer.Deserialize<WithSetterOnlyCollections>(yaml)!;

            Assert.Equal("Empty", result.GetName());
            Assert.Empty(result.GetArray());
            Assert.Null(result.GetList());
            Assert.Empty(result.GetDictionary());
            Assert.Empty(result.GetEnumerable());
        }

        [Fact]
        public void SetterOnlyCollection_DefaultAndCustomModifier_BlockYaml()
        {
            const string listYaml = """
                Value:
                  - 1
                  - 2
                  - 3
                """;
            const string dictYaml = """
                Value:
                  key: value
                """;

            var blockOptions = new YamlSerializerOptions { WriteStyle = YamlWriterStyle.Block, NewLine = "\n" };

            WithSetterOnlyProperty<List<int>> listResult = YamlSerializer.Deserialize<WithSetterOnlyProperty<List<int>>>(listYaml)!;
            Assert.Equal([1, 2, 3], listResult.GetValue());
            Assert.Equal("- 1\n- 2\n- 3\n", YamlSerializer.Serialize(listResult.GetValue(), blockOptions));

            WithSetterOnlyProperty<Dictionary<string, string>> dictResult = YamlSerializer.Deserialize<WithSetterOnlyProperty<Dictionary<string, string>>>(dictYaml)!;
            Assert.Equal("value", dictResult.GetValue()!["key"]);
            Assert.Equal("key: value\n", YamlSerializer.Serialize(dictResult.GetValue(), blockOptions));

            bool customSetterInvoked = false;
            var customOptions = new YamlSerializerOptions
            {
                TypeInfoResolver = new DefaultYamlTypeInfoResolver
                {
                    Modifiers =
                    {
                        typeInfo =>
                        {
                            if (typeInfo.Type != typeof(WithSetterOnlyProperty<List<int>>))
                            {
                                return;
                            }

                            YamlPropertyInfo property = Assert.Single(typeInfo.Properties);
                            Assert.NotNull(property.Set);
                            property.Set = (obj, val) =>
                            {
                                customSetterInvoked = true;
                                ((WithSetterOnlyProperty<List<int>>)obj)._value = (List<int>?)val;
                            };
                        }
                    }
                }
            };

            WithSetterOnlyProperty<List<int>> modified = YamlSerializer.Deserialize<WithSetterOnlyProperty<List<int>>>(listYaml, customOptions)!;
            Assert.True(customSetterInvoked);
            Assert.Equal([1, 2, 3], modified.GetValue());
        }
    }

    [YamlSerializable(typeof(SetterOnlyCollectionTests.WithSetterOnlyCollections))]
    [YamlSerializable(typeof(SetterOnlyCollectionTests.WithRequiredSetterOnlyCollections))]
    internal partial class SetterOnlyCollectionTestContext : YamlSerializerContext
    {
    }
}
