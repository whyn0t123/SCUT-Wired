# SCUT Wired 2.3 / drcom4scut local changes

Modified 2026-12-25. Original project by SeaLoong and contributors.
Upstream v0.6.1 at https://github.com/SeaLoong/drcom4scut/tree/c945f2d6410eac510c77f8a59c92d157728a9111
This local build is distributed with its source under LGPL-3.0-or-later.
See LICENSE and COPYING3. This build has no upstream endorsement. The original
README describes upstream releases. The package-level Chinese guide applies here.

## Changes specific to 2.3

- The continuous paired EAP and UDP client keeps processing the authenticated
  EAP state machine while UDP independently re-establishes readiness. Inactivity
  alone no longer triggers a local EAPOL-Logoff in that case. When UDP evidence
  expires we publish offline, even if a pending retry still has a few seconds to
  run. A local 1 second timer rechecks the signal without sending any new probes.
  A real EAP failure, a challenge, explicit shutdown and device changes retain
  the upstream handling. A missing UDP reply does not grant authorization.
- UDP-only backoff pauses cap at 30 seconds under the packaged settings.
  EAP backoff stays unchanged. The status file has an optional udp_issue code.
  Only fixed labels for failed stages are displayed. No addresses, extra packets
  or account data are included in the new field.
- Long-running UDP outages may require a manual disconnect and reconnect if
  the authenticator silently removed the original EAP session. An earlier EAP
  success cannot establish that the network or any individual game is reachable.
- Added tests for 3 consecutive 360 second deadlines with no UDP reply, a stall
  after 30 minutes of valid heartbeats and subsequent recovery, rejection while
  waiting, local status transitions, loopback recovery, and display of safe labels.
- The desktop uses a version-specific core ZIP. 51 offline desktop checks passed.

## Changes retained from 2.2

- src/udp.rs records a monotonic timestamp only on a completed periodic exchange
  in the existing Heartbeat4 phase and clears it on a new attempt or loss of readiness.
- src/client.rs scopes a watch channel to one EAP and UDP pair. The additional
  boolean eap_idle_extended is for local status reporting only.
- src/eap.rs checks the timestamp only at the existing authenticated idle deadline.
  It must postdate EAP success, come from a live channel, and have age strictly
  below min(2 * udp_timeout, original EAP idle duration). The next deadline
  is anchored to receipt time. There is no change to initial authorization,
  credential handling, challenge response, explicit failure or manual logoff.
- src/integration_tests.rs checks publication and clearing on loopback.
  Virtual-time tests in eap.rs exercise 60 s and 120 s base intervals, rejection,
  loss, pre-authentication state, closed channels, and EAP-only mode.
- build.rs requests user-mode synchronization imports on x86_64-pc-windows-gnu.
  This resolves a WaitOnAddress crash observed in the debug test harness.
- The GUI reads the new flag and emits one event per observed interval. It accepts
  the local archive by SHA-256. Core update checks are disabled in the GUI.

## Rebuild

Use a Windows x64 Rust 1.100.1 GNU toolchain with MinGW-w64 and Cargo.lock.
For the tested build, the Npcap SDK 1.15 Lib\x64 folder contained Packet.lib,
wpcap.lib and a copy of libsynchronization.a from MSYS2 UCRT64 lib.
Use a local writable copy of the SDK libraries if needed. No driver or SDK
is shipped. The GNU build needs the installed wpcap.dll at program startup.
The build here used Cargo's offline vendored dependencies verified against
Cargo.lock. Fetching the locked dependencies is necessary on a fresh machine.

PowerShell example, substituting your own SDK directory

~~~powershell
$env:LIBPCAP_LIBDIR = 'C:\sdk\Lib\x64'
$env:LIB = "$env:LIBPCAP_LIBDIR;$env:LIB"
$env:RUSTFLAGS = "-L native=$env:LIBPCAP_LIBDIR"
cargo +1.100.1-x86_64-pc-windows-gnu build --locked --release
cargo +1.100.1-x86_64-pc-windows-gnu test --locked --no-fail-fast
~~~

To use a locally rebuilt core, create a new core ZIP with one drcom4scut.exe at
its root, both license files and updated BUILD-INFO.json. Calculate its SHA-256
and set Checksum in the desktop src\Storage.cs to the lowercase digest. Preserve
the filename there or update it consistently. Run src\build.cmd test in the
desktop directory. The GUI compiler requires .NET Framework 4.8 on Windows x64.
Do not transfer any runtime profiles or session data into the archive.

## Offline checks on 2026-12-25

Rustfmt and Clippy with warnings denied passed for all targets with all features
and with no default features. The default-feature run had 169 passed and 3 failed
library tests, 19 passed CLI tests and 5 passed portal CLI tests. A separate
no-default-features run passed 43 selected EAP, UDP, client and integration tests.
The three failed Windows ACL tests were reproduced on upstream authentication
sources with only the MinGW linker adjustment. The updater reported mismatched
file permissions during staging. No permission checks were relaxed.

- update::windows::tests::generic_file_rights_are_mapped_by_windows
- update::windows::tests::windows_update_preserves_custom_dacl_and_rollback
- update::windows::tests::windows_update_preserves_user_owner_and_group_with_owner_rights_acl

No test signed in to a live campus account. Test results do not establish
long-term internet connectivity or game stability on the campus network.
