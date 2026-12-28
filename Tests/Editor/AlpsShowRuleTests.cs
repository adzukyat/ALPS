using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The rules a show plays by, each on a small show of a few fixtures whose values can be
    /// worked out from the rule itself: which fixtures are lit at which beat, the pan a blend
    /// gives, the entry a colour takes. Every show runs at 60 BPM, so a beat is a second, and is
    /// evaluated on the GPU through <see cref="AlpsGpuShow"/>. A sine fade is
    /// (1 - cos(pi x)) / 2 of the way in at x, so halfway through it is at half.
    /// </summary>
    public class AlpsShowRuleTests
    {
        private const float Tolerance = 1e-3f;
        private readonly List<AlpsGpuShow> _shows = new List<AlpsGpuShow>();

        [TearDown]
        public void DisposeShows()
        {
            foreach (var show in _shows)
            {
                show.Dispose();
            }

            _shows.Clear();
            RenderTexture.active = null;
        }

        private AlpsGpuShow Gpu(AlpsSequence sequence, int fixtures)
        {
            var show = AlpsTestShows.Compile(sequence, fixtures);
            CollectionAssert.IsEmpty(show.errors, "The show compiles without errors.");
            var gpu = new AlpsGpuShow(show, fixtures);
            _shows.Add(gpu);
            return gpu;
        }

        private static float At(AlpsGpuShow gpu, float time, int fixture, int channel)
        {
            return gpu.FramesAt(time)[fixture * AlpsShowLayout.FrameStride + channel];
        }

        private static float Brightness(AlpsGpuShow gpu, float time, int fixture = 0)
        {
            return At(gpu, time, fixture, AlpsShowLayout.FrameBrightness);
        }

        private static float Pan(AlpsGpuShow gpu, float time, int fixture = 0)
        {
            return At(gpu, time, fixture, AlpsShowLayout.FramePan);
        }

        private static float Tilt(AlpsGpuShow gpu, float time, int fixture = 0)
        {
            return At(gpu, time, fixture, AlpsShowLayout.FrameTilt);
        }

        private static Color Colour(AlpsGpuShow gpu, float time, int fixture = 0)
        {
            return new Color(
                At(gpu, time, fixture, AlpsShowLayout.FrameRed),
                At(gpu, time, fixture, AlpsShowLayout.FrameGreen),
                At(gpu, time, fixture, AlpsShowLayout.FrameBlue));
        }

        private static void AssertColour(Color expected, Color actual, string message = "")
        {
            Assert.AreEqual(expected.r, actual.r, Tolerance, message + " (red)");
            Assert.AreEqual(expected.g, actual.g, Tolerance, message + " (green)");
            Assert.AreEqual(expected.b, actual.b, Tolerance, message + " (blue)");
        }

        /// <summary>The fixtures lit past half at <paramref name="time"/>, in order.</summary>
        private static int[] Lit(AlpsGpuShow gpu, float time)
        {
            return Enumerable.Range(0, gpu.FixtureCount).Where(f => Brightness(gpu, time, f) > 50f).ToArray();
        }

        private static AlpsColorStop Gradient(Color from, Color to)
        {
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(from, 0f), new GradientColorKey(to, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            return new AlpsColorStop(from) { isGradient = true, gradient = gradient };
        }

        private static AlpsNote Swing(AlpsSequence sequence, float start, float length, AlpsSpreadValue amount, AlpsSequenceTrack track = null)
        {
            var note = AlpsTestShows.Move(sequence, 0f, 0f, start, length, track);
            note.effect.moveMotion = AlpsMoveMotion.Swing;
            note.effect.panSwing = amount;
            note.effect.tiltSwing = new AlpsSpreadValue(0f);
            return note;
        }

        // --- Tracks and lanes --------------------------------------------------------------------

        [Test]
        public void Tracks_ALaterTrackCoversAnEarlierOneKindByKind()
        {
            var sequence = AlpsTestShows.Sequence();
            var upper = sequence.AddTrack();
            var lower = sequence.AddTrack();
            AlpsTestShows.Move(sequence, 10f, 20f, 0f, 10f, upper);
            AlpsTestShows.Brightness(sequence, 50f, 0f, 10f, upper);
            AlpsTestShows.Color(sequence, Color.red, 0f, 10f, upper);
            AlpsTestShows.Move(sequence, -30f, 40f, 4f, 4f, lower).fadeIn = 2f;
            AlpsTestShows.Brightness(sequence, 80f, 4f, 4f, lower).fadeIn = 2f;
            var gpu = Gpu(sequence, 2);

            for (var f = 0; f < 2; f++)
            {
                Assert.AreEqual(10f, Pan(gpu, 2f, f), Tolerance, "Before the lower track plays, the upper one gives the pan.");
                Assert.AreEqual(50f, Brightness(gpu, 2f, f), Tolerance);

                // Halfway through its fade in the lower move is half over the upper one, while
                // its brightness comes in from dark rather than from the level above it.
                Assert.AreEqual(-10f, Pan(gpu, 5f, f), Tolerance, "Halfway from 10 to -30.");
                Assert.AreEqual(30f, Tilt(gpu, 5f, f), Tolerance, "Halfway from 20 to 40.");
                Assert.AreEqual(40f, Brightness(gpu, 5f, f), Tolerance, "Half of 80, from dark.");
                AssertColour(Color.red, Colour(gpu, 5f, f), "The lower track has no colour lane, so the colour above stays.");

                Assert.AreEqual(-30f, Pan(gpu, 7f, f), Tolerance, "The lower track covers the upper one.");
                Assert.AreEqual(40f, Tilt(gpu, 7f, f), Tolerance);
                Assert.AreEqual(80f, Brightness(gpu, 7f, f), Tolerance);

                Assert.AreEqual(10f, Pan(gpu, 9f, f), Tolerance, "Once the lower note ends, the upper track shows again.");
                Assert.AreEqual(50f, Brightness(gpu, 9f, f), Tolerance);
            }
        }

        [Test]
        public void ANote_ComesInFromWhatWasBefore()
        {
            var sequence = AlpsTestShows.Sequence();
            AlpsTestShows.Move(sequence, 0f, 0f, 0f, 4f);
            AlpsTestShows.Move(sequence, 40f, 0f, 4f, 4f).fadeIn = 2f;
            AlpsTestShows.Move(sequence, -40f, 0f, 10f, 4f).fadeIn = 2f;
            AlpsTestShows.Color(sequence, Color.red, 0f, 2f);
            AlpsTestShows.Color(sequence, Color.blue, 4f, 4f).fadeIn = 2f;
            AlpsTestShows.Brightness(sequence, 100f, 0f, 2f);
            AlpsTestShows.Brightness(sequence, 60f, 4f, 4f).fadeIn = 2f;
            AlpsTestShows.Brightness(sequence, 20f, 8f, 4f).fadeIn = 2f;
            var gpu = Gpu(sequence, 1);

            Assert.AreEqual(20f, Pan(gpu, 5f), Tolerance, "From the move it meets, halfway to 40.");
            Assert.AreEqual(40f, Pan(gpu, 9f), Tolerance, "Between moves the head stays where the last one left it.");
            Assert.AreEqual(0f, Pan(gpu, 11f), Tolerance, "After a gap a move comes in from that pose: halfway from 40 to -40.");

            AssertColour(Color.white, Colour(gpu, 3f), "Between colour notes the fixture's own colour shows.");
            AssertColour(new Color(0.5f, 0f, 0.5f), Colour(gpu, 5f), "After a gap, from the colour before as it ended: halfway from red to blue.");

            Assert.AreEqual(0f, Brightness(gpu, 3f), Tolerance, "Between brightness notes it is dark.");
            Assert.AreEqual(30f, Brightness(gpu, 5f), Tolerance, "After a gap brightness comes in from dark: half of 60.");
            Assert.AreEqual(40f, Brightness(gpu, 9f), Tolerance, "From the note it meets as that one plays on: halfway from 60 to 20.");
            Assert.AreEqual(20f, Brightness(gpu, 11f), Tolerance);
        }

        [Test]
        public void Tracking_KeepsThePoseUnderItsLaneAndSaysWhichEffectTracks()
        {
            // Nobody is tracked here, so the head keeps what lies under the tracking lane.
            var sequence = AlpsTestShows.Sequence();
            var upper = sequence.AddTrack();
            var lower = sequence.AddTrack();
            AlpsTestShows.Move(sequence, 25f, 15f, 0f, 8f, upper);
            var track = AlpsTestShows.Note(sequence, AlpsEffectKind.Move, 2f, 4f, lower);
            track.effect.moveMotion = AlpsMoveMotion.Track;
            track.lag = 1f;
            var gpu = Gpu(sequence, 2);

            Assert.AreEqual(0f, At(gpu, 1f, 0, AlpsShowLayout.FrameTrackEffect), "No effect tracks before the note.");
            Assert.AreEqual(2f, At(gpu, 2.5f, 0, AlpsShowLayout.FrameTrackEffect), "The second effect of the show tracks: its index plus one.");
            Assert.AreEqual(0f, At(gpu, 2.5f, 1, AlpsShowLayout.FrameTrackEffect), "A beat of lag holds the second fixture back.");
            Assert.AreEqual(2f, At(gpu, 3.5f, 1, AlpsShowLayout.FrameTrackEffect));
            for (var f = 0; f < 2; f++)
            {
                Assert.AreEqual(25f, Pan(gpu, 3.5f, f), Tolerance, "The pose under the lane.");
                Assert.AreEqual(15f, Tilt(gpu, 3.5f, f), Tolerance);
            }
        }

        // --- Repeats, lag and splits ----------------------------------------------------------

        [Test]
        public void Repeats_RestBetweenShortHitsAndRunOnFromLongOnes()
        {
            var sequence = AlpsTestShows.Sequence();
            var shortHits = AlpsTestShows.Brightness(sequence, 100f, 0f, 8f);
            shortHits.repeat = 2f;
            shortHits.hit = 1f;
            var shortGpu = Gpu(sequence, 1);
            foreach (var lit in new[] { 0.5f, 2.5f, 6.5f })
            {
                Assert.AreEqual(100f, Brightness(shortGpu, lit), Tolerance, $"A hit at {lit} beats.");
            }

            foreach (var rest in new[] { 1.5f, 3.5f, 7.5f, 8.5f })
            {
                Assert.AreEqual(0f, Brightness(shortGpu, rest), Tolerance, $"A rest at {rest} beats.");
            }

            // Hits four beats long every two beats, each rising over all four: at 4.5 the hit
            // that started at 2 is 2.5 beats in, brighter than the one that started at 4.
            sequence = AlpsTestShows.Sequence();
            var longHits = AlpsTestShows.Brightness(sequence, 100f, 0f, 8f);
            longHits.repeat = 2f;
            longHits.hit = 4f;
            longHits.fadeIn = 4f;
            var longGpu = Gpu(sequence, 1);
            var runOn = 100f * (1f - Mathf.Cos(Mathf.PI * 2.5f / 4f)) / 2f;
            Assert.AreEqual(runOn, Brightness(longGpu, 4.5f), 0.01f, "The hit from beat 2 runs on into the one from beat 4.");
            Assert.AreEqual(runOn, Brightness(longGpu, 6.5f), 0.01f, "And the one from beat 4 into the one from beat 6.");

            // A swing rests on its second value between hits, and each copy rises from there.
            sequence = AlpsTestShows.Sequence();
            var swing = Swing(sequence, 0f, 8f, new AlpsSpreadValue(40f));
            swing.repeat = 4f;
            swing.hit = 2f;
            swing.fadeIn = 1f;
            swing.fadeOut = 1f;
            var sway = AlpsTestShows.Note(sequence, AlpsEffectKind.Cone, 0f, 8f);
            sway.effect.coneMotion = AlpsConeMotion.Sway;
            sway.effect.width = new AlpsSpreadValue(10f);
            sway.effect.returnWidth = new AlpsSpreadValue(30f);
            sway.repeat = 4f;
            sway.hit = 2f;
            sway.fadeIn = 1f;
            sway.fadeOut = 1f;
            var swingGpu = Gpu(sequence, 1);
            Assert.AreEqual(20f, Pan(swingGpu, 0.5f), Tolerance, "The first hit fades in from the default pan, halfway to 40.");
            Assert.AreEqual(40f, Pan(swingGpu, 1f), Tolerance);
            Assert.AreEqual(0f, Pan(swingGpu, 1.5f), Tolerance, "Halfway back by the fade out.");
            Assert.AreEqual(-40f, Pan(swingGpu, 3f), Tolerance, "Resting on its second value.");
            Assert.AreEqual(0f, Pan(swingGpu, 4.5f), Tolerance, "The copy rises from -40, halfway to 40.");
            Assert.AreEqual(40f, Pan(swingGpu, 5f), Tolerance);
            Assert.AreEqual(10f, At(swingGpu, 1f, 0, AlpsShowLayout.FrameConeWidth), Tolerance, "The sway at its width.");
            Assert.AreEqual(30f, At(swingGpu, 3f, 0, AlpsShowLayout.FrameConeWidth), Tolerance, "Resting on the width it returns to.");
            Assert.AreEqual(20f, At(swingGpu, 4.5f, 0, AlpsShowLayout.FrameConeWidth), Tolerance, "The copy halfway from 30 to 10.");
        }

        [Test]
        public void Lag_DelaysEachOrderPositionByItsBeats()
        {
            var sequence = AlpsTestShows.Sequence();
            var note = AlpsTestShows.Brightness(sequence, 100f, 0f, 8f);
            note.repeat = 2f;
            note.hit = 1f;
            note.lag = 0.5f;
            var gpu = Gpu(sequence, 3);
            CollectionAssert.AreEqual(new[] { 0 }, Lit(gpu, 0.3f), "Only the first fixture has reached its first hit.");
            CollectionAssert.AreEqual(new[] { 1, 2 }, Lit(gpu, 1.2f), "The first rests while the later ones are in their first hit.");
            CollectionAssert.AreEqual(new[] { 0, 1 }, Lit(gpu, 2.7f), "Second hits at 2, 2.5 and 3.");
            CollectionAssert.AreEqual(new[] { 1, 2 }, Lit(gpu, 3.2f));

            sequence = AlpsTestShows.Sequence();
            AlpsTestShows.Move(sequence, 40f, 0f, 0f, 4f).lag = 1f;
            gpu = Gpu(sequence, 3);
            Assert.AreEqual(40f, Pan(gpu, 1.5f, 0), Tolerance);
            Assert.AreEqual(40f, Pan(gpu, 1.5f, 1), Tolerance, "A beat late, so already on its way.");
            Assert.AreEqual(0f, Pan(gpu, 1.5f, 2), Tolerance, "Two beats late, so still where it was.");
            Assert.AreEqual(40f, Pan(gpu, 2.5f, 2), Tolerance);
        }

        [Test]
        public void ASplitNote_GoesOnWithItsRhythm()
        {
            // Hits a beat long every two beats with a beat of lag, whole and split at 2.5. The
            // back piece's clip in says it starts half a beat into an interval, so its hits stay
            // where they were; a note starting at 2.5 with no clip in has hits of its own, and
            // a fixture its lag has not reached shows what was before it, here nothing.
            AlpsNote Hits(AlpsSequence s, float start, float length, float clipIn)
            {
                var n = AlpsTestShows.Brightness(s, 100f, start, length);
                n.repeat = 2f;
                n.hit = 1f;
                n.lag = 1f;
                n.clipIn = clipIn;
                return n;
            }

            var sequence = AlpsTestShows.Sequence();
            Hits(sequence, 0f, 8f, 0f);
            var whole = Gpu(sequence, 2);

            sequence = AlpsTestShows.Sequence();
            Hits(sequence, 0f, 2.5f, 0f);
            Hits(sequence, 2.5f, 5.5f, 0.5f);
            var colours = AlpsTestShows.Note(sequence, AlpsEffectKind.Color, 0f, 2.5f);
            colours.effect.colors = new List<AlpsColorStop> { new AlpsColorStop(Color.red), new AlpsColorStop(Color.blue) };
            colours.repeat = 2f;
            var back = sequence.AddNoteCopy(colours);
            back.start = 2.5f;
            back.length = 5.5f;
            back.clipIn = 0.5f;
            var split = Gpu(sequence, 2);

            sequence = AlpsTestShows.Sequence();
            Hits(sequence, 2.5f, 5.5f, 0f);
            var fresh = Gpu(sequence, 2);

            foreach (var time in new[] { 2.7f, 3.2f, 3.7f, 4.2f, 5.5f, 6.2f })
            {
                for (var f = 0; f < 2; f++)
                {
                    Assert.AreEqual(Brightness(whole, time, f), Brightness(split, time, f), Tolerance, $"The split plays as the whole note, fixture {f} at {time}.");
                }
            }

            Assert.AreEqual(100f, Brightness(split, 2.7f, 0), Tolerance, "The hit from beat 2 goes on into the back piece.");
            Assert.AreEqual(0f, Brightness(split, 3.2f, 0), Tolerance, "It ends at 3.");
            Assert.AreEqual(100f, Brightness(split, 3.2f, 1), Tolerance, "The lagging fixture is in the hit it started at 3.");
            Assert.AreEqual(100f, Brightness(split, 4.2f, 0), Tolerance, "The next hit at 4.");
            Assert.AreEqual(100f, Brightness(fresh, 3.2f, 0), Tolerance, "A note without clip in hits at its own start, 2.5.");
            Assert.AreEqual(0f, Brightness(fresh, 3.2f, 1), Tolerance, "Its lag has not reached the second fixture there, which shows the dark before it.");

            AssertColour(Color.blue, Colour(split, 2.7f), "The second interval's colour goes on.");
            AssertColour(Color.red, Colour(split, 4.2f), "The third interval takes the next one.");
        }

        // --- Groups --------------------------------------------------------------------------

        [Test]
        public void Groups_PlayTheirRoundsAndANoteOverACopyCoversIt()
        {
            var sequence = AlpsTestShows.Sequence();
            var group = sequence.AddGroup(0f, 2f, 8f);
            AlpsTestShows.Brightness(sequence, 100f, 0f, 1f).group = group.id;
            AlpsTestShows.Brightness(sequence, 30f, 4f, 1f);
            var gpu = Gpu(sequence, 1);
            Assert.AreEqual(100f, Brightness(gpu, 0.5f), Tolerance, "The note itself.");
            Assert.AreEqual(0f, Brightness(gpu, 1.5f), Tolerance);
            Assert.AreEqual(100f, Brightness(gpu, 2.5f), Tolerance, "The second round.");
            Assert.AreEqual(30f, Brightness(gpu, 4.5f), Tolerance, "A note over the third round covers it.");
            Assert.AreEqual(100f, Brightness(gpu, 6.5f), Tolerance, "The fourth round.");
            Assert.AreEqual(0f, Brightness(gpu, 8.5f), Tolerance, "The group is four rounds long.");

            // A move over the middle of a copy cuts it in two, and the cut ends do not fade.
            sequence = AlpsTestShows.Sequence();
            group = sequence.AddGroup(0f, 2f, 4f);
            var move = AlpsTestShows.Move(sequence, 40f, 0f, 0f, 2f);
            move.fadeIn = 1f;
            move.group = group.id;
            AlpsTestShows.Move(sequence, -40f, 0f, 2.8f, 0.4f);
            gpu = Gpu(sequence, 1);
            Assert.AreEqual(20f, Pan(gpu, 0.5f), Tolerance, "The note fades in from the default pan.");
            Assert.AreEqual(-40f, Pan(gpu, 3f), Tolerance, "The note over the copy.");
            Assert.AreEqual(40f, Pan(gpu, 3.5f), Tolerance, "The rest of the copy starts at its value, without fading in.");
        }

        // --- Brightness ----------------------------------------------------------------------

        [Test]
        public void Chase_MovesOnOnePositionPerNoteOrHit()
        {
            AlpsGpuShow Chase(int count, int every, bool bounce, float length)
            {
                var s = AlpsTestShows.Sequence();
                var n = AlpsTestShows.Brightness(s, 100f, 0f, length);
                n.repeat = 1f;
                n.effect.brightnessMotion = AlpsBrightnessMotion.Chase;
                n.effect.chaseCount = count;
                n.effect.chaseEvery = every;
                n.effect.chaseBounce = bounce;
                return Gpu(s, 5);
            }

            var round = Chase(2, 1, false, 5f);
            CollectionAssert.AreEqual(new[] { 0, 1 }, Lit(round, 0.5f));
            CollectionAssert.AreEqual(new[] { 1, 2 }, Lit(round, 1.5f));
            CollectionAssert.AreEqual(new[] { 3, 4 }, Lit(round, 3.5f));
            CollectionAssert.AreEqual(new[] { 0, 4 }, Lit(round, 4.5f), "Round past the last position.");

            var slow = Chase(2, 2, false, 4f);
            CollectionAssert.AreEqual(new[] { 0, 1 }, Lit(slow, 1.5f), "A step every second hit.");
            CollectionAssert.AreEqual(new[] { 1, 2 }, Lit(slow, 2.5f));

            var bouncing = Chase(2, 1, true, 7f);
            var starts = new[] { 0, 1, 2, 3, 2, 1, 0 };
            for (var hit = 0; hit < starts.Length; hit++)
            {
                CollectionAssert.AreEqual(new[] { starts[hit], starts[hit] + 1 }, Lit(bouncing, hit + 0.5f), $"Back and forth, hit {hit}.");
            }

            // Notes that do not repeat count one step each.
            var sequence = AlpsTestShows.Sequence();
            for (var i = 0; i < 3; i++)
            {
                var n = AlpsTestShows.Brightness(sequence, 100f, i, 1f);
                n.effect.brightnessMotion = AlpsBrightnessMotion.Chase;
                n.effect.chaseCount = 1;
            }

            var notes = Gpu(sequence, 5);
            for (var i = 0; i < 3; i++)
            {
                CollectionAssert.AreEqual(new[] { i }, Lit(notes, i + 0.5f), $"Note {i}.");
            }
        }

        [Test]
        public void RandomLight_LightsItsCountAnewEveryHit()
        {
            var sequence = AlpsTestShows.Sequence();
            var note = AlpsTestShows.Brightness(sequence, 100f, 0f, 6f);
            note.repeat = 1f;
            note.effect.brightnessMotion = AlpsBrightnessMotion.Random;
            note.effect.randomCount = 3;
            note.effect.seed = 4;
            var gpu = Gpu(sequence, 8);
            var picks = new HashSet<string>();
            for (var hit = 0; hit < 6; hit++)
            {
                var lit = Lit(gpu, hit + 0.5f);
                Assert.AreEqual(3, lit.Length, $"Three of eight in hit {hit}.");
                CollectionAssert.AreEqual(lit, Lit(gpu, hit + 0.9f), "The same three all through the hit.");
                picks.Add(string.Join(",", lit));
            }

            Assert.Greater(picks.Count, 1, "The picks change from hit to hit.");
        }

        [Test]
        public void ReturnLevel_IsWhereBrightnessFadesBackToAndRests()
        {
            var sequence = AlpsTestShows.Sequence();
            var once = AlpsTestShows.Brightness(sequence, 100f, 0f, 4f);
            once.effect.returnLevel = new AlpsSpreadValue(20f);
            once.fadeOut = 1f;
            var gpu = Gpu(sequence, 1);
            Assert.AreEqual(100f, Brightness(gpu, 0.5f), Tolerance);
            Assert.AreEqual(60f, Brightness(gpu, 3.5f), Tolerance, "Halfway from 100 back to 20.");

            sequence = AlpsTestShows.Sequence();
            var hits = AlpsTestShows.Brightness(sequence, 100f, 0f, 4f);
            hits.effect.returnLevel = new AlpsSpreadValue(20f);
            hits.repeat = 2f;
            hits.hit = 1f;
            hits.fadeIn = 0.5f;
            hits.fadeOut = 0.5f;
            gpu = Gpu(sequence, 1);
            Assert.AreEqual(50f, Brightness(gpu, 0.25f), Tolerance, "The first hit comes in from dark: half of 100.");
            Assert.AreEqual(60f, Brightness(gpu, 0.75f), Tolerance, "Halfway back to 20.");
            Assert.AreEqual(20f, Brightness(gpu, 1.5f), Tolerance, "Resting on the return level.");
            Assert.AreEqual(60f, Brightness(gpu, 2.25f), Tolerance, "The copy rises from 20, halfway to 100.");

            sequence = AlpsTestShows.Sequence();
            var noFades = AlpsTestShows.Brightness(sequence, 100f, 0f, 4f);
            noFades.effect.returnLevel = new AlpsSpreadValue(20f);
            noFades.repeat = 2f;
            noFades.hit = 1f;
            gpu = Gpu(sequence, 1);
            Assert.AreEqual(0f, Brightness(gpu, 1.5f), Tolerance, "Without fades the return level does not count.");
        }

        [Test]
        public void BlackoutOnReturn_DarkensTheWayBackWhicheverTrackLightsIt()
        {
            var sequence = AlpsTestShows.Sequence();
            var light = sequence.AddTrack();
            var moves = sequence.AddTrack();
            AlpsTestShows.Brightness(sequence, 100f, 0f, 16f, light);
            var swing = Swing(sequence, 0f, 8f, new AlpsSpreadValue(40f), moves);
            swing.effect.blackoutOnReturn = true;
            swing.repeat = 4f;
            swing.hit = 2f;
            swing.fadeIn = 1f;
            swing.fadeOut = 1f;
            var faded = Swing(sequence, 8f, 2f, new AlpsSpreadValue(40f), moves);
            faded.effect.blackoutOnReturn = true;
            faded.effect.blackoutFadeIn = 0.5f;
            faded.effect.blackoutFadeOut = 0.25f;
            faded.fadeOut = 1f;
            var gpu = Gpu(sequence, 1);

            Assert.AreEqual(100f, Brightness(gpu, 0.5f), Tolerance, "Lit on the way out.");
            Assert.AreEqual(0f, Brightness(gpu, 1.5f), Tolerance, "Dark on the way back, by the fade out.");
            Assert.AreEqual(0f, Brightness(gpu, 3f), Tolerance, "Dark while it rests.");
            Assert.AreEqual(100f, Brightness(gpu, 4.5f), Tolerance, "Lit again on the next way out.");

            // The way out of the last swing is its first beat; the light rises over half a beat
            // and goes dark over the last quarter of it.
            Assert.AreEqual(50f, Brightness(gpu, 8.25f), Tolerance, "Halfway up.");
            Assert.AreEqual(100f, Brightness(gpu, 8.6f), Tolerance);
            Assert.AreEqual(50f, Brightness(gpu, 8.875f), Tolerance, "Halfway down.");
            Assert.AreEqual(0f, Brightness(gpu, 9.2f), Tolerance);
        }

        // --- Move ----------------------------------------------------------------------------

        [Test]
        public void HeldPose_IsWhereTheLastMoveThatReachedTheHeadLeftIt()
        {
            var sequence = AlpsTestShows.Sequence();
            AlpsTestShows.Move(sequence, 20f, 10f, 0f, 1f);
            AlpsTestShows.Move(sequence, 50f, 30f, 2f, 2f).lag = 3f;
            var gpu = Gpu(sequence, 2);
            Assert.AreEqual(50f, Pan(gpu, 6f, 0), Tolerance, "The last move.");
            Assert.AreEqual(30f, Tilt(gpu, 6f, 0), Tolerance);
            Assert.AreEqual(20f, Pan(gpu, 6f, 1), Tolerance, "Three beats of lag never let the last move reach the second fixture, so the move before holds.");
            Assert.AreEqual(10f, Tilt(gpu, 6f, 1), Tolerance);

            sequence = AlpsTestShows.Sequence();
            Swing(sequence, 0f, 2f, new AlpsSpreadValue(40f)).fadeOut = 1f;
            gpu = Gpu(sequence, 1);
            Assert.AreEqual(-40f, Pan(gpu, 5f), Tolerance, "A swing leaves the head on its second value.");

            // A ring of 10 degrees around a horizontal beam: a quarter round it points 10
            // degrees up, and after its one round the head stays back where it started.
            sequence = AlpsTestShows.Sequence();
            var circle = AlpsTestShows.Move(sequence, 0f, 90f, 0f, 4f);
            circle.effect.moveMotion = AlpsMoveMotion.Circle;
            circle.effect.circleRadius = 10f;
            circle.effect.circleAspect = 1f;
            circle.effect.circleDirection = 1;
            gpu = Gpu(sequence, 1);
            Assert.AreEqual(-10f, Pan(gpu, 0f), 0.01f, "It starts 10 degrees to the side.");
            Assert.AreEqual(90f, Tilt(gpu, 0f), 0.01f);
            Assert.AreEqual(0f, Pan(gpu, 1f), 0.01f, "A quarter round.");
            Assert.AreEqual(80f, Tilt(gpu, 1f), 0.01f);
            Assert.AreEqual(10f, Pan(gpu, 2f), 0.01f, "Half round.");
            Assert.AreEqual(-10f, Pan(gpu, 6f), 0.01f, "Held back at its start.");
            Assert.AreEqual(90f, Tilt(gpu, 6f), 0.01f);
        }

        [Test]
        public void SwingAmounts_DifferAlongTheOrderPositions()
        {
            var sequence = AlpsTestShows.Sequence();
            var scissors = Swing(sequence, 0f, 8f, AlpsSpreadValue.OddEven(40f, -40f));
            scissors.repeat = 4f;
            scissors.hit = 2f;
            scissors.fadeOut = 1f;
            var gpu = Gpu(sequence, 2);
            Assert.AreEqual(40f, Pan(gpu, 0.5f, 0), Tolerance, "Odd fixtures swing one way.");
            Assert.AreEqual(-40f, Pan(gpu, 0.5f, 1), Tolerance, "Even ones the other.");
            Assert.AreEqual(-40f, Pan(gpu, 3f, 0), Tolerance, "Each rests on its own second value.");
            Assert.AreEqual(40f, Pan(gpu, 3f, 1), Tolerance);
            Assert.AreEqual(-40f, Pan(gpu, 10f, 0), Tolerance, "And holds it after the note.");
            Assert.AreEqual(40f, Pan(gpu, 10f, 1), Tolerance);

            sequence = AlpsTestShows.Sequence();
            Swing(sequence, 0f, 4f, AlpsSpreadValue.Spread(0f, 40f)).fadeOut = 1f;
            gpu = Gpu(sequence, 3);
            Assert.AreEqual(0f, Pan(gpu, 0.5f, 0), Tolerance, "A spread amount, 0 at the first position.");
            Assert.AreEqual(20f, Pan(gpu, 0.5f, 1), Tolerance);
            Assert.AreEqual(40f, Pan(gpu, 0.5f, 2), Tolerance, "40 at the last.");
        }

        [Test]
        public void RandomMovesAndCones_PickWithinTheirRangeAnewEveryHit()
        {
            var sequence = AlpsTestShows.Sequence();
            var move = AlpsTestShows.Move(sequence, 0f, 30f, 0f, 4f);
            move.repeat = 1f;
            move.effect.moveMotion = AlpsMoveMotion.Random;
            move.effect.randomPan = 60f;
            move.effect.randomTilt = 20f;
            move.effect.seed = 3;
            var cone = AlpsTestShows.Note(sequence, AlpsEffectKind.Cone, 0f, 4f);
            cone.repeat = 1f;
            cone.effect.coneMotion = AlpsConeMotion.Random;
            cone.effect.randomMin = 6f;
            cone.effect.randomMax = 30f;
            var gpu = Gpu(sequence, 3);
            var pans = new HashSet<float>();
            for (var hit = 0; hit < 4; hit++)
            {
                for (var f = 0; f < 3; f++)
                {
                    var pan = Pan(gpu, hit + 0.3f, f);
                    Assert.That(pan, Is.InRange(-60f, 60f), "Within the pan's range.");
                    Assert.That(Tilt(gpu, hit + 0.3f, f), Is.InRange(10f, 50f), "Within the tilt's range.");
                    Assert.That(At(gpu, hit + 0.3f, f, AlpsShowLayout.FrameConeWidth), Is.InRange(6f, 30f), "Within the cone's range.");
                    Assert.AreEqual(pan, Pan(gpu, hit + 0.8f, f), Tolerance, "The same pose all through the hit.");
                    pans.Add(Mathf.Round(pan));
                }
            }

            Assert.Greater(pans.Count, 6, "The poses differ along the fixtures and from hit to hit.");
        }

        // --- Order ---------------------------------------------------------------------------

        [Test]
        public void Order_CountsPositionsNormalReverseSymmetricAndInGroups()
        {
            float[] Pans(int fixtures, AlpsSpreadValue pan, AlpsOrderMode order = AlpsOrderMode.Normal, bool symmetric = false, int groupSize = 1)
            {
                var s = AlpsTestShows.Sequence();
                var n = AlpsTestShows.Move(s, 0f, 0f, 0f, 4f);
                n.effect.pan = pan;
                n.order = order;
                n.symmetric = symmetric;
                n.fixtureGroupSize = groupSize;
                var gpu = Gpu(s, fixtures);
                return Enumerable.Range(0, fixtures).Select(f => Pan(gpu, 1f, f)).ToArray();
            }

            var spread = AlpsSpreadValue.Spread(0f, 40f);
            Assert.That(Pans(5, spread), Is.EqualTo(new[] { 0f, 10f, 20f, 30f, 40f }).Within(Tolerance), "Normal: first to last.");
            Assert.That(Pans(5, spread, AlpsOrderMode.Reverse), Is.EqualTo(new[] { 40f, 30f, 20f, 10f, 0f }).Within(Tolerance), "Reverse: last to first.");
            Assert.That(Pans(5, spread, symmetric: true), Is.EqualTo(new[] { -40f, -20f, 0f, 20f, 40f }).Within(Tolerance),
                "Symmetric: three positions from the middle outward, the pan of the first half mirrored.");
            Assert.That(Pans(5, spread, AlpsOrderMode.Reverse, true), Is.EqualTo(new[] { 0f, -20f, 40f, 20f, 0f }).Within(Tolerance),
                "Reverse symmetric: from the edges inward.");
            Assert.That(Pans(6, spread, groupSize: 2), Is.EqualTo(new[] { 0f, 0f, 20f, 20f, 40f, 40f }).Within(Tolerance),
                "Groups of two neighbours count as one position.");
            Assert.That(Pans(4, AlpsSpreadValue.OddEven(10f, -10f)), Is.EqualTo(new[] { 10f, -10f, 10f, -10f }).Within(Tolerance),
                "Odd and even positions take turns.");

            var sequence = AlpsTestShows.Sequence();
            var note = AlpsTestShows.Brightness(sequence, 100f, 0f, 10f);
            note.lag = 1f;
            note.order = AlpsOrderMode.Reverse;
            var lagged = Gpu(sequence, 3);
            CollectionAssert.AreEqual(new[] { 2 }, Lit(lagged, 0.5f), "A lag counts in the order: the last fixture first.");
            CollectionAssert.AreEqual(new[] { 1, 2 }, Lit(lagged, 1.5f));
        }

        // --- Colour, gobo and laser ------------------------------------------------------------

        [Test]
        public void Gradients_AreWalkedOnceOverANoteOrAHit()
        {
            var sequence = AlpsTestShows.Sequence();
            var note = AlpsTestShows.Note(sequence, AlpsEffectKind.Color, 0f, 4f);
            note.effect.colors = new List<AlpsColorStop> { Gradient(Color.red, Color.blue) };
            note.lag = 1f;
            var gpu = Gpu(sequence, 2);
            AssertColour(Color.red, Colour(gpu, 1f, 1), "The second fixture is at the start of the note a beat late.");
            AssertColour(new Color(0.5f, 0f, 0.5f), Colour(gpu, 2f, 0), "Halfway through the note.");
            AssertColour(new Color(0.25f, 0f, 0.75f), Colour(gpu, 3f, 0), "Three quarters through.");
            AssertColour(new Color(0.5f, 0f, 0.5f), Colour(gpu, 3f, 1), "Halfway for the fixture a beat late.");

            sequence = AlpsTestShows.Sequence();
            note = AlpsTestShows.Note(sequence, AlpsEffectKind.Color, 0f, 8f);
            note.effect.colors = new List<AlpsColorStop> { Gradient(Color.red, Color.blue) };
            note.repeat = 2f;
            note.hit = 1f;
            gpu = Gpu(sequence, 1);
            AssertColour(new Color(0.5f, 0f, 0.5f), Colour(gpu, 2.5f), "Halfway through the second hit.");
            AssertColour(Color.blue, Colour(gpu, 1.5f), "A rest holds the end of its hit.");
        }

        [Test]
        public void ColorOffset_MovesFlowingColoursOnPerOrderPosition()
        {
            AlpsGpuShow Offset(float offset)
            {
                var s = AlpsTestShows.Sequence();
                for (var i = 0; i < 2; i++)
                {
                    var n = AlpsTestShows.Note(s, AlpsEffectKind.Color, i * 2f, 2f);
                    n.effect.colors = new List<AlpsColorStop> { new AlpsColorStop(Color.red), new AlpsColorStop(Color.green), new AlpsColorStop(Color.blue) };
                    n.effect.colorOffset = offset;
                }

                return Gpu(s, 3);
            }

            var whole = Offset(1f);
            AssertColour(Color.red, Colour(whole, 1f, 0), "The first note's first entry.");
            AssertColour(Color.green, Colour(whole, 1f, 1), "One entry on.");
            AssertColour(Color.blue, Colour(whole, 1f, 2), "Two entries on.");
            AssertColour(Color.green, Colour(whole, 3f, 0), "The next note flows on to the next entry.");
            AssertColour(Color.red, Colour(whole, 3f, 2), "Round past the last entry.");

            var half = Offset(0.5f);
            AssertColour(new Color(0.5f, 0.5f, 0f), Colour(half, 1f, 1), "Half an entry on mixes red and green.");
            AssertColour(Color.green, Colour(half, 1f, 2));

            var back = Offset(-1f);
            AssertColour(Color.blue, Colour(back, 1f, 1), "A negative offset goes back an entry.");
            AssertColour(Color.green, Colour(back, 1f, 2));
        }

        [Test]
        public void Gobos_FlowPerHitAndTurnInBeats()
        {
            var sequence = AlpsTestShows.Sequence();
            var note = AlpsTestShows.Note(sequence, AlpsEffectKind.Gobo, 0f, 4f);
            note.effect.gobos = new List<AlpsGoboStop> { new AlpsGoboStop(3), new AlpsGoboStop(5) };
            note.effect.goboRotationBeats = 4f;
            note.effect.goboFixtureStaggerDegrees = 10f;
            note.repeat = 1f;
            note.lag = 0.5f;
            note.fadeIn = 1f;
            var gpu = Gpu(sequence, 2);

            Assert.AreEqual(3f, At(gpu, 0.1f, 0, AlpsShowLayout.FrameGobo), "A gobo switches at once: it has no fade.");
            Assert.AreEqual(AlpsShowLayout.GoboOff, At(gpu, 0.2f, 1, AlpsShowLayout.FrameGobo), "The lag has not reached the second fixture yet.");
            Assert.AreEqual(5f, At(gpu, 1.2f, 0, AlpsShowLayout.FrameGobo), "The second hit, the second gobo.");
            Assert.AreEqual(3f, At(gpu, 1.2f, 1, AlpsShowLayout.FrameGobo), "Half a beat behind, still on the first.");
            Assert.AreEqual(108f, At(gpu, 1.2f, 0, AlpsShowLayout.FrameGoboRotation), 0.02f, "A turn every 4 beats: 1.2 beats in is 108 degrees.");
            Assert.AreEqual(73f, At(gpu, 1.2f, 1, AlpsShowLayout.FrameGoboRotation), 0.02f, "0.7 beats in, plus the stagger of 10 degrees.");
        }

        [Test]
        public void Laser_SpreadsItsShapeAndSpinsTheOtherWayWhenMirrored()
        {
            var sequence = AlpsTestShows.Sequence();
            var first = AlpsTestShows.Note(sequence, AlpsEffectKind.Laser, 0f, 4f);
            first.effect.laserFlatness = AlpsSpreadValue.Spread(0f, 100f);
            first.effect.laserBeams = new AlpsSpreadValue(8f);
            first.effect.laserThickness = new AlpsSpreadValue(60f);
            first.effect.laserSpinBeats = 4f;
            var second = AlpsTestShows.Note(sequence, AlpsEffectKind.Laser, 4f, 4f);
            second.effect.laserFlatness = new AlpsSpreadValue(100f);
            second.fadeIn = 2f;
            var gpu = Gpu(sequence, 3);
            Assert.That(Enumerable.Range(0, 3).Select(f => At(gpu, 1f, f, AlpsShowLayout.FrameLaserFlatness)), Is.EqualTo(new[] { 0f, 50f, 100f }).Within(Tolerance));
            Assert.AreEqual(8f, At(gpu, 1f, 1, AlpsShowLayout.FrameLaserBeams), Tolerance);
            Assert.AreEqual(60f, At(gpu, 1f, 1, AlpsShowLayout.FrameLaserThickness), Tolerance);
            Assert.AreEqual(90f, At(gpu, 1f, 1, AlpsShowLayout.FrameLaserSpin), 0.02f, "Once round every 4 beats.");
            Assert.That(Enumerable.Range(0, 3).Select(f => At(gpu, 5f, f, AlpsShowLayout.FrameLaserFlatness)), Is.EqualTo(new[] { 50f, 75f, 100f }).Within(Tolerance),
                "The next note fades its shape in from the one it meets.");

            sequence = AlpsTestShows.Sequence();
            var mirrored = AlpsTestShows.Note(sequence, AlpsEffectKind.Laser, 0f, 4f);
            mirrored.effect.laserSpinBeats = 4f;
            mirrored.symmetric = true;
            gpu = Gpu(sequence, 2);
            Assert.AreEqual(270f, At(gpu, 1f, 0, AlpsShowLayout.FrameLaserSpin), 0.02f, "The mirrored half goes round the other way.");
            Assert.AreEqual(90f, At(gpu, 1f, 1, AlpsShowLayout.FrameLaserSpin), 0.02f);
        }

        // --- Late in a long show ---------------------------------------------------------------

        [Test]
        public void LateInALongShow_TheRulesStillHold()
        {
            // 8000 beats in, a float beat steps by about 1/2000 of a beat, more than the
            // evaluator's tolerance, while the show still starts at beat 0.
            var sequence = AlpsTestShows.Sequence();
            var first = sequence.AddTrack();
            var late = sequence.AddTrack();
            AlpsTestShows.Brightness(sequence, 0f, 0f, 1f, first);
            var hits = AlpsTestShows.Brightness(sequence, 100f, 8000f, 8f, late);
            hits.repeat = 2f;
            hits.hit = 1f;
            hits.lag = 0.5f;
            AlpsTestShows.Move(sequence, 40f, 0f, 8000f, 4f, late).fadeIn = 1f;
            var front = AlpsTestShows.Note(sequence, AlpsEffectKind.Color, 8000f, 2.5f, late);
            front.effect.colors = new List<AlpsColorStop> { new AlpsColorStop(Color.red), new AlpsColorStop(Color.blue) };
            front.repeat = 1f;
            var back = sequence.AddNoteCopy(front);
            back.start = 8002.5f;
            back.length = 3.5f;
            back.clipIn = 0.5f;
            var gpu = Gpu(sequence, 2);

            CollectionAssert.AreEqual(new[] { 0 }, Lit(gpu, 8000.25f), "The second fixture has not reached its first hit.");
            CollectionAssert.AreEqual(new[] { 1 }, Lit(gpu, 8001.25f), "The first rests.");
            CollectionAssert.AreEqual(new[] { 0, 1 }, Lit(gpu, 8002.75f), "Both in their second hit.");
            CollectionAssert.AreEqual(new[] { 1 }, Lit(gpu, 8003.25f));
            Assert.AreEqual(20f, Pan(gpu, 8000.5f), 0.1f, "Halfway through the fade in.");
            Assert.AreEqual(40f, Pan(gpu, 8001.5f), Tolerance);
            AssertColour(Color.red, Colour(gpu, 8002.75f), "The third hit goes on into the back of the split.");
            AssertColour(Color.blue, Colour(gpu, 8003.25f), "The fourth takes the next colour.");
        }

        // --- The compiled arrays ---------------------------------------------------------------

        [Test]
        public void Compile_WritesTheNoteRowsTheEvaluatorReads()
        {
            var sequence = AlpsTestShows.Sequence();
            var move = AlpsTestShows.Move(sequence, 0f, 0f, 1f, 2f);
            move.effect.pan = AlpsSpreadValue.Spread(0f, 40f);
            move.fadeIn = 3f;
            var hits = AlpsTestShows.Brightness(sequence, 100f, 0f, 5f);
            hits.repeat = 2f;
            hits.hit = 3f;
            hits.fadeIn = 4f;
            AlpsTestShows.Brightness(sequence, 100f, 5f, 2f);
            var back = AlpsTestShows.Brightness(sequence, 100f, 7.5f, 1f);
            back.repeat = 1f;
            back.clipIn = 0.25f;
            var show = AlpsTestShows.Compile(sequence, 5);
            Assert.AreEqual(4, show.NoteCount);
            Assert.AreEqual(4, show.EffectCount, "One effect row per note.");

            float Note(int row, int field) => show.notes[row * AlpsShowLayout.NoteStride + field];

            // Row 0 is the move, the brightness notes follow in the order of their lane.
            Assert.AreEqual(AlpsShowLayout.KindMove, Note(0, AlpsShowLayout.NoteKind));
            Assert.AreEqual(1f, Note(0, AlpsShowLayout.NoteStart));
            Assert.AreEqual(3f, Note(0, AlpsShowLayout.NoteEnd));
            Assert.AreEqual(2f, Note(0, AlpsShowLayout.NoteFadeIn), "A fade is cut to its note.");
            Assert.AreEqual(2f, Note(0, AlpsShowLayout.NoteHit), "A note that does not repeat is one hit.");
            Assert.AreEqual(1f, Note(0, AlpsShowLayout.NotePose));
            Assert.AreEqual(5f, Note(0, AlpsShowLayout.NotePositionCount));
            var effect = (int)Note(0, AlpsShowLayout.NoteEffect) * AlpsShowLayout.EffectStride;
            Assert.AreEqual((int)AlpsSpreadMode.Spread, show.effects[effect + AlpsShowLayout.MovePan + AlpsShowLayout.ValueMode]);
            Assert.AreEqual(0f, show.effects[effect + AlpsShowLayout.MovePan + AlpsShowLayout.ValueA]);
            Assert.AreEqual(10f, show.effects[effect + AlpsShowLayout.MovePan + AlpsShowLayout.ValueB], "The step from one of five positions to the next.");
            var positions = (int)Note(0, AlpsShowLayout.NotePositions);
            for (var f = 0; f < 5; f++)
            {
                Assert.AreEqual(f, show.positions[positions + f * 2], $"Fixture {f}'s order position.");
                Assert.AreEqual(0, show.positions[positions + f * 2 + 1], "Not mirrored.");
            }

            Assert.AreEqual(2f, Note(1, AlpsShowLayout.NoteRepeat));
            Assert.AreEqual(3f, Note(1, AlpsShowLayout.NoteHit));
            Assert.AreEqual(3f, Note(1, AlpsShowLayout.NoteFadeIn), "A fade is cut to its hit.");
            Assert.AreEqual(0f, Note(1, AlpsShowLayout.NoteFirstHit));
            Assert.AreEqual(1f, Note(1, AlpsShowLayout.NoteSource));
            Assert.AreEqual(0f, Note(1, AlpsShowLayout.NoteOrd));
            Assert.AreEqual(-1f, Note(1, AlpsShowLayout.NotePrev));
            Assert.AreEqual(1f, Note(1, AlpsShowLayout.NoteHasReturn), "Brightness on with a fade has a return level.");

            Assert.AreEqual(3f, Note(2, AlpsShowLayout.NoteOrd), "After the three hits at 0, 2 and 4.");
            Assert.AreEqual(1f, Note(2, AlpsShowLayout.NotePrev));
            Assert.AreEqual(1f, Note(2, AlpsShowLayout.NotePrevAbuts), "It starts where the note before ends.");
            Assert.AreEqual(0f, Note(2, AlpsShowLayout.NoteHasReturn));

            Assert.AreEqual(4f, Note(3, AlpsShowLayout.NoteOrd));
            Assert.AreEqual(2f, Note(3, AlpsShowLayout.NotePrev));
            Assert.AreEqual(0f, Note(3, AlpsShowLayout.NotePrevAbuts), "Half a beat after the note before.");
            Assert.AreEqual(0f, Note(3, AlpsShowLayout.NoteSource), "A clip in: no first hit of its own.");
            Assert.AreEqual(8.25f, Note(3, AlpsShowLayout.NoteFirstHit), "Its next hit starts three quarters of a beat in.");
            Assert.AreEqual(7.25f, Note(3, AlpsShowLayout.NoteOrigin), "Its rhythm counts from a quarter beat before its start.");

            // The time index: beat buckets from the first note's start, each listing by kind the
            // notes over it and the moves that left a head where it is.
            Assert.AreEqual(0f, show.bucketOrigin);
            Assert.AreEqual(1f, show.bucketBeats);
            Assert.AreEqual(9, show.BucketCount, "Up to beat 8.5.");
            int[] Listed(int bucket, int kind)
            {
                var from = show.bucketStart[bucket * AlpsShowLayout.KindCount + kind];
                var to = show.bucketStart[bucket * AlpsShowLayout.KindCount + kind + 1];
                return show.bucketNotes.Skip(from).Take(to - from).ToArray();
            }

            CollectionAssert.AreEqual(new[] { 0 }, Listed(4, AlpsShowLayout.KindMove), "The move that ended at 3 holds the heads.");
            CollectionAssert.AreEqual(new[] { 1, 2 }, Listed(4, AlpsShowLayout.KindBrightness));
            CollectionAssert.AreEqual(new[] { 2, 3 }, Listed(7, AlpsShowLayout.KindBrightness));

            // A group's rounds are rows of their own that share the note's effect row.
            sequence = AlpsTestShows.Sequence();
            var group = sequence.AddGroup(0f, 2f, 6f);
            AlpsTestShows.Brightness(sequence, 100f, 0f, 1f).group = group.id;
            show = AlpsTestShows.Compile(sequence, 1);
            Assert.AreEqual(3, show.NoteCount, "The note and two copies.");
            Assert.AreEqual(1, show.EffectCount);
            for (var row = 0; row < 3; row++)
            {
                Assert.AreEqual(row * 2f, Note(row, AlpsShowLayout.NoteStart));
                Assert.AreEqual(row, Note(row, AlpsShowLayout.NoteOrd));
                Assert.AreEqual(0f, Note(row, AlpsShowLayout.NoteEffect));
            }
        }
    }
}
