# src — HLA Broker Translation Test Kit (code)

See [../docs/DESIGN.md](../docs/DESIGN.md) for the design,
[../docs/vr-link-knowledge.md](../docs/vr-link-knowledge.md) for the VR-Link API notes and
[../SETUP.md](../SETUP.md) for what to install and how to build and run.

## Projects

| Project | What it is |
|---|---|
| `BrokerTestKit.Engine` | class library: agent hosts, FOM loading, CSV parsing, value codec, test runners, reports |
| `BrokerTestKit.Cli` | command-line runner, also the entry point for CI |
| `BrokerTestKit.Gui` | WPF app over the engine |
| `BrokerTestKit.AgentNative` | two C++ agents on the raw MAK RTI; the normal way to join a federation |
| `BrokerTestKit.Agent` | the older managed agent on VR-Link, for standard RPR attributes only |

`LxnHlaFom.props` adds the shared FOM library from a clone of `hla-fom-lib` beside this repository.

Each agent is a separate process that joins **one** federation. The CLI and GUI start the agents
and hold no RTI connection themselves.

## CLI modes

| Mode | What it does |
|---|---|
| `entity <input.csv> <output.csv>` | golden-file test, one class per file, one row per entity or interaction |
| `case <file.testcase>` | golden-file test with several sheets, for objects that belong together |
| `template <fom> <ClassOrInteraction> [out.csv]` | make an empty sheet from a FOM |
| `fom <file> [class] [attribute.path ...]` | show what the kit reads from a FOM |
| `fomdiff <A files> vs <B files> [--class Name]` | compare the FOMs of the two sides |
| `native <input.csv> <output.csv>` | step-based test over the native agents, with a fixed rig and the sample FOMs |
| `run <input.csv> <output.csv>` | the same over the managed agents |

`entity` and `case` take `--profile <file>` for the rig, or `--selftest` to run both sides on one
federation without a broker. Use one of these two modes for your own FOMs. Exit code 0 means that
every row passed.

## Notes / gotchas

- Must run **x64** (`vrLinkSharp.dll` is a mixed-mode x64 DLL).
- `vrLinkSharp.dll` is **not in the repository**. Copy it from the MAK install to `lib/vrlink/`; the
  build puts it next to the exe. Copy it again when you upgrade VR-Link.
- The native VR-Link and RTI DLLs load from the MAK install through `SetDllDirectory` and `PATH`,
  so there is no need to copy them. The default folders are in
  `BrokerTestKit.Engine/MakEnvironment.cs`; a bridge profile sets the RTI per side.
- .NET's `Environment.SetEnvironmentVariable` does not reach native `getenv()`. `MakEnvironment`
  also calls `_putenv_s`, or the RTI would silently load another rid.
- HLA 1.3 identity in VR-Link is `federateType`; there is no `federateName`.
- Each VR-Link process uses one `vrl_run` seat; the native agents use `makrtiLib`. See your own
  with `lmutil lmstat -a`.

## BrokerTestKit.AgentNative (C++)

Two raw-RTI agents — `btk-agent13.exe` (HLA 1.3) and `btk-agent1516e.exe` (Evolved). They exist
because the C# VR-Link binding has no encoder for **custom** attributes, so those never reach
the wire. The native agents move exact bytes, resolved by name at runtime with no FOM compiled in.

Built separately (not in the `.sln`):

```bat
src\BrokerTestKit.AgentNative\build-native.bat
tests\native\run-smoke.bat
```

See [AgentNative/README.md](BrokerTestKit.AgentNative/README.md) for the line protocol.

## Engine: managed vs native paths

| | managed | native |
|---|---|---|
| agent host | `AgentHost` | `NativeAgentHost` |
| runner | `TestRunner` | `NativeTestRunner`, `TestCaseRunner` |
| observed value | decoded `ObservedEntity` (x/y/z/marking) | raw `byte[]` per attribute |
| custom attributes | ✗ | ✓ |
| CLI mode | `run` | `entity`, `case`, `native` |

The managed path is kept because it is a useful cross-check for *modelled* RPR state — if the two
disagree about a stock attribute, one of them is wrong and that is worth knowing.
