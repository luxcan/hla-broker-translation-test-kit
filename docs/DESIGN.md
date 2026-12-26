# HLA Broker Translation Test Kit — Design

> What the kit is for, how it is built, and why it is built this way.
>
> See also: **[APP-REQUIREMENTS.md](APP-REQUIREMENTS.md)** — numbered app requirements.
> **[mak-rti-knowledge.md](mak-rti-knowledge.md)** — MAK RTI and VR-Exchange facts.
> **[vr-link-knowledge.md](vr-link-knowledge.md)** — VR-Link API reference.

## 1. Goal

A tool that **automatically verifies the FOM-to-FOM translation of a VR-Exchange broker** every
time the broker changes, so a regression is caught before the broker is used.

The broker under test translates **HLA 1.3 → HLA Evolved (IEEE 1516-2010)**, for example from
RPR FOM 1.0 to RPR FOM 2.0. Both FOMs may be stock or customised: added attributes, new classes,
renames.

## 2. Test concept

Golden-file, black-box regression test driven by two CSV files:

```
                input.csv                        expected.csv
                   │                                  │
                   ▼                                  ▼  (compare)
        ┌──────────────────┐    broker     ┌──────────────────┐
        │  Federate A      │  (under test) │  Federate B      │
        │  Federation A    │ ────────────► │  Federation B    │
        │  (HLA 1.3)       │   translate   │  (HLA Evolved)   │
        └──────────────────┘               └──────────────────┘
            pump in                            verify received
```

- **input.csv** = the data pumped into Federation A.
- **expected.csv** = what has to arrive in Federation B.
- The kit joins Federation A as **Federate A** and Federation B as **Federate B**.
- Federate A publishes a row, the broker translates it, Federate B receives the result and
  compares it with the expected row.

The broker is treated as a **black box**. The kit does not use the broker's source or settings,
so it tests the real runtime behaviour.

## 3. Environment

- **Windows x64**, MAK RTI on both sides, VR-Exchange as the broker.
- The two federations may use **different RTI versions**. Each side has its own RTI `bin` folder,
  rid file and RTI Assistant port, all named in a bridge profile
  (`config/bridge-stock-rpr.profile`).
- The Visual C++ generation has to match **inside one process**, not across a federation: an agent
  or a broker can only load an RTI library built for a compatible compiler
  ([mak-rti-knowledge.md](mak-rti-knowledge.md) §2).
- Sample FOM pair: `MAK-RPR1-1-1.fed` + `.omt` (RPR 1.0, side A) and `RPR_FOM_v2.0_1516-2010.xml`
  (RPR 2.0, side B). They come with the MAK products.
- Licensing is FlexLM. Each VR-Link process uses one `vrl_run` seat; the native agents use
  `makrtiLib`. See your own seats with `lmutil lmstat -a`.

## 4. Architecture

```
   GUI (WPF)        CLI
        └─────┬──────┘
              ▼
           Engine  ── CSV, FOM lookup, codec, verification loop, reports (no RTI connection)
          ┌───┴───┐   line protocol over stdin/stdout
          ▼       ▼
      agent A   agent B   ── one process per federation
          │       │
   Federation A  Federation B
```

| Decision | Why |
|---|---|
| **One agent process per federation** | VR-Link's managed interface is a singleton per process: two connections in one process join, but move no data. Separate processes also let each side load its own RTI version. |
| **Native C++ agents on the raw RTI API** | The C# binding of VR-Link has no encoder for attributes it does not model, so custom attributes never reach the wire. The native agents move exact bytes by name, with no FOM compiled in. |
| **Two native agents**, `btk-agent13.exe` and `btk-agent1516e.exe` | The HLA 1.3 and Evolved APIs have almost nothing in common. Both agents speak the same line protocol, so the Engine does not care which one it drives. |
| **Managed VR-Link agent kept beside them** | It decodes standard RPR state by itself, which makes it a useful cross-check of the native path. |
| **Engine, GUI and CLI separated** | The CLI runs the same tests without a screen and exits non-zero on failure, so it fits CI. The GUI is for writing and examining tests. |
| **The rig is data** | A bridge profile names the agents, RTI folders, rid files, federations and FOMs. Another rig needs another profile, not a code change. |

The Universal HLA layer of VR-Link looks like a natural fit for by-name access, but it does not
deliver data in an ordinary federate ([vr-link-knowledge.md](vr-link-knowledge.md) §3), so the kit
does not use it.

### 4.1 Platform and project layout

`vrLinkSharp.dll` is an **x64 mixed-mode C++/CLI** assembly for .NET Framework. The C# projects
therefore target **.NET Framework 4.7.2, x64**, and not .NET 5 or later.

| Project | Role |
|---|---|
| `BrokerTestKit.Engine` | Class library: CSV and test-case parsing, codec, agent hosts, runners (§9.1), reports |
| `BrokerTestKit.Cli` | Headless runner, the CI entry point |
| `BrokerTestKit.Gui` | WPF application on top of the Engine |
| `BrokerTestKit.Agent` | Managed agent (C#, VR-Link) |
| `BrokerTestKit.AgentNative` | Native agents (C++, raw RTI), see its [README](../src/BrokerTestKit.AgentNative/README.md) |

FOM parsing and byte layout come from the shared library `hla-fom-lib`, built through
`src/LxnHlaFom.props`. `config/` holds the profile, the rid files and the FOMs; the rid files of
the MAK installation stay untouched.

## 5. FOM file formats

| | Federation A (HLA 1.3) | Federation B (HLA Evolved) |
|---|---|---|
| File the RTI loads | **`.fed`** | **`.xml`** (FDD), also `.fdd` |
| Format | Lisp-like parenthesized text | XML against the 1516 XSD |
| Root class | `ObjectRoot` | `HLAobjectRoot` |
| Datatypes inside file? | **No** | **Yes** |
| Modular? | Single file | **FOM modules** + MIM (`HLAstandardMIM.xml`) |

- **OMT** (Object Model Template, IEEE 1516.2) is the format specification. A 1.3 `.omt` file is
  not loaded by the RTI, but it carries the datatypes that the `.fed` lacks.
- **Consequence for the codec:** side B is self-describing, its layout comes from the FDD `.xml`.
  Side A needs the **`.omt`** beside the `.fed`.

## 6. VR-Exchange architecture

Hub-and-spoke around a canonical **Portal**; each protocol is a spoke:

```
Fed A (HLA 1.3) ──broker──► Portal (canonical) ◄──broker── Fed B (HLA Evolved)
```

- VR-Exchange ships `disBroker`, **`rprBroker`** (HLA-RPR) and `ddsBroker` in `brokers/`. Users add
  **translators and plugins** on top of these.
- A translator is C++ on state repositories: either the base class does the work and you override
  `translate()`, or you copy the fields yourself.
- The folder `translations/` holds language files for the user interface, not FOM translation.

A broker can carry data in three ways:

1. **Typed**: class and attribute names are bound to VR-Link concepts in the **FOM Mapper**.
2. **Generic**: `DtPortalGenericObject`, a class name plus a list of attribute/value pairs.
3. **Custom Portal objects**, as in `examples/modPortalApp`.

The kit does not need to know which one is used: it only looks at what is published on A and what
arrives on B.

### Time management

VR-Exchange can run time-regulating and time-constrained (`examples/timeMgmtHlaBroker`). The kit
does not use HLA time management. It gets repeatable results by handling one step at a time
(§9.1), which works whether or not the broker is time-managed.

## 7. Standard and custom attributes

| Attribute kind | In VR-Link | In the kit |
|---|---|---|
| **Standard RPR** (`WorldLocation`, `EntityType`, `Marking`, …) | decoded into typed properties | bytes, laid out from the FOM |
| **Custom** (added to your own FOM) | not modelled; raw bytes at best on receive, nothing on send | bytes, laid out from the FOM |

The native path handles both kinds the same way. Custom attributes are the ones most likely to be
lost or changed by a broker edit, so they are a main reason for the kit.

Attributes cross the wire as `byte[]`. The codec encodes and decodes them from the datatypes in the
`.omt` or FDD, including field offsets, alignment padding, variant records (`--variant`) and dynamic
arrays (`--array`). The CSV states no types, so test data and FOM cannot drift apart.

## 8. What "changing the broker" means for regression

Regressions come from two places, and the golden files catch both:

1. **Translator C++** — an edited `translate()` override or field copy.
2. **FOM Mapper** — a changed link between a FOM name and a VR-Link concept.

## 9. Harness shape

- **Federate A** publishes each input row: it registers the object, sets the row's attributes, and
  sends them as **one** update. An interaction is sent as one interaction.
- **Federate B** subscribes to the class and the attributes named in the expected sheet, and
  compares what it receives.
- **CSV schema:** one class per sheet, one row per entity or interaction, one column per attribute
  or field (`WorldLocation.X`). Details in [APP-REQUIREMENTS.md](APP-REQUIREMENTS.md) REQ-03.
- **Pairing rows:** `entityId` connects an input row with its expected row. It is not sent.
- **Matching objects:** the broker registers its own objects on B, with its own names. A received
  object therefore matches a row by **content**, when every expected field agrees. Give each entity
  something that survives translation, such as its marking or entity identifier.
- **Comparison:** numbers have a tolerance per column. An empty expected cell is not checked.
- **Negative tests:** an input row without an expected row means that nothing may arrive.
- **Self-test:** `--selftest` puts both agents on one federation, without the broker. A failure
  there is in the kit, not in the broker.

### 9.1 Verification model — one step at a time

The kit processes the input **one row at a time** and drives both sides itself:

```
for each input row:
    clear what B has observed and wait a short quiet time
    A publishes the row
    loop:
        if B's received state MATCHES this row's expected output  -> PASS, break
        if elapsed > timeout                                      -> FAIL or TIMEOUT, break
    A deletes the row's object; wait until it is gone on B, or FAIL
    record result (outcome + actual decoded values)
proceed to next row
```

**FAIL** means that something arrived but was wrong or incomplete. **TIMEOUT** means that nothing
arrived.

Rules that make it robust:
1. **Match-or-timeout, not a fixed sleep.** Go on as soon as the expected result matches. Only a
   failure costs the full timeout.
2. **Wait on content, not on "a callback fired".** HLA also delivers heartbeats, dead-reckoning
   updates and late stragglers. Only the row's expected values count as an arrival.
3. **Negative tests have their own, shorter timeout.** They always use all of it, because nothing
   arrives.
4. **Quiesce B between rows** (`--quiesce`), so stragglers of the previous row are not counted.
5. **Set the timeout above the real worst case** (`--timeout`): A → RTI, broker, RTI → B. A pass
   close to the timeout is reported as an early warning of a flaky test.

**State model: one entity at a time.** Each object is deleted on A after its row, and must
disappear on B before the next row starts (`EntityRemover`, shared by both runners).
- A removal that does not reach B within the timeout **fails** a row that had matched. A row that
  already failed or timed out keeps its verdict; its object is still deleted. The wait counts in
  neither the latency nor the row's elapsed time.
- An object that a later row uses again, or that a live object refers to (`@entityId`), stays until
  the last row that needs it. Referring objects are deleted before the ones they refer to.
- There is no option to keep all objects alive: this kit checks translation, it is not a load test.

Interactions have no lasting state, so there is nothing to delete; the kit waits for the matching
interaction within the timeout.

## 10. Linked objects

Some objects only make sense together. Example: an **aircraft with an emitter** (`Aircraft`,
`EmitterSystem`). Both have to arrive on side B, and the emitter's `HostObjectIdentifier` has to
point back at its aircraft.

A **multi-sheet test case** (`.testcase`, [APP-REQUIREMENTS.md](APP-REQUIREMENTS.md) REQ-13) covers
this:

- Rows that belong together form one step, and the step passes only when **all** its expected rows
  arrive. A missing emitter fails the step even when the aircraft is correct.
- A cell `@<entityId>` stands for the instance name of that row's object **on the same side**. On A
  it is the name the kit registered. On B it is the name of the object that matched the row,
  because the broker gives its objects new names. Comparing B with the name sent on A would be wrong.

What a federate receives when it joins after an object was already sent (late join) is described in
[mak-rti-knowledge.md](mak-rti-knowledge.md) §10.

## 11. VR-Exchange example source

Useful reading in the VR-Exchange install folder, for example `C:\MAK\vrexchange2.9`:

- `examples/simpleBroker/` — minimal DIS ↔ Portal translators (typed path).
- `examples/brokerPlugin/` — a plugin that extends `disBroker` and overrides `translate()`.
- `examples/modPortalApp/` — custom Portal object and interaction.
- `examples/modRprBroker/` — changes to the RPR-FOM broker (HLA).
- `examples/timeMgmtHlaBroker/` — an HLA broker with time management.
- `include/portal/pGenericObject.h` — the generic class name + attribute/value object.
