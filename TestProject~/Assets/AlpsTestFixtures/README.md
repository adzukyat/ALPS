# Adzuki Live Performance System Test Fixtures

`PreviewSmoke.unity` and `PreviewSmoke.playable` are committed fixtures used by the Level 3/4 EditMode tests: a show track whose sequence has a base track and an accent track, both bound to the scene's container.

`LegacyPingPong.playable` is the PreviewSmoke timeline as it was before shows became notes, with old ALPS Lighting Tracks saved before the wave shares. The tests of the old model's serialization upgrades load it.

To inspect the same fixture manually:

1. Open `TestProject~` in Unity 2022.3.22f1.
2. If external packages have not been downloaded yet, run `scripts/bootstrap-test-project.sh` from the repository root first.
3. Open `Assets/AlpsTestFixtures/PreviewSmoke.unity`.
4. Scrub the `PreviewSmoke.playable` Timeline on the `PreviewSmoke Director` object.

To rebuild the fixture, run `ALPS > Debug > Tests > Regenerate Preview Smoke Fixture`.
