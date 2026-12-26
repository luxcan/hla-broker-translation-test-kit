# config — RTI / FOM files for the harness

The RTI looks for its files in the working folder, then in the folder `RTI_CONFIG` names. The CLI
points `RTI_CONFIG` at **this folder**: it walks up from the exe to a `config/` that holds
`rid.mtl`. Set `BTK_RTI_CONFIG` to use another folder. With `--profile`, each side's `configDir`
decides instead.

Only this README and the bridge profile are in the repository. The rest is licensed or made from
licensed files, so you supply it; [SETUP.md](../SETUP.md) says where each file comes from.

## What lives here

| File | HLA | What it is |
|---|---|---|
| `bridge-stock-rpr.profile` | both | the two sides of the rig: RTI, rid, ports, federation, FOM |
| `bridge-fom-modules.txt` | Evolved | the FOM modules side B joins with, one per line; the profile reads it |
| `rid.mtl` | both | RTI settings for runs on a single RTI |
| `rid-fedA-rti451.mtl`, `rid-fedB-rti501.mtl` | 1.3 / Evolved | RTI settings for each side of the bridge |
| `MAK-RPR1-1-1.fed` | 1.3 | Federation A: RPR FOM 1.0 as MAK ships it, with MAK's own additions |
| `MAK-RPR1-1-1.omt` | 1.3 | the datatypes for it |
| `RPR_FOM_v2.0_1516-2010.xml` | Evolved | Federation B: the standard RPR FOM 2.0 (SISO-STD-001.1-2015) |
| `HLAstandardMIM.xml` | Evolved | the standard MIM |

The broker translates **RPR 1.0 (HLA 1.3) → RPR 2.0 (HLA Evolved)**. Use the same FOM files here
as the broker does, or the two sides of the test do not agree.

## Things to check in your environment

1. **RTI version.** The harness and the broker must use the same RTI version on each federation,
   because the wire protocol belongs to the version. VR-Exchange 2.9 and VR-Link 5.10 are VC14 and
   cannot load a VC10 RTI (*"Expected VC14 but found VC10"*).
2. **Connection settings.** Every federate of a federation needs the same ports and destination
   address. Set `RTI_configureConnectionWithRid 1` to take them from the rid, or `0` to take them
   from the RTI Assistant.
3. **rtiexec** is not needed when the rid sets `RTI_useRtiExec 0`.

## Sample FOMs

Optional samples with two invented attributes, `BtkCustomValue` and `BtkCustomTag`. The smoke test
and runs without a profile use them. [SETUP.md](../SETUP.md) says how to make them.

| File | HLA | What it is |
|---|---|---|
| `BTK-CustomRPR1.fed` | 1.3 | RPR 1.0 `.fed` + the 2 custom attributes on `BaseEntity` |
| `BTK-CustomRPR1.omt` | 1.3 | the matching OMT — **the only place 1.3 datatypes exist** |
| `BTK-CustomRPR2.xml` | Evolved | RPR 2.0 FDD **merged** with the same 2 custom attributes |
| `BTK-CustomRPR2-module.xml` | Evolved | the same attributes in a FOM **module** (new subclass) |

**Merged FDD vs module — not interchangeable.** A module may add *new subclasses* only; it may
not add attributes to a class another module already defines. If your additions extend
existing RPR classes, they must be in a single merged FDD. Modules also have to be passed at **join**
(`joinfom=`) — handed to create they are silently dropped.

Datatypes live in different places per HLA version, which is why 1.3 needs two files: the `.fed`
holds the structure only, the `.omt` holds the datatypes, and an Evolved FDD holds both.
