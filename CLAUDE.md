# CLAUDE.md

Guidance for Claude Code when working in this repository.

## What this project is

**HLA Broker Translation Test Kit** — a GUI + CLI tool that **regression-tests a MAK VR-Exchange
broker** which translates between an **HLA 1.3** federation and an **HLA Evolved
(IEEE 1516-2010)** federation. The tool joins both federations as federates: it pumps
data into Federation A from an input CSV, lets the broker translate A→B, and verifies
what Federation B receives against an output CSV (golden-file black-box testing).

This repository is **public**. Commit straight to `main`. MAK licensed files (rids, FOMs,
`vrLinkSharp.dll`) are gitignored, so a fresh clone needs them copied in before it builds or runs.
It also needs `hla-fom-lib` cloned beside it. [SETUP.md](SETUP.md) has every step.

## Key references — read these first

- **[docs/DESIGN.md](docs/DESIGN.md)** — the design: goal, test concept, architecture and the
  reasons behind it. **Start here.**
- **[docs/APP-REQUIREMENTS.md](docs/APP-REQUIREMENTS.md)** — the numbered requirements (REQ-01 =
  which FOM files each HLA version needs, etc.). Code comments refer to these numbers.
- **[docs/mak-rti-knowledge.md](docs/mak-rti-knowledge.md)** — MAK RTI facts: compiler versions and
  which RTI a process can load, the RTI Assistant port clash and the `RTI_ASSISTANT_PORT` fix, rid
  settings, the VR-Exchange configuration (§8) and the A→broker→B bridge (§9).
  **Consult before any cross-RTI or version question.**
- **[docs/vr-link-knowledge.md](docs/vr-link-knowledge.md)** — VR-Link API knowledge (C# binding,
  joining federations, encoding, time management, HLA 1.3 vs Evolved). **Consult this for any
  VR-Link API question** before searching the VR-Link documentation.

## Stack / environment facts

- Vendor: **MAK**. RTI = MAK RTI. Broker = **VR-Exchange 2.9** (`C:\MAK\vrexchange2.9`) — x64,
  built with **VC14**, `bin64` only. ⚠️ VR-Exchange 2.5.1 is **x86 / VC10** and cannot load any
  VC14+ RTI.
- Harness language = **C#**. The **native C++ agents** do the RTI work (see below). The older
  managed agent uses **VR-Link 5.10** (`C:\MAK\vrlink5.10`, set in `MakEnvironment.cs`; reference
  `vrLinkSharp.dll`, namespace `makVrl`). VR-Link allows **one `ExerciseConnection` per process**,
  and its Universal HLA layer does not receive, so the managed agent reads through
  `ReflectedEntityList`; see vr-link-knowledge.md §3.
- **One federation per agent process** (REQ-06). The CLI and GUI hold no RTI connection.
- **FOM reading and byte layout = the shared library** `Lxn.Hla.Fom` + `Lxn.Hla.Fom.Wire`, built from
  `../hla-fom-lib` through `src/LxnHlaFom.props`. `FomLoader` / `FomModel` only add this kit's policy
  (loose class names, codec kinds, what a sheet may address). A parsing or offset bug is fixed in
  the library, not here. Build with `msbuild … -restore`.
- The harness is **independent** of the C++ broker (tests it as a black box).
- **GUI = `src/BrokerTestKit.Gui`** (WPF): Dashboard → Pairs → Pair details → Add / edit test
  case → Test case result, plus Tools (CSV Template, FOM Registry → Add New FOM). Pairs and test cases are saved
  in `btk.db`; test-case sheets are content-addressed assets; GUI runs go through
  `TestCaseRunner`, the same as the CLI's `case` mode. Each screen is a `UserControl` in `Views/`
  with name-based navigation (`Page` enum, never an index). The run thread lives in
  `RunService.cs` and the licence/broker banner in `RigMonitor.cs`. Every run is saved as it
  happens, and *Export results…* writes CSV, HTML or JUnit XML (by extension). The CLI is the CI
  entry point (`entity`, `case`, `native`, `template`, `fom`, `fomdiff` modes). See REQ-10.
  ⚠️ The app-wide implicit `TextBlock` style overrides an inherited Foreground: a button template
  must re-point it (see `LinkButton` in `Themes/Pages.xaml`), or link and danger text renders white.
- **Custom attributes require the NATIVE agents**, not C#. The C# VR-Link binding has no FOM
  Mapper/encoder, so unmodelled attributes never reach the wire. `src/BrokerTestKit.AgentNative/`
  holds two raw-RTI C++ agents that move exact bytes by name: `btk-agent13.exe` (HLA 1.3) and
  `btk-agent1516e.exe` (Evolved). Build with `build-native.bat`; prove with
  `tests/native/run-smoke.bat` (both federations, exit 0). Read its README before editing:
  `/std:c++14` and `/DRTI_USES_STD_FSTREAM` are mandatory, `RTIambassador` connects inside its
  constructor so it must never be a global, and on Evolved FOM modules go to **join**
  (`joinfom=`) because create-time modules are silently dropped.
- **The bridge test** — `tests/native/run-bridge.ps1` publishes stock RPR 1.0 on
  HLA 1.3 / RTI 4.5.1(vc14), lets VR-Exchange 2.9 translate, and asserts what stock RPR 2.0 on
  Evolved / RTI 5.0.1 receives. `EntityIdentifier`/`EntityType`/`Marking` arrive
  byte-for-byte; `WorldLocation` arrives inside the RPR 2.0 `Spatial` variant record, which is
  the proof of real translation. ⚠️ The 1516e broker joins with extra FOM modules listed in
  `bin64\MAK-1516e-Config.xml`, and a federate that joins with only the base FDD receives
  *nothing, silently*. See [mak-rti-knowledge.md](docs/mak-rti-knowledge.md) §9 before debugging
  any Evolved federate that joins cleanly and then sees no data.
- **The rig is DATA, not code** — `config/bridge-stock-rpr.profile` (`BridgeProfile.cs`) holds both
  sides: agent binary, RTI bin, rid, `RTI_ASSISTANT_PORT`, `RTI_CONFIG`, federation, FOM + join
  modules, HLA class. `BrokerTestKit.Cli.exe entity in.csv expected.csv --profile <file>` runs a
  golden file over it (`--quiesce ms`, `--timeout s`, `--abort-after N`, `--quiet`,
  `--report out.csv|.xml|.html`, repeatable; `.xml` is JUnit for CI). Two spellings
  of the class are deliberate: the CSV's `# class:` is what the FOM PARSER resolves against (bare
  `GroundVehicle`), `class=` in the profile is what the RTI knows (fully qualified). Generate test
  data of any size with `tests/gen-volume-csv.ps1 -Rows N`.
- **Multi-sheet test cases (REQ-13)** — `BrokerTestKit.Cli.exe case <file.testcase> --profile <file>`
  (or `--selftest`). A `.testcase` manifest lists `send:` sheets (A) and `receive:` sheets (B). Rows
  group into one step per entity, and `@<entityId>` cells check RTIobjectId references against the
  object that matched on B. Example: an aircraft with an emitter (`Aircraft`, `EmitterSystem`,
  `HostObjectIdentifier`); both have to arrive on side B and the emitter has to point back at its
  aircraft. Keep test cases in `tests/cases/`, which is gitignored. The GUI builds the same test cases.
- ⚠️ **A native agent's JOIN that hangs ~30 s is usually the licence**, not the FOM: after the
  dongle is plugged in, `maklmgrd` can stay down until `lmutil lmreread`.
- **Variant records expand on request** — `template … --variant Spatial=DRM_FPW` writes a
  `# variant:` directive and turns RPR 2.0's `Spatial` from one hex blob into eleven values at the
  offsets the FOM implies. Opt-in: name nothing and the column stays hex.
  Dynamic arrays expand the same way with `--array Attr=N` (GUI: the "Variant / elements"
  column). Still hex by design: `HLAvariableArray` (its count prefix is not synthesised), arrays
  whose element holds a variant (`ArticulatedParametersArray`), and `HLAopaqueData`.
  `PropulsionSystemsData` and `VectoringNozzleSystemData` cannot be tested from RPR 1.0 to 2.0 with
  the stock FOMs: RPR 1.0 `GroundVehicle` does not have them, so side A has nothing to publish.
- ⚠️ **The broker normalises Euler angles.** Keep generated `Orientation` inside ±π (psi, phi) and
  ±π/2 (theta) or the golden file fails on correct broker behaviour — see §9.
- ⚠️ **If vrx never opens TCP 5111, check the licence first.** vrx stalls silently at `Locking
  Mutex: VRX-…` when the MAK vendor daemon is down, even though `lmgrd` is up and port 27000
  answers. `C:\MAK\MAKLicenseManager\lmutil.exe lmstat -c 27000@127.0.0.1` must show
  `maklmgrd: UP`; if not, `lmutil lmreread -c 27000@127.0.0.1` (needed after plugging in the
  dongle). See §9.

## Conventions

- **Only the standard RPR FOM 1.0 / 2.0 may appear in tracked files.** No names, layouts or values
  from any other FOM. The invented `Btk…` sample names are fine.
- When you confirm a new technical fact, update `docs/DESIGN.md`, `docs/mak-rti-knowledge.md` or
  `docs/vr-link-knowledge.md`, in your own words and naming the manual it comes from. Progress,
  dates, plans and private details go to `.private/`, never into these files.
- Do **not** read `AddingContent.pdf` (in any `C:\MAK\vrlink*\doc`) — it is a large 3D-art/terrain
  manual, irrelevant to this project.
- VR-Link developer detail lives in the **HTML reference** (`doc/reference/csharp/`,
  `doc/reference/hla1516e/`), not in the PDFs (the Getting Started PDF is concepts-only).

## Progress notes
Keep progress notes in `.private/`, which git ignores. Read `.private/PROGRESS.md` before you start a task. If it is missing, tell the user: a fresh clone or a new worktree does not have it, so the notes may be in another copy of the project. Do not guess what they said. If there are none yet, create the file.

Update it after each finished step and before you stop, also when the work is only half done. Write for a session that knows nothing about this one, and replace what is out of date:
- **Status:** what works, what is half done, and the exact next step.
- **Problems:** what goes wrong, what the right result is, the cause if known, and any trap in fixing it.
- **Tried:** what failed and why, and what worked but is not in the code yet. Write "nothing" if there is nothing.
- **Decisions and assumptions:** each with its reason, and whether the user confirmed it. Also what is still undecided, and what was tested only with invented data.
- **Waiting for:** who, what we asked, when and how, and what the answer changes.
- **This computer:** paths, settings and quirks that the work depends on.

Never put these notes, or anything else from `.private/`, in a tracked file, a commit message or a pull request, and never put passwords or keys in them. What users or developers of the project need to know, such as why the code works the way it does, stays in the tracked files, without private details.
