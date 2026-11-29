using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The order maths of <see cref="AlpsShowLayout"/>, which the compiler runs for every note
    /// and the arrangement for its slots: grouping, the symmetric fold, reverse, the random order
    /// the arrangement still has, and which fixtures a symmetric order mirrors.
    /// </summary>
    public class AlpsOrderTests
    {
        [Test]
        public void Order_NormalGroupsNeighboursBeforeCounting()
        {
            int Position(int fixture) => AlpsShowLayout.OrderPosition(AlpsShowLayout.OrderNormal, false, 0, fixture, 6, 2);

            CollectionAssert.AreEqual(new[] { 0, 0, 1, 1, 2, 2 }, Enumerable.Range(0, 6).Select(Position).ToArray());
        }

        [Test]
        public void Order_SymmetricCountsOutwardFromTheCentre()
        {
            int Position(int fixture, int count) => AlpsShowLayout.OrderPosition(AlpsShowLayout.OrderNormal, true, 0, fixture, count, 1);

            CollectionAssert.AreEqual(new[] { 2, 1, 0, 1, 2 }, Enumerable.Range(0, 5).Select(i => Position(i, 5)).ToArray());
            CollectionAssert.AreEqual(new[] { 1, 0, 0, 1 }, Enumerable.Range(0, 4).Select(i => Position(i, 4)).ToArray());
        }

        [Test]
        public void Order_SymmetricReverseCountsInwardFromTheEdges()
        {
            int Position(int fixture, int count) => AlpsShowLayout.OrderPosition(AlpsShowLayout.OrderReverse, true, 0, fixture, count, 1);

            CollectionAssert.AreEqual(new[] { 0, 1, 2, 1, 0 }, Enumerable.Range(0, 5).Select(i => Position(i, 5)).ToArray());
            CollectionAssert.AreEqual(new[] { 0, 1, 1, 0 }, Enumerable.Range(0, 4).Select(i => Position(i, 4)).ToArray());
        }

        [Test]
        public void Order_SymmetricRandomShufflesTheMirroredPairs()
        {
            const int count = 9;
            int[] Positions(int seed) => Enumerable.Range(0, count)
                .Select(i => AlpsShowLayout.OrderPosition(AlpsShowLayout.OrderRandom, true, seed, i, count, 1))
                .ToArray();

            var first = Positions(11);
            for (var i = 0; i < count; i++)
            {
                Assert.AreEqual(first[i], first[count - 1 - i], $"Fixture {i} shares its position with its mirror.");
            }

            CollectionAssert.AreEquivalent(Enumerable.Range(0, 5).ToArray(), first.Skip(4).ToArray(), "Every position of the half is used exactly once.");
            CollectionAssert.AreEqual(first, Positions(11), "The same seed gives the same order.");
            CollectionAssert.AreNotEqual(first, Positions(12), "A different seed shuffles differently.");
            Assert.IsTrue(AlpsShowLayout.IsMirrored(true, 0, count, 1), "A shuffled symmetric order still mirrors the first half.");
        }

        [Test]
        public void Order_ReverseCountsFromTheLastGroup()
        {
            int Position(int fixture, int groupSize) => AlpsShowLayout.OrderPosition(AlpsShowLayout.OrderReverse, false, 0, fixture, 6, groupSize);

            CollectionAssert.AreEqual(new[] { 5, 4, 3, 2, 1, 0 }, Enumerable.Range(0, 6).Select(i => Position(i, 1)).ToArray());
            CollectionAssert.AreEqual(new[] { 2, 2, 1, 1, 0, 0 }, Enumerable.Range(0, 6).Select(i => Position(i, 2)).ToArray());
            Assert.IsFalse(AlpsShowLayout.IsMirrored(false, 0, 6, 1), "Only symmetric mirrors pan.");
        }

        [Test]
        public void Order_SymmetricMirrorsOnlyTheFirstHalf()
        {
            bool Mirrored(int fixture, int count) => AlpsShowLayout.IsMirrored(true, fixture, count, 1);

            CollectionAssert.AreEqual(
                new[] { true, true, false, false, false },
                Enumerable.Range(0, 5).Select(i => Mirrored(i, 5)).ToArray(),
                "The middle fixture stays unmirrored.");
            CollectionAssert.AreEqual(new[] { true, true, false, false }, Enumerable.Range(0, 4).Select(i => Mirrored(i, 4)).ToArray());
            Assert.IsFalse(AlpsShowLayout.IsMirrored(false, 0, 5, 1));
        }

        [Test]
        public void Order_RandomIsAPermutationThatDependsOnTheSeed()
        {
            int[] Positions(int seed) => Enumerable.Range(0, 8)
                .Select(i => AlpsShowLayout.OrderPosition(AlpsShowLayout.OrderRandom, false, seed, i, 8, 1))
                .ToArray();

            var first = Positions(11);
            CollectionAssert.AreEquivalent(Enumerable.Range(0, 8).ToArray(), first, "Every position is used exactly once.");
            CollectionAssert.AreEqual(first, Positions(11), "The same seed gives the same order.");
            CollectionAssert.AreNotEqual(first, Positions(12), "A different seed shuffles differently.");
        }
    }

    /// <summary>
    /// The phase curve of the old clips (<see cref="AlpsPhaseCurve"/>, <see cref="AlpsEase"/>),
    /// which nothing plays any more but the old clip inspector still draws and the converter
    /// reads, and the upgrade of an in / out delay saved across the group.
    /// </summary>
    public class AlpsLegacyPhaseCurveTests
    {
        [Test]
        public void Phase_RiseOverTheWholeCycleIsASawtoothAndInverseFlipsIt()
        {
            Assert.AreEqual(0.25f, Wave(1f, 0f, 0f, 0.25f), 0.001f);
            Assert.AreEqual(0.25f, Wave(1f, 0f, 0f, 3.25f), 0.001f, "The phase wraps every cycle.");
            Assert.AreEqual(0.75f, Wave(1f, 0f, 0f, 0.25f, inverse: true), 0.001f);
        }

        [Test]
        public void Phase_EaseShapesTheCycle()
        {
            Assert.AreEqual(0.25f, Wave(1f, 0f, 0f, 0.5f, ease: AlpsEaseType.InQuad), 0.001f);
        }

        [Test]
        public void Phase_TheFallFollowsItsOwnEaseForwards()
        {
            // 20% into each half: InQuad rises to 0.04, OutQuad falls 0.36 of the way down.
            var up = Wave(0.5f, 0f, 0.5f, 0.1f, ease: AlpsEaseType.InQuad, fallEase: AlpsEaseType.OutQuad);
            var down = Wave(0.5f, 0f, 0.5f, 0.6f, ease: AlpsEaseType.InQuad, fallEase: AlpsEaseType.OutQuad);
            Assert.AreEqual(0.04f, up, 0.001f);
            Assert.AreEqual(0.64f, down, 0.001f);

            var linearFall = Wave(0.5f, 0f, 0.5f, 0.6f, ease: AlpsEaseType.InQuad);
            Assert.AreEqual(0.8f, linearFall, 0.001f, "The rise ease does not reach the fall.");
        }

        [Test]
        public void Phase_ReversedFallMirrorsTheRise()
        {
            // The reverse of the rise ease on the fall is the old shared ease run backwards.
            var up = Wave(0.5f, 0f, 0.5f, 0.1f, ease: AlpsEaseType.InQuad, fallEase: AlpsEaseType.OutQuad);
            var down = Wave(0.5f, 0f, 0.5f, 0.9f, ease: AlpsEaseType.InQuad, fallEase: AlpsEaseType.OutQuad);
            Assert.AreEqual(up, down, 0.001f, "The same distance from the bottom reads the same on both sides.");
        }

        [Test]
        public void Phase_InverseFlipsTheEasedWave()
        {
            var plain = Wave(0.5f, 0f, 0.5f, 0.1f, ease: AlpsEaseType.InQuad, fallEase: AlpsEaseType.OutBounce);
            var inverted = Wave(0.5f, 0f, 0.5f, 0.1f, true, AlpsEaseType.InQuad, AlpsEaseType.OutBounce);
            Assert.AreEqual(1f - plain, inverted, 0.0001f);
        }

        [Test]
        public void Ease_ReversedPlaysTheCurveBackwards()
        {
            foreach (AlpsEaseType type in System.Enum.GetValues(typeof(AlpsEaseType)))
            {
                var reversed = AlpsEase.Reversed(type);
                Assert.AreEqual(type, AlpsEase.Reversed(reversed), $"{type} reversed twice is itself.");
                for (var i = 0; i <= 20; i++)
                {
                    var t = i / 20f;
                    Assert.AreEqual(
                        1f - AlpsEase.Evaluate(type, 1f - t),
                        AlpsEase.Evaluate(reversed, t),
                        0.0005f,
                        $"{reversed} is not {type} backwards at {t}.");
                }
            }
        }

        [Test]
        public void Ease_EveryCurveRunsFromZeroToOne()
        {
            // The converter reads old eases through these, so every curve is anchored at both ends.
            foreach (AlpsEaseType type in System.Enum.GetValues(typeof(AlpsEaseType)))
            {
                Assert.AreEqual(0f, AlpsEase.Evaluate(type, 0f), 0.001f, $"{type} must start at 0.");
                Assert.AreEqual(1f, AlpsEase.Evaluate(type, 1f), 0.001f, $"{type} must end at 1.");
            }
        }

        [Test]
        public void Phase_RandomStaysInRangeAndIsDeterministic()
        {
            for (var i = 0; i < 50; i++)
            {
                var cycles = i * 0.137f;
                var a = AlpsPhaseCurve.Phase(AlpsShowLayout.PhaseRandom, 0, 0, 0.5f, 0f, 0.5f, false, 1f, cycles, 3, 9);
                var b = AlpsPhaseCurve.Phase(AlpsShowLayout.PhaseRandom, 0, 0, 0.5f, 0f, 0.5f, false, 1f, cycles, 3, 9);
                Assert.That(a, Is.InRange(0f, 1f));
                Assert.AreEqual(a, b);
            }
        }

        [Test]
        public void Phase_WaveHoldsAtTheTopAndAtTheBottom()
        {
            // 25% up, 25% held high, 25% down, 25% held low.
            float Quarters(float cycles) => Wave(0.25f, 0.25f, 0.25f, cycles);

            Assert.AreEqual(0.5f, Quarters(0.125f), 0.001f, "Half way up.");
            Assert.AreEqual(1f, Quarters(0.3f), 0.001f, "Held at the top.");
            Assert.AreEqual(0.5f, Quarters(0.625f), 0.001f, "Half way down.");
            Assert.AreEqual(0f, Quarters(0.8f), 0.001f, "Held at the bottom.");
            Assert.AreEqual(0f, Quarters(0.99f), 0.001f, "Still at the bottom as the cycle ends.");
        }

        [Test]
        public void Phase_WithoutHoldsIsATriangle()
        {
            Assert.AreEqual(1f, Wave(0.25f, 0f, 0.75f, 0.25f), 0.001f, "The peak sits where the rise ends.");
            Assert.AreEqual(0.5f, Wave(0.25f, 0f, 0.75f, 0.625f), 0.001f);
        }

        [Test]
        public void Phase_ZeroLengthRampsMakeASquareWave()
        {
            Assert.AreEqual(1f, Wave(0f, 0.5f, 0f, 0f), 0.001f, "A rise of zero jumps straight up.");
            Assert.AreEqual(1f, Wave(0f, 0.5f, 0f, 0.49f), 0.001f);
            Assert.AreEqual(0f, Wave(0f, 0.5f, 0f, 0.5f), 0.001f, "A fall of zero drops straight down.");
        }

        [Test]
        public void Phase_ReturnLegIsTheFallAndTheLowHold()
        {
            Assert.IsFalse(IsReturnLeg(AlpsShowLayout.PhaseWave, 0.25f, 0.25f, 0.25f, 0.45f), "Still at the top.");
            Assert.IsTrue(IsReturnLeg(AlpsShowLayout.PhaseWave, 0.25f, 0.25f, 0.25f, 0.55f), "Falling.");
            Assert.IsTrue(IsReturnLeg(AlpsShowLayout.PhaseWave, 0.25f, 0.25f, 0.25f, 0.9f), "Waiting at the bottom.");
            Assert.IsFalse(IsReturnLeg(AlpsShowLayout.PhaseRandom, 0.25f, 0.25f, 0.25f, 0.9f), "Only a wave has a return leg.");
        }

        [Test]
        public void Phase_AWaveThatNeverFallsNeverReturns()
        {
            Assert.IsFalse(IsReturnLeg(AlpsShowLayout.PhaseWave, 1f, 0f, 0f, 0.99f), "A sawtooth drops but does not return.");
            Assert.IsFalse(IsReturnLeg(AlpsShowLayout.PhaseWave, 0.5f, 0.5f, 0f, 0.99f));
            Assert.IsFalse(IsReturnLeg(AlpsShowLayout.PhaseWave, 0f, 1.5f, 0f, 1.7f), "A hold past its cycle that just ends does not return either.");
            Assert.IsFalse(AlpsPhaseCurve.Returns(0f, 2f, 0f));
            Assert.IsTrue(AlpsPhaseCurve.Returns(0f, 1.5f, 0.5f));
        }

        [Test]
        public void Phase_ALongWaveRunsOnIntoTheNextCycles()
        {
            // No rise, falling over two cycles: the wave of cycle 0 is still half way down at 1.0.
            Assert.AreEqual(0.5f, AlpsPhaseCurve.Wave(0, 0, 0f, 0f, 2f, 1f), 0.0001f);
            Assert.AreEqual(0f, AlpsPhaseCurve.Wave(0, 0, 0f, 0f, 2f, 2f), 0.0001f, "It ends after two cycles.");
            Assert.AreEqual(3f, AlpsPhaseCurve.Span(2f, 2f, 2f), 0.0001f, "A wave lasts three cycles at most.");
            Assert.AreEqual(1f, AlpsPhaseCurve.Span(0.25f, 0f, 0.25f), 0.0001f, "A wave that leaves a low hold lasts its cycle.");
        }

        [Test]
        public void Phase_OverlappingWavesTakeTheHighest()
        {
            // A fall over two cycles, firing every cycle: at 0.5 the new wave is at 0.75 and
            // the one before it at 0.25.
            var phase = AlpsPhaseCurve.Phase(AlpsShowLayout.PhaseWave, 0, 0, 0f, 0f, 2f, false, 1f, 3.5f, 0, 0, out var source);
            Assert.AreEqual(0.75f, phase, 0.0001f);
            Assert.AreEqual(3f, source, "The phase comes from the cycle that is highest.");

            // A slow rise that the wave before still beats: 0.2 up against 1 - 0.6 / 1.5 down.
            phase = AlpsPhaseCurve.Phase(AlpsShowLayout.PhaseWave, 0, 0, 0.5f, 0f, 1.5f, false, 1f, 3.1f, 0, 0, out source);
            Assert.AreEqual(1f - 0.6f / 1.5f, phase, 0.0001f);
            Assert.AreEqual(2f, source);

            // Held at the top over a cycle and a half, every cycle firing: always lit, and a
            // tie goes to the latest wave.
            phase = AlpsPhaseCurve.Phase(AlpsShowLayout.PhaseWave, 0, 0, 0f, 1.5f, 0f, false, 1f, 5.25f, 0, 0, out source);
            Assert.AreEqual(1f, phase, 0.0001f);
            Assert.AreEqual(5f, source);
        }

        [Test]
        public void Phase_ACycleThatDoesNotFireLetsTheWaveBeforeRunOn()
        {
            const int seed = 5;
            var checkedOverlap = false;
            for (var n = 1; n < 60; n++)
            {
                var fires = AlpsPhaseCurve.Fires(0.5f, n, 0, seed);
                var before = AlpsPhaseCurve.Fires(0.5f, n - 1, 0, seed);
                var phase = AlpsPhaseCurve.Phase(AlpsShowLayout.PhaseWave, 0, 0, 0f, 1.5f, 0f, false, 0.5f, n + 0.25f, 0, seed, out var source);
                Assert.AreEqual(fires || before ? 1f : 0f, phase, 0.0001f, $"Cycle {n}.");
                Assert.AreEqual(fires || !before ? n : n - 1, source, $"Cycle {n} comes from the wave that lights it.");
                checkedOverlap |= !fires && before;
            }

            Assert.IsTrue(checkedOverlap, "Some cycle rests while the one before still lights.");
        }

        [Test]
        public void InOut_DelaySavedAcrossTheGroupConvertsToTheNearestBeats()
        {
            var set = InOut(1f, 1f);
            JsonUtility.FromJsonOverwrite("{\"version\":2,\"spreadBeats\":2}", set.phase);

            Assert.IsTrue(set.ConvertLegacyDelays(4));
            Assert.AreEqual(0.6667f, set.phase.spreadBeats, 0.00001f, "Kept to the digits the stepper shows.");

            set = InOut(1f, 1f);
            set.symmetric = true;
            JsonUtility.FromJsonOverwrite("{\"version\":2,\"spreadBeats\":2}", set.phase);

            Assert.IsTrue(set.ConvertLegacyDelays(6));
            Assert.AreEqual(1f, set.phase.spreadBeats, 0.0001f, "Symmetric counts three positions out from the middle.");
        }

        // ------------------------------------------------------------------ helpers

        private static float Wave(
            float rise,
            float holdHigh,
            float fall,
            float cycles,
            bool inverse = false,
            AlpsEaseType ease = AlpsEaseType.Linear,
            AlpsEaseType fallEase = AlpsEaseType.Linear)
        {
            return AlpsPhaseCurve.Phase(AlpsShowLayout.PhaseWave, (int)ease, (int)fallEase, rise, holdHigh, fall, inverse, 1f, cycles, 0, 0);
        }

        private static bool IsReturnLeg(int mode, float rise, float holdHigh, float fall, float cycles)
        {
            return AlpsPhaseCurve.IsReturnLeg(mode, rise, holdHigh, fall, 1f, cycles, 0, 0);
        }

        private static AlpsClipEffectSet Set(float rise = 1f, float holdHigh = 0f, float fall = 0f)
        {
            var set = new AlpsClipEffectSet();
            set.phase.mode = AlpsPhaseMode.Wave;
            set.phase.SetShares(rise, holdHigh, fall);
            set.phase.ease = AlpsEaseType.Linear;
            set.phase.beatsPerCycle = 1f;
            set.phase.spread = 0f;
            set.phase.fixtureGroupSize = 1;
            return set;
        }

        /// <summary>A linear in / out phase of <paramref name="inBeats"/> and <paramref name="outBeats"/>.</summary>
        private static AlpsClipEffectSet InOut(float inBeats, float outBeats)
        {
            var set = Set();
            set.phase.mode = AlpsPhaseMode.InOut;
            set.phase.inBeats = inBeats;
            set.phase.outBeats = outBeats;
            set.phase.fallEase = AlpsEaseType.Linear;
            return set;
        }
    }
}
