# App Requirements

> What the app does, one section per requirement. Code comments refer to these numbers.
> See also: [DESIGN.md](DESIGN.md) (architecture and reasons),
> [vr-link-knowledge.md](vr-link-knowledge.md) (VR-Link API facts),
> [mak-rti-knowledge.md](mak-rti-knowledge.md) (MAK RTI and VR-Exchange facts),
> [SETUP.md](../SETUP.md) (install and build).

Federation **A** is where the kit publishes, federation **B** is where it checks what arrived. The
broker under test sits between them.

---

## REQ-01 — FOM file inputs depend on the HLA version

| HLA version | File | Why |
|---|---|---|
| **HLA 1.3** | **`.fed`** (required) | the RTI creates and joins the federation with it |
| | **`.omt`** (needed for datatypes) | a `.fed` has no datatypes, so the `.omt` is needed too |
| **HLA Evolved (1516-2010)** | **`.xml`** FDD (required) | holds both the structure and the datatypes |
| | FOM module `.xml` (optional, any number) | merged at join |
| | MIM `.xml` (optional) | the RTI has a default; without one it may warn that the MOM is not available |

- A `.fed` only says that an attribute exists. The `.omt` says what its bytes are, for example that
  `WorldLocation` is three doubles. Loading a `.fed` without its `.omt` is an error that says so.
- The `.fed` and `.omt` must describe the same classes and attributes. Nothing checks this for you.

**Rules for Evolved FOM modules** (behaviour of the MAK RTI)

1. **Give extra modules at join, not at create.** The RTI silently drops extra modules given at
   create, and their attributes are then missing without an error.
2. **A module may add new subclasses only.** Attributes added to existing classes need one merged
   FDD: the RTI refuses a module that changes a class another module already defines. In a module, an
   existing class appears by name only, and the new attributes go on a new subclass.

| Your customisation | Supply |
|---|---|
| adds attributes to existing RPR classes | one merged FDD |
| adds new subclasses only | the standard FDD plus a module |

Federation B must also join with the same modules as the broker, or it can receive nothing without
any error. See [mak-rti-knowledge.md](mak-rti-knowledge.md) §9.

---

## REQ-02 — Per-federation connection configuration

Each side has its own settings, so A and B may differ in HLA version, FOM and RTI: FOM files,
federation name, federate name, RTI `bin` folder, rid file, `RTI_CONFIG` folder and RTI Assistant
port. The FOM decides the HLA version, and with it the agent: `btk-agent13.exe` or
`btk-agent1516e.exe`.

The GUI keeps these settings in a pair (REQ-10). The CLI reads them from a `.profile` file; copy
`config/bridge-stock-rpr.profile` to make your own.

Two RTI versions cannot share one RTI Assistant port (default 6003). The GUI warns before such a
run. Give each side its own port; see [mak-rti-knowledge.md](mak-rti-knowledge.md) §3.

---

## REQ-03 — Golden-file CSV: one row per entity or interaction

One class per file, one column per attribute, one row per entity or interaction. Row N is one step:
publish it on A, then check it on B.

Input sheet, HLA 1.3 with RPR 1.0:

```csv
# class: Aircraft
# kind: object
entityId,Marking.MarkingData:string,WorldLocation.X,WorldLocation.Y,WorldLocation.Z
1:1:101,EAGLE-01,-2696048.0,1234.5,5500000.0
1:1:102,EAGLE-02,-2696148.0,1334.5,5500100.0
```

Expected sheet, HLA Evolved with RPR 2.0, where the position is inside `Spatial`:

```csv
# class: Aircraft
# kind: object
# variant: Spatial=DRM_FPW
# tolerance: Spatial.WorldLocation.*=0.5
entityId,Marking.MarkingData:string,Spatial.WorldLocation.X,Spatial.WorldLocation.Y,Spatial.WorldLocation.Z
1:1:101,EAGLE-01,-2696048.0,1234.5,5500000.0
1:1:102,EAGLE-02,-2696148.0,1334.5,5500100.0
```

The examples are shortened: a real broker may need more attributes, such as `EntityIdentifier`,
`EntityType` and the dead-reckoning algorithm, which decides the `Spatial` alternative on B.

- **`entityId`** ties an input row to its expected row and names it in the report. It is not sent.
- **No datatype column.** Types and offsets come from the FOM (REQ-09).
- **Fields go by name**, such as `WorldLocation.X`. Columns of one attribute are sent as one value.
- **Column names may differ** between the two sheets. That difference is the translation under test.
- **Empty cell**: do not set it (input), do not check it (expected).
- **Input row without an expected row**: a negative test. Nothing may arrive on B.
- **`Attr:kind`** in a header changes how the bytes are read, for example `:string` for text that the
  FOM declares as plain bytes. The position still comes from the FOM.

| Directive | Meaning |
|---|---|
| `# class:` | the class or interaction (required) |
| `# kind:` | `object` (default) or `interaction` |
| `# tolerance:` | allowed difference: `Attr=0.5`, `WorldLocation.*=0.5`, or one number for all columns |
| `# variant:` | the alternative of a variant record, such as `Spatial=DRM_FPW`; without it the column is hex |
| `# array:` | the number of elements of a dynamic array, such as `PropulsionSystemsData=2` |

`BrokerTestKit.Cli.exe template <fom> <class> out.csv [--expected] [--variant …] [--array …]` writes
an empty sheet from a FOM. The GUI has the same tool under *CSV Template*.

---

## REQ-04 — Verification rules

For each step the kit:

1. waits until B is quiet;
2. publishes the row on A;
3. waits until an object or interaction on B **matches the expected values, or the time runs out**.
   It matches on content, never after a fixed delay;
4. deletes the entity on A and waits until it is gone on B;
5. records the result.

Only **one entity**, with the objects linked to it, is alive at a time. **Removal is checked**: a
delete that does not reach B fails the step. Negative tests have their own, shorter time limit. A pass
close to the time limit gets a warning.

CLI options: `--timeout s`, `--quiesce ms`, and `--abort-after N` to stop after N timeouts in a row.

---

## REQ-05 — Results and CI

| Result | Meaning | Look first at |
|---|---|---|
| **Pass** | the expected values arrived | |
| **Fail** | something arrived, but not as expected | the translation, field by field |
| **Timeout** | nothing arrived | whether the broker runs, the subscription, the join modules |

Each compared field shows the expected value, the actual value, the difference and the tolerance. The
CLI returns a non-zero exit code when any row does not pass, so it can gate a CI job.

The file extension picks the report format, in the CLI (`--report`, may be repeated) and in the GUI
(*Export results…*):

| Extension | Format | For |
|---|---|---|
| `.xml` | JUnit XML | CI servers. One test case per row; Fail is a `failure`, Timeout is an `error` |
| `.html`, `.htm` | one self-contained page | people |
| anything else | CSV | Excel and diffs |

An aborted run adds one extra error to the JUnit file, so CI does not show it as green.

```bat
BrokerTestKit.Cli.exe entity in.csv expected.csv --profile my.profile --report run.xml --report run.html
```

The GUI saves every run row by row, so a stopped run keeps the rows that finished.

---

## REQ-06 — One federation per agent process

VR-Link cannot move data over two connections in one process. The app therefore starts one agent
process per federation and talks to it over standard input and output. The GUI and the engine hold no
RTI connection, so a crash in an RTI stops an agent and not the app.

---

## REQ-07 — Licence awareness

Each VR-Link process uses one `vrl_run` seat. The native agents, which run the test cases, use
`makrtiLib` instead. See your own licences with `lmutil lmstat -a`.

When the licence server is down, an agent usually hangs in its join and prints nothing. After a join
timeout the app asks the licence server for its state and says which case it is:

- no server answers: check the licence server setting and that `lmgrd` runs;
- the MAK vendor daemon (`maklmgrd`) is down: run `lmutil lmreread`, and check the dongle if you use one;
- the licence is fine: look at the Assistant port, the rid file or the FOM.

Known FlexNet error codes are shown in words, with the original text below them.

---

## REQ-08 — Custom attributes

Attributes that are not in standard RPR can be sent and checked like any other, on both federations.

The C# VR-Link binding has no way to encode an attribute it does not know, and drops it without an
error. The kit uses two native agents instead, one for HLA 1.3 and one for Evolved. They call the RTI
directly and move exact bytes by attribute name. See the
[agent README](../src/BrokerTestKit.AgentNative/README.md).

The samples use invented names: `BtkCustomValue` (a double) and `BtkCustomTag` (plain bytes).

---

## REQ-09 — FOM-agnostic addressing

No FOM is compiled into the app. Classes, interactions, attributes and parameters are looked up by name
at run time, and types and offsets are read from the FOM files by the shared library `Lxn.Hla.Fom`. A
new or changed FOM needs new templates, but no rebuild. A name that is not in the FOM gives an error.

Some data stays hex, because the FOM alone does not fix its layout: variant records and dynamic arrays
without a `# variant:` or `# array:` directive, `HLAvariableArray`, arrays whose elements hold a
variant, and `HLAopaqueData`. The standard MIM types are built in. The RPR basic types, such as
`RPRunsignedInteger16BE`, are not: a FOM that uses them without defining them gives hex fields.

Check that a FOM can be read before you write tests for it:

```bat
BrokerTestKit.Cli.exe fom <file.omt|file.xml> [class] [attribute.path ...]
```

**To test your own FOMs:** put the files in `config/`, point a pair or a copied profile at them, make
the templates, fill them in and run. For each attribute the broker translates, write the input value
on A and the value you expect on B: the same, renamed, scaled (with a tolerance) or mapped to another
enumeration value. To check that a whole object is not translated, use a negative test.

---

## REQ-10 — GUI

`src/BrokerTestKit.Gui` is a WPF app built around two saved things: a **pair** (one broker crossing,
A to B) and its **test cases**.

| Screen | What it is for |
|---|---|
| Dashboard | counts, the last run and recent runs; the first steps on first launch |
| Pairs, Pair details | the crossings, their test cases and recent runs; run one test case or all |
| New / Edit Pair | the settings of both sides (REQ-02), join modules, self-test and licence server |
| Add / Edit Test Case | Send and Receive sheets, several classes per side; upload a CSV or edit it in a grid |
| Test Case Result | live or saved results per row and field, latency, export |
| All Results | every saved run, with filters |
| Compare FOMs | the FOMs of A and B class by class |
| CSV Template | an empty sheet for a class or interaction |
| FOM Registry, Add New FOM | the FOM files the pairs use (REQ-01) |

- A banner appears when the licence daemon is down (this also blocks Run) or the broker is not running.
- A **self-test** pair runs without a broker, to check your sheets and your RTI.
- **Compare FOMs** compares the byte layout, not only the type name. A member is *Same*, *Renamed*
  (other type name, same bytes), *Differs*, *Only on A* or *Only on B*. It can start a test case with
  matching sheets for both sides. In the CLI: `fomdiff <A files> vs <B files> [--class Name]`.
- The GUI and the CLI `case` mode run a test case with the same code.

---

## REQ-11 — Build environment

- The C# projects target .NET Framework 4.7.2, x64.
- The native agents are built separately with `src/BrokerTestKit.AgentNative/build-native.bat`. If one
  is missing, the app names that script.

[SETUP.md](../SETUP.md) has all the steps.

---

## REQ-12 — Interactions

A row can also be one interaction. The sheet looks the same, with parameters as columns:

```csv
# class: WeaponFire
# kind: interaction
entityId,FiringObjectIdentifier:string,FireMissionIndex,FuseType,WarheadType
fire-1,SHOOTER-01,42,1000,2000
```

An interaction has no identity on the wire, so it is matched on its values only. There is no removal to
check.

---

## REQ-13 — Multi-sheet test cases

A test case can cover several classes on each side. Example: an aircraft with an emitter. Both have to
arrive on side B, and the emitter has to point back at its aircraft.

A `.testcase` file lists the sheets, with paths relative to itself. `send:` is side A, `receive:` is
side B. Each sheet is an ordinary CSV (REQ-03); object and interaction sheets can be mixed.

```
name:    aircraft-emitter
send:    aircraft-in.csv
send:    emitter-in.csv
receive: aircraft-out.csv
receive: emitter-out.csv
```

The emitter sheets refer to the aircraft with `@` and its `entityId`:

```csv
# class: EmitterSystem
# kind: object
entityId,HostObjectIdentifier,EmitterType
emitter-1,@1:1:101,42
```

**References.** `@<entityId>` means the RTI object name of that row's object **on the same side**. On B
it is the name of the object that matched the row there, because a broker may give objects new names. Use
`@<Class>/<entityId>` when the id is in more than one sheet, and `@@` for a real `@`. A reference fills
a whole attribute, not a field inside one.

**Steps.** Rows that belong together form one step:

- a Send row uses its own `entityId`, or joins the step of the row it refers to;
- a Receive row joins the Send row with the same `entityId`. If there is none, it follows its reference;
- a step without Receive rows is a negative test;
- a Receive row that belongs to no Send row is an error when the file is loaded;
- an `entityId` may appear once per sheet.

**Result.** A step passes when every Receive row has matched its own object or interaction and the
objects are gone after the delete. If nothing arrives it is a Timeout, and anything in between is a Fail:
a missing emitter fails the step even when its aircraft arrived. Reports also count the results per class.

```bat
BrokerTestKit.Cli.exe case aircraft-emitter.testcase --profile my.profile
BrokerTestKit.Cli.exe case aircraft-emitter.testcase --selftest
```
