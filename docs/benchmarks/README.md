# Benchmarks

Styml against the YAML libraries for .NET, with System.Text.Json on the equivalent JSON as the reference: what reading
and writing the same data costs when it is YAML instead of JSON. The README carries the summary; this page has every
row.

## What is measured

| | |
| --- | --- |
| Libraries | Styml (the commit below), Meziantou.Framework.Yaml 2.0.23, VYaml 1.6.1, SharpYaml 3.17.0, YamlDotNet 18.1.1, System.Text.Json 11.0.0 (in-box) |
| Documents | `bench/corpus`, the five medium documents: `compose-m` (a Compose file, 44 KB), `k8s-m` (Kubernetes manifests, 76 KB), `openapi-m` (an OpenAPI description, 91 KB), `records-m` (a list of records, 96 KB), `workflow-m` (a CI workflow, 25 KB), each with a JSON twin of the same data |
| Machine | Apple M4 Pro (14 cores, 48 GB), macOS 27.3.1 |
| Runtime | .NET 11.0.0 (SDK 11.0.100), Arm64 RyuJIT |
| Harness | BenchmarkDotNet 0.16.0-preview.2, ShortRun job (3 warm-up and 3 measured iterations) with 3 launches, out of process, memory diagnoser on |
| Date and commit | 2026-12-26, commit `d78bccf`, with YamlDotNet 18.1.1 in place of the 18.1.2 it pins |

Each scenario reads or writes one whole document per call:

- **Deserialize, source-generated:** UTF-8 bytes to the object model, through each library's generated contract
  (Styml's `YamlSerializerContext`, Meziantou's generated serializer context, YamlDotNet's static context, SharpYaml's
  generated serializer, VYaml's generated formatters, System.Text.Json's `JsonSerializerContext`).
- **Deserialize, reflection:** the same with reflection. VYaml has no reflection serializer.
- **Serialize, source-generated:** the object model to YAML (System.Text.Json: to JSON). Styml's and Meziantou's main
  rows return a new `byte[]` (`YamlSerializer.SerializeToUtf8Bytes`); Styml's "reused writer and buffer" row writes into
  a reused `Utf8YamlWriter` and buffer, the like-for-like of Meziantou's "reused buffer" row and of SharpYaml's and
  VYaml's rows, which write into reused buffers (Meziantou's and SharpYaml's are UTF-16). YamlDotNet returns a `string`.
- **DOM parse:** a whole document into each library's document model: Styml's `YamlDocument` and `YamlNode`, Meziantou's
  `YamlDocument` and its mutable model (the "`YamlNode`" row, a `YamlStream`), YamlDotNet's `YamlStream`, SharpYaml's
  `YamlStream`, System.Text.Json's `JsonDocument` and `JsonNode`. VYaml has no DOM. Styml's `YamlDocument` and
  `JsonDocument` rent their storage from the array pool and return it on dispose, so their allocation is the document
  object alone (72 B), except Styml's on `workflow-m`. The time ratios of this scenario are against `YamlDocument`.
- **Tokenize:** the reader alone, every token to the end.

YamlDotNet, SharpYaml and Meziantou's mutable DOM read the document as a string decoded in setup; Styml, VYaml,
System.Text.Json and Meziantou's other rows read UTF-8 bytes.

Every library runs with its default options; Styml writes block style. A setup check runs before any timing and fails
the run if two libraries do not read or write the same data. The ratio columns compare each row with Styml's on the
same document: below 1 is faster or smaller than Styml.

## How to run

```sh
dotnet build bench/Styml.Benchmarks -c Release
sh bench/run-panel.sh
python3 bench/report-panel.py bench/results/Panel/net11.0/results full
python3 bench/report-panel.py bench/results/Panel/net11.0/results pivot README.md src/Styml/PACKAGE.md
python3 bench/charts/generate_charts.py --readme README.md --page docs/benchmarks/README.md
```

`bench/run-panel.sh` waits for a quiet machine (1-minute load below 6, 5-minute below 8) before each class and logs the
loads. The numbers on this page are one such run, with one document measured again (see the end); ShortRun's error
columns are wide by design, so a difference of a few percent between two libraries is within the noise.

## Charts

One chart per scenario on the Kubernetes manifests (`k8s-m`), made by `bench/charts/generate_charts.py` from the run's
reports: duration and allocation, one bar per library, Styml in indigo and System.Text.Json in grey as the reference.

<!-- panel:charts -->
![Deserialize, source-generated, k8s-m: Styml 203 µs and 188.8 KB allocated; time against it: Meziantou 1.22×, VYaml 1.84×, SharpYaml 5.03×, YamlDotNet 8.69×, System.Text.Json (JSON) 0.86×. Smaller is better.](charts/deserialize-sourcegen.png)

![Deserialize, reflection, k8s-m: Styml 198 µs and 188.8 KB allocated; time against it: Meziantou 1.24×, SharpYaml 6.73×, YamlDotNet 10.01×, System.Text.Json (JSON) 0.88×. Smaller is better.](charts/deserialize-reflection.png)

![Serialize, source-generated, k8s-m: Styml 52 µs and 73.1 KB allocated; time against it: Styml, reused buffer 0.99×, Meziantou 1.08×, VYaml 1.89×, SharpYaml 3.42×, YamlDotNet 31.66×, System.Text.Json (JSON) 0.76×. Smaller is better.](charts/serialize-sourcegen.png)

![DOM parse, k8s-m: Styml YamlDocument 144 µs and 72 B allocated; time against it: Styml YamlNode 2.26×, Meziantou YamlDocument 0.81×, Meziantou YamlNode 3.29×, SharpYaml 8.31×, YamlDotNet 10.34×, JsonDocument (JSON) 1.09×, JsonNode (JSON) 2.29×. Smaller is better.](charts/dom-parse.png)

![Tokenize (the reader alone), k8s-m: Styml 109 µs and 0 B allocated; time against it: Meziantou 0.75×, VYaml 3.29×, SharpYaml 7.95×, YamlDotNet 10.46×, System.Text.Json (JSON) 1.10×. Smaller is better.](charts/tokenize.png)
<!-- /panel:charts -->

## Results

### Deserialize, source-generated

| Document | Library | Mean (µs) | Error (µs) | Time vs Styml | Allocated | Allocated vs Styml |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| compose-m | Styml | 118.2 | 1.5 | 1.00 | 151.7 KB | 1.00 |
| compose-m | Meziantou | 138.7 | 18.8 | 1.17 | 153.1 KB | 1.01 |
| compose-m | YamlDotNet | 898.8 | 15.2 | 7.61 | 1.59 MB | 10.76 |
| compose-m | SharpYaml | 577.6 | 27.3 | 4.89 | 861.3 KB | 5.68 |
| compose-m | VYaml | 204.6 | 5.1 | 1.73 | 151.2 KB | 1.00 |
| compose-m | System.Text.Json (JSON input) | 94.9 | 5.1 | 0.80 | 151.6 KB | 1.00 |
| k8s-m | Styml | 202.7 | 4.2 | 1.00 | 188.8 KB | 1.00 |
| k8s-m | Meziantou | 247.2 | 7.2 | 1.22 | 197.5 KB | 1.05 |
| k8s-m | YamlDotNet | 1,761.5 | 55.1 | 8.69 | 3.08 MB | 16.70 |
| k8s-m | SharpYaml | 1,020.0 | 11.7 | 5.03 | 1.60 MB | 8.67 |
| k8s-m | VYaml | 373.1 | 8.9 | 1.84 | 185.5 KB | 0.98 |
| k8s-m | System.Text.Json (JSON input) | 175.3 | 2.9 | 0.86 | 188.6 KB | 1.00 |
| openapi-m | Styml | 292.2 | 2.9 | 1.00 | 314.8 KB | 1.00 |
| openapi-m | Meziantou | 338.1 | 5.4 | 1.16 | 317.5 KB | 1.01 |
| openapi-m | YamlDotNet | 2,494.7 | 101.5 | 8.54 | 4.37 MB | 14.22 |
| openapi-m | SharpYaml | 1,371.2 | 17.0 | 4.69 | 2.35 MB | 7.66 |
| openapi-m | VYaml | 524.1 | 14.6 | 1.79 | 311.4 KB | 0.99 |
| openapi-m | System.Text.Json (JSON input) | 254.8 | 6.9 | 0.87 | 314.6 KB | 1.00 |
| records-m | Styml | 339.1 | 14.7 | 1.00 | 228.0 KB | 1.00 |
| records-m | Meziantou | 438.9 | 7.5 | 1.29 | 282.5 KB | 1.24 |
| records-m | YamlDotNet | 3,111.4 | 30.5 | 9.18 | 5.60 MB | 25.14 |
| records-m | SharpYaml | 1,795.4 | 21.7 | 5.29 | 2.92 MB | 13.09 |
| records-m | VYaml | 712.1 | 11.5 | 2.10 | 227.5 KB | 1.00 |
| records-m | System.Text.Json (JSON input) | 328.7 | 3.7 | 0.97 | 228.0 KB | 1.00 |
| workflow-m | Styml | 64.4 | 0.5 | 1.00 | 89.6 KB | 1.00 |
| workflow-m | Meziantou | 72.9 | 1.8 | 1.13 | 86.2 KB | 0.96 |
| workflow-m | YamlDotNet | 515.0 | 14.0 | 7.99 | 948.2 KB | 10.59 |
| workflow-m | SharpYaml | 310.7 | 3.0 | 4.82 | 542.7 KB | 6.06 |
| workflow-m | VYaml | 127.1 | 1.6 | 1.97 | 83.5 KB | 0.93 |
| workflow-m | System.Text.Json (JSON input) | 54.3 | 1.2 | 0.84 | 84.9 KB | 0.95 |

### Deserialize, reflection

| Document | Library | Mean (µs) | Error (µs) | Time vs Styml | Allocated | Allocated vs Styml |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| compose-m | Styml | 114.5 | 2.5 | 1.00 | 151.7 KB | 1.00 |
| compose-m | Meziantou | 129.6 | 4.2 | 1.13 | 152.0 KB | 1.00 |
| compose-m | YamlDotNet | 975.6 | 5.2 | 8.52 | 1.71 MB | 11.58 |
| compose-m | SharpYaml | 667.6 | 3.4 | 5.83 | 943.6 KB | 6.22 |
| compose-m | System.Text.Json (JSON input) | 91.8 | 0.9 | 0.80 | 151.6 KB | 1.00 |
| k8s-m | Styml | 198.2 | 1.2 | 1.00 | 188.8 KB | 1.00 |
| k8s-m | Meziantou | 246.1 | 3.1 | 1.24 | 186.3 KB | 0.99 |
| k8s-m | YamlDotNet | 1,984.4 | 52.3 | 10.01 | 3.13 MB | 16.97 |
| k8s-m | SharpYaml | 1,334.1 | 13.5 | 6.73 | 1.84 MB | 9.98 |
| k8s-m | System.Text.Json (JSON input) | 174.6 | 2.3 | 0.88 | 188.6 KB | 1.00 |
| openapi-m | Styml | 290.8 | 0.9 | 1.00 | 314.8 KB | 1.00 |
| openapi-m | Meziantou | 356.6 | 9.4 | 1.23 | 312.3 KB | 0.99 |
| openapi-m | YamlDotNet | 2,751.3 | 134.9 | 9.46 | 4.69 MB | 15.27 |
| openapi-m | SharpYaml | 1,688.6 | 45.7 | 5.81 | 2.68 MB | 8.71 |
| openapi-m | System.Text.Json (JSON input) | 255.7 | 3.4 | 0.88 | 314.6 KB | 1.00 |
| records-m | Styml | 337.7 | 4.3 | 1.00 | 228.0 KB | 1.00 |
| records-m | Meziantou | 452.9 | 7.6 | 1.34 | 228.4 KB | 1.00 |
| records-m | YamlDotNet | 3,513.3 | 159.7 | 10.40 | 5.86 MB | 26.30 |
| records-m | SharpYaml | 2,135.0 | 24.4 | 6.32 | 3.48 MB | 15.64 |
| records-m | System.Text.Json (JSON input) | 327.8 | 2.7 | 0.97 | 228.0 KB | 1.00 |
| workflow-m | Styml | 64.3 | 0.3 | 1.00 | 89.6 KB | 1.00 |
| workflow-m | Meziantou | 78.2 | 1.0 | 1.22 | 84.4 KB | 0.94 |
| workflow-m | YamlDotNet | 577.5 | 27.6 | 8.98 | 970.4 KB | 10.84 |
| workflow-m | SharpYaml | 432.3 | 3.7 | 6.72 | 617.2 KB | 6.89 |
| workflow-m | System.Text.Json (JSON input) | 53.9 | 0.6 | 0.84 | 84.9 KB | 0.95 |

### Serialize, source-generated

| Document | Library | Mean (µs) | Error (µs) | Time vs Styml | Allocated | Allocated vs Styml |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| compose-m | Styml | 36.0 | 0.6 | 1.00 | 41.3 KB | 1.00 |
| compose-m | Styml, reused writer and buffer | 35.1 | 0.4 | 0.97 | 0 B | 0.00 |
| compose-m | Meziantou | 49.4 | 1.3 | 1.37 | 48.5 KB | 1.17 |
| compose-m | Meziantou, reused buffer | 46.0 | 0.6 | 1.28 | 6.0 KB | 0.15 |
| compose-m | YamlDotNet | 765.9 | 11.6 | 21.26 | 980.1 KB | 23.71 |
| compose-m | SharpYaml | 128.1 | 2.6 | 3.56 | 472 B | 0.01 |
| compose-m | VYaml | 75.0 | 4.0 | 2.08 | 10.6 KB | 0.26 |
| compose-m | System.Text.Json (JSON output) | 20.8 | 0.3 | 0.58 | 36.3 KB | 0.88 |
| k8s-m | Styml | 51.7 | 0.6 | 1.00 | 73.1 KB | 1.00 |
| k8s-m | Styml, reused writer and buffer | 50.9 | 0.6 | 0.99 | 0 B | 0.00 |
| k8s-m | Meziantou | 55.8 | 0.7 | 1.08 | 83.4 KB | 1.14 |
| k8s-m | Meziantou, reused buffer | 53.2 | 2.0 | 1.03 | 448 B | 0.01 |
| k8s-m | YamlDotNet | 1,636.6 | 60.4 | 31.66 | 1.85 MB | 25.98 |
| k8s-m | SharpYaml | 177.0 | 2.2 | 3.42 | 25.3 KB | 0.35 |
| k8s-m | VYaml | 97.7 | 0.9 | 1.89 | 6.2 KB | 0.08 |
| k8s-m | System.Text.Json (JSON output) | 39.2 | 0.6 | 0.76 | 55.0 KB | 0.75 |
| openapi-m | Styml | 84.9 | 1.7 | 1.00 | 85.9 KB | 1.00 |
| openapi-m | Styml, reused writer and buffer | 70.3 | 0.8 | 0.83 | 0 B | 0.00 |
| openapi-m | Meziantou | 91.7 | 10.6 | 1.08 | 88.2 KB | 1.03 |
| openapi-m | Meziantou, reused buffer | 71.8 | 1.5 | 0.85 | 512 B | 0.01 |
| openapi-m | YamlDotNet | 2,718.6 | 86.3 | 32.01 | 3.00 MB | 35.79 |
| openapi-m | SharpYaml | 231.1 | 4.1 | 2.72 | 992 B | 0.01 |
| openapi-m | VYaml | 147.7 | 5.9 | 1.74 | 12.2 KB | 0.14 |
| openapi-m | System.Text.Json (JSON output) | 52.5 | 0.5 | 0.62 | 62.9 KB | 0.73 |
| records-m | Styml | 134.1 | 2.1 | 1.00 | 91.8 KB | 1.00 |
| records-m | Styml, reused writer and buffer | 126.4 | 1.9 | 0.94 | 0 B | 0.00 |
| records-m | Meziantou | 136.4 | 1.3 | 1.02 | 93.3 KB | 1.02 |
| records-m | Meziantou, reused buffer | 118.4 | 0.7 | 0.88 | 272 B | 0.00 |
| records-m | YamlDotNet | 2,651.3 | 48.2 | 19.77 | 2.95 MB | 32.86 |
| records-m | SharpYaml | 315.1 | 6.7 | 2.35 | 472 B | 0.01 |
| records-m | VYaml | 202.1 | 6.8 | 1.51 | 12.2 KB | 0.13 |
| records-m | System.Text.Json (JSON output) | 105.5 | 0.6 | 0.79 | 89.6 KB | 0.98 |
| workflow-m | Styml | 20.2 | 0.4 | 1.00 | 22.5 KB | 1.00 |
| workflow-m | Styml, reused writer and buffer | 20.3 | 0.2 | 1.01 | 0 B | 0.00 |
| workflow-m | Meziantou | 43.2 | 0.7 | 2.14 | 27.9 KB | 1.24 |
| workflow-m | Meziantou, reused buffer | 42.7 | 0.7 | 2.12 | 4.9 KB | 0.22 |
| workflow-m | YamlDotNet | 509.9 | 20.8 | 25.28 | 616.2 KB | 27.40 |
| workflow-m | SharpYaml | 68.7 | 1.5 | 3.40 | 9.5 KB | 0.42 |
| workflow-m | VYaml | 39.4 | 1.1 | 1.95 | 3.3 KB | 0.15 |
| workflow-m | System.Text.Json (JSON output) | 15.4 | 0.1 | 0.77 | 19.7 KB | 0.88 |

### DOM parse

| Document | Library | Mean (µs) | Error (µs) | Time vs Styml | Allocated | Allocated vs Styml |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| compose-m | Styml `YamlDocument` | 78.3 | 0.4 | 1.00 | 72 B | 1.00 |
| compose-m | System.Text.Json `JsonDocument` (JSON input) | 67.9 | 0.9 | 0.87 | 72 B | 1.00 |
| compose-m | Styml `YamlNode` | 152.5 | 1.1 | 1.95 | 399.6 KB | 5683.56 |
| compose-m | Meziantou `YamlDocument` | 61.9 | 0.8 | 0.79 | 344 B | 4.78 |
| compose-m | Meziantou `YamlNode` | 218.0 | 5.2 | 2.78 | 597.6 KB | 8498.78 |
| compose-m | YamlDotNet | 707.4 | 7.1 | 9.03 | 1.39 MB | 20255.11 |
| compose-m | SharpYaml | 618.6 | 2.0 | 7.90 | 942.8 KB | 13408.78 |
| compose-m | System.Text.Json `JsonNode` (JSON input) | 133.8 | 5.8 | 1.71 | 379.0 KB | 5390.33 |
| k8s-m | Styml `YamlDocument` | 143.6 | 0.6 | 1.00 | 72 B | 1.00 |
| k8s-m | System.Text.Json `JsonDocument` (JSON input) | 156.2 | 1.4 | 1.09 | 72 B | 1.00 |
| k8s-m | Styml `YamlNode` | 324.4 | 6.5 | 2.26 | 824.9 KB | 11732.00 |
| k8s-m | Meziantou `YamlDocument` | 116.6 | 1.2 | 0.81 | 344 B | 4.78 |
| k8s-m | Meziantou `YamlNode` | 472.9 | 4.9 | 3.29 | 1.21 MB | 17613.56 |
| k8s-m | YamlDotNet | 1,485.6 | 8.1 | 10.34 | 2.78 MB | 40529.11 |
| k8s-m | SharpYaml | 1,193.1 | 3.4 | 8.31 | 1.83 MB | 26714.56 |
| k8s-m | System.Text.Json `JsonNode` (JSON input) | 328.3 | 7.0 | 2.29 | 809.5 KB | 11512.93 |
| openapi-m | Styml `YamlDocument` | 206.3 | 1.8 | 1.00 | 72 B | 1.00 |
| openapi-m | System.Text.Json `JsonDocument` (JSON input) | 196.8 | 2.9 | 0.95 | 72 B | 1.00 |
| openapi-m | Styml `YamlNode` | 467.9 | 10.7 | 2.27 | 1.19 MB | 17354.68 |
| openapi-m | Meziantou `YamlDocument` | 161.4 | 1.4 | 0.78 | 344 B | 4.78 |
| openapi-m | Meziantou `YamlNode` | 684.3 | 5.5 | 3.32 | 1.70 MB | 24731.44 |
| openapi-m | YamlDotNet | 2,167.3 | 26.9 | 10.51 | 4.00 MB | 58232.11 |
| openapi-m | SharpYaml | 1,693.6 | 46.1 | 8.21 | 2.65 MB | 38640.78 |
| openapi-m | System.Text.Json `JsonNode` (JSON input) | 635.8 | 23.6 | 3.08 | 1.15 MB | 16712.49 |
| records-m | Styml `YamlDocument` | 267.1 | 4.6 | 1.00 | 72 B | 1.00 |
| records-m | System.Text.Json `JsonDocument` (JSON input) | 264.3 | 4.1 | 0.99 | 72 B | 1.00 |
| records-m | Styml `YamlNode` | 771.6 | 6.0 | 2.89 | 1.44 MB | 20933.86 |
| records-m | Meziantou `YamlDocument` | 231.1 | 1.2 | 0.87 | 344 B | 4.78 |
| records-m | Meziantou `YamlNode` | 900.6 | 18.6 | 3.37 | 2.10 MB | 30599.44 |
| records-m | YamlDotNet | 2,788.9 | 26.4 | 10.44 | 5.19 MB | 75535.89 |
| records-m | SharpYaml | 2,238.0 | 12.1 | 8.38 | 3.45 MB | 50255.44 |
| records-m | System.Text.Json `JsonNode` (JSON input) | 736.0 | 14.6 | 2.76 | 1.37 MB | 19911.10 |
| workflow-m | Styml `YamlDocument` | 53.5 | 0.6 | 1.00 | 5.9 KB | 1.00 |
| workflow-m | System.Text.Json `JsonDocument` (JSON input) | 42.6 | 1.6 | 0.80 | 72 B | 0.01 |
| workflow-m | Styml `YamlNode` | 99.7 | 0.6 | 1.86 | 265.7 KB | 45.29 |
| workflow-m | Meziantou `YamlDocument` | 33.6 | 0.1 | 0.63 | 344 B | 0.06 |
| workflow-m | Meziantou `YamlNode` | 123.2 | 1.3 | 2.30 | 362.5 KB | 61.78 |
| workflow-m | YamlDotNet | 395.3 | 7.2 | 7.38 | 834.4 KB | 142.22 |
| workflow-m | SharpYaml | 338.1 | 9.3 | 6.31 | 587.2 KB | 100.07 |
| workflow-m | System.Text.Json `JsonNode` (JSON input) | 80.7 | 1.5 | 1.51 | 221.1 KB | 37.69 |

### Tokenize (reader only)

| Document | Library | Mean (µs) | Error (µs) | Time vs Styml | Allocated | Allocated vs Styml |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| compose-m | Styml | 69.8 | 2.0 | 1.00 | 0 B | ? |
| compose-m | Meziantou | 45.2 | 1.7 | 0.65 | 0 B | ? |
| compose-m | YamlDotNet | 611.8 | 19.3 | 8.77 | 948.8 KB | ? |
| compose-m | SharpYaml | 490.9 | 15.0 | 7.03 | 678.6 KB | ? |
| compose-m | VYaml | 187.0 | 17.1 | 2.68 | 1.1 KB | ? |
| compose-m | System.Text.Json (JSON input) | 56.6 | 0.8 | 0.81 | 0 B | ? |
| k8s-m | Styml | 109.0 | 1.4 | 1.00 | 0 B | ? |
| k8s-m | Meziantou | 82.2 | 2.2 | 0.75 | 0 B | ? |
| k8s-m | YamlDotNet | 1,139.9 | 33.9 | 10.46 | 1.78 MB | ? |
| k8s-m | SharpYaml | 866.5 | 19.3 | 7.95 | 1.26 MB | ? |
| k8s-m | VYaml | 358.3 | 6.4 | 3.29 | 1.1 KB | ? |
| k8s-m | System.Text.Json (JSON input) | 119.5 | 2.0 | 1.10 | 0 B | ? |
| openapi-m | Styml | 156.9 | 2.9 | 1.00 | 0 B | ? |
| openapi-m | Meziantou | 107.2 | 3.0 | 0.68 | 0 B | ? |
| openapi-m | YamlDotNet | 1,515.4 | 29.5 | 9.66 | 2.48 MB | ? |
| openapi-m | SharpYaml | 1,162.2 | 20.7 | 7.41 | 1.73 MB | ? |
| openapi-m | VYaml | 557.2 | 8.9 | 3.55 | 1.1 KB | ? |
| openapi-m | System.Text.Json (JSON input) | 160.4 | 3.3 | 1.02 | 0 B | ? |
| records-m | Styml | 220.3 | 3.1 | 1.00 | 0 B | ? |
| records-m | Meziantou | 168.1 | 1.4 | 0.76 | 0 B | ? |
| records-m | YamlDotNet | 2,052.6 | 61.9 | 9.32 | 3.34 MB | ? |
| records-m | SharpYaml | 1,519.1 | 28.6 | 6.89 | 2.38 MB | ? |
| records-m | VYaml | 660.9 | 7.7 | 3.00 | 1.1 KB | ? |
| records-m | System.Text.Json (JSON input) | 223.8 | 3.8 | 1.02 | 0 B | ? |
| workflow-m | Styml | 37.6 | 1.0 | 1.00 | 0 B | ? |
| workflow-m | Meziantou | 24.5 | 0.4 | 0.65 | 0 B | ? |
| workflow-m | YamlDotNet | 346.5 | 16.1 | 9.21 | 548.2 KB | ? |
| workflow-m | SharpYaml | 276.2 | 8.4 | 7.34 | 424.9 KB | ? |
| workflow-m | VYaml | 133.6 | 4.2 | 3.55 | 1.1 KB | ? |
| workflow-m | System.Text.Json (JSON input) | 36.1 | 0.8 | 0.96 | 0 B | ? |

The loads during the run (1-minute averages, from the panel's log and a sample every minute): every class started with
the load between 2.9 and 5.2. During source-generated deserialize it was 7.2 within the first minute and rose to 10.2 at
about the time SharpYaml read `records-m`, where two of the nine iterations took about twice as long as the others; all
six libraries were measured again on that document right after the panel, with the same job, and the table shows that
second measurement. It reached 7.1 at the end of tokenize. Times are means of 9 measured iterations (3 launches of 3);
ShortRun's error columns are wide by design.
