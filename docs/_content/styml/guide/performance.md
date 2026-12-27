---
title: Performance
description: Benchmarks of Styml against Meziantou.Framework.Yaml, VYaml, SharpYaml and YamlDotNet, with System.Text.Json on the same data as JSON, and how to keep it fast.
---

Styml keeps System.Text.Json's design: a UTF-8 reader and writer over spans, pooled buffers, a document that rents its
storage, and cached contracts. In the benchmarks below it is, on average over the documents, the fastest of the .NET
YAML libraries at deserializing, serializing and building the mutable DOM; Meziantou.Framework.Yaml is faster at
tokenizing and at parsing a read-only document. System.Text.Json, handling the same data as JSON, is the reference.

## Benchmarks

Styml against Meziantou.Framework.Yaml, VYaml, SharpYaml and YamlDotNet, with System.Text.Json reading or writing the
same data as JSON as the reference, measured with BenchmarkDotNet on the documents of `bench/corpus` (a Compose file,
Kubernetes manifests, an OpenAPI description, a list of records, a CI workflow). The charts and the first two tables are
the Kubernetes manifests (`k8s-m`); the versions, the machine and the date of the run are in the README and in
docs/benchmarks. These results are copied from the README, which the benchmark tooling updates:

<!-- include:benchmarks -->
![Deserialize, source-generated, k8s-m: Styml 203 µs and 188.8 KB allocated; time against it: Meziantou 1.22×, VYaml 1.84×, SharpYaml 5.03×, YamlDotNet 8.69×, System.Text.Json (JSON) 0.86×. Smaller is better.](https://raw.githubusercontent.com/sebastienros/styml/main/docs/benchmarks/charts/deserialize-sourcegen.png)

![Serialize, source-generated, k8s-m: Styml 52 µs and 73.1 KB allocated; time against it: Styml, reused buffer 0.99×, Meziantou 1.08×, VYaml 1.89×, SharpYaml 3.42×, YamlDotNet 31.66×, System.Text.Json (JSON) 0.76×. Smaller is better.](https://raw.githubusercontent.com/sebastienros/styml/main/docs/benchmarks/charts/serialize-sourcegen.png)

![DOM parse, k8s-m: Styml YamlDocument 144 µs and 72 B allocated; time against it: Styml YamlNode 2.26×, Meziantou YamlDocument 0.81×, Meziantou YamlNode 3.29×, SharpYaml 8.31×, YamlDotNet 10.34×, JsonDocument (JSON) 1.09×, JsonNode (JSON) 2.29×. Smaller is better.](https://raw.githubusercontent.com/sebastienros/styml/main/docs/benchmarks/charts/dom-parse.png)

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
<!-- /include:benchmarks -->

Every row of every document, the method and how to run the benchmarks:
[docs/benchmarks](https://github.com/sebastienros/styml/blob/main/docs/benchmarks/README.md).

## Keep it fast

- **Reuse the options.** `YamlSerializerOptions` caches the contract of each type: a new instance per call builds
  them again. Keep one per configuration, in a static field or in dependency injection.
- **Use a source-generated context.** It builds contracts at compile time, starts faster and allocates less:
  [Source generation](source-generation.md).
- **Read and write UTF-8.** `SerializeToUtf8Bytes`, `Deserialize(ReadOnlySpan<byte>)` and the stream overloads skip
  the conversion from and to UTF-16 strings.
- **Read with YamlDocument.** It allocates the document object alone, and returns its storage to the pool on
  `Dispose`. `YamlNode` builds objects, for documents you change.
- **Stream documents.** `DeserializeAsyncEnumerable` reads a stream of documents one at a time.
