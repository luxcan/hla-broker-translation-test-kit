# VR-Link Knowledge Base

> What you need to know about MAK VR-Link, and about the raw RTI API next to it, to maintain this
> kit. The harness uses VR-Link **5.10** (path set in `MakEnvironment.cs`, default
> `C:\MAK\vrlink5.10`). See [DESIGN.md](DESIGN.md) for how this is applied and
> [mak-rti-knowledge.md](mak-rti-knowledge.md) for RTI and VR-Exchange facts.
>
> **Tags:** ✅ confirmed · ⚠️ caveat / gap · ❓ not verified.

---

## 0. Where to look in the MAK documentation

Paths are relative to the VR-Link install folder.

| Source | Use it for |
|---|---|
| `doc/reference/csharp/` (HTML) | The C# API reference: classes, methods, properties |
| `doc/reference/hla1516e/` (HTML) | The C++ developer manual: concepts, time management, encoders. Most of it maps to C# |
| VR-Link Getting Started Guide (PDF) | Installation, `rid.mtl`, `RTI_CONFIG`, how FOM files are found. No code |
| MAK Interoperability Guide (PDF) | Mixing HLA versions and MAK products, FOM file naming |
| VR-Link Release Notes (PDF) | Changed defaults per version |
| `doc/AddingContent.pdf` | Nothing: it is about 3D art and terrain |

The developer detail is in the HTML reference, not in the PDFs.

---

## 1. Choosing the HLA version ✅

- **C++**: the HLA version is fixed when you compile. One binary = one HLA version.
- **C#**: the version is chosen at **runtime**, by the initializer class you pass to
  `ExerciseConnection`. One agent program therefore serves both HLA 1.3 and HLA Evolved.
  ⚠️ It still needs **one process per connection**, see §3y.

The C# API is `vrLinkSharp.dll` in the install's `bin64`, namespace `makVrl`. C++ names lose their
`Dt` prefix, methods stay camelCase and state is exposed as camelCase properties. Below it sits a
native layer (`managedInterface*.dll`) that exists once per process.

⚠️ **Finding `vrLinkSharp.dll`.** It is a mixed-mode managed assembly. .NET does not search `PATH`
for managed assemblies, so adding `bin64` to `PATH` alone ends in `FileNotFoundException`. Ways out:

1. handle `AppDomain.AssemblyResolve` and `Assembly.LoadFrom` the file (**the harness does this**);
2. copy the DLL next to the exe;
3. build into `bin64`.

With option 1, register the handler before any `makVrl` type is touched, and keep the `makVrl` code
in a separate method so that it is compiled later. The *native* DLLs (`managedInterface*.dll`, the
RTI) do load through `PATH` and `SetDllDirectory(bin64)`.

---

## 2. Joining a federation (C#) ✅

```csharp
using makVrl;

// In the agent process for federation B: HLA Evolved (1516-2010)
var initE = new Hla1516eExerciseConnectionInitializer {
    federationName          = "BTK-FedB",
    federateName            = "HarnessB",
    federateType            = "Tester",
    fedFilename             = "RPR_FOM_v2.0_1516-2010.xml",
    fomModules              = new List<string>{ /* FOM module paths */ },
    rprVersion              = 2.0,
    enableGenericAttributes = true,      // allows access to unmapped attributes by name
    networkBigEndian        = true,
};
var connB = new ExerciseConnection(initE);   // the constructor connects and joins
// ... use ...
connB.Dispose();                             // resigns
```

For federation A (HLA 1.3), a separate process does the same with
`Hla13ExerciseConnectionInitializer` and a `.fed` file. It has no `fomModules` and no `federateName`. The Evolved
initializer also has a `mim` property.

⚠️ **Set these explicitly, the defaults change between VR-Link versions:**

- the federation name;
- the FOM, the FOM modules and the FOM mapper. The default for Evolved is an extended RPR 2.0, which
  does not match peers that use the plain one.

The RID file is `rid.mtl`. `RTI_CONFIG` names the folder with the RID and FOM files. The RTI can run
without `rtiexec` (lightweight mode), but time management, DDM, MOM, synchronisation points and
save/restore need it.

---

## 3. ⚠️ The Universal HLA layer does not receive

The C# reference describes a "Universal" message layer that gives FOM-independent access by name with
raw bytes. In an ordinary VR-Link federate (VR-Link 5.10 with MAK RTI 5.0.1) **it carries no data**:

- a handler for `UniversalHlaObjStateMessage` gets no messages, with or without a class filter;
- sending a `UniversalHlaObjStateMessage` puts nothing on the wire;
- MAK's own `talkHLA13_64.exe` and `listenHLA13_64.exe` do exchange data in the same federation, so
  the setup is not the cause;
- `ExerciseConnection` has no call to switch the layer on.

**Use instead:**

- the **typed path** (§3a) for attributes the RPR FOM mapper knows;
- the **native agents** (§3v) for everything else, custom attributes included.

## 3a. The typed path: ReflectedEntityList and EntityStateRepository ✅

```csharp
var list = new ReflectedEntityList(exConn);
try {
    exConn.drainInput(-1.0);                  // negative, see §3z rule 1
    foreach (var ent in list.entities) {
        EntityStateRepository esr = ent.esr;
        var id  = esr.id;
        var pos = esr.worldPosition;          // already decoded
    }
}
finally { list.Dispose(); }                   // not IDisposable, so no `using`
```

- **Mapped RPR attributes** are decoded properties on `EntityStateRepository`: identity and type,
  position, velocity, acceleration, orientation, marking, damage and appearance. VR-Link encodes and
  decodes them, so no byte codec is needed. The full list is in the C# reference.
- **Unmapped attributes** have a by-name channel: `getAttribute`, `setAttribute` and `hasAttribute`
  on `StateRepository`, with `enableGenericAttributes` on. ⚠️ `hasAttribute` returns false for
  attributes the mapper does know, such as `WorldLocation`. ⚠️ The C# binding has no FOM mapper or
  encoder of your own to plug in, so custom attributes never reach the wire this way. Use the native
  agents.
- A renamed FOM attribute is handled in the FOM mapper. Code that reads the properties stays the same.

## 3b. The Universal layer's classes (for reference only)

You may meet these names in the C# reference. They do not work for this kit, see §3.

| Class | Meant for |
|---|---|
| `UniversalHlaObjDiscoveryMessage` | an object appeared: class and name only |
| `UniversalHlaObjStateMessage` | object attributes by name, as `byte[]` |
| `UniversalHlaObjRemovedMessage` | an object was removed |
| `UniversalHlaInteractionMessage` | interaction parameters by name, as `byte[]` |

They are routed through `addMessageHandler` and `sendMessage` on `ExerciseConnection`.

## 3v. The native agents: raw MAK RTI in C++ ✅

The limits of §3 and §3a belong to the C# binding, not to HLA. The raw RTI API moves exact bytes by
name for any FOM. `src/BrokerTestKit.AgentNative/` holds two agents that use it:

| Side | HLA | Source | Program |
|---|---|---|---|
| A | 1.3 | `btk_agent13.cpp` | `btk-agent13.exe` |
| B | Evolved | `btk_agent1516e.cpp` | `btk-agent1516e.exe` |

- Attribute values go in and come out as raw bytes. No encoder is involved.
- Classes and attributes are looked up by name. No FOM is compiled in.
- There is no dead reckoning, thresholding or smoothing between the test and the wire.
- They link only the RTI, so they use the `makrtiLib` licence feature and not `vrl_run` (§3x).

`tests/native/run-smoke.bat` checks both agents, custom attributes included. Exit code 0 means every
byte came back the same.

### Build rules, each one is fatal if missed ⚠️

- **`/std:c++14`**: the HLA 1.3 headers use dynamic exception specifications, which C++17 removed.
- **`/DRTI_USES_STD_FSTREAM`**: without it the RTI headers ask for the old `<fstream.h>`.
- **Compiler**: VC14 to VC17 share one ABI, so Visual Studio 2022 can link the RTI's VC14.x libraries.

### `RTIambassador` connects inside its constructor (HLA 1.3) ⚠️

A global `RTI::RTIambassador` contacts the RTI before `main()` runs. It then reads MAK's default
`rid.mtl` instead of yours and fails with a connection error about the RTI Forwarder. Create it only
after `RTI_RID_FILE` is set.

### How the Evolved API differs

| HLA 1.3 | HLA Evolved |
|---|---|
| create `RTI::RTIambassador` directly | create it through `RTIambassadorFactory` |
| connects by itself | `connect()` is a separate first step |
| `char*` names | `std::wstring` names |
| integer handles | handle classes with `toString()` |
| `AttributeHandleValuePairSet` | `AttributeHandleValueMap` |
| `tick(min, max)` | `evokeMultipleCallbacks(min, max)` |
| name an object when you register it | reserve the name first |
| one `.fed` | FDD, optional modules, optional MIM |

⚠️ **Reserve instance names.** On Evolved, registering an object under a name fails with
`ObjectInstanceNameNotReserved` unless `reserveObjectInstanceName()` was called and its success
callback has arrived. The agent reserves, waits up to 5 seconds, and falls back to a name chosen by
the RTI.

### FOM module rules (MAK RTI 5.0.1) ⚠️

1. **Pass modules when you join, not when you create.** When several files are given to
   `createFederationExecution`, only the first is used. There is no error; the attributes of the other
   files are just missing. Give the modules to `joinFederationExecution` (the agent's `joinfom=`).
2. **A module can add new subclasses, but not new attributes to a class from another module.** Repeat
   the existing class by name only and put the new attributes on a new subclass. Otherwise the RTI
   refuses to merge the object classes.

So an RPR 2.0 that adds attributes to *existing* RPR classes cannot be a module. It has to be one
merged FDD.

## 3w. HLA 1.3 datatypes are in the .omt, not in the .fed ✅

A `.fed` lists classes and attributes with their transport and order. It has **no datatypes**. Those
are in the `.omt` (Object Model Template), a text file. It names the datatype of each attribute and
the fields of each complex datatype, like this invented sample:

```lisp
(Attribute (Name "BtkPosition") (DataType "BtkPositionStruct"))

(ComplexDataType (Name "BtkPositionStruct")
    (ComplexComponent (FieldName "X") (DataType "double") (Cardinality "1"))
    (ComplexComponent (FieldName "Y") (DataType "double") (Cardinality "1")))
```

| Side | Where the datatypes are |
|---|---|
| A: HLA 1.3 | the `.omt`, for example `MAK-RPR1-1-1.omt` beside `MAK-RPR1-1-1.fed` |
| B: HLA Evolved | the FDD `.xml` itself |

Both can be read by a program, so nothing FOM-specific is compiled in and columns such as
`WorldLocation.X` work for any FOM. A customised 1.3 FOM therefore needs its `.omt` as well as its
`.fed`.

⚠️ The OMT gives the logical type only. That values are **big-endian** on the wire is an RPR/DIS rule.

## 3x. Licences ⚠️

Each VR-Link process uses one `vrl_run` seat. The native agents use `makrtiLib` instead. See your own
seats with `lmutil lmstat -a`.

- With C# agents, a run needs two `vrl_run` seats: one for each federation.
- MAK's `talkHLA13` and `listenHLA13` are VR-Link programs and take a seat too. If none is free, stop
  an agent first.
- When all seats are taken, the next process fails at connect with a message that names the feature
  and a FlexNet error `-4,132`.
- The VR-Exchange broker does not use `vrl_run`. It has its own features (`mak_portal`, `portal_adp`).

## 3y. One ExerciseConnection per process ⚠️

**The C# binding cannot exchange data over two `ExerciseConnection`s in one process**, not even when
one is HLA 1.3 and the other Evolved. Both join, but then:

- published data does not reach the wire;
- creating a second `ReflectedEntityList`, or disposing an `EntityPublisher`, can end in an
  `AccessViolationException`.

The same code with a single connection works. The cause is the native layer below the C# API, which
exists once per process (§1).

⚠️ A plain `try/catch` does not catch an `AccessViolationException`: .NET treats it as a corrupted
state and the process ends.

**So the harness runs one agent process per federation**, controlled over IPC. The GUI and the Engine
hold no RTI connection, which also lets the two sides use different RTI versions.

## 3z. Runtime rules for the C# binding ✅

1. **Give `drainInput` a negative value.** With `drainInput(0.0)` objects register, but attribute
   updates are neither sent nor received, and there is no error. `-1.0` handles everything that is
   waiting and returns. `FederateConnection.Pump()` uses it by default.
2. **Give a publisher a fixed `esr.id` before its first `tick()`.** Otherwise VR-Link registers a new
   object on every tick.
   ```csharp
   esr.type = t; esr.guise = t;
   esr.id = "1:2:3";                 // site:host:entity number
   esr.entityIdentifier = esr.id;    // needed for the RPR FOM
   esr.markingText = "BTK-PUB";      // a stable key to match on
   ```
3. **Advance the simulation time in every loop**: `exConn.clock.setSimTime(t)`, then `pub.tick(dt)`.
   Reflected state is dead-reckoned to the simulation time.
4. **Run loopback tests across two processes.** A publisher and a subscriber in one process do not see
   each other (§3y).
5. **`EntityPublisher.Dispose()` can fail with an `AccessViolationException`** while it sends the
   delete. Report the test result before teardown, so that a crash there cannot hide it.
6. **`ReflectedEntityList` and `EntityPublisher` do not implement `IDisposable`.** Call `Dispose()` in
   a `finally`.

---

## 4. C++ names for the typed path

Useful when you read the C++ manual: `DtExerciseConn`, `DtEntityPublisher`, `DtEntityStateRepository`,
`DtReflectedEntityList` and `DtFireInteraction`. In C#, drop the `Dt`; `send` and `sendStamped` become
`sendMessage`, and `addCallback` becomes `addMessageHandler`. Interactions are `*Message` classes such
as `FireMessage`. VR-Link has a C# code generator for other object types; the kit does not need it.

---

## 5. The pump loop and callbacks ⚠️

- **Call `drainInput()` in every loop.** It ticks the RTI and fires the handlers. Without it nothing
  is received.
- **Discovery comes before state.** A newly discovered object has a name and class but no values yet.
  Check values when an update arrives, never at discovery.
- **Make no RTI calls inside a callback.** Do that work after the tick.
- **Interactions are gone after the handler.** Copy out what you need.

---

## 6. FOM mapping ✅

VR-Link has three layers: the FOM-independent API, the **FOM mapper** (`DtFomMapper`) and the RTI. The
mapper translates between VR-Link's concepts and the names and encodings of one FOM, so a program can
change FOM without changing its own code. The initializer's `fomMapper` selects it. VR-Link ships
mappers for RPR, a smaller RPR subset and an empty one to start from.

Writing your own mapper is a C++ job; the C# binding has no way to do it. Attributes the mapper does
not know need `enableGenericAttributes` (C#), with the limits in §3a.

The native agents do not use a mapper. They work with the FOM's own names and bytes.

---

## 7. Encoding and decoding

The kit turns CSV text into bytes and back, from the datatypes in the FOM (§3w). The byte layout comes
from the shared library `Lxn.Hla.Fom.Wire`; a layout bug is fixed there.

- RPR values are **big-endian**.
- `WorldLocation` is three 64-bit floats: geocentric x, y and z in metres (WGS84).
- `EntityIdentifier` is three 16-bit integers: site, application and entity number.
- `Orientation` is three Euler angles in radians (psi, theta, phi), relative to geocentric axes. It is
  not heading, pitch and roll.
- A variant record starts with a discriminant that says which alternative follows. Padding depends on
  the alignment of the fields.

⚠️ MAK's documentation does not give the standard encodings (`HLAfixedRecord`, `HLAvariableArray`,
`HLAvariantRecord` and so on). They are in **IEEE 1516.2-2010** and in the **SISO RPR FOM** documents.

---

## 8. Time management ⚠️

VR-Link offers HLA time management in C++, through the RTI ambassador. The C# reference documents no
way to use it. ❓ The kit has not looked further, because it does not need it: it sends one step at a
time in receive order, then waits until side B matches or a timeout passes. See the time management
chapter of the C++ manual if you ever need more.

---

## 9. HLA 1.3 and Evolved: the differences that matter ✅

| Topic | HLA 1.3 | HLA Evolved (1516-2010) |
|---|---|---|
| FOM file | `.fed` | FDD `.xml`, with optional modules and MIM |
| Object root class | `ObjectRoot` | `HLAobjectRoot` |
| Interaction root class | `InteractionRoot` | `HLAinteractionRoot` |
| Datatypes in that file | no, see §3w | yes |

The RTI uses the class path as written, so `ObjectRoot.X` and `HLAobjectRoot.X` are different names.
A correct broker rewrites the root in both directions: an object published as
`ObjectRoot.BaseEntity.PhysicalEntity.Platform.Aircraft` on side A appears under `HLAobjectRoot` on
side B.

Do not expect ownership, DDM or MOM to cross a broker that forwards only object and interaction
updates.

---

## 10. FOM file names

- MAK's own FOM files are named `MAK-<FOM name><revision and version>`, for example
  `MAK-RPR1-1-1.fed`. Older releases used names that start with `VR-Link`.
- The standard Evolved RPR FOM is `RPR_FOM_v2.0_1516-2010.xml`. MAK's additions are separate modules.
- Files with nearly the same name can differ in content. Give both sides of a federation the same
  files. The Interoperability Guide has the details.

---

## 11. RPR FOM

RPR (Real-time Platform Reference) is the HLA counterpart of DIS. The main class tree is `BaseEntity`,
`PhysicalEntity`, `Platform`, then `Aircraft`, `GroundVehicle` and others. `EntityType` has seven
fields.

⚠️ MAK's documentation has no full list of classes and datatypes. Use the FOM files themselves or the
**SISO RPR FOM** documents (SISO-STD-001 and 001.1).

---

## 12. VR-Exchange (the broker under test) ✅

- VR-Exchange has a portal and one broker process per connection. Each broker translates between its
  own protocol and a common internal form.
- A FOM mapper for VR-Exchange **must be built with the VR-Link version that VR-Exchange itself uses**.
  The harness is independent of this: it sees the broker as a black box.
- The mapping rules and broker settings are in the VR-Exchange User's Guide and in the `examples`
  folder of its install. How this kit connects to it is in
  [mak-rti-knowledge.md](mak-rti-knowledge.md).

---

## 13. External references

- **IEEE 1516.2-2010**: standard datatype encodings.
- **SISO-STD-001 and 001.1 (RPR FOM)**: classes, datatypes and encodings.
- **VR-Exchange User's Guide**: broker settings and mapping.
