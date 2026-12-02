# Upstream review status

This draft proposes an opt-in four-machine client prototype, not an immediate
replacement of the existing client. Each machine enters on **1P only**. The
prototype changes the room group/wire version, expands member/packet capacities,
and adapts score and result mapping for four separate machines.

## Source provenance and integration boundary

The implementation was developed against a user-supplied compiled WorldLink
client. Its source was reconstructed, modified and tested locally before this
draft. It is now added on top of upstream commit
`fdce68e284a519041f271c248e146a2a7aa86555` as a separate `mod-fourplayer/`
build. Existing `mod/`, Kotlin services, frontend and release workflows remain
unchanged. This means duplicated legacy client code remains; it has **not** been
represented as a clean, in-place source port. Maintainer feedback is requested
before splitting common fixes and integrating an optional four-machine mode.

No game/Unity/loader binaries, assets, live logs, card files or local machine
configuration are committed. Local references are ignored. The MIT copyright
and license are preserved.

## Review map

- `src/FourMachineProtocol.cs`: isolated room/wire marker, packet capacities,
  single-player join gate, four-member broadcast and ranks.
- `src/FourPlayerMapping.cs`: game array and physical/remote player mapping.
- `src/FutariSocket.cs`, `src/FutariClient.cs`: relay stream isolation.
- `src/LobbyRecruitSync.cs`: bounded worker mailbox, main-thread recruitment
  updates, expiry cleanup and disposal handling.
- `src/RecruitSongSafety.cs`, `src/Futari.cs`: song/chart/difficulty guards,
  staged recruitment selections, Freedom/Course isolation.
- `src/GhostSafetyPatch.cs`: guard missing NPC source charts.
- `src/LiveScore*`, `src/ReadyInfo*`: live score HUD and preparation information.
- `src/LocalTestControl.cs`: optional local file bridge, disabled unless an
  explicit local marker exists. Its inclusion should be revisited before merge.

## Verification and remaining work

The seven managed regression suites total 288 checks. They exercise actual
managed game types through local test fixtures; they do not execute Unity-native
rendering. Build and test commands are in BUILDING.md, run from this directory.

Earlier `.12` field testing used **one real game plus three lightweight protocol
clients**. Join, start, score exchange, result completion and distinct ranks were
observed. This is not evidence of four real games working across all resources,
accounts, plugin combinations or game builds. `.13` adds recruitment/Freedom
guards but the reported white-screen/Freedom failures have not yet received
complete real-game regression confirmation.

Before marking ready for review/merge:

- Agree on optional mode configuration and compatibility with existing clients.
- Decide whether to reuse/refactor upstream source instead of retaining this
  reconstructed standalone snapshot; preserve the existing Unity integration.
- Complete four-real-machine testing and investigate the reported failures with
  full exception stacks.
- Fix the known shutdown reconnect path: interval finalizers may reconnect after
  stopping, and `ConnectAsync` can still create a thread during teardown.
- Review reflection patches, game-build pinning, local test control, and separate
  generally useful stability fixes into smaller changes if preferred.
- Integrate into upstream build/release workflows only after that review. Existing
  upstream CI does not compile or validate this separate target automatically.

Please keep this pull request in **draft** while these items remain open.
