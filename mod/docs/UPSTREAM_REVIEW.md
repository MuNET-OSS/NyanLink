# Upstream review status

The four-machine prototype is now integrated into the existing `mod/WorldLink.csproj`
following review feedback. The duplicate `mod-fourplayer/` source tree is removed.
`TomletShim.cs`, `FutariTypes.cs` (including messages and logging), `FutariExt.cs`,
`BuildInfo.cs`, and the original Cake build are reused. Existing conditional
hooks in FutariPatch are retained. The Unity/AquaMai embedding path is not validated.

## Review map

- `WorldLink/FutariPatch.cs`, `FutariClient.cs`, `FutariSocket.cs`: modifications to existing hooks and transport.
- `WorldLink/FourMachineProtocol.cs`, `FourPlayerMapping.cs`: four-machine protocol/mapping.
- `WorldLink/LobbyRecruitSync.cs`, `RecruitSongSafety.cs`, `GhostSafetyPatch.cs`: recruitment/chart guards.
- `WorldLink/LiveScore*`, `ReadyInfo*`: gameplay scores and preparation information.
- `WorldLink/LocalTestControl.cs`: optional local test bridge, disabled unless explicitly enabled.
- `../tests/mod/`: managed regression suites, excluded from production compilation.

The initial prototype came from reconstructed user-supplied plugin source. This
branch retains upstream history and MIT attribution. No proprietary references,
assets, card files or live logs are committed.

## Performance changes

The HUD reuses its four sampling objects and list. Unchanged updates reuse the
published snapshot and formatted labels; unchanged renderer sort values are not
written again. Changed data still updates every frame with exact values. There is
no claim of zero allocation or measured FPS improvement. Font atlas refresh and
mesh invalidation remain active even when scores are unchanged.

## Validation and remaining work

The local SDK-free build compiles the production source. Seven managed suites
pass 289 checks, including 10,000 repeated unchanged score updates. These tests
do not execute native Unity rendering. The Cake/SDK pipeline has not been run
locally, and the repository's CI result must be assessed separately.

Prior field tests used one real game plus three lightweight clients, not four real
games. White-screen/Freedom guards still need regression testing on affected games.
The known shutdown reconnect issue remains. Game assembly pinning, optional mode
configuration, Unity embedding compatibility and the test bridge need further review.
Keep the PR in draft until those questions and four-real-machine testing are resolved.
