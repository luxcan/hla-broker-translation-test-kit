# Setup

This repo deliberately **does not** contain MAK's licensed files. Everything below comes from
your own MAK install; nothing here is redistributable by us. See `.gitignore` for the exact list.

Paths are MAK's default install folders. Change them where yours differ.

## Fresh clone — checklist

In order; each step has a section below.

1. Install the products in the table below and make sure the MAK licence server runs.
   `C:\MAK\MAKLicenseManager\lmutil.exe lmstat -c 27000@127.0.0.1` must show `maklmgrd: UP`.
   If it doesn't, run `lmutil lmreread -c 27000@127.0.0.1`. With a licence dongle, plugging it in
   is not always enough on its own.
2. Copy the FOMs into `config/` ([Files you must supply](#files-you-must-supply)).
3. Create the rid files in `config/` ([RID files](#rid-files)): `rid.mtl` for single-RTI work,
   plus `rid-fedA-rti451.mtl` and `rid-fedB-rti501.mtl` for the bridge.
4. Copy `vrLinkSharp.dll` from your VR-Link install to `lib/vrlink/`, and clone
   [`hla-fom-lib`](https://github.com/luxcan/hla-fom-lib) **beside this repository**
   ([Build](#build)).
5. Build: `build-native.bat`, then the solution ([Build](#build)).
6. Prove the install: `tests\native\run-smoke.bat` ([Prove the install](#prove-the-install)). It
   needs the sample FOMs and four agent scripts, which you make yourself.
7. For the bridge: create VR-Exchange's `BTK-Bridge.xml` and its two `.bcf` files in
   `C:\MAK\vrexchange2.9\bin64` ([The VR-Exchange side](#the-vr-exchange-side)), with paths that
   point at **this clone**, and the module list ([Configure the rig](#configure-the-rig)). Then
   `tests\native\run-bridge.ps1` must exit 0.

## What you need installed

| Thing | Version | Notes |
|---|---|---|
| MAK RTI | `makRti5.0.1` (Fed B), `makRti4.5.1(vc14)` (Fed A of the bridge) | in `C:\MAK\makRti<ver>`; 4.6.1 works too |
| VR-Link | 5.10 | for `vrLinkSharp.dll` and the older managed agent; the native agents do not need it |
| VR-Exchange | **2.9** (x64, VC14) | the broker under test. Version 2.5.1 is x86/VC10 and cannot load a VC14+ RTI |
| Visual Studio | 2022, C++ workload | `/std:c++14` — see below |
| .NET Framework | 4.7.2 targeting pack | REQ-11 |
| .NET SDK | 9.0 or later | builds the shared FOM library, `hla-fom-lib` |
| MAK licence | FlexLM server | `MAKLMGRD_LICENSE_FILE`, e.g. `27000@127.0.0.1` |

Each VR-Link process uses one `vrl_run` seat; the native agents use `makrtiLib`. See your own
seats with `lmutil lmstat -a`.

Two RTI **versions** run side by side only if each has its own RTI Assistant port: set
`RTI_ASSISTANT_PORT` per side (the bridge profile uses 6003 for A and 6004 for B). If they share
the default 6003, the second one is dropped with *"Invalid message version from Assistant"*. See
[docs/mak-rti-knowledge.md](docs/mak-rti-knowledge.md) §3.

## Files you must supply

Copy these into `config/` from your MAK install:

| File | Where to get it |
|---|---|
| `MAK-RPR1-1-1.fed` | `C:\MAK\vrlink5.10\data\hla\` |
| `MAK-RPR1-1-1.omt` | the same folder — the datatypes the `.fed` lacks; the bridge profile's `[A] fom` |
| `RPR_FOM_v2.0_1516-2010.xml` | `C:\MAK\vrlink5.10\data\hla1516e\` (VR-Exchange's `bin64` has it too) |
| `HLAstandardMIM.xml` | `C:\MAK\makRti<ver>\data\` |

`lib/vrlink/vrLinkSharp.dll` is not in the repository either: copy it from
`C:\MAK\vrlink5.10\bin64\`, and again when you upgrade VR-Link. The C# projects reference it at
build time, but only the managed agent uses it at run time; the native agents talk to the RTI
directly.

### Using your own FOMs

Nothing about a FOM is compiled in. What each HLA version needs:

- **HLA 1.3 needs both files.** The `.fed` only tells the RTI that a class or attribute exists. The
  `.omt` holds the datatypes, so without it the kit cannot know that `WorldLocation` is three
  doubles. Keep the two in step: nothing else checks that they agree.
- **HLA Evolved needs the FDD (`.xml`)**, which holds both. Additions to an existing class must be
  **merged into one FDD**. A FOM module may only add new classes; the RTI refuses a module that
  adds attributes to a class another module defines.

To test with them: put the files in `config/`, copy `config/bridge-stock-rpr.profile` to a new
`.profile`, point `fedFile`, `fom` and `joinFom` at them, and generate the sheets from the FOMs.
The broker needs them as well: a custom attribute crosses from HLA 1.3 to Evolved only if the
broker has a FOM Mapper for it.

### Sample FOMs with custom attributes

The smoke test, the CLI's runs without `--profile`, and the GUI's first start look for sample FOMs
with these names. They are modified copies of MAK's files, so you make them yourself. The bridge
does not need them.

| File | What it is |
|---|---|
| `BTK-CustomRPR1.fed` | `MAK-RPR1-1-1.fed` plus two attributes on `BaseEntity`: `BtkCustomValue` and `BtkCustomTag` |
| `BTK-CustomRPR1.omt` | `MAK-RPR1-1-1.omt` with the same two: `BtkCustomValue` a `double`, `BtkCustomTag` a run of `octet` |
| `BTK-CustomRPR2.xml` | RPR 2.0 as one FDD, with the same two merged into `BaseEntity`: `HLAfloat64BE` and `HLAopaqueData` |
| `BTK-CustomRPR2-module.xml` | a FOM module with one new class, `HLAobjectRoot.BaseEntity.BtkCustomEntity`, that holds the two attributes |

### RID files

`config/rid.mtl` is **not** in the repo either. Start from your RTI's shipped rid
(`C:\MAK\makRti<ver>\rid.mtl`) and set:

```lisp
(setqb RTI_extend13and1516interop 1)   ;; one RTI serves HLA 1.3 AND 1516 at once
(setqb RTI_useRtiExec 0)               ;; peer-to-peer, no rtiexec process
```

Bridging two RTIs needs one rid per side on **distinct** `RTI_udpPort` / `RTI_tcpPort` /
`RTI_destAddrString`. MAK's stock rids already differ per version, so start from those rather
than one shared file. [docs/mak-rti-knowledge.md](docs/mak-rti-knowledge.md) §4 explains the
settings that matter.

The bridge profile (`config/bridge-stock-rpr.profile`) expects two of them by name:

| File | Start from | For |
|---|---|---|
| `rid-fedA-rti451.mtl` | `C:\MAK\makRti4.5.1(vc14)\rid.mtl` | Federation A (HLA 1.3, RPR 1.0) |
| `rid-fedB-rti501.mtl` | `C:\MAK\makRti5.0.1\rid.mtl` | Federation B (Evolved, RPR 2.0) |

If federates join late and miss attributes that are sent only once, see mak-rti-knowledge §10 for
the `HLAautoProvide` settings.

### Test data

`tests/*.csv`, `tests/cases/`, `tests/templates/` and `tests/native/*.txt` are excluded too. A
generated CSV template carries the FOM's attribute names, datatypes and **byte offsets**, and an
agent script names its attributes. That is FOM structure in another format, so it is excluded on
the same grounds as the FOMs.

Generate the templates from your own FOMs: register them in the GUI, then
**CSV template → Download template…**, or use the CLI
([Generate test data from a FOM](#generate-test-data-from-a-fom)).

The scripts in `tests/native/` read agent commands from `.txt` files that you write yourself. The
commands are in [the native agents' README](src/BrokerTestKit.AgentNative/README.md):

| Script | Needs |
|---|---|
| `run-smoke.bat` | `sub13.txt`, `pub13.txt`, `sub1516e.txt`, `pub1516e.txt`. The publisher sends `EntityIdentifier`, `BtkCustomValue` and `BtkCustomTag` with the bytes that the `:assert` lines in the script expect; the subscriber subscribes to them and ends with `WAIT ms=9000` |
| `run-bridge.ps1` | `rpr-pub-fedA.txt` and `rpr-sub-fedB.txt`. The subscriber passes the broker's FOM modules as `joinfom=` and subscribes at `GroundVehicle`. The publisher sends the values that `$expected` in the script lists, with the whole dead-reckoning set (mak-rti-knowledge §9) |
| `run-latejoin.ps1` | `latejoin-pub-fedA.txt` and `latejoin-sub-fedB.txt`, plus the files in the next table |

`run-latejoin.ps1` shows what a federate misses when it joins late (mak-rti-knowledge §10). It is
optional and needs its own set of files. The publisher sends one update with 8 attributes, then
updates with 1 or 2; the subscriber repeats `WAIT` and `SNAPSHOT`. The bridge configs are copies of
`BTK-Bridge.xml` in the VR-Exchange `bin64`, and the rids are in `config/`:

| Run with | Needs |
|---|---|
| no switch | `BTK-Bridge-same501.xml` (both brokers on RTI 5.0.1), `rid-fedA-rti501.mtl` (a 5.0.1 rid with the ports of side A), `rid-fedB-rti501.mtl` |
| `-SplitRti` | `BTK-Bridge.xml` and `rid-fedA-rti451.mtl` instead, as for `run-bridge.ps1` |
| `-AutoProvide` | the same bridge config and rids with `-autoprovide` before the extension, and auto-provide on in them. `-AutoProvideCreatorOnly` and `-AutoProvideJoinerOnly` use a mix |
| `-Heartbeat` | `BTK-Bridge-same501-heartbeat.xml`, whose side B `.bcf` sets `<heartbeat>`; with `-HeartbeatTicks N`, `BTK-Bridge-same501-hbN.xml` |
| `-FomAutoProvide` | `BTK-Bridge-same501-fomap.xml`, whose side B broker loads an FDD with `autoProvide` on. `-FomAutoProvideBoth` also needs `latejoin-sub-fedB-ap.txt` |
| `-Isolate`, `-Volume` | `latejoin-pub-fedA-isolate.txt`, `latejoin-pub-fedA-vol.txt` |

## Build

```bat
src\BrokerTestKit.AgentNative\build-native.bat
msbuild HLABrokerTranslationTestKit.sln -restore -p:Configuration=Debug -p:Platform=x64
```

The first line builds the two raw-RTI C++ agents into `build\native`. The RTI and Visual Studio
folders are set at the top of that script.

FOM reading and byte layout come from the shared library `Lxn.Hla.Fom` / `Lxn.Hla.Fom.Wire`, built
from source in a clone of `hla-fom-lib` beside this repository (`src/LxnHlaFom.props`). For a clone
anywhere else, pass `-p:LxnHlaFomRoot=<absolute path>`. The library is not in the solution, so
build once from the command line before opening it in Visual Studio, and again after updating the
library.

`/std:c++14` and `/DRTI_USES_STD_FSTREAM` are **mandatory** for the native agents — C++17 removed
the dynamic exception specifications the HLA 1.3 headers use, and without the fstream define the
headers reach for a pre-standard `<fstream.h>`. `src/BrokerTestKit.AgentNative/README.md` has the
rest.

## Prove the install

```bat
tests\native\run-smoke.bat
```

Expected, on both federations:

```
RESULT: PASS - custom attributes round-tripped byte-for-byte on BOTH federations.
```

If it cannot reach the RTI, check `RTI_RID_FILE` points at **this repo's** `config\rid.mtl` —
MAK's stock rid expects an `rtiexec` and fails with *"Failed to create a reliable connection to
the RTI Forwarder"*.

## Configure the rig

Everything about the two federations lives in a **bridge profile**, not in code:

```
config\bridge-stock-rpr.profile
```

One `[A]` and one `[B]` section, each naming the agent binary, the RTI install whose `bin` goes
on `PATH`, the rid file, `RTI_ASSISTANT_PORT`, `RTI_CONFIG`, the federation and FOM to join, and
the HLA class the test data travels on. Paths are absolute or relative to the profile itself.

Point it at a different rig by editing that file — nothing is compiled in. The profile is
validated on load, so a missing rid, a missing FOM module or two RTI installs sharing one
Assistant port fail immediately with a named reason instead of an hour later as silence.

Two entries deserve attention because they are the ones that fail quietly:

- **`[B] configDir`** must be the **VR-Exchange `bin64`** directory, not `config\`. The Evolved
  broker joins with the extra FOM modules listed in `bin64\MAK-1516e-Config.xml`, and those names
  have to resolve to the broker's own copies.
- **`[B] joinFom`** must give those same modules (16 in VR-Exchange 2.9). The profile reads them from
  `config\bridge-fom-modules.txt`, which is not in the repository: make it yourself, with one file
  name per line, from the module list in `bin64\MAK-1516e-Config.xml`. A federate that joins with only the base FDD
  has a different FDD from the broker and receives **nothing at all** — no error, no warning.

### The VR-Exchange side

The broker's own configuration lives in the VR-Exchange install, not in this repo:

| File in `C:\MAK\vrexchange2.9\bin64` | What it does |
|---|---|
| `BTK-Bridge.xml` | the two connections (one broker per federation) and **each one's environment**: `PATH`, `RTI_CONFIG`, `RTI_RID_FILE`, `RTI_ASSISTANT_PORT` |
| `BTK-FedA-RPR1-rti451.bcf` | broker A: `execName BTK-FedA`, the RPR 1.0 `.fed` |
| `BTK-FedB-RPR2-rti501.bcf` | broker B: `execName BTK-FedB`, RPR 2.0 plus the join modules |

Create them from [docs/mak-rti-knowledge.md](docs/mak-rti-knowledge.md) §8–§9. Then:
- **Point every `RTI_CONFIG` / `RTI_RID_FILE` line at this clone's `config\`.** They are absolute
  paths, so change them when you move or rename the clone. A broker whose paths are wrong logs
  *"could not connect to the RTI"* even though vrx opens TCP 5111.
- **Check the licence before blaming the configs.** If vrx never opens TCP 5111 and stops at
  `Locking Mutex`, the vendor daemon is down (checklist step 1).

## Generate test data from a FOM

Nothing about any FOM is compiled in. Point the generator at whichever `.omt` or FDD you were
given, name a class or an interaction, and it emits the sheet:

```bat
BrokerTestKit.Cli.exe template <fom.omt|fom.xml> <ClassOrInteraction> out.csv ^
    [--expected] [--rows N] [--only a,b,c] [--max N] [--skip-variable] ^
    [--variant Attr=ENUMERATOR] [--array Attr=COUNT]
```

The FOM decides the columns, so the author never writes a datatype:

- fixed records are **expanded to leaf sub-fields** with their offsets — `WorldLocation.X/.Y/.Z`,
  `EntityIdentifier.FederateIdentifier.SiteID` — because that is the level people reason about
  and the level tolerances apply at;
- **variant records expand once you say which alternative you mean.** A variant has no layout
  until its discriminant is fixed, so name one and the rest is ordinary:

  ```bat
  BrokerTestKit.Cli.exe template RPR_FOM_v2.0_1516-2010.xml GroundVehicle out.csv ^
      --variant Spatial=DRM_FPW
  ```

  writes `# variant: Spatial=DRM_FPW` into the sheet and turns one hex column into eleven values -
  `Spatial.WorldLocation.X`, `Spatial.Orientation.Psi`, and so on - at the offsets the FOM implies.
  The parser reads the directive back, so the sheet stays self-describing. Name nothing and the
  column stays a single hex blob;

- **variable-length arrays expand once you say how many elements you want**, for example
  `--array PropulsionSystemsData=2`. Without that they are one whole-attribute hex column. Always
  hex: `HLAvariableArray`, arrays whose element has no fixed size (`ArticulatedParametersArray`),
  and `HLAopaqueData`;
- opaque byte arrays get a `:string` hint, since a FOM cannot say "these bytes are text".

**Nothing is dropped silently.** If the column cap is hit, the sheet carries a `*** TRUNCATED ***`
block naming every missing attribute, the CLI repeats it on stderr, and the exit code is 3. The
cap defaults to 512 — a backstop, not a way to narrow a sheet; use `--only` for that.

## Run a golden-file test

Start the bridge, then run the CSV pair from the root of this repository. The build puts
`BrokerTestKit.Cli.exe` in `src\BrokerTestKit.Cli\bin\x64\Debug\`; the examples leave that folder out.

```bat
start "" /d C:\MAK\vrexchange2.9\bin64 C:\MAK\vrexchange2.9\bin64\vrx.exe -l BTK-Bridge.xml -G

BrokerTestKit.Cli.exe entity in.csv expected.csv --profile config\bridge-stock-rpr.profile ^
    --quiesce 50 --timeout 15 --quiet --report run-report.csv --report run-report.xml --report run-report.html
```

`--quiet` prints failures and a rows/s heartbeat instead of a line per row; `--report` writes
every row's outcome regardless, and may repeat: the extension picks the format (`.xml` = JUnit XML
for CI, `.html` = a self-contained page, anything else = CSV). `--abort-after N` stops after N
timeouts in a row. Exit code is 0 only if every row passed.

For a test with more than one class, run `case <file.testcase>` with the same options. Example: an
aircraft with an emitter (`Aircraft`, `EmitterSystem`, `HostObjectIdentifier`); both have to arrive
on side B and the emitter has to point back at its aircraft. See
[REQ-13](docs/APP-REQUIREMENTS.md).

`tests\gen-volume-csv.ps1 -Rows N` generates a matching input/expected pair of any size for this
rig — useful for volume runs. Each entity is deleted, and checked to be gone on side B, before the
next one is sent. Read its header before changing the values: the numbers are chosen
so that **no tolerance is needed anywhere**, and the Euler angles are deliberately kept inside
their legal ranges because the broker normalises anything outside them.

## Where the app keeps its data

The GUI stores its SQLite database and every imported FOM **beside the exe**
(`src\BrokerTestKit.Gui\bin\x64\Debug\`), so the tool is one folder you can copy or hand over.
That folder is build output — **a clean rebuild deletes it**, database included. Copy `btk.db`
and `assets\` somewhere else first if a run history matters.
