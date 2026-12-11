# AGENTS.md

Guidance for AI agents working in this repository. This is the single source of truth: `CLAUDE.md` only points
here. Record new guidance in this file.

Styml is System.Text.Json from dotnet/runtime `v11.0.0`, imported, renamed to `System.Text.Yaml` / `Yaml*` and adapted
to YAML 1.2. It keeps the API shape (`YamlSerializer`, `Utf8YamlReader`, `Utf8YamlWriter`, `YamlDocument`, `YamlNode`,
a source generator); the package and assembly are `Styml`. Most of the code is still upstream's, kept close enough
that upstream fixes merge by replay. Two rules decide most edits: **keep upstream syncs possible**, and **the
yaml-test-suite is right**.

## Build, test, benchmark

The SDK is pinned by `global.json` (11.0.100, `rollForward: latestFeature`). `Styml.slnx` lists the benchmarks and the
playground for the IDE but does not build them.

The test projects use three `Microsoft.DotNet.*` packages that only dnceng's public `dotnet-eng` feed serves, and the
repository has no `NuGet.config`. Restore once with both sources, as CI does:

```bash
dotnet restore Styml.slnx --source https://api.nuget.org/v3/index.json --source https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-eng/nuget/v3/index.json -p:NoWarn=NU1507
```

```bash
dotnet build src/Styml/Styml.csproj                                    # net11.0, net10.0, netstandard2.0 and the generator
dotnet build test/Styml.Yaml.Tests/Styml.Yaml.Tests.csproj -f net11.0
dotnet test test/Styml.Yaml.Tests/Styml.Yaml.Tests.csproj -f net11.0 --no-build   # ~16,500 tests, a few minutes
```

| Project | Target frameworks |
|---|---|
| `src/Styml` | net11.0, net10.0, netstandard2.0 |
| `src/Styml.SourceGeneration` | netstandard2.0 |
| Test projects | net11.0, net10.0, net481 (runs the netstandard2.0 library; Windows only); `Styml.Parity.Tests`: net11.0, net10.0 |
| `playground/` | net10.0 (Blazor WebAssembly) |
| `bench/` | net11.0, net10.0 |

Develop against net11.0, as CI does.

### Tests

xunit **v2** (`xunit.core` 2.9.3) on **VSTest** (`Microsoft.NET.Test.Sdk`, `xunit.runner.visualstudio`), not
Microsoft.Testing.Platform: `--filter` takes VSTest expressions, and there is no test executable to run directly.

```bash
dotnet test test/Styml.Yaml.Tests/Styml.Yaml.Tests.csproj -f net11.0 --no-build --filter "FullyQualifiedName~YamlTestSuiteTests"
dotnet test test/Styml.Yaml.Tests/Styml.Yaml.Tests.csproj -f net11.0 --no-build --filter "FullyQualifiedName=System.Text.Yaml.Tests.YamlTestSuiteTests.Case"
```

- A bare `dotnet test` filters with `category!=OuterLoop&category!=failing&category!=jsonoutput`
  (`VSTestTestCaseFilter`, `test/Directory.Build.targets`). A `--filter` **replaces** that default.
- Theories are not pre-enumerated (`test/xunit.runner.json`): a theory is one test case, so one yaml-test-suite case
  cannot be selected by name. The second command above runs all 402.
- A filter that matches nothing prints "No test matches" and exits 0. Read the count.
- Two legs. **Y**, the default: the writer's block style is the default. **YJ**: `STYML_TEST_WRITER=json` makes the
  JSON-compatible style the default and runs the `jsonoutput` tests too. `test/TestShims/GrammarModeInitializer.cs`
  checks the mode in a module initializer, so a wrong mode fails every test.

```bash
STYML_TEST_WRITER=json dotnet test test/Styml.Yaml.Tests/Styml.Yaml.Tests.csproj -f net11.0 --no-build --filter "FullyQualifiedName~YamlTestSuiteWriterTests|FullyQualifiedName~Tests.Readme"
eng/test/run-tests.sh net11.0 test/Styml.Parity.Tests/Styml.Parity.Tests.csproj    # CI's form: Release build, then the leg
```

`eng/test/run-tests.sh <tfm> [projects]` builds each project in Release and runs it with the leg's filter (trx under
`artifacts/testresults`; `STYML_TEST_CONFIGURATION=Debug` for the product's `Debug.Assert`s). CI (`build.yml`) runs
`eng/upstream/check`, a Release build of every target and the pack, then legs Y and YJ of the five test projects on
net11.0 (Linux and Windows) and leg Y of `Styml.Yaml.Tests` on net481. The net10.0 legs, net481 for the other projects
and the Debug leg are local gates (`docs/release.md`).

| Project | What it holds |
|---|---|
| `test/Styml.Tests` | Upstream's System.Text.Json.Tests, renamed: reader, writer, DOM, nodes, serializer |
| `test/Styml.SourceGeneration.Tests` | Upstream's: the serializer suites through generated contexts, reflection off |
| `test/Styml.SourceGeneration.Unit.Tests` | Upstream's: generator diagnostics, and emitted source against `Baselines/` |
| `test/Styml.SourceGeneration.TestLibrary` | Upstream's: contexts the generator tests use (not a test project) |
| `test/Common` | Upstream's shared test sources, compiled into `Styml.Tests` and `Styml.SourceGeneration.Tests` |
| `test/Styml.Yaml.Tests` | Styml's own: yaml-test-suite, JSON equivalence, chunking and sequences, typed reads, serializer, DOM, comments, public API, README and docs samples |
| `test/Styml.Parity.Tests` | Every row of `docs/feature-parity.md`, for YamlDotNet, SharpYaml and Styml; a failure names the row |
| `test/TestShims`, `test/Vendored` | A stand-in for upstream's TestUtilities, and upstream test helpers vendored verbatim |
| `playground/Styml.Playground.Tests` | The playground's logic; run by `docs.yml`, not `build.yml` |

`test/EXCLUSIONS.md` lists every upstream test that is not imported, not compiled, retired, retargeted or tagged, with
its reason. No test is skipped beyond upstream's own conditions; keep it that way.

### Benchmarks

`bench/README.md` covers the scripts; `docs/benchmarks/README.md` the published panel, its machine and how to rerun it.

```bash
dotnet build bench/Styml.Benchmarks/Styml.Benchmarks.csproj -c Release
dotnet run --project bench/Styml.Benchmarks/Styml.Benchmarks.csproj -c Release -f net11.0 --no-build -- check
STYML_BENCH_DOCS=k8s-m dotnet run --project bench/Styml.Benchmarks/Styml.Benchmarks.csproj -c Release -f net11.0 --no-build -- dry --filter Styml.Benchmarks.Tokenize.Styml_Yaml
```

- `check` runs only the equal-work check (every library reads or writes the same data), which every timed run does first.
- Jobs are ShortRun; `dry` runs each case once. `STYML_BENCH_DOCS` picks documents, `STYML_BENCH_LAUNCHES` adds
  launches, `STYML_BENCH_RESULTS` names the folder under `bench/results` (untracked: delete it when done).
- Two builds are compared by DLL swap: `bench/build-base.sh` builds a side folder with an older commit's `Styml.dll`,
  and the `run-*` scripts alternate base and change in one sitting.
- `bench/run-identity.sh` compares the harness's outputs byte for byte with `bench/identity/`; a difference is a change
  of behaviour. Run it on Linux or macOS (on Windows the written line breaks differ), after making the string sets its
  header names (`bench/quote-dump-strings.py`, `eng/crossread`: Ruby, PyYAML).
- `bench/corpus` is generated by `bench/corpus/generate.cs` from a fixed seed, and the tests read it too
  (`SequenceTests`, `BlockWriterTests`, the parity cross-reads). Do not hand-edit it.
- The benchmark tables and charts of `README.md`, `PACKAGE.md` and `docs/benchmarks/` are generated
  (`bench/run-panel.sh`, `report-panel.py`, `charts/generate_charts.py`); never edit them by hand.

A pull request that touches a hot path (reader, writer, converters, DOM parse) reports the affected rows, base against
head, with their error columns. A row that moves is rerun alternating base, head, base before it counts.

### Things that will waste your time

- `EnableDefaultItems` is off, as in dotnet/runtime: a new `.cs` file, test files included, compiles only once it is
  listed as `<Compile Include>` in its csproj. The playground is the exception.
- `ImplicitUsings` is off: write the `using`s.
- The README and docs tests read copies of `README.md`, `docs/options.md` and the guide pages made at build time:
  after editing one, build again, or `--no-build` tests the old text.
- `-p:UpdateBaselines=true` (with `RepoRootDir`) makes the generator unit tests rewrite their baselines, but
  `YamlSourceGeneratorOutputTests.cs` still uses upstream's path, `src/libraries/System.Text.Yaml/tests/...`. Move
  what it writes into `test/Styml.SourceGeneration.Unit.Tests/Baselines`.

## Keeping upstream syncs possible

`UPSTREAM.md` is the record: the scripted import and rename, the layout mapping, file headers, and every change to an
imported file with its reason. Its machine-readable part, `eng/upstream/baseline.json` and `baseline-tree.txt` (the
blob SHA of every renamed imported file), is written only by `eng/upstream/sync`; `eng/upstream/check` fails when they,
`counterparts.json` and `UPSTREAM.md` disagree. `upstream.yml` reports weekly, in one issue, what upstream changed; a
person merges it three-way by replay with `eng/upstream/sync` (`docs/upstream-sync.md`). Judge every edit by how it
will merge.

```bash
eng/upstream/check
```

1. **YAML code goes in new files**, as partials next to the upstream type: `Utf8YamlReader.Yaml*.cs`,
   `YamlReaderHelper.Yaml*.cs`, `YamlParseState.cs`, `Utf8YamlWriter.Block*.cs`, `YamlWriterHelper.Block.cs`,
   `YamlDocument.Yaml*.cs`, `ThrowHelper.Yaml.cs`. An imported file gets the smallest hook that calls into them.
2. **Know whether a file is imported, and whether Styml has edited it.** Listed in `baseline-tree.txt` means imported;
   the same SHA from `git hash-object` means unedited. The sync applies upstream changes to an unedited file as they
   are and merges an edited one three-way.

   ```bash
   grep " src/Styml/System/Text/Yaml/Reader/Utf8YamlReader.cs$" eng/upstream/baseline-tree.txt
   git hash-object src/Styml/System/Text/Yaml/Reader/Utf8YamlReader.cs
   ```

   The renamed csprojs live under other names (`counterparts.json`, `moved`).
3. **Record every change to an imported file**: a row in the matching "Local deviations" table of `UPSTREAM.md`
   (file, change, why). A change to an imported test (retarget, trait, theory split) also goes in `test/EXCLUSIONS.md`
   with its reason. Assertions are not weakened.
4. **Headers**: an imported file keeps dotnet/runtime's header ("Licensed to the .NET Foundation under one or more
   agreements...") even when edited. A file Styml creates starts with
   `// Copyright (c) Sébastien Ros. Licensed under the MIT license.`
5. **Vendored files** (`src/Vendored`, `test/Vendored`) are upstream files the csprojs link, kept at their upstream
   paths and not renamed. Taking another one means a line in `eng/import/manifest.txt` and a `Compile` item.
6. **New tests go in new files**, normally in `test/Styml.Yaml.Tests` or `Styml.Parity.Tests`; generator tests in a
   new file of a generator test project (`TagDiscriminatorGeneratorTests.cs`). Upstream's test files keep upstream's
   tests. A test that asserts the JSON-compatible output text carries `[Trait("category", "jsonoutput")]`.
7. **Messages** live in `Resources/Strings.resx`, thrown through the throw helpers, and say "YAML". "JSON" stays only
   where it names JSON itself (the JSON-compatible style, the JSON schema, JSON Lines).
8. **Public API**: `PublicApiTests` compares the public surface with `PublicApi/m2b.<tfm>.txt`, plus every
   `PublicApi/m*-additions.txt`, minus `m*-removals*.txt`. List a new member in an additions file whose name starts
   with `m` (the glob), such as `m-dom-comments-additions.txt`; the failure message prints the lines to copy. A new
   property of an options type or attribute must also be in `docs/options.md`
   (`ReadmeDocTests.OptionsReferenceNamesEveryAddedMember`).

### Milestone and decision tags

Comments, file names and the records mention steps (M2 to M7e) and decisions (D1 to D10), with "exit criterion n",
"oracle n" or "gate Gn". They come from the plan Styml was built under before it was published, which is not in the
repository; `UPSTREAM.md`, `test/EXCLUSIONS.md`, `PublicApi` file names and comments record what each step did. Some
decisions read from context: D1 is the reader's JSON grammar switch, D8 its deletion (in M7a), D10 a collection key read
as one `PropertyName` with `KeyKind.Complex`.

- Read them as history that explains why code is the way it is. Do not look for the plan, and do not renumber or
  strip tags in text you are not otherwise changing.
- Do not create new ones: nothing after M7e or D10 exists. Later changes describe themselves in plain words
  (`PublicApi/m-dom-comments-additions.txt`).

## YAML conformance

**The yaml-test-suite is the conformance authority.** When it disagrees with intuition, a reading of the spec,
another library or an existing unit test, the suite wins and the unit test changes.

Example: case `L24T/01` is `foo: |\n  x\n   ` with no line break at the end. The suite expects the value `x\n \n`:
clip chomping ends the last line with a line break even when the input ends without one. YamlDotNet 18.1.0 returns
`x\n `. Styml follows the suite.

- The suite is vendored in `test/yaml-test-suite` (release `data-2022-01-17`, 402 cases: 308 valid, 94 errors; its
  `README.md` explains the case files) and refreshed only by `eng/test/vendor-yaml-test-suite.sh`.
- `YamlTestSuiteTests` checks each case's verdict and exact event trace (`Case`), the same verdict from a bare read
  loop (`PlainReadLoop`), that comments returned as tokens leave the other tokens unchanged, and the case count (402).
  `YamlTestSuiteWriterTests` writes every valid case in block style and reads the same events back.
  `YamlTestSuiteDomTests` walks `YamlDocument` and compares its trace with the reader's.
- The exception lists in `test/Styml.Yaml.Tests/YamlTestSuite`: `false-accepts.txt`, `false-rejects.txt`,
  `trace-differences.txt` (reader) and `writer-differences.txt` (block write-back), one `<case id> <reason>` per line.
  **All four are empty.** A listed case must still behave as listed: once it passes, its test fails until the entry is
  removed, and `ListsAreWellFormed` (`ListIsWellFormed` for the writer's list) rejects an unknown id, a duplicate or a
  missing reason. An entry records a design decision; it is not a way to make a run green.
- `JsonEquivalenceTests` reads JSON documents (`JsonCorpus/corpus.json`, extracted from upstream's tests by
  `eng/test/json-corpus/extract-json-corpus.cs`) and compares them with System.Text.Json 11.0.0.

## Where things are

Under `src/Styml/System/Text/Yaml`:

- `Reader`: `Utf8YamlReader`, upstream's API and `TryGet*`; the YAML grammar is in `Utf8YamlReader.Yaml.*.cs` (Block,
  Flow, Scalars, Keys, KeyProbe, Documents, Numbers, Lenient, Segments). Upstream's JSON lexer is deleted.
- `Writer`: upstream's JSON-compatible and indented styles; the block style, the default, in `Utf8YamlWriter.Block*.cs`.
- `Document`, `Nodes`: `YamlDocument` / `YamlElement` (read-only) and `YamlNode`; YAML parts in `*.Yaml*.cs`,
  `*.Comments.cs`, `*.Merge.cs`, `*.ComplexKeys.cs`.
- `Serialization`: `YamlSerializer`, converters, contract metadata.

`src/Common` is compiled into both the library and the generator (attributes, naming policies, option enums).

## Source generator, trimming, packaging

- **Generator**: netstandard2.0, upstream's Roslyn 4.4 code path, compiled against
  `Microsoft.CodeAnalysis.CSharp.Workspaces` 4.4.0. Do not raise that version: the 4.8-based unit tests and older
  compilers would stop loading it. Diagnostics are `STYML1030` and up. `Styml.csproj` packs it into
  `analyzers/dotnet/cs`; projects in the repo reference it with
  `OutputItemType="Analyzer" ReferenceOutputAssembly="false"`.
- **Trimming and AOT**: `IsTrimmable` and `IsAotCompatible` are on for the .NETCoreApp targets, and every trim or AOT
  warning is fixed or justified in place. `aot.yml` (on demand, and before each release) publishes `samples/AotSmoke`
  trimmed and as Native AOT on linux-x64, warnings as errors, and runs it. Locally:

  ```bash
  dotnet publish samples/AotSmoke/AotSmoke.csproj -c Release -r win-x64 -p:SmokeMode=Trim -o artifacts/trim-smoke
  ```

- **Reflection switch**: `src/Styml/buildTransitive/Styml.targets` maps the `YamlSerializerIsReflectionEnabledByDefault`
  MSBuild property to the `System.Text.Yaml.YamlSerializer.IsReflectionEnabledByDefault` runtime option, as the SDK
  does for System.Text.Json. It ships in the package; `test/Directory.Build.targets` imports it.
- **Package**: `src/Styml/PACKAGE.md` is the NuGet readme. The version is `VersionPrefix` in `Styml.csproj`; `main`
  builds push `preview.<run>` to Feedz, a `v*.*.*` tag on `main` publishes to nuget.org (`docs/release.md`). CI runs
  `samples/RoundTrip` from the packed package.

## Documentation

- **README samples are tests.** Each block between `<!-- sample:<name> -->` and `<!-- /sample:<name> -->` in
  `README.md` is generated from a region of `test/Styml.Yaml.Tests/Readme/ReadmeSamples.cs`
  (`// readme: <name> [language]` ... `// readme: end`), with the output from `Readme/expected/<name>.txt`, which the
  sample's test compares; `ReadmeDocTests` fails when they drift. Never edit a sample block by hand. To change one,
  edit the region and its test, record the output (`STYML_README_RECORD` set to the `Readme` folder makes the samples
  write their outputs instead of comparing them), review it, then copy the samples into the README with
  `python3 eng/docs/readme.py`.
- **Guide pages** (`docs/_content/styml/guide`, built by Douze) work the same way: `// docs:` regions in
  `test/Styml.Yaml.Tests/Docs/*.cs`, `STYML_DOCS_RECORD`, `eng/docs/site.py` and `DocsSiteTests`. `docs/README.md` has
  the commands. `docs.yml` checks and builds the site, tests and publishes the playground, and deploys from `main`.

  ```bash
  python3 eng/docs/readme.py --check
  python3 -I eng/docs/site.py --check
  dotnet test playground/Styml.Playground.Tests -c Release
  ```

- `build.yml` skips pull requests that touch only `docs/**` or `README.md`, so CI runs no `ReadmeDocTests` for them:
  run the `Tests.Readme` and `Tests.Docs` tests yourself.

## Performance

Styml keeps System.Text.Json's design and costs: in the published panel tokenizing allocates 0 B, `YamlDocument` 72 B
(its storage is pooled), and a serialize into a reused writer and buffer 0 B. Preserve:

- **No allocation in the reader.** `Utf8YamlReader` is a ref struct over UTF-8 spans or a `ReadOnlySequence<byte>`, and
  a single-segment read allocates nothing (`SequenceTests.SingleSegmentReadsDoNotAllocate`, over the bench
  documents). No strings, boxing, closures, LINQ or collections on the `Read` path. YAML processing (folding, escapes,
  tag expansion) happens on access (`GetString`, `CopyString`, `TryGet*`, `TryCopyExpandedTag`), as JSON unescaping
  does upstream.
- **Resumability.** Everything a reader needs to resume is in `CurrentState` (`YamlReaderState` and its
  `YamlParseState`). `ChunkingTests` splits every suite input at every byte offset and expects the one-shot trace.
- **Linear time** in the input, whatever its shape: `KeyProbeCostTests`, and `TagTests.ManyTagDirectivesInOneHeader`
  with 50,000 `%TAG` directives.

## Conventions

- `Directory.Build.props` reproduces dotnet/runtime's compiler settings without Arcade: `LangVersion` preview,
  `Features` `strict;nullablePublicOnly`, `AllowUnsafeBlocks`, `ImplicitUsings` and `EnableDefaultItems` off.
  `Nullable` is enabled in `src` and `annotations` in the imported tests (`Styml.Yaml.Tests` and `Styml.Parity.Tests`
  enable it).
- `TreatWarningsAsErrors` is off and no analyzers are added beyond the SDK's and `xunit.analyzers`. The library builds
  with 0 warnings, trim and AOT analyzers included; keep it at 0.
- Package versions live in `Directory.Packages.props` (central package management), with where each comes from. Never
  put a version in a csproj.
- There is no `.editorconfig`. Follow the file you edit, which is dotnet/runtime style. `GenerateDocumentationFile`
  is on: public API gets XML docs.
- netstandard2.0 code branches on `#if NET` / `#if !NET`, as upstream does. Polyfills are upstream's vendored files
  (`src/Vendored`), linked by the csproj and `Directory.Build.targets`. Only the net481 test leg executes that build,
  and CI runs it for `Styml.Yaml.Tests` alone.

## Pull requests

Nothing in the repository prescribes branch names or a template; CI (above) is the bar. Say what changed and why,
which tests were added, which legs and targets you ran, and give benchmark rows for hot-path changes. In the same pull
request, update the `UPSTREAM.md` and `test/EXCLUSIONS.md` rows for edits to imported files, the `PublicApi`
additions and `docs/options.md` for new API, and the README samples and guide pages for visible behaviour.
