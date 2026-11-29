using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The parts of the engine beside the rules of <see cref="AlpsShowRuleTests"/>: flicker,
    /// whose noise is held by its bounds and its fades rather than by values, the time to beat
    /// conversion around tempo changes and before beat 0, very long shows, and a show compiled
    /// through a real director, with its targets, its warnings and its errors.
    /// </summary>
    public class AlpsShowEngineTests
    {
        private const float Bpm = 60f;
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void DestroyCreated()
        {
            RenderTexture.active = null;
            foreach (var created in _created)
            {
                if (created != null)
                {
                    Object.DestroyImmediate(created);
                }
            }

            _created.Clear();
            AlpsPreviewDriver.MarkDirty();
        }

        private T Keep<T>(T created) where T : Object
        {
            _created.Add(created);
            return created;
        }

        private static float Channel(float[] frames, int fixture, int channel)
        {
            return frames[fixture * AlpsShowLayout.FrameStride + channel];
        }

        // --- Flicker ---------------------------------------------------------------------------

        private static readonly float[] Times = { 0.3f, 1.1f, 2.45f, 3.7f, 5.2f, 6.05f, 7.9f };

        [Test]
        public void Flicker_ShakesTheBrightnessScaleByItsStrength()
        {
            var sequence = AlpsTestShows.Sequence(Bpm);
            AlpsTestShows.Note(sequence, AlpsEffectKind.Flicker, 0f, 10f).effect.flickerStrength = 0.6f;
            using (var gpu = new AlpsGpuShow(AlpsTestShows.Compile(sequence, 3)))
            {
                var seen = new HashSet<float>();
                foreach (var time in Times)
                {
                    var frames = gpu.FramesAt(time);
                    for (var f = 0; f < 3; f++)
                    {
                        var scale = Channel(frames, f, AlpsShowLayout.FrameBrightnessScale);
                        Assert.That(scale, Is.InRange(1f - 0.6f - 1e-5f, 1f + 1e-5f), $"Between 1 and 1 minus the strength, at {time} s.");
                        Assert.AreEqual(0f, Channel(frames, f, AlpsShowLayout.FrameBrightness), "Flicker lights nothing on its own.");
                        seen.Add(Mathf.Round(scale * 1000f));
                    }
                }

                Assert.Greater(seen.Count, 10, "The noise moves over time and differs along the fixtures.");
                Assert.AreEqual(1f, Channel(gpu.FramesAt(12f), 0, AlpsShowLayout.FrameBrightnessScale), 1e-6f, "After the note it is still.");
            }
        }

        [Test]
        public void Flicker_FadesScaleTheStrength()
        {
            AlpsCompiledShow Show(float fadeIn, float fadeOut)
            {
                var sequence = AlpsTestShows.Sequence(Bpm);
                var note = AlpsTestShows.Note(sequence, AlpsEffectKind.Flicker, 0f, 8f);
                note.effect.flickerStrength = 0.8f;
                note.fadeIn = fadeIn;
                note.fadeOut = fadeOut;
                note.shape = AlpsFadeShape.Sine;
                return AlpsTestShows.Compile(sequence, 2);
            }

            using (var full = new AlpsGpuShow(Show(0f, 0f)))
            using (var faded = new AlpsGpuShow(Show(4f, 2f)))
            {
                foreach (var time in Times)
                {
                    // The noise is the same in both, so the faded one shakes by the fades' share.
                    var share = AlpsFadeShapes.In(AlpsFadeShape.Sine, time / 4f) * AlpsFadeShapes.Out(AlpsFadeShape.Sine, (8f - time) / 2f);
                    for (var f = 0; f < 2; f++)
                    {
                        var shake = 1f - Channel(full.FramesAt(time), f, AlpsShowLayout.FrameBrightnessScale);
                        var fadedShake = 1f - Channel(faded.FramesAt(time), f, AlpsShowLayout.FrameBrightnessScale);
                        Assert.AreEqual(shake * share, fadedShake, 1e-4f, $"Fixture {f} at {time} s.");
                    }
                }
            }
        }

        [Test]
        public void Flicker_TheLowestTrackWinsEvenAtNoStrength()
        {
            AlpsCompiledShow Show(float upper, float lower)
            {
                var sequence = AlpsTestShows.Sequence(Bpm);
                AlpsTestShows.Note(sequence, AlpsEffectKind.Flicker, 0f, 10f, sequence.AddTrack()).effect.flickerStrength = upper;
                AlpsTestShows.Note(sequence, AlpsEffectKind.Flicker, 2f, 4f, sequence.AddTrack()).effect.flickerStrength = lower;
                return AlpsTestShows.Compile(sequence, 1);
            }

            using (var quiet = new AlpsGpuShow(Show(0.9f, 0f)))
            using (var shaking = new AlpsGpuShow(Show(0f, 0.9f)))
            {
                Assert.AreNotEqual(1f, Channel(quiet.FramesAt(1f), 0, AlpsShowLayout.FrameBrightnessScale), "Before the lower note, the upper one shakes.");
                Assert.AreEqual(1f, Channel(quiet.FramesAt(3f), 0, AlpsShowLayout.FrameBrightnessScale), 1e-6f, "The lower note covers it at no strength.");
                Assert.AreEqual(1f, Channel(shaking.FramesAt(1f), 0, AlpsShowLayout.FrameBrightnessScale), 1e-6f);
                Assert.AreNotEqual(1f, Channel(shaking.FramesAt(3f), 0, AlpsShowLayout.FrameBrightnessScale), "The lower note shakes over the still one.");
            }
        }

        [Test]
        public void Flicker_RestsAreStill()
        {
            var sequence = AlpsTestShows.Sequence(Bpm);
            var note = AlpsTestShows.Note(sequence, AlpsEffectKind.Flicker, 0f, 8f);
            note.effect.flickerStrength = 0.9f;
            note.repeat = 2f;
            note.hit = 1f;
            using (var gpu = new AlpsGpuShow(AlpsTestShows.Compile(sequence, 1)))
            {
                foreach (var rest in new[] { 1.3f, 3.6f, 5.2f, 7.8f })
                {
                    Assert.AreEqual(1f, Channel(gpu.FramesAt(rest), 0, AlpsShowLayout.FrameBrightnessScale), 1e-6f, $"At {rest} s, between the hits.");
                }

                var hits = new[] { 0.4f, 2.5f, 4.7f, 6.2f }.Select(t => Channel(gpu.FramesAt(t), 0, AlpsShowLayout.FrameBrightnessScale));
                Assert.IsTrue(hits.Any(scale => scale < 0.99f), "The hits shake.");
            }
        }

        // --- Time to beat ------------------------------------------------------------------

        [Test]
        public void Tempo_TurnsTheTimeIntoBeatsAcrossItsChanges()
        {
            // A gobo turning a degree a beat from beat -4 shows the beat the evaluator is on.
            var sequence = AlpsTestShows.Sequence(120f);
            sequence.firstBeatSeconds = 0.5f;
            sequence.tempoChanges.Add(new AlpsTempoChange(4f, 60f));
            sequence.tempoChanges.Add(new AlpsTempoChange(8f, 240f));
            var gobo = AlpsTestShows.Note(sequence, AlpsEffectKind.Gobo, -4f, 40f).effect;
            gobo.goboRotationBeats = 360f;
            var show = AlpsTestShows.Compile(sequence, 1);
            CollectionAssert.AreEqual(new[] { 0f, 0.5f, 2f, 4f, 2.5f, 1f, 8f, 6.5f, 4f }, show.tempo);

            var times = new[] { 0f, 0.25f, 0.5f, 1f, 2.45f, 2.5f, 2.55f, 3.5f, 6.45f, 6.5f, 6.55f, 7f, 9f };
            using (var gpu = new AlpsGpuShow(show, 1))
            {
                foreach (var time in times)
                {
                    var beat = AlpsTempoMap.BeatAt(sequence, time);
                    Assert.AreEqual(beat, show.BeatAt(time), 1e-5, $"The compiled table at {time} s.");
                    Assert.AreEqual((float)beat + 4f, gpu.FramesAt(time)[AlpsShowLayout.FrameGoboRotation], 2e-3f, $"The evaluator at {time} s, beat {beat}.");
                }
            }

            Assert.AreEqual(-1.0, show.BeatAt(0.0), 1e-9, "Before the first beat, at its tempo.");
            Assert.AreEqual(4.0, show.BeatAt(2.5), 1e-9);
            Assert.AreEqual(5.0, show.BeatAt(3.5), 1e-9, "60 bpm after beat 4.");
            Assert.AreEqual(10.0, show.BeatAt(7.0), 1e-9, "240 bpm after beat 8.");
            Assert.AreEqual(7.0, show.SecondsAt(10.0), 1e-9);
        }

        [Test]
        public void Tempo_PlaysNotesBeforeBeatZero()
        {
            var sequence = AlpsTestShows.Sequence(120f);
            sequence.firstBeatSeconds = 2f;
            AlpsTestShows.Brightness(sequence, 60f, -2f, 1f);
            AlpsTestShows.Brightness(sequence, 30f, 0f, 1f);
            var show = AlpsTestShows.Compile(sequence, 1);
            Assert.AreEqual(-2f, show.bucketOrigin, "The time index starts at the first note.");
            using (var gpu = new AlpsGpuShow(show, 1))
            {
                Assert.AreEqual(0f, gpu.FramesAt(0.9f)[AlpsShowLayout.FrameBrightness], 1e-4f, "Beat -2.2, before the note.");
                Assert.AreEqual(60f, gpu.FramesAt(1.25f)[AlpsShowLayout.FrameBrightness], 1e-4f, "Beat -1.5.");
                Assert.AreEqual(0f, gpu.FramesAt(1.75f)[AlpsShowLayout.FrameBrightness], 1e-4f, "Beat -0.5, between them.");
                Assert.AreEqual(30f, gpu.FramesAt(2.25f)[AlpsShowLayout.FrameBrightness], 1e-4f, "Beat 0.5.");
            }
        }

        // --- Long shows --------------------------------------------------------------------------

        [Test]
        public void LateInALongShow_ARepeatingRandomMoveKeepsThePoseOfItsLastHit()
        {
            // Past beat 4096 a float beat steps by more than twice the evaluator's tolerance, so
            // "just before the end" once came out as the end itself, the hit after the last one.
            var sequence = AlpsTestShows.Sequence(Bpm);
            AlpsTestShows.Brightness(sequence, 0f, 0f, 1f);
            var move = AlpsTestShows.Move(sequence, 0f, 30f, 5000f, 8f);
            move.repeat = 1f;
            move.effect.moveMotion = AlpsMoveMotion.Random;
            move.effect.seed = 5;
            using (var gpu = new AlpsGpuShow(AlpsTestShows.Compile(sequence, 4)))
            {
                var last = gpu.FramesAt(5007.6f);
                foreach (var after in new[] { 5008.4f, 5012f, 5100f })
                {
                    var frames = gpu.FramesAt(after);
                    for (var f = 0; f < 4; f++)
                    {
                        Assert.AreEqual(Channel(last, f, AlpsShowLayout.FramePan), Channel(frames, f, AlpsShowLayout.FramePan), 1e-3f, $"Fixture {f} keeps its last pan at {after} s.");
                        Assert.AreEqual(Channel(last, f, AlpsShowLayout.FrameTilt), Channel(frames, f, AlpsShowLayout.FrameTilt), 1e-3f, $"Fixture {f} keeps its last tilt at {after} s.");
                    }
                }

                Assert.AreNotEqual(Channel(gpu.FramesAt(5006.6f), 0, AlpsShowLayout.FramePan), Channel(last, 0, AlpsShowLayout.FramePan), "The hits pick poses of their own.");
            }
        }

        [Test]
        public void RandomLight_PicksItsCountAmongMoreOrderPositionsThanTheGridHasRows()
        {
            // The segments of multi light bars and the slots of penlight areas are order
            // positions too, so a target can have more of them than the grid has rows.
            const int fixtures = 400;
            var sequence = AlpsTestShows.Sequence(Bpm);
            var note = AlpsTestShows.Brightness(sequence, 100f, 0f, 8f);
            note.repeat = 1f;
            note.effect.brightnessMotion = AlpsBrightnessMotion.Random;
            note.effect.randomCount = 3;
            note.effect.seed = 9;
            using (var gpu = new AlpsGpuShow(AlpsTestShows.Compile(sequence, fixtures)))
            {
                foreach (var time in new[] { 0.5f, 1.5f, 2.5f, 6.5f })
                {
                    var frames = gpu.FramesAt(time);
                    var lit = 0;
                    for (var f = 0; f < fixtures; f++)
                    {
                        if (Channel(frames, f, AlpsShowLayout.FrameBrightness) > 50f)
                        {
                            lit++;
                        }
                    }

                    Assert.AreEqual(3, lit, $"Three of {fixtures} at {time} s.");
                }
            }
        }

        [Test]
        public void Compile_CountsEveryHitOfAVeryLongRepeatingNote()
        {
            // A sixteenth over 7000 beats is 112000 hits, past where the count once stopped, so
            // the colours of the note after it went on from the wrong entry.
            var sequence = AlpsTestShows.Sequence(Bpm);
            var first = AlpsTestShows.Color(sequence, Color.red, 0f, 7000f);
            first.repeat = 0.0625f;
            AlpsTestShows.Color(sequence, Color.blue, 7000f, 4f);
            var show = AlpsTestShows.Compile(sequence, 1);
            var stride = AlpsShowLayout.NoteStride;
            Assert.AreEqual(2, show.notes.Length / stride);
            Assert.AreEqual(0f, show.notes[AlpsShowLayout.NoteOrd]);
            Assert.AreEqual(112000f, show.notes[stride + AlpsShowLayout.NoteOrd], "The note after it is counted after every hit.");
        }

        [Test]
        public void Compile_WarnsPastTheBeatsAndCountsTheGpuKeepsExact()
        {
            var near = AlpsTestShows.Sequence(Bpm);
            AlpsTestShows.Brightness(near, 100f, 65000f, 4f);
            CollectionAssert.IsEmpty(AlpsTestShows.Compile(near, 1).warnings, "A show up to beat 65536 plays as written.");

            var far = AlpsTestShows.Sequence(Bpm);
            AlpsTestShows.Brightness(far, 100f, 70000f, 4f);
            var warnings = AlpsTestShows.Compile(far, 1).warnings;
            Assert.AreEqual(1, warnings.Count, string.Join("\n", warnings));
            StringAssert.Contains("reaches beat 70004", warnings[0]);

            var many = AlpsTestShows.Sequence(Bpm);
            var hats = AlpsTestShows.Color(many, Color.white, 0f, 60000f);
            hats.repeat = 1f / 512f;
            warnings = AlpsTestShows.Compile(many, 1).warnings;
            Assert.AreEqual(1, warnings.Count, string.Join("\n", warnings));
            StringAssert.Contains("30720000 notes and hits", warnings[0]);
        }

        // --- Through a director --------------------------------------------------------------

        private AlpsContainer Container(string name, int fixtures)
        {
            var container = Keep(new GameObject(name)).AddComponent<AlpsContainer>();
            for (var i = 0; i < fixtures; i++)
            {
                var fixture = GameObject.CreatePrimitive(PrimitiveType.Cube);
                fixture.name = name + " " + i;
                fixture.transform.SetParent(container.transform, false);
                var vrsl = fixture.AddComponent<AdzukiSoft.ALPS.Vrsl.VRStageLighting_DMX_Static>();
                vrsl.objRenderers = new[] { fixture.GetComponent<MeshRenderer>() };
                fixture.AddComponent<AlpsVRSLFixture>().target = vrsl;
            }

            return container;
        }

        private PlayableDirector Director(out TimelineAsset timeline)
        {
            timeline = Keep(ScriptableObject.CreateInstance<TimelineAsset>());
            var director = Keep(new GameObject("Director")).AddComponent<PlayableDirector>();
            director.playableAsset = timeline;
            director.playOnAwake = false;
            director.timeUpdateMode = DirectorUpdateMode.Manual;
            return director;
        }

        [Test]
        public void Compile_ResolvesEachTracksTargetThroughTheDirector()
        {
            var left = Container("Left", 2);
            var right = Container("Right", 1);
            var director = Director(out var timeline);
            var sequence = AlpsTestShows.AddShow(timeline, Bpm, 1.5);
            var a = AlpsTestShows.Bind(director, sequence, left);
            var b = AlpsTestShows.Bind(director, sequence, right);
            sequence.AddTrack(AlpsEffectKind.Brightness);
            AlpsTestShows.Brightness(sequence, 40f, 0f, 4f, a);
            AlpsTestShows.Brightness(sequence, 80f, 1f, 2f, b);
            var both = AlpsTestShows.Bind(director, sequence, left);
            AlpsTestShows.Color(sequence, Color.red, 0f, 4f, both);

            // The asset holds a fade that does not fit its note, which the compile's copy fits
            // and the asset keeps.
            var note = sequence.notes[0];
            note.fadeIn = 10f;
            AlpsTestShows.Fit(timeline);

            var show = AlpsShowCompiler.Compile(director);
            CollectionAssert.IsEmpty(show.errors);
            Assert.AreEqual(1, show.warnings.Count, string.Join("\n", show.warnings));
            StringAssert.Contains("Track 3", show.warnings[0], "The track without a target plays nothing.");
            Assert.AreEqual(1.5, show.sequenceStart, "Sequence time 0 is where the clip starts.");
            CollectionAssert.AreEqual(left.Fixtures().Concat(right.Fixtures()), show.fixtures);
            CollectionAssert.AreEqual(new[] { 2, 1 }, show.groupCount, "Two tracks on the same container share a target.");
            Assert.AreEqual(3, show.NoteCount);
            Assert.AreEqual(10f, note.fadeIn, "The asset is left as it was.");
            // Rows run by kind, then track: the brightness note of the first track.
            var row = Enumerable.Range(0, show.NoteCount).Select(i => i * AlpsShowLayout.NoteStride).First(r =>
                (int)show.notes[r + AlpsShowLayout.NoteKind] == AlpsShowLayout.KindBrightness && (int)show.notes[r + AlpsShowLayout.NoteTrack] == 0);
            Assert.AreEqual(4f, show.notes[row + AlpsShowLayout.NoteFadeIn], "The compiled copy fits the fade to the note.");

            // The preview plays it where the clip is: 1.1 seconds into the clip is beat 1.1.
            director.RebuildGraph();
            director.time = 2.6;
            director.Evaluate();
            var frames = AlpsGpuShow.ReadFrames(AlpsPreviewDriver.GetFrames(director), 3);
            Assert.AreEqual(1f, Channel(frames, 0, AlpsShowLayout.FrameRed), 1e-4f);
            Assert.AreEqual(80f, Channel(frames, 2, AlpsShowLayout.FrameBrightness), 1e-3f, "The right container's note covers nothing of the left.");
            Assert.Greater(Channel(frames, 0, AlpsShowLayout.FrameBrightness), 0f);
            Assert.Less(Channel(frames, 0, AlpsShowLayout.FrameBrightness), 40f, "The left one still fades in.");
        }

        [Test]
        public void Compile_ReadsAValidSequenceAsItIsAndNeverChangesIt()
        {
            var left = Container("Left", 3);
            var director = Director(out var timeline);
            var sequence = AlpsTestShows.AddShow(timeline, Bpm);
            var track = AlpsTestShows.Bind(director, sequence, left);
            var swing = AlpsTestShows.Move(sequence, 10f, 40f, 0f, 8f, track);
            swing.effect.moveMotion = AlpsMoveMotion.Swing;
            swing.repeat = 2f;
            swing.fadeIn = 0.5f;
            swing.lag = 0.25f;
            AlpsTestShows.Color(sequence, Color.cyan, 1f, 4f, track).effect.colorMotion = AlpsColorMotion.Random;
            var group = sequence.AddGroup(8f, 2f, 8f);
            AlpsTestShows.Brightness(sequence, 70f, 8f, 1f, track).group = group.id;
            sequence.Sanitize();
            AlpsTestShows.Fit(timeline);
            Assert.IsTrue(sequence.IsSanitized());
            var before = AlpsSequenceModelTests.Json(sequence);

            // Valid, it is compiled as it is.
            var direct = AlpsShowCompiler.Compile(director);
            Assert.AreEqual(before, AlpsSequenceModelTests.Json(sequence), "Compiling reads the sequence and writes nothing.");

            // A null entry is not valid, so the same notes go through a sanitized copy, which
            // compiles to the very same show.
            sequence.notes.Add(null);
            var copied = AlpsShowCompiler.Compile(director);
            Assert.IsNull(sequence.notes[sequence.notes.Count - 1], "The copy is sanitized, not the asset.");
            sequence.notes.RemoveAt(sequence.notes.Count - 1);
            Assert.AreEqual(before, AlpsSequenceModelTests.Json(sequence));
            CollectionAssert.AreEqual(direct.notes, copied.notes);
            CollectionAssert.AreEqual(direct.effects, copied.effects);
            CollectionAssert.AreEqual(direct.colors, copied.colors);
            CollectionAssert.AreEqual(direct.bucketStart, copied.bucketStart);
            CollectionAssert.AreEqual(direct.bucketNotes, copied.bucketNotes);
            CollectionAssert.AreEqual(direct.tempo, copied.tempo);

            // A note without an effect plays the default one, and keeps none.
            var bare = AlpsTestShows.Sequence(Bpm);
            AlpsTestShows.Brightness(bare, 50f).effect = null;
            var standalone = AlpsShowCompiler.CompileStandalone(bare, 1);
            Assert.AreEqual(1, standalone.NoteCount);
            Assert.IsNull(bare.notes[0].effect, "The compiler leaves the note as it found it.");
        }

        [Test]
        public void Compile_ReportsAFixtureWithNothingToDrive()
        {
            var container = Container("Broken", 1);
            var broken = container.GetComponentInChildren<AlpsVRSLFixture>();
            Object.DestroyImmediate(broken.GetComponent<AdzukiSoft.ALPS.Vrsl.VRStageLighting_DMX_Static>());
            broken.target = null;
            var director = Director(out var timeline);
            var sequence = AlpsTestShows.AddShow(timeline);
            AlpsTestShows.Bind(director, sequence, container);

            var show = AlpsShowCompiler.Compile(director);
            Assert.AreEqual(1, show.errors.Count, string.Join("\n", show.errors));
            StringAssert.Contains("nothing to drive", show.errors[0]);
        }

        [Test]
        public void Compile_ReportsMoreTrackedUsersThanTheShaderHolds()
        {
            var sequence = AlpsTestShows.Sequence(Bpm);
            for (var i = 0; i <= AlpsShowPlayer.GpuMaxTrackedUsers; i++)
            {
                var move = AlpsTestShows.Note(sequence, AlpsEffectKind.Move, i, 1f).effect;
                move.moveMotion = AlpsMoveMotion.Track;
                move.trackUserName = "User " + i;
            }

            var show = AlpsTestShows.Compile(sequence, 1);
            Assert.AreEqual(AlpsShowPlayer.GpuMaxTrackedUsers + 1, show.userNames.Length);
            Assert.AreEqual(1, show.errors.Count);
            StringAssert.Contains("users at most", show.errors[0]);
        }

        [Test]
        public void Compile_PlaysOnlyTheFirstClipOfTheTrack()
        {
            var container = Container("Rig", 1);
            var director = Director(out var timeline);
            var sequence = AlpsTestShows.AddShow(timeline, Bpm, 2.0);
            AlpsTestShows.Brightness(sequence, 50f, 0f, 4f, AlpsTestShows.Bind(director, sequence, container));

            // A second clip on the same track, earlier, holding another sequence.
            var track = AlpsShowTrack.Find(timeline);
            var extra = track.CreateClip<AlpsShowClip>();
            extra.start = 0.0;
            var other = ((AlpsShowClip)extra.asset).sequence;
            AlpsTestShows.Brightness(other, 100f, 0f, 1f, AlpsTestShows.Bind(director, other, container));
            AlpsTestShows.Brightness(other, 100f, 1f, 1f);

            var show = AlpsShowCompiler.Compile(director);
            Assert.IsTrue(show.warnings.Any(w => w.Contains("more than one clip")), string.Join("\n", show.warnings));
            Assert.AreEqual(0.0, show.sequenceStart, "The clip that starts first plays.");
            Assert.AreEqual(2, show.NoteCount, "Its notes, not the other clip's.");
        }

        [Test]
        public void Compile_WarnsThatOldTracksNoLongerPlay()
        {
            var container = Container("Rig", 1);
            var director = Director(out var timeline);
            var old = timeline.CreateTrack<AlpsLightingTrack>(null, "Old");
            old.CreateClip<AlpsLightingClip>();
            director.SetGenericBinding(old, container);

            var show = AlpsShowCompiler.Compile(director);
            Assert.AreEqual(1, show.warnings.Count, string.Join("\n", show.warnings));
            StringAssert.Contains("no longer plays", show.warnings[0]);
            Assert.AreEqual(0, show.FixtureCount, "The old track drives nothing.");
            Assert.IsFalse(show.HasNotes);

            var sequence = AlpsTestShows.AddShow(timeline);
            AlpsTestShows.Brightness(sequence, 100f, 0f, 4f, AlpsTestShows.Bind(director, sequence, container));
            show = AlpsShowCompiler.Compile(director);
            Assert.AreEqual(1, show.warnings.Count, "Beside a show the old track still only warns.");
            Assert.AreEqual(1, show.NoteCount);
        }

        [Test]
        public void Compile_MutedShowPlaysNothing()
        {
            var container = Container("Rig", 1);
            var director = Director(out var timeline);
            var sequence = AlpsTestShows.AddShow(timeline);
            AlpsTestShows.Brightness(sequence, 100f, 0f, 4f, AlpsTestShows.Bind(director, sequence, container));
            AlpsShowTrack.Find(timeline).muted = true;

            var show = AlpsShowCompiler.Compile(director);
            Assert.IsFalse(show.HasNotes);
            Assert.AreEqual(0, show.FixtureCount);
        }
    }
}
