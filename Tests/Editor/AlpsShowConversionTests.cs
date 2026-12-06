using System.Collections.Generic;
using System.Linq;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Converting a show of lighting tracks into one sequence: each mapping from the old phase,
    /// values and palettes to a note on a small clip, the report, layers and targets, Clip In,
    /// and putting a converted show into a Timeline through its director with undo. The new
    /// evaluator is written elsewhere, so these check the converted data, not how it plays.
    /// All clips run at 120 BPM, where a second is two beats.
    /// </summary>
    public class AlpsShowConversionTests
    {
        private const float Tolerance = 1e-3f;

        private readonly List<Object> _created = new List<Object>();
        private AlpsLanguage _language;

        [SetUp]
        public void OpenScene()
        {
            _language = AlpsStrings.Language;
            AlpsStrings.Language = AlpsLanguage.English;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [TearDown]
        public void CloseScene()
        {
            AlpsStrings.Language = _language;
            foreach (var created in _created)
            {
                if (created != null)
                {
                    Object.DestroyImmediate(created);
                }
            }

            _created.Clear();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        // --- Building old shows ---

        private TimelineAsset NewTimeline()
        {
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            _created.Add(timeline);
            return timeline;
        }

        private static AlpsContainer Container(int fixtures, string name = "Stage")
        {
            var containerObject = AlpsCreateMenu.CreateContainer(null);
            containerObject.name = name;
            for (var i = 0; i < fixtures; i++)
            {
                AlpsCreateMenu.CreateFixture(AlpsCreateMenu.ParLight, containerObject);
            }

            return containerObject.GetComponent<AlpsContainer>();
        }

        private static PlayableDirector Director(TimelineAsset timeline)
        {
            var director = new GameObject("Director").AddComponent<PlayableDirector>();
            director.playableAsset = timeline;
            return director;
        }

        private static AlpsLightingTrack Track(TimelineAsset timeline, string name = "Wash", TrackAsset parent = null)
        {
            var track = timeline.CreateTrack<AlpsLightingTrack>(parent, name);
            track.bpm = 120f;
            return track;
        }

        private static AlpsClipEffectSet Clip(AlpsLightingTrack track, double start, double duration, out TimelineClip clip, string name = "Chorus")
        {
            clip = track.CreateClip<AlpsLightingClip>();
            clip.start = start;
            clip.duration = duration;
            clip.displayName = name;
            var asset = (AlpsLightingClip)clip.asset;
            asset.data = new AlpsClipEffectSet();
            return asset.data;
        }

        private static AlpsClipEffectSet Clip(AlpsLightingTrack track, double start, double duration)
        {
            return Clip(track, start, duration, out _);
        }

        /// <summary>A Timeline with one lighting track over <paramref name="fixtures"/> pars and one clip of four seconds (eight beats).</summary>
        private AlpsClipEffectSet OneClip(out TimelineAsset timeline, out PlayableDirector director, int fixtures = 4)
        {
            timeline = NewTimeline();
            director = Director(timeline);
            var track = Track(timeline);
            director.SetGenericBinding(track, Container(fixtures));
            return Clip(track, 0.0, 4.0);
        }

        private static AlpsEffect Add(AlpsClipEffectSet set, AlpsEffectKind kind)
        {
            return set.Add(kind);
        }

        private static AlpsShowConversionResult Convert(TimelineAsset timeline, PlayableDirector director)
        {
            return AlpsShowConversion.Convert(timeline, director);
        }

        private static List<AlpsNote> NotesOf(AlpsShowConversionResult result, AlpsEffectKind kind)
        {
            return result.Sequence.notes.Where(note => note.kind == kind).OrderBy(note => note.start).ToList();
        }

        private static AlpsNote Only(AlpsShowConversionResult result, AlpsEffectKind kind)
        {
            var notes = NotesOf(result, kind);
            Assert.AreEqual(1, notes.Count, $"One {kind} note.");
            return notes[0];
        }

        private static bool Reports(AlpsShowConversionResult result, string key)
        {
            return result.Entries.Any(entry => entry.Key == key);
        }

        private static void AssertReports(AlpsShowConversionResult result, string key, AlpsConversionSeverity severity)
        {
            var entry = result.Entries.FirstOrDefault(each => each.Key == key);
            Assert.NotNull(entry, $"Reports {key}. It reported: {string.Join(", ", result.Entries.Select(each => each.Key))}");
            Assert.AreEqual(severity, entry.Severity, key);
            Assert.IsFalse(string.IsNullOrEmpty(entry.Message), key);
            Assert.AreNotEqual(key, entry.Message, $"{key} has a string.");
        }

        private static void Ranged(AlpsAnimatableValue value, float low, float high)
        {
            value.isRange = true;
            value.range = new Vector2(low, high);
        }

        // --- Positions and plain values ---

        [Test]
        public void PositionsAndLengths_GoFromSecondsToBeats()
        {
            var timeline = NewTimeline();
            var director = Director(timeline);
            var track = Track(timeline);
            director.SetGenericBinding(track, Container(4));
            var set = Clip(track, 2.0, 4.0);
            Add(set, AlpsEffectKind.Brightness).brightness.value = 80f;

            var result = Convert(timeline, director);

            Assert.AreEqual(120f, result.Sequence.bpm);
            Assert.AreEqual(0f, result.Sequence.firstBeatSeconds);
            var note = Only(result, AlpsEffectKind.Brightness);
            Assert.AreEqual(4f, note.start, Tolerance);
            Assert.AreEqual(8f, note.length, Tolerance);
            Assert.AreEqual(AlpsBrightnessMotion.On, note.effect.brightnessMotion);
            Assert.AreEqual(AlpsSpreadMode.Same, note.effect.level.mode);
            Assert.AreEqual(80f, note.effect.level.value, Tolerance);
            Assert.IsFalse(note.Repeats, "A plain value does not move with the phase.");
            Assert.AreEqual(0f, note.lag, "Nor does it lag.");
            CollectionAssert.IsEmpty(result.Entries, "A plain brightness carries over whole.");
        }

        [Test]
        public void PlainAndSpreadValues_StayFixed()
        {
            var set = OneClip(out var timeline, out var director);
            var move = Add(set, AlpsEffectKind.Move);
            move.pan.hasSpread = true;
            move.pan.spreadRange = new Vector2(-30f, 30f);
            move.tilt.value = 40f;

            var note = Only(Convert(timeline, director), AlpsEffectKind.Move);

            Assert.AreEqual(AlpsMoveMotion.Fixed, note.effect.moveMotion);
            Assert.AreEqual(AlpsSpreadMode.Spread, note.effect.pan.mode);
            Assert.AreEqual(-30f, note.effect.pan.first, Tolerance);
            Assert.AreEqual(30f, note.effect.pan.second, Tolerance);
            Assert.AreEqual(AlpsSpreadMode.Same, note.effect.tilt.mode);
            Assert.AreEqual(40f, note.effect.tilt.value, Tolerance);
        }

        // --- The shared phase ---

        [Test]
        public void AWave_BecomesARepeatWithFadesAndLag()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.beatsPerCycle = 2f;
            set.phase.SetShares(0.25f, 0.25f, 0.25f);
            set.phase.spread = 1f;
            Ranged(Add(set, AlpsEffectKind.Brightness).brightness, 0f, 100f);

            var result = Convert(timeline, director);
            var note = Only(result, AlpsEffectKind.Brightness);

            Assert.AreEqual(2f, note.repeat, Tolerance, "The cycle is the interval.");
            Assert.AreEqual(0.5f, note.fadeIn, Tolerance, "The rise is the fade in.");
            Assert.AreEqual(0.5f, note.fadeOut, Tolerance, "The fall is the fade out.");
            Assert.AreEqual(1.5f, note.hit, Tolerance, "Rise, high hold and fall are the hit; the low hold rests.");
            Assert.AreEqual(0.5f, note.lag, Tolerance, "A delay of one cycle over four fixtures is half a beat between neighbours.");
            Assert.AreEqual(100f, note.effect.level.value, Tolerance);
            Assert.AreEqual(0f, note.effect.returnLevel.value, Tolerance);
            Assert.AreEqual(AlpsFadeShape.Sine, note.shape);
            Assert.AreEqual(2f, note.clipIn, Tolerance, "The rhythm goes on from before the note, as the cycles before an old clip counted.");
            Assert.AreEqual(0f, note.FirstHit, Tolerance, "Its first hit still starts with it.");
            Assert.IsFalse(Reports(result, "convert.ease"), "InOutSine is the sine fade.");
        }

        [Test]
        public void AnInvertedWave_SwapsTheValueAndWhatItReturnsTo()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.inverse = true;
            Ranged(Add(set, AlpsEffectKind.Cone).coneWidth, 10f, 30f);

            var result = Convert(timeline, director);
            var note = Only(result, AlpsEffectKind.Cone);

            Assert.AreEqual(AlpsConeMotion.Sway, note.effect.coneMotion);
            Assert.AreEqual(10f, note.effect.width.value, Tolerance, "Inverted, the wave went to the low end.");
            Assert.AreEqual(30f, note.effect.returnWidth.value, Tolerance, "And rested on the high end.");
            AssertReports(result, "convert.cone.length", AlpsConversionSeverity.Dropped);
        }

        [Test]
        public void AWaveLongerThanItsCycle_IsAHitLongerThanItsInterval()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.SetShares(1f, 0.5f, 1f);
            Ranged(Add(set, AlpsEffectKind.Brightness).brightness, 0f, 100f);

            var note = Only(Convert(timeline, director), AlpsEffectKind.Brightness);

            Assert.AreEqual(2f, note.repeat, Tolerance);
            Assert.AreEqual(5f, note.hit, Tolerance, "Two and a half cycles.");
            Assert.AreEqual(2f, note.fadeIn, Tolerance);
            Assert.AreEqual(2f, note.fadeOut, Tolerance);
        }

        [Test]
        public void ARestingLevel_KeepsAHairOfFade()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.SetShares(0f, 0.5f, 0f);
            Ranged(Add(set, AlpsEffectKind.Brightness).brightness, 20f, 100f);

            var note = Only(Convert(timeline, director), AlpsEffectKind.Brightness);

            Assert.AreEqual(1f, note.hit, Tolerance, "Half a cycle on.");
            Assert.AreEqual(100f, note.effect.level.value, Tolerance);
            Assert.AreEqual(20f, note.effect.returnLevel.value, Tolerance);
            Assert.Greater(note.fadeIn + note.fadeOut, 0f, "A note keeps its return level only while it has a fade.");
            Assert.LessOrEqual(note.fadeIn, AlpsShowConversion.HairFade + 1e-6f);
        }

        [Test]
        public void PerCycleTiming_AlternatesTheEndsEveryCycle()
        {
            var set = OneClip(out var timeline, out var director);
            var cone = Add(set, AlpsEffectKind.Cone);
            Ranged(cone.coneWidth, 8f, 30f);
            cone.coneWidth.timing = AlpsTimingMode.PerCycle;

            var note = Only(Convert(timeline, director), AlpsEffectKind.Cone);

            Assert.AreEqual(4f, note.repeat, Tolerance, "Two cycles: one on each end.");
            Assert.AreEqual(2f, note.hit, Tolerance);
            Assert.AreEqual(0f, note.fadeIn, Tolerance);
            Assert.AreEqual(8f, note.effect.width.value, Tolerance, "Even cycles, the hits, stood on the low end.");
            Assert.AreEqual(30f, note.effect.returnWidth.value, Tolerance, "Odd ones on the high end.");
        }

        [Test]
        public void AnInOut_IsOneNoteWithFadesAndLag_FollowedByWhatItReturnsTo()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.mode = AlpsPhaseMode.InOut;
            set.phase.inBeats = 1f;
            set.phase.outBeats = 2f;
            set.phase.SetSpreadBeats(0.5f);
            Ranged(Add(set, AlpsEffectKind.Brightness).brightness, 0f, 100f);

            var result = Convert(timeline, director);
            var notes = NotesOf(result, AlpsEffectKind.Brightness);

            Assert.AreEqual(2, notes.Count, "The in / out and the level it goes back to.");
            var main = notes[0];
            Assert.IsFalse(main.Repeats);
            Assert.AreEqual(1f, main.fadeIn, Tolerance);
            Assert.AreEqual(2f, main.fadeOut, Tolerance);
            Assert.AreEqual(0.5f, main.lag, Tolerance);
            Assert.AreEqual(6.5f, main.length, Tolerance, "The first fixture finished three delays before the clip's end.");
            Assert.AreEqual(100f, main.effect.level.value, Tolerance);
            var tail = notes[1];
            Assert.AreEqual(6.5f, tail.start, Tolerance);
            Assert.AreEqual(1.5f, tail.length, Tolerance);
            Assert.AreEqual(0.5f, tail.lag, Tolerance, "Each fixture keeps fading out until it reaches it.");
            Assert.AreEqual(0f, tail.effect.level.value, Tolerance);
            Assert.AreEqual(0f, tail.fadeIn + tail.fadeOut, Tolerance);
        }

        [Test]
        public void ANegativeDelay_ReversesTheOrder()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.spread = -1f;
            var brightness = Add(set, AlpsEffectKind.Brightness).brightness;
            brightness.isRange = true;
            brightness.hasSpread = true;
            brightness.spreadRange = new Vector2(0f, 0f);
            brightness.spreadRangeEnd = new Vector2(100f, 50f);

            var note = Only(Convert(timeline, director), AlpsEffectKind.Brightness);

            Assert.AreEqual(AlpsOrderMode.Reverse, note.order);
            Assert.AreEqual(0.5f, note.lag, Tolerance);
            Assert.AreEqual(AlpsSpreadMode.Spread, note.effect.level.mode);
            Assert.AreEqual(50f, note.effect.level.first, Tolerance, "The first position of the reversed order was the last one.");
            Assert.AreEqual(100f, note.effect.level.second, Tolerance);
            Assert.AreEqual(1.5f, note.clipIn, Tolerance, "The last position ran three delays early, so the hits come that much sooner.");
        }

        [Test]
        public void ARandomWander_BecomesTheRandomMotion()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.mode = AlpsPhaseMode.Random;
            Ranged(Add(set, AlpsEffectKind.Move).pan, -60f, 60f);

            var result = Convert(timeline, director);
            var note = Only(result, AlpsEffectKind.Move);

            Assert.AreEqual(AlpsMoveMotion.Random, note.effect.moveMotion);
            Assert.AreEqual(0f, note.effect.pan.value, Tolerance);
            Assert.AreEqual(60f, note.effect.randomPan, Tolerance);
            Assert.AreEqual(0f, note.effect.randomTilt, Tolerance);
            Assert.AreEqual(1f, note.repeat, Tolerance, "The wander changed twice a cycle.");
            Assert.AreEqual(1f, note.fadeIn, Tolerance, "And it travels the whole way.");
            AssertReports(result, "convert.random.noise", AlpsConversionSeverity.Approximated);
        }

        [Test]
        public void AnInAlone_HoldsTheEndItRisesTo_AfterItsNoteToo()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.mode = AlpsPhaseMode.InOut;
            set.phase.inOutMode = AlpsInOutMode.InOnly;
            set.phase.inBeats = 6f;
            var move = Add(set, AlpsEffectKind.Move);
            Ranged(move.tilt, 0f, 62f);
            move.pan.hasSpread = true;
            move.pan.isRange = true;
            move.pan.spreadRange = new Vector2(0f, -30f);
            move.pan.spreadRangeEnd = new Vector2(0f, -62f);
            var cone = Add(set, AlpsEffectKind.Cone);
            Ranged(cone.coneWidth, 14f, 4f);

            var result = Convert(timeline, director);
            var head = Only(result, AlpsEffectKind.Move);
            var beam = Only(result, AlpsEffectKind.Cone);

            // A swing or a sway would be back on its other value once the note is over, where
            // the next note fades in from and a head is held.
            Assert.AreEqual(AlpsMoveMotion.Fixed, head.effect.moveMotion, "The head stays where the in took it.");
            Assert.AreEqual(62f, head.effect.tilt.value, Tolerance);
            Assert.AreEqual(AlpsSpreadMode.Spread, head.effect.pan.mode);
            Assert.AreEqual(0f, head.effect.pan.first, Tolerance);
            Assert.AreEqual(-62f, head.effect.pan.second, Tolerance, "Each fixture's own end, which a swing could only average.");
            Assert.AreEqual(6f, head.fadeIn, Tolerance, "It comes in from what was before over the in.");
            Assert.AreEqual(0f, head.fadeOut, Tolerance);
            Assert.AreEqual(AlpsConeMotion.Fixed, beam.effect.coneMotion);
            Assert.AreEqual(4f, beam.effect.width.value, Tolerance);
            Assert.AreEqual(6f, beam.fadeIn, Tolerance);
            AssertReports(result, "convert.inOut.fromBefore", AlpsConversionSeverity.Approximated);

            set.phase.inverse = true;
            head = Only(Convert(timeline, director), AlpsEffectKind.Move);
            Assert.AreEqual(0f, head.effect.tilt.value, Tolerance, "Inverted, the in falls to the low end and stays there.");
            Assert.AreEqual(-30f, head.effect.pan.second, Tolerance);
        }

        [Test]
        public void ARange_SwingsAroundItsMiddle()
        {
            var set = OneClip(out var timeline, out var director);
            Ranged(Add(set, AlpsEffectKind.Move).pan, -90f, 90f);

            var note = Only(Convert(timeline, director), AlpsEffectKind.Move);

            Assert.AreEqual(AlpsMoveMotion.Swing, note.effect.moveMotion);
            Assert.AreEqual(0f, note.effect.pan.value, Tolerance);
            Assert.AreEqual(90f, note.effect.panSwing.value, Tolerance);
            Assert.AreEqual(0f, note.effect.tiltSwing.value, Tolerance);
            Assert.AreEqual(2f, note.repeat, Tolerance);
            Assert.AreEqual(1f, note.fadeIn, Tolerance);
            Assert.AreEqual(1f, note.fadeOut, Tolerance);
            Assert.AreEqual(0f, note.hit, Tolerance, "Rise and fall fill the cycle.");
        }

        [Test]
        public void TheEases_BecomeAFadeShape()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.ease = AlpsEaseType.OutQuad;
            set.phase.fallEase = AlpsEaseType.OutQuad;
            Ranged(Add(set, AlpsEffectKind.Brightness).brightness, 0f, 100f);

            var result = Convert(timeline, director);

            Assert.AreEqual(AlpsFadeShape.Push, Only(result, AlpsEffectKind.Brightness).shape, "Fast then settling is a push.");
            AssertReports(result, "convert.ease", AlpsConversionSeverity.Approximated);
        }

        [Test]
        public void FireChance_IsTheRandomLightOnBrightness_AndReportedElsewhere()
        {
            var set = OneClip(out var timeline, out var director, 8);
            set.phase.fireChance = 0.25f;
            Ranged(Add(set, AlpsEffectKind.Brightness).brightness, 0f, 100f);
            Ranged(Add(set, AlpsEffectKind.Move).tilt, 0f, 40f);

            var result = Convert(timeline, director);
            var brightness = Only(result, AlpsEffectKind.Brightness);

            Assert.AreEqual(AlpsBrightnessMotion.Random, brightness.effect.brightnessMotion);
            Assert.AreEqual(2, brightness.effect.randomCount, "A quarter of eight.");
            AssertReports(result, "convert.fireChance.random", AlpsConversionSeverity.Approximated);
            var dropped = result.Entries.First(entry => entry.Key == "convert.fireChance");
            Assert.AreEqual(AlpsEffectKind.Move, dropped.Kind);
            Assert.AreEqual(AlpsConversionSeverity.Dropped, dropped.Severity);
        }

        // --- Moves ---

        [Test]
        public void ACircle_GoesRoundOncePerCycle()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.SetShares(1f, 0f, 0f);
            set.phase.ease = AlpsEaseType.Linear;
            Add(set, AlpsEffectKind.Move).moveMode = AlpsMoveMode.Circle;

            var result = Convert(timeline, director);
            var note = Only(result, AlpsEffectKind.Move);

            Assert.AreEqual(AlpsMoveMotion.Circle, note.effect.moveMotion);
            Assert.AreEqual(2f, note.repeat, Tolerance);
            Assert.AreEqual(0f, note.hit, Tolerance, "A round fills the cycle.");
            Assert.AreEqual(10f, note.effect.circleRadius, Tolerance);
            Assert.AreEqual(30f, note.effect.tilt.value, Tolerance, "The center is the circle's pan and tilt.");
            Assert.AreEqual(1, note.effect.circleDirection);
            CollectionAssert.IsEmpty(result.Entries.Where(entry => entry.Key.StartsWith("convert.circle")));
        }

        [Test]
        public void ACircleThereAndBack_IsReported()
        {
            var set = OneClip(out var timeline, out var director);
            Add(set, AlpsEffectKind.Move).moveMode = AlpsMoveMode.Circle;

            var result = Convert(timeline, director);

            Assert.AreEqual(0f, Only(result, AlpsEffectKind.Move).hit, Tolerance);
            AssertReports(result, "convert.circle.back", AlpsConversionSeverity.Approximated);
        }

        [Test]
        public void ACircleOnAnInOut_GoesRoundHoldsAndComesBack()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.mode = AlpsPhaseMode.InOut;
            set.phase.ease = AlpsEaseType.Linear;
            set.phase.fallEase = AlpsEaseType.Linear;
            set.phase.inBeats = 2f;
            set.phase.outBeats = 2f;
            Add(set, AlpsEffectKind.Move).moveMode = AlpsMoveMode.Circle;

            var result = Convert(timeline, director);
            var notes = NotesOf(result, AlpsEffectKind.Move);

            Assert.AreEqual(3, notes.Count);
            Assert.AreEqual(AlpsMoveMotion.Circle, notes[0].effect.moveMotion);
            Assert.AreEqual(2f, notes[0].length, Tolerance);
            Assert.AreEqual(1, notes[0].effect.circleDirection);
            Assert.AreEqual(AlpsMoveMotion.Fixed, notes[1].effect.moveMotion, "It holds where a round starts.");
            Assert.AreEqual(4f, notes[1].length, Tolerance);
            Assert.AreEqual(AlpsMoveMotion.Circle, notes[2].effect.moveMotion);
            Assert.AreEqual(-1, notes[2].effect.circleDirection, "And comes back round the other way.");
            AssertReports(result, "convert.circle.inOut", AlpsConversionSeverity.Approximated);
        }

        [Test]
        public void TrackingAUser_Stays()
        {
            var set = OneClip(out var timeline, out var director);
            var move = Add(set, AlpsEffectKind.Move);
            move.moveMode = AlpsMoveMode.TrackUser;
            move.trackUserName = "Alice";
            move.trackSpeed = 3f;

            var note = Only(Convert(timeline, director), AlpsEffectKind.Move);

            Assert.AreEqual(AlpsMoveMotion.Track, note.effect.moveMotion);
            Assert.AreEqual("Alice", note.effect.trackUserName);
            Assert.AreEqual(3f, note.effect.trackSpeed, Tolerance);
        }

        [Test]
        public void BlackoutOnReturn_TakesItsFadesInBeats()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.SetShares(0.25f, 0.25f, 0.5f);
            var move = Add(set, AlpsEffectKind.Move);
            Ranged(move.pan, -45f, 45f);
            move.blackoutOnReturn = true;
            move.blackoutFadeIn = 0.2f;
            move.blackoutFadeOut = 0.1f;

            var result = Convert(timeline, director);
            var note = Only(result, AlpsEffectKind.Move);

            Assert.IsTrue(note.effect.blackoutOnReturn);
            Assert.AreEqual(0.2f, note.effect.blackoutFadeIn, Tolerance, "A fifth of the one beat the way out took.");
            Assert.AreEqual(0.1f, note.effect.blackoutFadeOut, Tolerance);
            AssertReports(result, "convert.blackout.fades", AlpsConversionSeverity.Approximated);
        }

        [Test]
        public void BlackoutOnAHeadThatStands_SwingsByNothing()
        {
            var set = OneClip(out var timeline, out var director);
            Add(set, AlpsEffectKind.Move).blackoutOnReturn = true;

            var note = Only(Convert(timeline, director), AlpsEffectKind.Move);

            Assert.AreEqual(AlpsMoveMotion.Swing, note.effect.moveMotion, "Only a swing is dark on its way back.");
            Assert.AreEqual(0f, note.effect.panSwing.value, Tolerance);
            Assert.AreEqual(0f, note.effect.tiltSwing.value, Tolerance);
            Assert.IsTrue(note.effect.blackoutOnReturn);
            Assert.AreEqual(2f, note.repeat, Tolerance);
        }

        [Test]
        public void PanAheadOfTilt_IsReported_AndHalfACycleSwingsTheOtherWay()
        {
            var set = OneClip(out var timeline, out var director);
            var move = Add(set, AlpsEffectKind.Move);
            Ranged(move.pan, -40f, 40f);
            Ranged(move.tilt, 0f, 60f);

            var result = Convert(timeline, director);
            AssertReports(result, "convert.panTiltOffset", AlpsConversionSeverity.Approximated);

            move.panTiltPhaseOffsetDegrees = 180f;
            result = Convert(timeline, director);
            Assert.IsFalse(Reports(result, "convert.panTiltOffset"));
            var note = Only(result, AlpsEffectKind.Move);
            Assert.AreEqual(-40f, note.effect.panSwing.value, Tolerance);
            Assert.AreEqual(30f, note.effect.tiltSwing.value, Tolerance);
        }

        // --- Palettes ---

        [Test]
        public void AColourPerCycle_FlowsAnEntryPerHit_AndTheNextClipStartsOnItsFirst()
        {
            var timeline = NewTimeline();
            var director = Director(timeline);
            var track = Track(timeline);
            director.SetGenericBinding(track, Container(4));
            var colors = new[] { Color.red, Color.green, Color.blue };
            foreach (var start in new[] { 0.0, 4.0 })
            {
                var set = Clip(track, start, start == 0.0 ? 4.0 : 2.0);
                var color = Add(set, AlpsEffectKind.Color);
                color.colorStops = colors.Select(each => new AlpsColorStop(each)).ToList();
                color.colorPhasing.timing = AlpsTimingMode.PerCycle;
            }

            var notes = NotesOf(Convert(timeline, director), AlpsEffectKind.Color);

            Assert.AreEqual(2, notes.Count);
            Assert.AreEqual(2f, notes[0].repeat, Tolerance);
            Assert.AreEqual(AlpsColorMotion.Flow, notes[0].effect.colorMotion);
            CollectionAssert.AreEqual(colors, notes[0].effect.colors.Select(stop => stop.color));
            // The first note had four hits, so the lane is on its fifth: the second entry of three.
            Assert.AreEqual(Color.red, notes[1].effect.colors[1].color, "The second clip's first cycle was red.");
            Assert.AreEqual(Color.green, notes[1].effect.colors[2].color);
        }

        [Test]
        public void AColourSweptWithinACycle_StepsEvenly()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.SetShares(1f, 0f, 0f);
            set.phase.ease = AlpsEaseType.Linear;
            Add(set, AlpsEffectKind.Color).colorStops = new List<AlpsColorStop> { new AlpsColorStop(Color.red), new AlpsColorStop(Color.blue) };

            var note = Only(Convert(timeline, director), AlpsEffectKind.Color);

            Assert.AreEqual(1f, note.repeat, Tolerance, "Two entries a cycle.");
            Assert.AreEqual(2, note.effect.colors.Count);
            Assert.AreEqual(0f, note.fadeIn, "The old palette stepped.");
        }

        [Test]
        public void AColourThereAndBack_ListsTheWayBack()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.ease = AlpsEaseType.Linear;
            set.phase.fallEase = AlpsEaseType.Linear;
            Add(set, AlpsEffectKind.Color).colorStops = new List<AlpsColorStop>
            {
                new AlpsColorStop(Color.red), new AlpsColorStop(Color.green), new AlpsColorStop(Color.blue),
            };

            var result = Convert(timeline, director);
            var note = Only(result, AlpsEffectKind.Color);

            Assert.AreEqual(2f / 6f, note.repeat, Tolerance);
            CollectionAssert.AreEqual(new[] { Color.red, Color.green, Color.blue, Color.blue, Color.green, Color.red },
                note.effect.colors.Select(stop => stop.color));
            Assert.IsFalse(Reports(result, "convert.palette.steps"), "Six even steps are exact.");
        }

        [Test]
        public void AGradient_IsKeptAsAnEntry()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.SetShares(1f, 0f, 0f);
            set.phase.ease = AlpsEaseType.Linear;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.red, 0f), new GradientColorKey(Color.blue, 1f) }, new[] { new GradientAlphaKey(1f, 0f) });
            Add(set, AlpsEffectKind.Color).colorStops = new List<AlpsColorStop> { new AlpsColorStop { isGradient = true, gradient = gradient } };

            var result = Convert(timeline, director);
            var note = Only(result, AlpsEffectKind.Color);

            Assert.AreEqual(2f, note.repeat, Tolerance, "Walked once per cycle.");
            Assert.AreEqual(1, note.effect.colors.Count);
            Assert.IsTrue(note.effect.colors[0].isGradient);
            Assert.AreEqual(Color.blue, note.effect.colors[0].Evaluate(1f));
            Assert.IsFalse(Reports(result, "convert.palette.gradient"));
        }

        [Test]
        public void APaletteOnAnInOut_BecomesANotePerEntry()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.mode = AlpsPhaseMode.InOut;
            set.phase.ease = AlpsEaseType.Linear;
            set.phase.fallEase = AlpsEaseType.Linear;
            set.phase.inBeats = 2f;
            set.phase.outBeats = 2f;
            Add(set, AlpsEffectKind.Color).colorStops = new List<AlpsColorStop> { new AlpsColorStop(Color.red), new AlpsColorStop(Color.blue) };

            var result = Convert(timeline, director);
            var notes = NotesOf(result, AlpsEffectKind.Color);

            Assert.AreEqual(3, notes.Count, "Red, blue on the way up and while it holds, red again on the way down.");
            Assert.AreEqual(1f, notes[0].length, Tolerance);
            Assert.AreEqual(Color.blue, notes[1].effect.colors[0].color);
            Assert.AreEqual(6f, notes[1].length, Tolerance);
            Assert.AreEqual(Color.red, notes[2].effect.colors[0].color);
            AssertReports(result, "convert.palette.inOut", AlpsConversionSeverity.Approximated);
        }

        [Test]
        public void APaletteWithoutEntries_IsLeftOut()
        {
            var set = OneClip(out var timeline, out var director);
            Add(set, AlpsEffectKind.Color);

            var result = Convert(timeline, director);

            CollectionAssert.IsEmpty(NotesOf(result, AlpsEffectKind.Color));
            AssertReports(result, "convert.color.empty", AlpsConversionSeverity.Dropped);
        }

        [Test]
        public void AGobo_KeepsItsTurn()
        {
            var set = OneClip(out var timeline, out var director);
            var gobo = Add(set, AlpsEffectKind.Gobo);
            gobo.goboStops = new List<AlpsGoboStop> { new AlpsGoboStop(3) };
            gobo.goboRotationBeats = 4f;
            gobo.goboProjectionOff = true;

            var note = Only(Convert(timeline, director), AlpsEffectKind.Gobo);

            Assert.AreEqual(3, note.effect.gobos.Single().goboIndex);
            Assert.AreEqual(4f, note.effect.goboRotationBeats, Tolerance);
            Assert.IsTrue(note.effect.goboProjectionOff);
        }

        // --- The other kinds ---

        [Test]
        public void Flicker_CarriesOverAsItIs()
        {
            var set = OneClip(out var timeline, out var director);
            var flicker = Add(set, AlpsEffectKind.Flicker);
            flicker.flickerSpeed = 7f;
            flicker.flickerStrength = 0.6f;
            flicker.flickerFixtureStagger = 0.2f;

            var result = Convert(timeline, director);
            var note = Only(result, AlpsEffectKind.Flicker);

            Assert.AreEqual(7f, note.effect.flickerSpeed, Tolerance);
            Assert.AreEqual(0.6f, note.effect.flickerStrength, Tolerance);
            Assert.AreEqual(0.2f, note.effect.flickerFixtureStagger, Tolerance);
            Assert.AreEqual(8f, note.length, Tolerance);
            CollectionAssert.IsEmpty(result.Entries);
        }

        [Test]
        public void ALaserRange_HoldsItsMiddle()
        {
            var set = OneClip(out var timeline, out var director);
            var laser = Add(set, AlpsEffectKind.Laser);
            Ranged(laser.laserBeams, 4f, 16f);
            laser.laserSpinBeats = 8f;

            var result = Convert(timeline, director);
            var note = Only(result, AlpsEffectKind.Laser);

            Assert.AreEqual(10f, note.effect.laserBeams.value, Tolerance);
            Assert.AreEqual(50f, note.effect.laserFlatness.value, Tolerance);
            Assert.AreEqual(8f, note.effect.laserSpinBeats, Tolerance);
            AssertReports(result, "convert.value.range", AlpsConversionSeverity.Approximated);
        }

        [Test]
        public void ABrightnessFade_IsTheNotesFade_ButNotOnARepeat()
        {
            var set = OneClip(out var timeline, out var director);
            var brightness = Add(set, AlpsEffectKind.Brightness);
            brightness.fadeInBeats = 1f;
            brightness.fadeOutBeats = 2f;

            var note = Only(Convert(timeline, director), AlpsEffectKind.Brightness);
            Assert.AreEqual(1f, note.fadeIn, Tolerance);
            Assert.AreEqual(2f, note.fadeOut, Tolerance);

            Ranged(brightness.brightness, 0f, 100f);
            var result = Convert(timeline, director);
            Assert.IsTrue(Only(result, AlpsEffectKind.Brightness).Repeats);
            AssertReports(result, "convert.brightness.fadeRepeat", AlpsConversionSeverity.Dropped);
        }

        // --- Timeline's own clip settings ---

        [Test]
        public void TimelinesMixIn_BecomesTheFadeIn_ButCannotReachARepeat()
        {
            var timeline = NewTimeline();
            var director = Director(timeline);
            var track = Track(timeline);
            director.SetGenericBinding(track, Container(4));
            var set = Clip(track, 0.0, 4.0, out var clip);
            clip.easeInDuration = 1.0;
            Add(set, AlpsEffectKind.Brightness);
            Ranged(Add(set, AlpsEffectKind.Cone).coneWidth, 10f, 20f);
            Add(set, AlpsEffectKind.Move);

            var result = Convert(timeline, director);

            Assert.AreEqual(2f, Only(result, AlpsEffectKind.Brightness).fadeIn, Tolerance);
            Assert.AreEqual(2f, Only(result, AlpsEffectKind.Move).fadeIn, Tolerance);
            AssertReports(result, "convert.mix.in", AlpsConversionSeverity.Approximated);
            Assert.AreEqual(AlpsEffectKind.Move, result.Entries.Single(entry => entry.Key == "convert.mix.in").Kind);
            AssertReports(result, "convert.mix.inBrightness", AlpsConversionSeverity.Approximated);
            Assert.AreEqual(AlpsEffectKind.Brightness, result.Entries.Single(entry => entry.Key == "convert.mix.inBrightness").Kind,
                "Brightness says it rises from dark, not from the tracks above.");
            Assert.IsFalse(Reports(result, "convert.mix.blend"), "An ease is no blend with a clip before it.");
            Assert.AreEqual(AlpsEffectKind.Cone, result.Entries.First(entry => entry.Key == "convert.mix.inRepeat").Kind);
        }

        [Test]
        public void ClipIn_GoesOnWithTheRhythm()
        {
            var timeline = NewTimeline();
            var director = Director(timeline);
            var track = Track(timeline);
            director.SetGenericBinding(track, Container(4));
            var set = Clip(track, 2.0, 2.0, out var clip);
            clip.clipIn = 0.5;
            Ranged(Add(set, AlpsEffectKind.Brightness).brightness, 0f, 100f);

            var note = Only(Convert(timeline, director), AlpsEffectKind.Brightness);

            Assert.AreEqual(1f, note.clipIn, Tolerance, "Half a second is a beat into the rhythm.");
            Assert.AreEqual(1f, note.FirstHit, Tolerance, "Its first whole hit starts on the next cycle.");
        }

        [Test]
        public void APhaseOffset_StartsTheHitsLater()
        {
            var set = OneClip(out var timeline, out var director);
            var brightness = Add(set, AlpsEffectKind.Brightness);
            Ranged(brightness.brightness, 0f, 100f);
            brightness.phaseOffset = 0.25f;

            var result = Convert(timeline, director);
            var note = Only(result, AlpsEffectKind.Brightness);

            Assert.AreEqual(1.5f, note.clipIn, Tolerance);
            Assert.AreEqual(0.5f, note.FirstHit, Tolerance, "A quarter of a two beat cycle late.");
            AssertReports(result, "convert.phaseOffset", AlpsConversionSeverity.Approximated);
        }

        [Test]
        public void AClipOfItsOwnTempo_KeepsItsSeconds()
        {
            var set = OneClip(out var timeline, out var director);
            set.bpm = 60f;
            Ranged(Add(set, AlpsEffectKind.Brightness).brightness, 0f, 100f);

            var result = Convert(timeline, director);
            var note = Only(result, AlpsEffectKind.Brightness);

            Assert.AreEqual(8f, note.length, Tolerance, "Four seconds at the show's 120.");
            Assert.AreEqual(4f, note.repeat, Tolerance, "Two beats at 60 are four at 120.");
            AssertReports(result, "convert.clip.bpm", AlpsConversionSeverity.Approximated);
        }

        [Test]
        public void ARandomOrder_IsReported()
        {
            var set = OneClip(out var timeline, out var director);
            set.order = AlpsOrderMode.Random;
            Add(set, AlpsEffectKind.Brightness);

            var result = Convert(timeline, director);

            Assert.AreEqual(AlpsOrderMode.Normal, Only(result, AlpsEffectKind.Brightness).order);
            AssertReports(result, "convert.clip.randomOrder", AlpsConversionSeverity.Approximated);
        }

        [Test]
        public void AFollowedProfile_ConvertsWhatPlays()
        {
            var set = OneClip(out var timeline, out var director);
            Add(set, AlpsEffectKind.Brightness).brightness.value = 10f;
            var asset = (AlpsLightingClip)timeline.GetOutputTracks().First().GetClips().First().asset;
            var profile = ScriptableObject.CreateInstance<AlpsClipProfile>();
            _created.Add(profile);
            profile.data = new AlpsClipEffectSet();
            Add(profile.data, AlpsEffectKind.Brightness).brightness.value = 50f;
            asset.profile = profile;
            asset.syncProfile = true;

            var result = Convert(timeline, director);

            Assert.AreEqual(50f, Only(result, AlpsEffectKind.Brightness).effect.level.value, Tolerance);
            AssertReports(result, "convert.clip.profile", AlpsConversionSeverity.Approximated);
        }

        // --- Even and odd ---

        [Test]
        public void EvenAndOddValues_BecomeOddEven()
        {
            var set = OneClip(out var timeline, out var director);
            Add(set, AlpsEffectKind.Brightness);
            Add(set, AlpsEffectKind.Brightness);
            set.effects.Single(effect => effect.parity == AlpsParity.Even).brightness.value = 30f;
            set.effects.Single(effect => effect.parity == AlpsParity.Odd).brightness.value = 80f;

            var result = Convert(timeline, director);
            var note = Only(result, AlpsEffectKind.Brightness);

            Assert.AreEqual(AlpsSpreadMode.OddEven, note.effect.level.mode);
            Assert.AreEqual(80f, note.effect.level.first, Tolerance, "Odd positions, counted from 1, are the first value.");
            Assert.AreEqual(30f, note.effect.level.second, Tolerance);
            CollectionAssert.IsEmpty(result.Entries);
        }

        [Test]
        public void HalvesHalfACycleApart_TakeTurnsThroughTheLag()
        {
            var set = OneClip(out var timeline, out var director);
            Ranged(Add(set, AlpsEffectKind.Brightness).brightness, 0f, 100f);
            Add(set, AlpsEffectKind.Brightness);
            set.effects.Single(effect => effect.parity == AlpsParity.Even).phaseOffset = 0.5f;

            var result = Convert(timeline, director);
            var note = Only(result, AlpsEffectKind.Brightness);

            Assert.AreEqual(1f, note.lag, Tolerance, "Half the interval.");
            Assert.AreEqual(2f, note.clipIn, Tolerance, "The odd half's rhythm.");
            AssertReports(result, "convert.parity.turns", AlpsConversionSeverity.Approximated);
        }

        [Test]
        public void HalvesSweepingOppositeWays_CrossAsScissors()
        {
            var set = OneClip(out var timeline, out var director);
            var even = Add(set, AlpsEffectKind.Move);
            Ranged(even.pan, -50f, 50f);
            Ranged(even.tilt, 20f, 60f);
            var odd = Add(set, AlpsEffectKind.Move);
            odd.pan.range = new Vector2(50f, -50f);

            var result = Convert(timeline, director);
            var note = Only(result, AlpsEffectKind.Move);

            Assert.AreEqual(AlpsMoveMotion.Swing, note.effect.moveMotion);
            Assert.AreEqual(AlpsSpreadMode.Same, note.effect.pan.mode, "Both halves swing around the same middle.");
            Assert.AreEqual(0f, note.effect.pan.value, Tolerance);
            Assert.AreEqual(AlpsSpreadMode.OddEven, note.effect.panSwing.mode);
            Assert.AreEqual(-50f, note.effect.panSwing.first, Tolerance, "Odd positions, counted from 1, swing from 50 to -50.");
            Assert.AreEqual(50f, note.effect.panSwing.second, Tolerance);
            Assert.AreEqual(AlpsSpreadMode.Same, note.effect.tiltSwing.mode, "The tilt both halves share stays one amount.");
            Assert.AreEqual(20f, note.effect.tiltSwing.value, Tolerance);
            Assert.IsFalse(Reports(result, "convert.parity.dropped"), "Scissors are exact now.");
            Assert.IsFalse(Reports(result, "convert.parity.turns"));
        }

        [Test]
        public void HalvesFlowingPalettesHalfARoundApart_FlowOnePaletteWithAnOffset()
        {
            foreach (var size in new[] { 2, 4 })
            {
                var set = OneClip(out var timeline, out var director);
                var palette = new[] { Color.red, Color.green, Color.blue, Color.white }.Take(size).ToList();
                var even = Add(set, AlpsEffectKind.Color);
                even.colorStops = palette.Select(color => new AlpsColorStop(color)).ToList();
                even.colorPhasing.timing = AlpsTimingMode.PerCycle;
                var odd = Add(set, AlpsEffectKind.Color);
                odd.colorStops = palette.Select((color, i) => new AlpsColorStop(palette[(i + size / 2) % size])).ToList();

                var result = Convert(timeline, director);
                var note = Only(result, AlpsEffectKind.Color);

                Assert.AreEqual(AlpsColorMotion.Flow, note.effect.colorMotion);
                Assert.AreEqual(size / 2f, note.effect.colorOffset, Tolerance, "Each position half a round on from its neighbour.");
                Assert.AreEqual(size, note.effect.colors.Count);
                CollectionAssert.AreEquivalent(palette, note.effect.colors.Select(stop => stop.color));
                Assert.IsFalse(Reports(result, "convert.parity.dropped"), $"{size} entries swapped are exact now.");
            }
        }

        [Test]
        public void HalvesFlowingPalettesTurnedOtherwise_KeepTheEvenHalf()
        {
            var set = OneClip(out var timeline, out var director);
            var even = Add(set, AlpsEffectKind.Color);
            even.colorStops = new List<AlpsColorStop> { new AlpsColorStop(Color.red), new AlpsColorStop(Color.green), new AlpsColorStop(Color.blue) };
            even.colorPhasing.timing = AlpsTimingMode.PerCycle;
            var odd = Add(set, AlpsEffectKind.Color);
            odd.colorStops = new List<AlpsColorStop> { new AlpsColorStop(Color.green), new AlpsColorStop(Color.blue), new AlpsColorStop(Color.red) };

            var result = Convert(timeline, director);

            Assert.AreEqual(0f, Only(result, AlpsEffectKind.Color).effect.colorOffset, "A third of a round cannot alternate.");
            AssertReports(result, "convert.parity.dropped", AlpsConversionSeverity.Approximated);
        }

        [Test]
        public void HalvesThatDifferInMore_KeepTheEvenHalf()
        {
            var set = OneClip(out var timeline, out var director);
            Add(set, AlpsEffectKind.Brightness);
            Add(set, AlpsEffectKind.Brightness);
            Ranged(set.effects.Single(effect => effect.parity == AlpsParity.Odd).brightness, 0f, 100f);

            var result = Convert(timeline, director);

            Assert.IsFalse(Only(result, AlpsEffectKind.Brightness).Repeats, "The even half stood still.");
            AssertReports(result, "convert.parity.dropped", AlpsConversionSeverity.Approximated);
        }

        // --- Tracks, layers and targets ---

        [Test]
        public void Tracks_KeepTheirLayerOrderAndTargets()
        {
            var timeline = NewTimeline();
            var director = Director(timeline);
            var stage = Container(2, "Stage");
            var floor = Container(3, "Floor");
            var first = Track(timeline, "First");
            var layer = Track(timeline, "Layer", first);
            var second = Track(timeline, "Second");
            var muted = Track(timeline, "Muted");
            var unbound = Track(timeline, "Unbound");
            muted.muted = true;
            director.SetGenericBinding(first, stage);
            director.SetGenericBinding(second, floor);
            director.SetGenericBinding(muted, floor);
            foreach (var track in new[] { first, layer, second, muted, unbound })
            {
                Add(Clip(track, 0.0, 1.0, out _, track.name + " clip"), AlpsEffectKind.Brightness);
            }

            var result = Convert(timeline, director);

            Assert.AreEqual(5, result.LightingTrackCount);
            Assert.AreEqual(5, result.ClipCount);
            Assert.AreEqual(4, result.Sequence.tracks.Count, "The muted track played nothing.");
            CollectionAssert.AreEqual(new AlpsTarget[] { stage, stage, floor, null }, result.Targets,
                "A layer drives what its parent is bound to, later tracks cover earlier ones.");
            CollectionAssert.AreEqual(new[] { first, first, second, unbound }, result.Sources);
            for (var i = 0; i < 4; i++)
            {
                var notes = result.Sequence.notes.Where(note => note.track == result.Sequence.tracks[i].id).ToList();
                Assert.AreEqual(1, notes.Count);
            }

            var mutedEntry = result.Entries.Single(entry => entry.Key == "convert.track.muted");
            Assert.AreEqual("Muted", mutedEntry.TrackName);
            Assert.IsFalse(mutedEntry.IsAboutClip);
            Assert.AreEqual("Unbound", result.Entries.Single(entry => entry.Key == "convert.track.unbound").TrackName);
        }

        [Test]
        public void TheReport_SaysWhichTrackAndClip()
        {
            var timeline = NewTimeline();
            var director = Director(timeline);
            var track = Track(timeline, "Wash");
            director.SetGenericBinding(track, Container(4));
            var set = Clip(track, 8.0, 2.0, out _, "Drop");
            set.order = AlpsOrderMode.Random;
            Add(set, AlpsEffectKind.Brightness);

            var result = Convert(timeline, director);
            var entry = result.Entries.Single();

            Assert.AreEqual("Wash", entry.TrackName);
            Assert.AreEqual("Drop", entry.ClipName);
            Assert.AreEqual(16f, entry.ClipBeat, Tolerance);
            Assert.AreEqual("5.1", entry.Where, "Beat 16 is the first beat of bar 5.");
            StringAssert.Contains("Drop", result.ReportText());
        }

        // --- Into the Timeline ---

        [Test]
        public void Apply_AddsTheShowTrackAndSetsItsTargets()
        {
            var set = OneClip(out var timeline, out var director);
            Add(set, AlpsEffectKind.Brightness);
            var target = director.GetGenericBinding(timeline.GetOutputTracks().First()) as AlpsTarget;
            var second = Director(timeline);
            var otherTarget = Container(2, "Other");
            second.SetGenericBinding(timeline.GetOutputTracks().First(), otherTarget);

            var result = AlpsShowConverter.Apply(director);

            var show = AlpsShowTrack.Find(timeline);
            Assert.NotNull(show);
            Assert.AreSame(result.Sequence, show.Sequence);
            Assert.AreEqual(1, show.Sequence.notes.Count);
            Assert.AreSame(target, AlpsShowTrack.ResolveTarget(director, show.Sequence.tracks[0]));
            Assert.AreSame(otherTarget, AlpsShowTrack.ResolveTarget(second, show.Sequence.tracks[0]), "Each director keeps its own binding.");
            Assert.AreEqual(show.Sequence.DurationSeconds(), show.ShowClip.duration, 1e-6);
            Assert.AreEqual(1, AlpsShowCompiler.CollectTracks(timeline).Count, "The old track stays.");
            Assert.IsTrue(AlpsShowConverter.HasShow(director));

            Add(set, AlpsEffectKind.Flicker);
            var again = AlpsShowConverter.Apply(director);

            Assert.AreEqual(1, AlpsShowTrack.FindAll(timeline).Count, "Converting again replaces the show.");
            Assert.AreSame(again.Sequence, AlpsShowTrack.Find(timeline).Sequence);
            Assert.AreEqual(2, again.Sequence.notes.Count);
            Assert.AreSame(target, AlpsShowTrack.ResolveTarget(director, again.Sequence.tracks[0]));
        }

        [Test]
        public void Apply_IsOneUndoStep()
        {
            var set = OneClip(out var timeline, out var director);
            Add(set, AlpsEffectKind.Brightness);
            Undo.IncrementCurrentGroup();

            var result = AlpsShowConverter.Apply(director);
            var name = result.Sequence.tracks[0].target.exposedName;
            Assert.NotNull(AlpsShowTrack.Find(timeline));
            Assert.NotNull(director.GetReferenceValue(name, out _));

            Undo.PerformUndo();

            Assert.IsNull(AlpsShowTrack.Find(timeline), "The show track is gone again.");
            director.GetReferenceValue(name, out var valid);
            Assert.IsFalse(valid, "And so is its target on the director.");
            Assert.AreEqual(1, AlpsShowCompiler.CollectTracks(timeline).Count);
        }

        [Test]
        public void Apply_ConvertingAgain_KeepsTheClipItsAudioAndItsTempoMap()
        {
            var timeline = NewTimeline();
            var director = Director(timeline);
            var track = Track(timeline);
            director.SetGenericBinding(track, Container(4));
            Add(Clip(track, 2.0, 1.0), AlpsEffectKind.Brightness);
            var late = Add(Clip(track, 8.0, 2.0), AlpsEffectKind.Brightness);
            late.fadeInBeats = 1f;
            AlpsShowConverter.Apply(director);

            var show = AlpsShowTrack.Find(timeline);
            var audio = AudioClip.Create("Reference", 4410, 1, 44100, false);
            _created.Add(audio);
            var kept = show.Sequence;
            kept.referenceAudio = audio;
            kept.referenceVolume = 0.6f;
            kept.firstBeatSeconds = 0.5f;
            kept.tempoChanges.Add(new AlpsTempoChange(8f, 60f));
            kept.gridBeats = 0.5f;
            kept.pixelsPerBeat = 40f;
            show.ShowClip.start = 1.0;

            var preview = AlpsShowConverter.Preview(director);
            var result = AlpsShowConverter.Apply(director);
            var sequence = AlpsShowTrack.Find(timeline).Sequence;

            Assert.AreSame(result.Sequence, sequence);
            Assert.AreEqual(1.0, AlpsShowTrack.Find(timeline).ShowClip.start, 1e-9, "The show clip stays where it was moved.");
            Assert.AreSame(audio, sequence.referenceAudio, "The reference audio stays.");
            Assert.AreEqual(0.6f, sequence.referenceVolume, Tolerance);
            Assert.AreEqual(0.5f, sequence.firstBeatSeconds, Tolerance, "So does the first beat.");
            Assert.AreEqual(120f, sequence.bpm, Tolerance);
            Assert.AreEqual(1, sequence.tempoChanges.Count, "And the tempo change.");
            Assert.AreEqual(60f, sequence.tempoChanges[0].bpm, Tolerance);
            Assert.AreEqual(0.5f, sequence.gridBeats, Tolerance);
            Assert.AreEqual(40f, sequence.pixelsPerBeat, Tolerance);

            // Every note plays at the Timeline seconds its old clip did.
            var notes = NotesOf(result, AlpsEffectKind.Brightness);
            Assert.AreEqual(2, notes.Count);
            var clipStart = AlpsShowTrack.Find(timeline).ShowClip.start;
            double Seconds(float beat) => AlpsTempoMap.SecondsAt(sequence, beat) + clipStart;
            Assert.AreEqual(2.0, Seconds(notes[0].start), 1e-4);
            Assert.AreEqual(3.0, Seconds(notes[0].End), 1e-4);
            Assert.AreEqual(8.0, Seconds(notes[1].start), 1e-4);
            Assert.AreEqual(10.0, Seconds(notes[1].End), 1e-4);
            Assert.AreEqual(0.5f, notes[1].fadeIn, Tolerance, "Half a second, a beat at 120, is half a beat after the change to 60.");
            AssertReports(result, "convert.again.tempo", AlpsConversionSeverity.Approximated);
            CollectionAssert.AreEqual(result.Entries.Select(entry => entry.Key), preview.Entries.Select(entry => entry.Key), "The window shows what converting again does.");
        }

        [Test]
        public void Apply_ConvertingAgain_SaysWhatStartsBeforeTheClip()
        {
            var set = OneClip(out var timeline, out var director);
            Add(set, AlpsEffectKind.Brightness);
            AlpsShowConverter.Apply(director);
            AlpsShowTrack.Find(timeline).ShowClip.start = 2.0;

            var result = AlpsShowConverter.Apply(director);

            AssertReports(result, "convert.again.beforeClip", AlpsConversionSeverity.Dropped);
            Assert.IsFalse(Reports(result, "convert.again.tempo"), "The tempo map is the lighting tracks' own.");
            var note = Only(result, AlpsEffectKind.Brightness);
            Assert.AreEqual(-4f, note.start, Tolerance, "Two seconds before the clip, at 120 BPM.");
        }

        // --- Timeline blends, fades from dark and mix curves ---

        private static float[] CompiledRow(AlpsSequence sequence, AlpsEffectKind kind, int index)
        {
            var show = AlpsShowCompiler.CompileStandalone(sequence, 4);
            var stride = AlpsShowLayout.NoteStride;
            var rows = new List<float[]>();
            for (var at = 0; at + stride <= show.notes.Length; at += stride)
            {
                if ((int)show.notes[at + AlpsShowLayout.NoteKind] == (int)kind)
                {
                    rows.Add(show.notes.Skip(at).Take(stride).ToArray());
                }
            }

            return rows[index];
        }

        [Test]
        public void ABlendBetweenTwoClips_FadesFromTheEarlierNoteIntoTheLater()
        {
            foreach (var kind in new[] { AlpsEffectKind.Brightness, AlpsEffectKind.Move })
            {
                var timeline = NewTimeline();
                var director = Director(timeline);
                var track = Track(timeline);
                director.SetGenericBinding(track, Container(4));
                var first = Add(Clip(track, 0.0, 4.0), kind);
                var second = Add(Clip(track, 3.0, 5.0, out var clip, "Verse"), kind);
                clip.blendInDuration = 1.0;
                if (kind == AlpsEffectKind.Brightness)
                {
                    second.brightness.value = 50f;
                }
                else
                {
                    first.pan.value = -40f;
                    second.pan.value = 40f;
                }

                var result = Convert(timeline, director);
                var notes = NotesOf(result, kind);

                Assert.AreEqual(2, notes.Count, kind.ToString());
                Assert.AreEqual(0f, notes[0].start, Tolerance);
                Assert.AreEqual(6f, notes[0].End, Tolerance, $"{kind}: the earlier note ends where the later one starts.");
                Assert.AreEqual(6f, notes[1].start, Tolerance);
                Assert.AreEqual(2f, notes[1].fadeIn, Tolerance, "It fades in over the blend.");
                Assert.AreEqual(1f, CompiledRow(result.Sequence, kind, 1)[AlpsShowLayout.NotePrevAbuts], $"{kind}: the two meet, so the later one comes in from the earlier one.");
                AssertReports(result, "convert.mix.blend", AlpsConversionSeverity.Approximated);
                Assert.IsFalse(Reports(result, "convert.mix.in"));
            }
        }

        [Test]
        public void ABrightnessFadeIn_OnAClipThatMeetsTheOneBefore_StillComesInFromDark()
        {
            var timeline = NewTimeline();
            var director = Director(timeline);
            var track = Track(timeline);
            director.SetGenericBinding(track, Container(4));
            Add(Clip(track, 0.0, 2.0), AlpsEffectKind.Brightness);
            Add(Clip(track, 2.0, 2.0), AlpsEffectKind.Brightness).fadeInBeats = 1f;
            Add(Clip(track, 4.0, 2.0), AlpsEffectKind.Brightness);

            var result = Convert(timeline, director);
            var notes = NotesOf(result, AlpsEffectKind.Brightness);

            Assert.AreEqual(3, notes.Count);
            Assert.AreEqual(4f - AlpsShowConversion.HairGap, notes[0].End, 1e-5f, "The note before the fade ends a hair early.");
            Assert.AreEqual(4f, notes[1].start, Tolerance);
            Assert.AreEqual(8f, notes[1].End, Tolerance, "A note without a fade of its own meets the next one.");
            Assert.AreEqual(0f, CompiledRow(result.Sequence, AlpsEffectKind.Brightness, 1)[AlpsShowLayout.NotePrevAbuts], "So the fade in comes in from dark, as the clip's did.");
            Assert.AreEqual(1f, CompiledRow(result.Sequence, AlpsEffectKind.Brightness, 2)[AlpsShowLayout.NotePrevAbuts]);
        }

        [Test]
        public void TimelinesOwnMixCurves_AreReported()
        {
            var set = OneClip(out var timeline, out var director);
            Add(set, AlpsEffectKind.Brightness);
            var clip = timeline.GetOutputTracks().First().GetClips().First();
            clip.easeInDuration = 1.0;
            clip.blendInCurveMode = TimelineClip.BlendCurveMode.Manual;
            Assert.IsFalse(Reports(Convert(timeline, director), "convert.mix.curveIn"), "Timeline's own curve is the fade's shape.");

            clip.mixInCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
            AssertReports(Convert(timeline, director), "convert.mix.curveIn", AlpsConversionSeverity.Approximated);
        }

        // --- Short in / outs, overlapping waves, reversed halves and hit counts ---

        [Test]
        public void AShortInOut_RisesToWhereItsInAndOutCrossed()
        {
            var timeline = NewTimeline();
            var director = Director(timeline);
            var track = Track(timeline);
            director.SetGenericBinding(track, Container(4));
            var set = Clip(track, 0.0, 2.0);
            set.phase.mode = AlpsPhaseMode.InOut;
            set.phase.inBeats = 4f;
            set.phase.outBeats = 4f;
            set.phase.ease = AlpsEaseType.Linear;
            set.phase.fallEase = AlpsEaseType.Linear;
            Ranged(Add(set, AlpsEffectKind.Brightness).brightness, 0f, 100f);

            var result = Convert(timeline, director);
            var note = Only(result, AlpsEffectKind.Brightness);

            Assert.AreEqual(50f, note.effect.level.value, 0.5f, "Four beats in and four out over four beats crossed half way up.");
            Assert.AreEqual(2f, note.fadeIn, 0.01f, "They crossed half way through.");
            Assert.AreEqual(2f, note.fadeOut, 0.01f);
            AssertReports(result, "convert.inOut.short", AlpsConversionSeverity.Approximated);
        }

        [Test]
        public void AMoveWaveLongerThanItsCycle_SaysTheOverlapNowFades()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.SetShares(1f, 0.5f, 1f);
            Ranged(Add(set, AlpsEffectKind.Move).pan, -30f, 30f);
            Ranged(Add(set, AlpsEffectKind.Brightness).brightness, 0f, 100f);

            var result = Convert(timeline, director);

            AssertReports(result, "convert.wave.overlap", AlpsConversionSeverity.Approximated);
            Assert.IsTrue(result.Entries.Where(entry => entry.Key == "convert.wave.overlap").All(entry => entry.Kind == AlpsEffectKind.Move),
                "Brightness still shows the brightest hit under way.");
        }

        [Test]
        public void HalvesSweepingOppositeWays_WithANegativeDelay_KeepWhichWayEachSwings()
        {
            var set = OneClip(out var timeline, out var director);
            set.phase.spread = -0.5f;
            var even = Add(set, AlpsEffectKind.Move);
            Ranged(even.pan, -50f, 50f);
            Ranged(even.tilt, 20f, 60f);
            var odd = Add(set, AlpsEffectKind.Move);
            odd.pan.range = new Vector2(50f, -50f);

            var note = Only(Convert(timeline, director), AlpsEffectKind.Move);

            Assert.AreEqual(AlpsOrderMode.Reverse, note.order);
            Assert.AreEqual(AlpsSpreadMode.OddEven, note.effect.panSwing.mode);
            Assert.AreEqual(50f, note.effect.panSwing.first, Tolerance, "The first of the reversed order, old position 4, swung from -50 to 50.");
            Assert.AreEqual(-50f, note.effect.panSwing.second, Tolerance);
        }

        [Test]
        public void HalvesFlowingPalettesHalfARoundApart_WithANegativeDelay_PlayWhatEachFixturePlayed()
        {
            foreach (var spread in new[] { 0.5f, -0.5f })
            {
                foreach (var size in new[] { 2, 4 })
                {
                    var set = OneClip(out var timeline, out var director);
                    set.phase.spread = spread;
                    var palette = new[] { Color.red, Color.green, Color.blue, Color.white }.Take(size).ToList();
                    var even = Add(set, AlpsEffectKind.Color);
                    even.colorStops = palette.Select(color => new AlpsColorStop(color)).ToList();
                    even.colorPhasing.timing = AlpsTimingMode.PerCycle;
                    var odd = Add(set, AlpsEffectKind.Color);
                    odd.colorStops = palette.Select((color, i) => new AlpsColorStop(palette[(i + size / 2) % size])).ToList();
                    odd.colorPhasing.timing = AlpsTimingMode.PerCycle;

                    var result = Convert(timeline, director);
                    var note = Only(result, AlpsEffectKind.Color);
                    Assert.IsFalse(Reports(result, "convert.parity.dropped"), $"spread {spread}, {size} entries: one palette with an offset.");

                    // What each fixture showed at a time, the old way and the new.
                    const int positions = 4;
                    var cycle = set.phase.beatsPerCycle;
                    var delay = set.phase.PositionDelayCycles(positions);
                    var compared = 0;
                    for (var t = 0.013f; t < 8f; t += 0.05f)
                    {
                        for (var k = 0; k < positions; k++)
                        {
                            var cycles = AlpsPhaseCurve.FixtureCycles(t, cycle, delay, k, 0f);
                            var position = note.order == AlpsOrderMode.Reverse ? positions - 1 - k : k;
                            var hits = (t - note.start - note.FirstHit - note.lag * position) / note.repeat;
                            if (Near(cycles) || Near(hits))
                            {
                                continue;
                            }

                            var oldStops = k % 2 == 0 ? odd.colorStops : even.colorStops;
                            var expected = oldStops[Mathf.FloorToInt(cycles) % size + (Mathf.FloorToInt(cycles) % size < 0 ? size : 0)].color;
                            var index = Mathf.FloorToInt(hits) + Mathf.FloorToInt(position * note.effect.colorOffset + 1e-4f);
                            var actual = note.effect.colors[((index % size) + size) % size].color;
                            Assert.AreEqual(expected, actual, $"spread {spread}, {size} entries: old position {k} at beat {t}.");
                            compared++;
                        }
                    }

                    Assert.Greater(compared, 100);
                }
            }

            bool Near(float x) => Mathf.Abs(x - Mathf.Round(x)) < 0.02f;
        }

        [Test]
        public void HitCounts_AreTheCompilers_SoTheNextClipStartsOnItsFirstEntry()
        {
            var colors = new[] { Color.red, Color.green, Color.blue };
            var failures = 0;
            for (var i = 0; i < 40; i++)
            {
                var timeline = NewTimeline();
                var director = Director(timeline);
                var track = Track(timeline);
                director.SetGenericBinding(track, Container(4));
                var start = 1000.0 + i * 1.37;
                // A few cycles of 0.3 s, and a sliver more, as a clip's end lands where it may.
                var length = (2 + i % 5) * 0.3 + 0.000004;
                foreach (var (at, duration) in new[] { (start, length), (start + length, 1.0) })
                {
                    var set = Clip(track, at, duration);
                    set.phase.beatsPerCycle = 0.6f;
                    var color = Add(set, AlpsEffectKind.Color);
                    color.colorStops = colors.Select(each => new AlpsColorStop(each)).ToList();
                    color.colorPhasing.timing = AlpsTimingMode.PerCycle;
                }

                var result = Convert(timeline, director);
                var notes = NotesOf(result, AlpsEffectKind.Color);
                var ord = (int)CompiledRow(result.Sequence, AlpsEffectKind.Color, 1)[AlpsShowLayout.NoteOrd];
                if (notes[1].effect.colors[ord % colors.Length].color != Color.red)
                {
                    failures++;
                }
            }

            Assert.AreEqual(0, failures, "The second clip's first cycle, red, is where the compiler counts the lane to.");
        }

        // --- Merging non-overlapping tracks sharing a target ---

        [Test]
        public void SameContainerTracks_WithoutTimeOverlap_MergeIntoOneTrack()
        {
            var timeline = NewTimeline();
            var director = Director(timeline);
            var container = Container(4, "Movers");
            var first = Track(timeline, "Verse");
            var second = Track(timeline, "Chorus");
            director.SetGenericBinding(first, container);
            director.SetGenericBinding(second, container);
            Add(Clip(first, 0.0, 2.0), AlpsEffectKind.Brightness);
            Add(Clip(second, 2.0, 2.0), AlpsEffectKind.Brightness).fadeInBeats = 1f;

            var result = Convert(timeline, director);

            Assert.AreEqual(1, result.Sequence.tracks.Count);
            Assert.AreEqual(1, result.MergedTrackCount);
            Assert.AreSame(container, result.Targets[0]);
            var notes = NotesOf(result, AlpsEffectKind.Brightness);
            Assert.AreEqual(2, notes.Count);
            Assert.AreEqual(result.Sequence.tracks[0].id, notes[0].track);
            Assert.AreEqual(result.Sequence.tracks[0].id, notes[1].track);
            Assert.AreEqual(4f - AlpsShowConversion.HairGap, notes[0].End, 1e-5f,
                "A touching brightness fade-in on the merged track still comes in from dark.");
        }

        [Test]
        public void SameContainerTracks_WithDifferentEffectKindsAtSameTime_MergeIntoOneTrack()
        {
            var timeline = NewTimeline();
            var director = Director(timeline);
            var container = Container(4, "Movers");
            var moveTrack = Track(timeline, "Move");
            var colorTrack = Track(timeline, "Color");
            director.SetGenericBinding(moveTrack, container);
            director.SetGenericBinding(colorTrack, container);
            Add(Clip(moveTrack, 0.0, 4.0), AlpsEffectKind.Move);
            var colorSet = Clip(colorTrack, 0.0, 4.0);
            Add(colorSet, AlpsEffectKind.Color).colorStops = new List<AlpsColorStop> { new AlpsColorStop(Color.red) };
            Add(colorSet, AlpsEffectKind.Brightness);

            var result = Convert(timeline, director);

            Assert.AreEqual(1, result.Sequence.tracks.Count);
            Assert.AreEqual(1, result.MergedTrackCount);
            Assert.AreEqual(3, result.Sequence.notes.Count);
            Assert.IsTrue(result.Sequence.notes.All(note => note.track == result.Sequence.tracks[0].id));
        }

        [Test]
        public void SameContainerTracks_WithOverlappingSameEffect_StaySeparate()
        {
            var timeline = NewTimeline();
            var director = Director(timeline);
            var container = Container(4, "Movers");
            var first = Track(timeline, "Base");
            var second = Track(timeline, "Flash");
            director.SetGenericBinding(first, container);
            director.SetGenericBinding(second, container);
            Add(Clip(first, 0.0, 4.0), AlpsEffectKind.Brightness);
            Add(Clip(second, 2.0, 2.0), AlpsEffectKind.Brightness);

            var result = Convert(timeline, director);

            Assert.AreEqual(2, result.Sequence.tracks.Count);
            Assert.AreEqual(0, result.MergedTrackCount);
        }

        [Test]
        public void SameContainerTracks_WithInterveningSharedFixtureTrack_PreservePriority()
        {
            // Case A: All [0,2], Left [2,4], All [2,4] -> All [0,2] merges down into All [2,4] so All stays after Left.
            var allObj = new GameObject("All");
            _created.Add(allObj);
            var all = allObj.AddComponent<AlpsContainer>();
            var leftObj = new GameObject("Left");
            leftObj.transform.SetParent(allObj.transform);
            var left = leftObj.AddComponent<AlpsContainer>();
            var fixture = new GameObject("Head 1");
            fixture.transform.SetParent(leftObj.transform);
            fixture.AddComponent<AlpsVRSLFixture>();

            var timelineA = NewTimeline();
            var directorA = Director(timelineA);
            var a1 = Track(timelineA, "All 1");
            var mid = Track(timelineA, "Left");
            var a2 = Track(timelineA, "All 2");
            directorA.SetGenericBinding(a1, all);
            directorA.SetGenericBinding(mid, left);
            directorA.SetGenericBinding(a2, all);
            Add(Clip(a1, 0.0, 2.0), AlpsEffectKind.Brightness);
            Add(Clip(mid, 2.0, 2.0), AlpsEffectKind.Brightness);
            Add(Clip(a2, 2.0, 2.0), AlpsEffectKind.Brightness);

            var resultA = Convert(timelineA, directorA);
            Assert.AreEqual(2, resultA.Sequence.tracks.Count);
            Assert.AreEqual(1, resultA.MergedTrackCount);
            CollectionAssert.AreEqual(new AlpsTarget[] { left, all }, resultA.Targets,
                "All stays after Left so All [2,4] still overrides Left [2,4].");

            // Case B: All [0,2], Left [0,4], All [2,4] -> cannot merge either way without inverting priority.
            var timelineB = NewTimeline();
            var directorB = Director(timelineB);
            var b1 = Track(timelineB, "All 1");
            var midB = Track(timelineB, "Left");
            var b2 = Track(timelineB, "All 2");
            directorB.SetGenericBinding(b1, all);
            directorB.SetGenericBinding(midB, left);
            directorB.SetGenericBinding(b2, all);
            Add(Clip(b1, 0.0, 2.0), AlpsEffectKind.Brightness);
            Add(Clip(midB, 0.0, 4.0), AlpsEffectKind.Brightness);
            Add(Clip(b2, 2.0, 2.0), AlpsEffectKind.Brightness);

            var resultB = Convert(timelineB, directorB);
            Assert.AreEqual(3, resultB.Sequence.tracks.Count);
            Assert.AreEqual(0, resultB.MergedTrackCount);
            CollectionAssert.AreEqual(new AlpsTarget[] { all, left, all }, resultB.Targets);
        }

        [Test]
        public void SameContainerTracks_MergedFlowingPalettes_KeepTheirFirstEntry()
        {
            var timeline = NewTimeline();
            var director = Director(timeline);
            var container = Container(4, "Movers");
            var first = Track(timeline, "Part 1");
            var second = Track(timeline, "Part 2");
            director.SetGenericBinding(first, container);
            director.SetGenericBinding(second, container);

            var colors = new[] { Color.red, Color.green, Color.blue };
            var firstSet = Clip(first, 0.0, 1.0);
            firstSet.phase.beatsPerCycle = 1f;
            var c1 = Add(firstSet, AlpsEffectKind.Color);
            c1.colorStops = colors.Select(c => new AlpsColorStop(c)).ToList();
            c1.colorPhasing.timing = AlpsTimingMode.PerCycle;

            var secondSet = Clip(second, 2.0, 1.0);
            secondSet.phase.beatsPerCycle = 1f;
            var c2 = Add(secondSet, AlpsEffectKind.Color);
            c2.colorStops = colors.Select(c => new AlpsColorStop(c)).ToList();
            c2.colorPhasing.timing = AlpsTimingMode.PerCycle;

            var result = Convert(timeline, director);
            Assert.AreEqual(1, result.Sequence.tracks.Count);
            var notes = NotesOf(result, AlpsEffectKind.Color);
            var ord = (int)CompiledRow(result.Sequence, AlpsEffectKind.Color, 1)[AlpsShowLayout.NoteOrd];
            Assert.AreEqual(Color.red, notes[1].effect.colors[ord % colors.Length].color,
                "Flowing palettes rotate after merging so the second clip still opens on its own first colour.");
        }

        [Test]
        public void UnboundTracks_NeverMerge()
        {
            var timeline = NewTimeline();
            var director = Director(timeline);
            var first = Track(timeline, "Unbound 1");
            var second = Track(timeline, "Unbound 2");
            Add(Clip(first, 0.0, 2.0), AlpsEffectKind.Brightness);
            Add(Clip(second, 4.0, 2.0), AlpsEffectKind.Brightness);

            var result = Convert(timeline, director);

            Assert.AreEqual(2, result.Sequence.tracks.Count);
            Assert.AreEqual(0, result.MergedTrackCount);
        }

        [Test]
        public void DirectorLookups_FindDirectorFromTrackClipAndProfile()
        {
            var timeline = NewTimeline();
            var director = Director(timeline);
            var track = Track(timeline, "Wash");
            director.SetGenericBinding(track, Container(2));
            Clip(track, 0.0, 2.0, out var timelineClip);
            var clipAsset = (AlpsLightingClip)timelineClip.asset;
            var profile = ScriptableObject.CreateInstance<AlpsClipProfile>();
            _created.Add(profile);
            clipAsset.profile = profile;

            Assert.AreSame(director, AlpsShowConverter.FindDirectorFor(track));
            Assert.AreSame(director, AlpsShowConverter.FindDirectorFor(clipAsset));
            CollectionAssert.AreEqual(new[] { director }, AlpsShowConverter.FindDirectorsFor(profile));
        }

        [Test]
        public void FormatConsoleReport_IncludesSummaryMergedTracksAndFixtureStatus()
        {
            var set = OneClip(out var timeline, out var director);
            set.order = AlpsOrderMode.Random;
            Add(set, AlpsEffectKind.Brightness);
            var result = AlpsShowConverter.Apply(director);
            result.MergedTrackCount = 2;
            result.UpgradedFixtureCount = 3;
            result.BlockedFixtures.Add(new AlpsVrslMigrationItem
            {
                Root = director.gameObject,
                BlockedKey = AlpsVrslMigration.BlockedNested,
            });

            var report = AlpsShowConverter.FormatConsoleReport(director, result);

            StringAssert.Contains("[ALPS]", report);
            StringAssert.Contains(AlpsStrings.Tr("convert.console.merged", 2), report);
            StringAssert.Contains(AlpsStrings.Tr("convert.console.fixtures", 3), report);
            StringAssert.Contains(AlpsStrings.Tr("convert.console.fixturesBlocked", 1), report);
            StringAssert.Contains(AlpsStrings.Tr(AlpsVrslMigration.BlockedNested), report);
            StringAssert.Contains(result.ReportText().Trim(), report);
        }
    }
}
