# MAK RTI and VR-Exchange: what you need to know

Technical facts for running the kit with MAK RTI and VR-Exchange: which versions work together,
how to set up the broker, and what to check when nothing arrives. Paths are the MAK default install
paths; yours may differ.

Companion docs: [SETUP.md](../SETUP.md) (installing and configuring the kit),
[vr-link-knowledge.md](vr-link-knowledge.md) (VR-Link API), [DESIGN.md](DESIGN.md).

---

## 1. RTI versions and compiler builds

Each MAK RTI is built with one Visual C++ (VC) version, and that decides which programs can load it.

| Install | Bits | Compiler family |
|---|---|---|
| `makRti4.3`, `makRti4.4.2`, `makRti4.5.1` | 32 + 64 | **VC10** |
| `makRti4.5.1(vc14)`, `makRti4.6.1`, `makRti5.0.1` | 64 only | **VC14 or later** |

RTI 4.5.1 exists in both families, so check which one you have. To find out for any install, run
`dumpbin /dependents` on `bin\libRTI-NG_64.dll`: `MSVCR100` means VC10, `VCRUNTIME140` means VC14 or
later.

---

## 2. One agent binary serves several RTI versions

The native agents bind the RTI library when they start, from `PATH`. The library has the same name in
every version, so the same `btk-agent13.exe` joins 4.5.1(vc14), 4.6.1 or 5.0.1 without a rebuild.
Only `PATH` differs. To bridge two RTI versions you need both installed, but only one build of the
agents.

### The compiler build matters per process, not per federation

Federates linked with different VC builds of the **same RTI version** share a federation normally.
The VC build decides which library a process can load; the network protocol belongs to the RTI
version. So a VC10 application on `makRti4.5.1` and VR-Exchange 2.9 on `makRti4.5.1(vc14)` can meet
in one federation.

**Different RTI versions** running at the same time do get in each other's way: see §3.

### Loading a VC10 RTI into a VC14+ process

- **VR-Exchange refuses it.** It checks the compiler of the library it loads and stops with
  *"Mismatching RTI compiler version … Expected VC14 but found VC10"*.
- **The HLA 1.3 agent can do it**, because only integer handles and byte buffers cross the DLL
  boundary and the RTI frees its own objects. This is not supported: mixing C runtimes is undefined
  behaviour in general, so do not rely on it for new code.
- **HLA Evolved cannot.** That API passes C++ standard library objects across the boundary, and the
  process crashes with an access violation.

⚠️ Set `MAKLMGRD_LICENSE_FILE` explicitly, for example `27000@127.0.0.1`. Without it an older RTI may
report that it found no licence and then **hang** instead of failing.

---

## 3. Two RTI versions at once: the RTI Assistant port

Running two RTI versions on one computer with default settings fails with:

> *Invalid message version from Assistant*

**Cause.** Every federate connects to the RTI Assistant at start-up, by default on TCP port **6003**.
The first version to start owns that port, so federates of the other version reach the wrong
Assistant and are disconnected.

**Fix.** Set the environment variable `RTI_ASSISTANT_PORT` to a different value for each RTI version.
It is an environment variable, not a rid setting; the *VR-Exchange Users Guide*, section 5.3, covers
connecting two different RTIs. The kit's profile sets it with `assistantPort`: 6003 for A and 6004
for B.

**Rule:** give every RTI version its own `RTI_ASSISTANT_PORT`, its own `RTI_RID_FILE` and its own
`PATH`. Do not make either RTI the default when you install it, and keep every RTI out of the global
`PATH`, so that only the environment of each process decides.

Separate ports in the rid are needed too, but they are not enough on their own. They separate the
federation data, not the Assistant. MAK's stock rids already differ:

| RTI | `RTI_udpPort` / `RTI_tcpPort` | `RTI_destAddrString` |
|---|---|---|
| 4.6.1 | 4000 | 229.7.7.7 |
| 5.0.1 | 5000 | 229.7.7.10 |

If the error stays after you change the port, look for an old `rtiAssistant.exe` that is still
running, possibly as administrator, and close it.

---

## 4. The rid file (`rid.mtl`)

The rid is the RTI's configuration file, named by `RTI_RID_FILE`. It holds the ports, the multicast
group, the forwarder address and whether an `rtiexec` is expected. The rid shipped with each RTI
documents every parameter in its comments, so look there first.

### Settings the kit relies on

```lisp
(setqb RTI_extend13and1516interop 1)      ;; one RTI serves HLA 1.3 and HLA 1516 together
(setqb RTI_enableFomComponentSorting 1)   ;; 5.0.1 only; for mixed HLA versions
(setqb RTI_useRtiExec 0)                  ;; no rtiexec process needed
(setqb RTI_udpPort 4000)                  ;; different on each side of the bridge
(setqb RTI_tcpPort 4000)
(setqb RTI_destAddrString "229.7.7.7")    ;; multicast group: which federation traffic you see
(setqb RTI_tcpForwarderAddr "127.0.0.1")
```

⚠️ MAK's unchanged rid expects an `rtiexec`. Without one, the join fails with *"Failed to create a
reliable connection to the RTI Forwarder"*. Always point the kit at your own rid.

### Moving a rid to another RTI version

Start from the rid shipped with the version you will run; do not copy one forward. Parameters come
and go between versions, and an old rid then carries settings the new RTI does not know and lacks
ones it wants. To see what changed, compare the two shipped rids. The changes most likely to matter:

- `RTI_enableFomBackwardsCompatibility` exists in 4.3 to 4.6.1 but not in 5.0.1, which has
  `RTI_enableFomComponentSorting` instead.
- `RTI_packetBundlingSize` was split in 4.6.1 into `RTI_tcpPacketBundlingSize` and
  `RTI_udpPacketBundlingSize`.

---

## 5. Environment variables

| Variable | Purpose |
|---|---|
| `PATH` | must contain the chosen RTI's `bin`; this selects the RTI **version** |
| `RTI_RID_FILE` | the rid to load; this selects the network settings |
| `RTI_CONFIG` | the folder where the RTI looks for FOM files |
| `RTI_ASSISTANT_PORT` | the RTI Assistant's port (§3) |
| `MAKLMGRD_LICENSE_FILE` | the licence server, e.g. `27000@127.0.0.1` |

For developers:

- ⚠️ In .NET, `Environment.SetEnvironmentVariable` is **invisible to native `getenv()`**. Managed code
  must also call `_putenv_s` (see `MakEnvironment`), or the RTI silently loads the wrong rid.
- ⚠️ `RTI::RTIambassador` **connects inside its constructor**. A global instance connects before
  `main()` can set `RTI_RID_FILE`, so create it only when it is needed.
- ⚠️ HLA 1.3 attribute and parameter handles are unique only **within a class**. A federate that
  declares more than one class must keep its handle-to-name maps per class.

---

## 6. Licensing

- Each VR-Link process uses one `vrl_run` seat. The native agents talk to the RTI directly and use
  `makrtiLib` instead. See your own seats with `lmutil lmstat -a`.
- When all seats are taken, FlexNet reports error `-4,132`.
- Error `-97` means MAK's vendor daemon, `maklmgrd`, is not running.

⚠️ **A join that gets no answer for about 30 seconds is usually the licence, not the FOM.** The RTI
gives no licence error; the CLI only reports *"no reply to 'JOIN …'"*. Check the licence server:

```bat
C:\MAK\MAKLicenseManager\lmutil.exe lmstat -c 27000@127.0.0.1
```

It must show `maklmgrd: UP`. The server itself can be up, and port 27000 can answer, while the vendor
daemon is down. In that case:

1. If you use a USB dongle, check that it is plugged in. `lmutil lmhostid -flexid` prints nothing when
   it is not found.
2. Run `lmutil lmreread -c 27000@127.0.0.1`. Plugging the dongle in is not enough on its own.
3. Run `lmstat` again.

---

## 7. Checklist for bridging two RTI versions

1. Both RTIs are installed, and each side has its **own rid** with different `RTI_udpPort`,
   `RTI_tcpPort` and `RTI_destAddrString` (§4).
2. Each RTI version has its own `RTI_ASSISTANT_PORT` (§3). Leaving both unset means 6003 for both.
3. Each process has its own `PATH`. The kit sets this for each agent.
4. The licence server answers and `MAKLMGRD_LICENSE_FILE` is set (§6).
5. VR-Exchange 2.9 uses VC14 or later RTIs on both sides (§1, §8).

---

## 8. VR-Exchange

### Which version

| Install | Bits | Can load |
|---|---|---|
| `vrexchange2.9` | 64 (`bin64`) | VC14 and later RTIs: 4.5.1(vc14), 4.6.1, 5.0.1 |
| `vrexchange2.5.1` | 32 (`bin`) | VC10 RTIs only: 4.3, 4.4.2, 4.5.1 |

The kit's bridge uses **2.9**. The compiler check is fatal (§2), so both brokers of one VR-Exchange
need RTIs from the same family. Two VR-Exchanges do not get around this, because each has its own
portal and queues.

### Where the configuration lives

| File | Holds |
|---|---|
| `bin64\VR-Exchange.xml` | the **connections**: name, `.bcf`, broker program, `startOnLaunch`, and the environment of each connection |
| `bin64\<name>.bcf` | the settings of one broker: `execName`, `fedFileName`, `rprFomVersion`, `fomModules` and so on |
| `%APPDATA%\MAK\RTI\<ver>\<host>\connections.xml` | the RTI Assistant's named RTI connections |

`vrx.exe -l <file>` loads another connections file, and `-G` runs without the GUI.

### Setting up the kit's bridge

Create these files in `bin64`; the shipped `VR-Exchange.xml` and `.bcf` files are a good start.

| File | Needs |
|---|---|
| `BTK-Bridge.xml` | two connections, both with `startOnLaunch`, each with its own environment |
| `BTK-FedA-RPR1-rti451.bcf` | HLA 1.3 broker (`rprHla13Broker.exe`), `execName` `BTK-FedA`, RPR 1.0, `MAK-RPR1-1-1.fed` |
| `BTK-FedB-RPR2-rti501.bcf` | Evolved broker (`rprHla1516eBroker.exe`), `execName` `BTK-FedB`, RPR 2.0, `RPR_FOM_v2.0_1516-2010.xml` and the join modules (§9) |

- The environment of a connection selects its RTI: `PATH`, `RTI_RID_FILE`, `RTI_CONFIG` and
  `RTI_ASSISTANT_PORT`. Use the same rids and ports as the kit's profile.
- The paths are absolute. If you move or rename your clone, change them. A broker with a wrong path
  logs *"could not connect to the RTI"*, although VR-Exchange opens TCP 5111 as usual.
- `tests/native/run-bridge.ps1` reads the broker logs as `BTK-FedA.log` and `BTK-FedB.log` in `bin64`.
- A `.bcf` for 2.9 is XML. The old `(setqb …)` form is ignored, and the broker then joins with
  defaults, without a warning.
- In XML comments, do not use `--` as a dash. It is not allowed there and the file will not load.
- The portal quits when its standard input reaches end of file.

### Both brokers on one RTI version

You do not need two RTI versions. RTI 5.0.1 serves both HLA 1.3 and Evolved, so both brokers and both
agents can use it. Keep one rid per side, on separate ports and multicast groups, with
`RTI_enableFomComponentSorting` set to 1. You can also turn the Assistant off with
`RTI_ASSISTANT_DISABLE=1`.

### Configuration errors appear on standard output only

If the connections file cannot be read, VR-Exchange prints the file, line and reason to **standard
output and nowhere else**. The log file shows a normal start, but with the default queue names `CQ`,
`IQ` and `OQ` instead of yours. **Always capture standard output when you start `vrx.exe`.**

Other things to know when reading logs:

- **Broker logs are appended to, run after run.** Empty them first, or an old *"Joined federation"*
  line looks like success. `run-bridge.ps1` does this.
- Broker logs do not name the RTI version. To see which library a broker loaded, list its modules in
  PowerShell: `(Get-Process rprHla1516eBroker).Modules`.
- To check a broker's environment, set `brokersShouldDumpEnvironmnt` (spelled like that) or start the
  broker with `-E`. The log then contains the whole environment, so leave it off otherwise.

### Starting a broker by hand

The portal prints the command line it uses for each broker. With the portal running, you can start one
yourself:

```
rprHla13Broker.exe -l "<name>.bcf" -t 5111 --controlQueueName BTKCQ ^
    --interactionQueueName BTKIQ --objectQueueName BTKOQ -G --brokerName "<name>"
```

- The queue names must match those of the portal.
- Settings can also come from the command line: `-x <federation> -F <fed file> --rprFomVersion 1.0|2.0
  --fomModules <file> -L <log>`. Repeat `--fomModules` for each module.
- *"Broker TCP Socket didn't connect in time"* means the broker did not reach the **portal**. It has
  nothing to do with the RTI.

### Translators and the FOM

- The built-in RPR translators know **standard RPR**, so a bridge between standard FOMs needs nothing
  extra.
- Custom attributes do not cross on their own. VR-Exchange's generic translators do not work between
  different HLA versions (*VR-Exchange Users Guide*, appendix A.1.2), so an HLA 1.3 to Evolved bridge
  needs a **FOM Mapper** (`fomMapperLibName`) for them.
- On side B the broker may register an object as a **subclass** from one of its extra modules. A
  subscriber to the standard class still discovers it (§9).

### RPR 1.0 and RPR 2.0 compared

| | RPR 1.0 (`MAK-RPR1-1-1.omt`) | RPR 2.0 (`RPR_FOM_v2.0_1516-2010.xml`) |
|---|---|---|
| `EntityIdentifier` | 6 bytes | same |
| `EntityType` | 8 bytes | same |
| `Marking` | 12 bytes | same |
| `WorldLocation` | 24 bytes | **absent**; part of the `Spatial` variant record |
| `GroundVehicle` class | `ObjectRoot.BaseEntity.PhysicalEntity.Platform.GroundVehicle` | `HLAobjectRoot.BaseEntity.PhysicalEntity.Platform.GroundVehicle` |

The first three must arrive byte for byte. `WorldLocation` arriving inside `Spatial` shows that the
broker really translates. Compare your own FOMs with the CLI's `fomdiff` mode.

---

## 9. Getting data across the bridge

`tests/native/run-bridge.ps1` runs the whole chain and exits 0 when it works: `btk-agent13` publishes a
`GroundVehicle` on side A, VR-Exchange translates it, and `btk-agent1516e` checks what arrives on
side B.

### Join with the same FOM modules as the broker

🚨 **If an Evolved federate joins cleanly and then sees nothing, check this first.**

The Evolved broker does not join with the RPR 2.0 file alone. It also brings the FOM modules listed in
`bin64\MAK-1516e-Config.xml`. A federate that joins with only `RPR_FOM_v2.0_1516-2010.xml` has a
different FDD and **receives nothing: no exception, no warning, no log line.**

- Pass the same modules when joining. In the profile this is `joinFom`; for the agent it is `joinfom=`.
  The kit reads them from a list file with one module per line (see [SETUP.md](../SETUP.md)). The names
  depend on the VR-Exchange version, so take them from your own `MAK-1516e-Config.xml`.
- The names must resolve to the broker's own copies, so `RTI_CONFIG` for the side B agent is the
  VR-Exchange `bin64`, not the kit's `config`.

### A successful create does not mean you are alone

With `RTI_useRtiExec 0` there is no central place that knows which federations exist. Creating a
federation then succeeds even when others have already joined it. `OK CREATE` without `existing=1`
therefore says nothing about whether the agent and the broker share a federation.

### Subscribe at the class you want reported

An object is reported **as the class you subscribed to**, with only that class's attributes:

- Subscribe at `GroundVehicle`, and it arrives as `GroundVehicle` with all its attributes, even when
  the broker registered a subclass.
- Subscribe at `BaseEntity`, and it arrives as `BaseEntity` without `Marking`, which is declared lower
  down. This looks like a half-broken bridge, but it is only the subscription.

### `Spatial` needs the whole dead-reckoning set

If you publish `WorldLocation` alone on side A, the broker sends **no `Spatial`** on side B. The other
attributes still cross. Publish the full set: `DeadReckoningAlgorithm`, `IsFrozen`, `Orientation`,
`VelocityVector` and `WorldLocation`. With algorithm 2 (`DRM_FPW`), `Spatial` is then 60 bytes:

| Offset | Bytes | Content |
|---|---|---|
| 0 | 1 | `DeadReckoningAlgorithm`, which selects the variant |
| 1 | 7 | padding |
| 8 | 24 | `WorldLocation`, 3 x float64, the same bytes as on side A |
| 32 | 1 | `IsFrozen` |
| 33 | 3 | padding |
| 36 | 12 | `Orientation`, 3 x float32 |
| 48 | 12 | `VelocityVector`, 3 x float32 |

### The broker normalises Euler angles

If `Orientation` is outside the legal range, VR-Exchange replaces it with an equal attitude inside the
range. For example, psi/theta/phi of `1.0 / -2.0 / 0.5` rad arrives as about
`-2.1416 / -1.1416 / -2.6416`. This is correct behaviour. `WorldLocation` and `VelocityVector` are not
changed.

So keep test data within **±π for psi and phi, and ±π/2 for theta**, or the expected file will not
match. `tests/gen-volume-csv.ps1` does this.

### Large runs

- `maxObjectViewCount` in the connections file (5000 by default) limits how many objects the portal
  handles. Raise it if you keep more objects alive.
- Run live tests one at a time. Several at once can lose single attributes.
- The latency the kit reports is measured from outside, from handing the update to agent A to seeing
  the state on side B. It includes the agents' own work, so it is an upper limit for the broker.

### VR-Exchange never opens TCP 5111: check the licence

`vrx` stops after `Locking Mutex: VRX-…`, TCP 5111 never opens and both broker logs stay empty.
Restarting changes nothing. The usual cause is that the **MAK vendor daemon is down**. Fix it as
described in §6, then start `vrx` again.

⚠️ In `cmd /c "set MAKLMGRD_LICENSE_FILE=… && vrx …"` the space before `&&` becomes part of the value,
and `vrx` then cannot find the licence server. Set the variable beforehand instead.

### Every row times out in a setup that used to pass: restart VR-Exchange

Run a sheet that passed before. If it times out as well, the broker setup is stuck; restart VR-Exchange
before you change anything else. If it passes, the problem is in the new test.

### A dead broker does not stop the run

If the broker dies, publishing on side A still works, but nothing arrives on side B. Every remaining row
waits its full time (`--timeout`, 15 seconds by default) and is recorded as `Timeout`. Use
`--abort-after N` to stop after N timeouts in a row. It is off by default, because in a test of things
that must not cross, timeouts can be the right answer.

---

## 10. Joining late

Many simulators send every attribute once, when they register an object, and after that only what
changes. That is correct HLA. But `EntityType`, `EntityIdentifier` and `Marking` never change, so they
are sent only once. A federate that joins later discovers the object but does not get those values,
and the RTI does not store them. `tests/native/run-latejoin.ps1` reproduces this.

### Which side lost the data

| What you see on side B | Who joined late | Where to fix it |
|---|---|---|
| the entity appears and moves, but has no type, identifier or marking | the consumer on side B | side B: heartbeat or auto-provide (below) |
| the entity **never appears** | the broker on side A, and the publisher did not answer its request | the publisher on side A |

In the second case the broker never learned the type. With `publicationCriteria` in the `.bcf` set to
require the entity type, it holds back the whole object.

### Late broker: the publisher has to answer

When VR-Exchange's HLA 1.3 broker discovers an object without values, it asks for them
(`requestClassAttributeValueUpdate`). The RTI passes this to the owner as
`provideAttributeValueUpdate`. If the publisher answers, the type crosses and no configuration is
needed. If it does not, nothing on the RTI side can help, because auto-provide uses the same callback.
HLA requires a federate to answer, but not every one does.

A sign of this problem is the same request arriving at the publisher again and again without an answer.
`btk-agent13` answers by default; start it with `--no-provide` to imitate a publisher that does not.

If you implement the callback in your own HLA 1.3 federate:

- Put the request in a queue and answer it after `tick()` returns. Answering inside the callback raises
  `ConcurrentAccessAttempted`.
- Serve that queue in every loop that calls `tick()`.
- Answer from the merged state of everything sent so far, not from the last update, which may hold only
  the position.

### Late consumer: heartbeat, the simplest fix

Set `<heartbeat>` in the side B `.bcf`. The broker then sends all attributes again at that interval, so
every late consumer catches up without any change of its own. The default, `-1`, is off.

🚨 **The unit is milliseconds.** Use `5000` for five seconds. A value of `5` floods the federation with
updates. The DIS broker's heartbeat setting is in seconds, so do not copy a value from there.

### Late consumer: auto-provide

With auto-provide on, the RTI asks the owner for all values as soon as the late federate subscribes, and
VR-Exchange answers. In the consumer's rid:

```lisp
(setqb RTI_preferRidToFedSwitchTable 1)   ;; needed, or the next line is ignored
(setqb RTI_autoProvideSwitch 1)
```

- **MAK RTI uses the switch of the federate that joins late**, not of the one that created the
  federation. Set it for each consumer.
- `RTI_preferRidToFedSwitchTable 1` takes **all** switches from the rid, not only this one. Set the
  others to the values in your FDD, or you change more than you meant to. The shipped default differs:
  1 in RTI 4.5.1, 0 in 5.0.1.
- You can set `autoProvide` in the FDD's `<switches>` instead. Then **every federate must load that
  changed file**; changing only the creator's copy does not help late joiners. `RTI_CONFIG` decides
  which copy a process loads, and the kit's `config` and the VR-Exchange `bin64` each have one.
- ⚠️ The RTI does not warn when federates have different switches.

### Recovering a consumer without changing settings

Stop and restart VR-Exchange. On a clean stop the broker deletes its objects on side B, and after the
restart the consumer discovers them again with all values. This works only when the broker resigns
cleanly. After a crash nothing is deleted, and the consumer keeps an object that no longer updates.

### Testing for it

- Test with several objects and check that **all** of them have a type. Objects registered after the
  consumer joined always look right.
- The kit's agents never request values themselves, so they show the worst case. A consumer that does
  request them on discovery, as VR-Exchange's HLA 1.3 broker does, may not have this problem.
