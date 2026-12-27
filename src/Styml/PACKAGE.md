## About

Styml is a YAML 1.2 library for .NET with the API of System.Text.Json: `YamlSerializer`, `Utf8YamlReader`,
`Utf8YamlWriter`, `YamlDocument`, `YamlNode`, converters and a source generator, in the `System.Text.Yaml` namespace.

## How to use

```csharp
using System.Text.Yaml;
using System.Text.Yaml.Serialization;

var service = new Service("web", "nginx:1.27", [80, 443], new() { ["TIER"] = "front", ["REPLICAS"] = "3" });

string yaml = YamlSerializer.Serialize(service);
// Name: web
// Image: nginx:1.27
// Ports:
// - 80
// - 443
// Environment:
//   TIER: front
//   REPLICAS: "3"

Service? back = YamlSerializer.Deserialize<Service>(yaml);

// The same with a source-generated context, for trimming and Native AOT.
string generated = YamlSerializer.Serialize(service, AppYamlContext.Default.Service);

public record Service(string Name, string Image, int[] Ports, Dictionary<string, string> Environment);

[YamlSerializable(typeof(Service))]
internal partial class AppYamlContext : YamlSerializerContext;
```

## Relationship with System.Text.Json

Styml is a clone of System.Text.Json from dotnet/runtime (`main`, commit `376a9500edbe`), renamed and adapted to YAML 1.2: the same
API shape (the serializer and its options, the reader, the writer, the DOM, converters, the contract model and the
source generator), in the `System.Text.Yaml` namespace, plus what YAML adds: anchors and aliases, tags and tag-based
polymorphism, block and flow styles, scalar styles and comments, schemas, merge keys, collection keys and
multi-document streams. It writes block YAML by default and JSON as an option. Styml is an independent project, not a
Microsoft or .NET Foundation product; most of its code is System.Text.Json's, under the MIT license of the .NET
Foundation and its contributors, and the package carries THIRD-PARTY-NOTICES.txt.

## Benchmarks

Styml against Meziantou.Framework.Yaml 2.0.23, VYaml 1.6.1, SharpYaml 3.17.0 and YamlDotNet 18.1.1, with
System.Text.Json on the same data as JSON as the reference; .NET 11.0.0, Apple M4 Pro, BenchmarkDotNet ShortRun. The
first two tables are the Kubernetes manifests of the repository's benchmark corpus (76 KB).

<!-- panel:pivot -->
Mean time on k8s-m (microseconds; smaller is better):

| Scenario | Styml | Meziantou | VYaml | SharpYaml | YamlDotNet | System.Text.Json |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Deserialize, source-generated | **202.7** | 247.2 | 373.1 | 1,020.0 | 1,761.5 | 175.3 |
| Deserialize, reflection | **198.2** | 246.1 | n/a | 1,334.1 | 1,984.4 | 174.6 |
| Serialize, source-generated | **51.7** | 55.8 | 97.7 | 177.0 | 1,636.6 | 39.2 |
| Serialize, reused buffer | **50.9** | 53.2 | 97.7 | 177.0 | — | — |
| DOM parse (`YamlDocument`, `JsonDocument`) | **143.6** | 116.6 | n/a | 1,193.1 | 1,485.6 | 156.2 |
| DOM parse, mutable (`YamlNode`, `JsonNode`) | **324.4** | 472.9 | n/a | 1,193.1 | 1,485.6 | 328.3 |
| Tokenize | **109.0** | 82.2 | 358.3 | 866.5 | 1,139.9 | 119.5 |

Allocated on k8s-m (smaller is better):

| Scenario | Styml | Meziantou | VYaml | SharpYaml | YamlDotNet | System.Text.Json |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Deserialize, source-generated | **188.8 KB** | 197.5 KB | 185.5 KB | 1.60 MB | 3.08 MB | 188.6 KB |
| Deserialize, reflection | **188.8 KB** | 186.3 KB | n/a | 1.84 MB | 3.13 MB | 188.6 KB |
| Serialize, source-generated | **73.1 KB** | 83.4 KB | 6.2 KB | 25.3 KB | 1.85 MB | 55.0 KB |
| Serialize, reused buffer | **0 B** | 448 B | 6.2 KB | 25.3 KB | — | — |
| DOM parse (`YamlDocument`, `JsonDocument`) | **72 B** | 344 B | n/a | 1.83 MB | 2.78 MB | 72 B |
| DOM parse, mutable (`YamlNode`, `JsonNode`) | **824.9 KB** | 1.21 MB | n/a | 1.83 MB | 2.78 MB | 809.5 KB |
| Tokenize | **0 B** | 0 B | 1.1 KB | 1.26 MB | 1.78 MB | 0 B |

Time against Styml's, the geometric mean over the five documents (below 1 is faster than Styml):

| Scenario | Styml | Meziantou | VYaml | SharpYaml | YamlDotNet | System.Text.Json |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Deserialize, source-generated | **1.00×** | 1.19× | 1.88× | 4.94× | 8.38× | 0.87× |
| Deserialize, reflection | **1.00×** | 1.23× | n/a | 6.27× | 9.45× | 0.87× |
| Serialize, source-generated | **1.00×** | 1.28× | 1.82× | 3.05× | 25.49× | 0.70× |
| Serialize, reused buffer | **1.00×** | 1.22× | 1.93× | 3.23× | — | — |
| DOM parse (`YamlDocument`, `JsonDocument`) | **1.00×** | 0.77× | n/a | 7.78× | 9.46× | 0.93× |
| DOM parse, mutable (`YamlNode`, `JsonNode`) | **1.00×** | 1.34× | n/a | 3.51× | 4.26× | 0.99× |
| Tokenize | **1.00×** | 0.70× | 3.20× | 7.32× | 9.47× | 0.98× |
<!-- /panel:pivot -->

## More

The repository's README covers every option and behaviour with tested samples, YAML conformance and the charts:
https://github.com/sebastienros/styml. The options reference: https://github.com/sebastienros/styml/blob/main/docs/options.md.
