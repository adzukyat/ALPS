using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The sequence model on its own: what a new note and effect start with, copies are deep,
    /// the editing helpers keep tracks, lanes, notes and groups whole, and Sanitize brings a
    /// broken sequence back to a valid one.
    /// </summary>
    public class AlpsSequenceModelTests
    {
        private const float Tolerance = 1e-5f;

        // --- Defaults ---

        [Test]
        public void NewSequence_StartsEmptyAtTheSpecsDefaults()
        {
            var sequence = new AlpsSequence();

            Assert.AreEqual(120f, sequence.bpm);
            Assert.AreEqual(0f, sequence.firstBeatSeconds);
            Assert.IsEmpty(sequence.tempoChanges);
            Assert.IsNull(sequence.referenceAudio);
            Assert.AreEqual(0.25f, sequence.referenceVolume);
            Assert.IsEmpty(sequence.tracks);
            Assert.IsEmpty(sequence.notes);
            Assert.IsEmpty(sequence.groups);
            Assert.AreEqual(1, sequence.nextId);
            Assert.AreEqual(0.25f, sequence.gridBeats);
            Assert.AreEqual(26f, sequence.pixelsPerBeat);
        }

        [Test]
        public void NewNote_TakesTheClipDefaults()
        {
            var sequence = new AlpsSequence();
            var track = sequence.AddTrack();

            var note = sequence.AddNote(track, AlpsEffectKind.Brightness, 2f, 3f);

            // No fades, a sine shape, no lag or repeat, one fixture per order position, normal order, no group.
            Assert.AreEqual(track.id, note.track);
            Assert.AreEqual(AlpsEffectKind.Brightness, note.kind);
            Assert.AreEqual(2f, note.start);
            Assert.AreEqual(3f, note.length);
            Assert.AreEqual(0f, note.fadeIn);
            Assert.AreEqual(0f, note.fadeOut);
            Assert.AreEqual(AlpsFadeShape.Sine, note.shape);
            Assert.AreEqual(0f, note.lag);
            Assert.AreEqual(0f, note.repeat);
            Assert.AreEqual(0f, note.hit);
            Assert.AreEqual(0f, note.clipIn);
            Assert.AreEqual(1, note.fixtureGroupSize);
            Assert.AreEqual(AlpsOrderMode.Normal, note.order);
            Assert.IsFalse(note.symmetric);
            Assert.AreEqual(0, note.group);
            Assert.NotNull(note.effect);
        }

        [Test]
        public void NewEffect_TakesEachKindsDefaults()
        {
            var move = AlpsNoteEffect.Create(AlpsEffectKind.Move);
            Assert.AreEqual(AlpsMoveMotion.Fixed, move.moveMotion);
            AssertSame(0f, move.pan);
            AssertSame(35f, move.tilt);
            AssertSame(40f, move.panSwing);
            AssertSame(0f, move.tiltSwing);
            Assert.IsFalse(move.blackoutOnReturn);
            Assert.AreEqual(0f, move.blackoutFadeIn);
            Assert.AreEqual(0f, move.blackoutFadeOut);
            Assert.AreEqual(14f, move.circleRadius);
            Assert.AreEqual(1f, move.circleAspect);
            Assert.AreEqual(1, move.circleDirection);
            Assert.AreEqual(60f, move.randomPan);
            Assert.AreEqual(20f, move.randomTilt);
            Assert.AreEqual(string.Empty, move.trackUserName);
            Assert.AreEqual(5.5f, move.trackSpeed);

            var brightness = AlpsNoteEffect.Create(AlpsEffectKind.Brightness);
            Assert.AreEqual(AlpsBrightnessMotion.On, brightness.brightnessMotion);
            AssertSame(100f, brightness.level);
            AssertSame(0f, brightness.returnLevel);
            Assert.AreEqual(2, brightness.chaseCount);
            Assert.AreEqual(1, brightness.chaseEvery);
            Assert.IsFalse(brightness.chaseBounce);
            Assert.AreEqual(4, brightness.randomCount);

            var color = AlpsNoteEffect.Create(AlpsEffectKind.Color);
            Assert.AreEqual(AlpsColorMotion.Flow, color.colorMotion);
            Assert.AreEqual(1, color.colors.Count);
            Assert.IsFalse(color.colors[0].isGradient);
            Assert.AreEqual(Color.white, color.colors[0].color);

            var cone = AlpsNoteEffect.Create(AlpsEffectKind.Cone);
            Assert.AreEqual(AlpsConeMotion.Fixed, cone.coneMotion);
            AssertSame(12f, cone.width);
            AssertSame(30f, cone.returnWidth);
            Assert.AreEqual(6f, cone.randomMin);
            Assert.AreEqual(30f, cone.randomMax);

            var flicker = AlpsNoteEffect.Create(AlpsEffectKind.Flicker);
            Assert.AreEqual(12f, flicker.flickerSpeed);
            Assert.AreEqual(0.3f, flicker.flickerStrength);
            Assert.AreEqual(0.6f, flicker.flickerFixtureStagger);

            var gobo = AlpsNoteEffect.Create(AlpsEffectKind.Gobo);
            Assert.AreEqual(1, gobo.gobos.Count);
            Assert.AreEqual(AlpsNoteEffect.DefaultGoboIndex, gobo.gobos[0].goboIndex);
            Assert.IsFalse(gobo.gobos[0].IsOff, "A new gobo note shows a pattern.");
            Assert.AreEqual(0f, gobo.goboRotationBeats);
            Assert.AreEqual(0f, gobo.goboFixtureStaggerDegrees);
            Assert.IsFalse(gobo.goboProjectionOff);

            var laser = AlpsNoteEffect.Create(AlpsEffectKind.Laser);
            AssertSame(50f, laser.laserFlatness);
            AssertSame(8f, laser.laserBeams);
            AssertSame(100f, laser.laserThickness);
            Assert.AreEqual(0f, laser.laserSpinBeats);
            Assert.AreEqual(0, laser.seed);
        }

        [Test]
        public void SpreadValue_RunsFromTheFirstPositionToTheLastOrTakesTurns()
        {
            Assert.AreEqual(7f, new AlpsSpreadValue(7f).At(3, 5));

            var spread = AlpsSpreadValue.Spread(-40f, 40f);
            Assert.AreEqual(-40f, spread.At(0, 5), Tolerance);
            Assert.AreEqual(0f, spread.At(2, 5), Tolerance);
            Assert.AreEqual(40f, spread.At(4, 5), Tolerance);
            Assert.AreEqual(-40f, spread.At(0, 1), Tolerance, "One position keeps the first value.");

            var oddEven = AlpsSpreadValue.OddEven(100f, 0f);
            Assert.AreEqual(100f, oddEven.At(0, 4), "Position 0 is the first, an odd one.");
            Assert.AreEqual(0f, oddEven.At(1, 4));
            Assert.AreEqual(100f, oddEven.At(2, 4));
        }

        [Test]
        public void FadeShapes_SineEasesBothWaysAndPushIsCubic()
        {
            Assert.AreEqual(0.5f, AlpsFadeShapes.In(AlpsFadeShape.Sine, 0.5f), Tolerance);
            Assert.AreEqual(0.875f, AlpsFadeShapes.In(AlpsFadeShape.Push, 0.5f), Tolerance, "OutCubic on the way in.");
            Assert.AreEqual(0.125f, AlpsFadeShapes.Out(AlpsFadeShape.Push, 0.5f), Tolerance, "InCubic of what is left on the way out.");
            Assert.AreEqual(1f, AlpsFadeShapes.In(AlpsFadeShape.Sine, 2f), Tolerance);
            Assert.AreEqual(0f, AlpsFadeShapes.Out(AlpsFadeShape.Sine, -1f), Tolerance);
        }

        // --- Notes ---

        [Test]
        public void Note_HitsAndFadeRoomFollowTheRepeat()
        {
            var note = new AlpsNote { kind = AlpsEffectKind.Brightness, start = 0f, length = 8f };
            Assert.IsFalse(note.Repeats);
            Assert.AreEqual(8f, note.HitLength);
            Assert.AreEqual(8f, note.FadeRoom);
            Assert.AreEqual(1f, note.Times);
            Assert.AreEqual(0f, note.FirstHit);

            note.repeat = 2f;
            Assert.AreEqual(2f, note.HitLength, "A hit of 0 is the whole interval.");
            Assert.AreEqual(4f, note.Times);

            note.hit = 0.5f;
            Assert.AreEqual(0.5f, note.HitLength);
            Assert.AreEqual(0.5f, note.FadeRoom);

            note.hit = 100f;
            Assert.AreEqual(2f * AlpsNote.HitMax, note.HitLength, "A hit runs on over 16 intervals at most.");

            note.clipIn = 0.5f;
            Assert.AreEqual(1.5f, note.FirstHit, Tolerance, "The back of a split note goes on with its rhythm.");
            note.clipIn = 2f;
            Assert.AreEqual(0f, note.FirstHit, "A clip in of a whole interval starts on a hit.");
        }

        [Test]
        public void Note_FadesOutOnlyForBrightnessFlickerSwingsAndSways()
        {
            Assert.IsTrue(Note(AlpsEffectKind.Brightness).UsesFadeOut);
            Assert.IsTrue(Note(AlpsEffectKind.Flicker).UsesFadeOut);
            Assert.IsFalse(Note(AlpsEffectKind.Move).UsesFadeOut);
            Assert.IsFalse(Note(AlpsEffectKind.Cone).UsesFadeOut);
            Assert.IsFalse(Note(AlpsEffectKind.Color).UsesFadeOut);
            Assert.IsFalse(Note(AlpsEffectKind.Gobo).UsesFadeOut);
            Assert.IsFalse(Note(AlpsEffectKind.Laser).UsesFadeOut);

            var swing = Note(AlpsEffectKind.Move);
            swing.effect.moveMotion = AlpsMoveMotion.Swing;
            Assert.IsTrue(swing.UsesFadeOut);
            Assert.IsTrue(swing.HasTwoValues);

            var sway = Note(AlpsEffectKind.Cone);
            sway.effect.coneMotion = AlpsConeMotion.Sway;
            Assert.IsTrue(sway.UsesFadeOut);

            Assert.IsFalse(Note(AlpsEffectKind.Gobo).UsesFadeIn, "A gobo changes at once.");
            Assert.IsTrue(Note(AlpsEffectKind.Laser).UsesFadeIn);
        }

        [Test]
        public void FitFades_KeepsTheShareOfEachFade()
        {
            var both = new AlpsNote { kind = AlpsEffectKind.Brightness, length = 2f, fadeIn = 3f, fadeOut = 1f };
            both.FitFades();
            Assert.AreEqual(1.5f, both.fadeIn, Tolerance);
            Assert.AreEqual(0.5f, both.fadeOut, Tolerance);

            var fixedMove = new AlpsNote { kind = AlpsEffectKind.Move, length = 2f, fadeIn = 3f, fadeOut = 3f };
            fixedMove.FitFades();
            Assert.AreEqual(2f, fixedMove.fadeIn, Tolerance);
            Assert.AreEqual(3f, fixedMove.fadeOut, "A fade out the effect does not use is left alone.");

            var hits = new AlpsNote { kind = AlpsEffectKind.Brightness, length = 8f, repeat = 1f, fadeIn = 1f, fadeOut = 1f };
            hits.FitFades();
            Assert.AreEqual(0.5f, hits.fadeIn, Tolerance, "A repeating note's fades share one hit.");
            Assert.AreEqual(0.5f, hits.fadeOut, Tolerance);
        }

        // --- Editing ---

        [Test]
        public void Ids_AreSharedByTracksNotesAndGroups()
        {
            var sequence = new AlpsSequence();
            var track = sequence.AddTrack();
            var note = sequence.AddNote(track, AlpsEffectKind.Move, 0f, 1f);
            var group = sequence.AddGroup(0f, 1f, 4f);

            Assert.AreEqual(1, track.id);
            Assert.AreEqual(2, note.id);
            Assert.AreEqual(3, group.id);
            Assert.AreEqual(4, sequence.nextId);
        }

        [Test]
        public void Lanes_KeepTheOrderOfTheKinds()
        {
            var sequence = new AlpsSequence();
            var track = sequence.AddTrack(AlpsEffectKind.Laser, AlpsEffectKind.Move);
            sequence.AddNote(track, AlpsEffectKind.Brightness, 0f, 1f);
            sequence.AddNote(track, AlpsEffectKind.Brightness, 1f, 1f);
            sequence.AddLane(track.id, AlpsEffectKind.Cone);

            CollectionAssert.AreEqual(
                new[] { AlpsEffectKind.Move, AlpsEffectKind.Cone, AlpsEffectKind.Brightness, AlpsEffectKind.Laser },
                track.lanes);
        }

        [Test]
        public void RemovingALaneOrATrack_TakesItsNotesAndEmptyGroups()
        {
            var sequence = new AlpsSequence();
            var a = sequence.AddTrack();
            var b = sequence.AddTrack();
            var moveA = sequence.AddNote(a, AlpsEffectKind.Move, 0f, 1f);
            var dimA = sequence.AddNote(a, AlpsEffectKind.Brightness, 0f, 1f);
            var dimB = sequence.AddNote(b, AlpsEffectKind.Brightness, 0f, 1f);
            var group = sequence.AddGroup(0f, 1f, 4f);
            moveA.group = group.id;

            Assert.IsTrue(sequence.RemoveLane(a.id, AlpsEffectKind.Move));
            Assert.IsFalse(a.HasLane(AlpsEffectKind.Move));
            Assert.IsNull(sequence.FindNote(moveA.id));
            Assert.IsNull(sequence.FindGroup(group.id), "The group had no other note.");
            Assert.AreSame(dimA, sequence.FindNote(dimA.id));

            Assert.IsTrue(sequence.RemoveTrack(a.id));
            Assert.IsNull(sequence.FindTrack(a.id));
            Assert.IsNull(sequence.FindNote(dimA.id));
            Assert.AreSame(dimB, sequence.FindNote(dimB.id));
            Assert.AreSame(b, sequence.TrackOf(dimB));
        }

        [Test]
        public void Notes_AreFoundAddedCopiedAndRemoved()
        {
            var sequence = new AlpsSequence();
            var track = sequence.AddTrack();
            var late = sequence.AddNote(track, AlpsEffectKind.Color, 4f, 1f);
            var early = sequence.AddNote(track, AlpsEffectKind.Color, 1f, 1f);
            sequence.AddNote(track, AlpsEffectKind.Move, 0f, 1f);
            var group = sequence.AddGroup(4f, 1f, 2f);
            late.group = group.id;

            CollectionAssert.AreEqual(new[] { early, late }, sequence.NotesOn(track.id, AlpsEffectKind.Color));

            var copy = sequence.AddNoteCopy(late);
            Assert.AreNotEqual(late.id, copy.id);
            Assert.AreEqual(group.id, copy.group, "A copy stays in the group.");
            Assert.AreNotSame(late.effect, copy.effect);
            CollectionAssert.AreEquivalent(new[] { late, copy }, sequence.MembersOf(group.id));

            Assert.IsTrue(sequence.RemoveNote(late.id));
            Assert.NotNull(sequence.FindGroup(group.id), "The copy keeps the group.");
            Assert.IsTrue(sequence.RemoveNote(copy.id));
            Assert.IsNull(sequence.FindGroup(group.id));
            Assert.IsFalse(sequence.RemoveNote(copy.id));
        }

        [Test]
        public void Tracks_MoveInThePriorityOrder()
        {
            var sequence = new AlpsSequence();
            var a = sequence.AddTrack();
            var b = sequence.AddTrack();
            var c = sequence.AddTrack();

            Assert.IsTrue(sequence.MoveTrack(a.id, 2));
            CollectionAssert.AreEqual(new[] { b, c, a }, sequence.tracks);
            Assert.IsTrue(sequence.MoveTrack(c.id, -5));
            CollectionAssert.AreEqual(new[] { c, b, a }, sequence.tracks);
            Assert.AreEqual(2, sequence.TrackIndex(a.id));
        }

        [Test]
        public void RemovingAGroup_LeavesItsNotesInNone()
        {
            var sequence = new AlpsSequence();
            var track = sequence.AddTrack();
            var note = sequence.AddNote(track, AlpsEffectKind.Move, 0f, 1f);
            var group = sequence.AddGroup(0f, 1f, 4f);
            note.group = group.id;

            Assert.IsTrue(sequence.RemoveGroup(group.id));
            Assert.AreEqual(0, note.group);
            Assert.AreSame(note, sequence.FindNote(note.id));
        }

        [Test]
        public void NormalizeGroups_ReachesOverItsNotesAndKeepsItsRounds()
        {
            var sequence = new AlpsSequence();
            var track = sequence.AddTrack();
            var note = sequence.AddNote(track, AlpsEffectKind.Brightness, 1f, 1.5f);
            var group = sequence.AddGroup(2f, 1f, 4f);
            note.group = group.id;

            sequence.NormalizeGroups();

            // groupOf: start = min(2, 1) = 1, span = max(2 + 1, 2.5) - 1 = 2, four rounds of it.
            Assert.AreEqual(1f, group.start, Tolerance);
            Assert.AreEqual(2f, group.span, Tolerance);
            Assert.AreEqual(8f, group.length, Tolerance);
            Assert.AreEqual(4f, group.Rounds, Tolerance);
            Assert.AreEqual(9f, sequence.EndBeat(), Tolerance, "The show ends with the group's last round.");
        }

        // --- Copies ---

        [Test]
        public void Copies_AreDeep()
        {
            var original = Filled();
            var before = Json(original);

            var copy = new AlpsSequence(original);
            Assert.AreEqual(before, Json(copy), "A copy has every value of the original.");

            // Change everything a shallow copy would share.
            original.tempoChanges[0].bpm = 90f;
            original.tracks[0].lanes.Add(AlpsEffectKind.Laser);
            original.tracks[0].expanded = !original.tracks[0].expanded;
            var effect = original.notes[0].effect;
            effect.pan.first = 77f;
            effect.level.second = 3f;
            effect.colors[0].color = Color.red;
            effect.colors[1].gradient.SetKeys(
                new[] { new GradientColorKey(Color.black, 0f) },
                new[] { new GradientAlphaKey(1f, 0f) });
            effect.colors.Add(new AlpsColorStop(Color.green));
            effect.gobos[0].goboIndex = 7;
            effect.laserBeams.value = 33f;
            effect.panSwing.first = 5f;
            effect.tiltSwing.value = 6f;
            original.notes[0].start = 99f;
            original.groups[0].span = 42f;

            Assert.AreEqual(before, Json(copy), "Changing the original left the copy as it was.");

            var noteCopy = new AlpsNote(copy.notes[0]);
            Assert.AreNotSame(copy.notes[0].effect, noteCopy.effect);
            Assert.AreNotSame(copy.notes[0].effect.colors[1].gradient, noteCopy.effect.colors[1].gradient);
            Assert.AreEqual(copy.notes[0].id, noteCopy.id, "A note's copy keeps its id; AddNoteCopy gives a new one.");
        }

        // --- Sanitize ---

        [Test]
        public void Sanitize_LeavesAValidSequenceAsItIs()
        {
            var sequence = Filled();
            var before = Json(sequence);

            sequence.Sanitize();

            Assert.AreEqual(before, Json(sequence));
        }

        [Test]
        public void Sanitize_BringsTheTempoAndTheWindowStateIntoRange()
        {
            var sequence = new AlpsSequence
            {
                bpm = float.NaN,
                firstBeatSeconds = float.PositiveInfinity,
                referenceVolume = 3f,
                gridBeats = -1f,
                pixelsPerBeat = 1000f,
                tempoChanges = new List<AlpsTempoChange>
                {
                    new AlpsTempoChange(16f, 90f),
                    new AlpsTempoChange(0f, 60f),
                    new AlpsTempoChange(-4f, 60f),
                    new AlpsTempoChange(8f, 0f),
                    null,
                    new AlpsTempoChange(16f, 150f),
                    new AlpsTempoChange(float.NaN, 100f),
                },
            };

            sequence.Sanitize();

            Assert.AreEqual(AlpsSequence.DefaultBpm, sequence.bpm);
            Assert.AreEqual(0f, sequence.firstBeatSeconds);
            Assert.AreEqual(1f, sequence.referenceVolume);
            Assert.AreEqual(AlpsSequence.DefaultGridBeats, sequence.gridBeats);
            Assert.AreEqual(AlpsSequence.MaxPixelsPerBeat, sequence.pixelsPerBeat);
            Assert.AreEqual(2, sequence.tempoChanges.Count);
            Assert.AreEqual(8f, sequence.tempoChanges[0].beat);
            Assert.AreEqual(AlpsSequence.MinBpm, sequence.tempoChanges[0].bpm);
            Assert.AreEqual(16f, sequence.tempoChanges[1].beat);
            Assert.AreEqual(150f, sequence.tempoChanges[1].bpm, "The later of two changes on one beat wins.");
        }

        [Test]
        public void Sanitize_DropsNotesWithNowhereToPlayAndAddsTheLanesOfTheRest()
        {
            var sequence = new AlpsSequence();
            var track = sequence.AddTrack(AlpsEffectKind.Color, AlpsEffectKind.Move, AlpsEffectKind.Color, (AlpsEffectKind)42);
            track.lanes.Add((AlpsEffectKind)42);
            track.lanes.Add(AlpsEffectKind.Move);
            var kept = sequence.AddNote(track, AlpsEffectKind.Brightness, 0f, 1f);
            track.lanes.Remove(AlpsEffectKind.Brightness);
            var orphan = sequence.AddNote(track, AlpsEffectKind.Move, 0f, 1f);
            orphan.track = 999;
            var empty = sequence.AddNote(track, AlpsEffectKind.Move, 0f, 0f);
            var unknown = sequence.AddNote(track, AlpsEffectKind.Move, 0f, 1f);
            unknown.kind = (AlpsEffectKind)42;
            var broken = sequence.AddNote(track, AlpsEffectKind.Move, float.NaN, 1f);
            sequence.notes.Add(null);

            sequence.Sanitize();

            CollectionAssert.AreEqual(new[] { kept }, sequence.notes);
            CollectionAssert.AreEqual(
                new[] { AlpsEffectKind.Move, AlpsEffectKind.Color, AlpsEffectKind.Brightness },
                track.lanes);
            Assert.IsNull(sequence.FindNote(orphan.id));
            Assert.IsNull(sequence.FindNote(empty.id));
            Assert.IsNull(sequence.FindNote(unknown.id));
            Assert.IsNull(sequence.FindNote(broken.id));
        }

        [Test]
        public void Sanitize_PutsANotesValuesInRange()
        {
            var sequence = new AlpsSequence();
            var track = sequence.AddTrack();
            var note = sequence.AddNote(track, AlpsEffectKind.Brightness, 0f, 4f);
            note.order = AlpsOrderMode.Random;
            note.shape = (AlpsFadeShape)9;
            note.lag = -1f;
            note.repeat = -2f;
            note.hit = float.NaN;
            note.clipIn = -3f;
            note.fixtureGroupSize = 0;
            note.group = 12345;
            note.fadeIn = 3f;
            note.fadeOut = 3f;
            note.effect.brightnessMotion = (AlpsBrightnessMotion)9;
            note.effect.moveMotion = (AlpsMoveMotion)9;
            note.effect.level = null;
            note.effect.pan.mode = (AlpsSpreadMode)9;
            note.effect.chaseCount = 0;
            note.effect.chaseEvery = -1;
            note.effect.randomCount = -4;
            note.effect.circleDirection = 0;
            note.effect.colors.Clear();
            note.effect.gobos = new List<AlpsGoboStop> { null, new AlpsGoboStop { goboIndex = 50 } };
            note.effect.trackUserName = null;
            note.effect.panSwing = null;
            note.effect.tiltSwing.first = float.NaN;
            note.effect.colorOffset = float.PositiveInfinity;
            var reversed = sequence.AddNote(track, AlpsEffectKind.Move, 0f, 1f);
            reversed.order = AlpsOrderMode.Reverse;
            reversed.effect = null;

            sequence.Sanitize();

            Assert.AreEqual(AlpsOrderMode.Normal, note.order, "A note has no random order.");
            Assert.AreEqual(AlpsFadeShape.Sine, note.shape);
            Assert.AreEqual(0f, note.lag);
            Assert.AreEqual(0f, note.repeat);
            Assert.AreEqual(0f, note.hit);
            Assert.AreEqual(0f, note.clipIn);
            Assert.AreEqual(1, note.fixtureGroupSize);
            Assert.AreEqual(0, note.group, "The group is gone.");
            Assert.AreEqual(2f, note.fadeIn, Tolerance, "The fades fit the note.");
            Assert.AreEqual(2f, note.fadeOut, Tolerance);
            Assert.AreEqual(AlpsBrightnessMotion.On, note.effect.brightnessMotion);
            Assert.AreEqual(AlpsMoveMotion.Fixed, note.effect.moveMotion);
            AssertSame(100f, note.effect.level);
            Assert.AreEqual(AlpsSpreadMode.Same, note.effect.pan.mode);
            Assert.AreEqual(1, note.effect.chaseCount);
            Assert.AreEqual(1, note.effect.chaseEvery);
            Assert.AreEqual(0, note.effect.randomCount);
            Assert.AreEqual(1, note.effect.circleDirection);
            Assert.AreEqual(1, note.effect.colors.Count, "A note has a colour at least.");
            Assert.AreEqual(Color.white, note.effect.colors[0].color);
            Assert.AreEqual(1, note.effect.gobos.Count);
            Assert.AreEqual(AlpsGoboStop.MaxIndex, note.effect.gobos[0].goboIndex);
            Assert.AreEqual(string.Empty, note.effect.trackUserName);
            AssertSame(40f, note.effect.panSwing);
            Assert.AreEqual(0f, note.effect.tiltSwing.first, "A broken end of a swing's amount takes its value.");
            Assert.AreEqual(0f, note.effect.colorOffset);

            Assert.AreEqual(AlpsOrderMode.Reverse, reversed.order);
            Assert.NotNull(reversed.effect, "A note without an effect gets its kind's default.");
        }

        [Test]
        public void Sanitize_MakesIdsUniqueAndKeepsTheNextOnePastThem()
        {
            var sequence = new AlpsSequence();
            var first = new AlpsSequenceTrack { id = 5 };
            var duplicate = new AlpsSequenceTrack { id = 5 };
            var unnumbered = new AlpsSequenceTrack { id = 0 };
            sequence.tracks.AddRange(new[] { first, duplicate, unnumbered });
            var a = new AlpsNote { id = 9, track = 5, kind = AlpsEffectKind.Move, length = 1f };
            var b = new AlpsNote { id = 9, track = 5, kind = AlpsEffectKind.Move, start = 1f, length = 1f };
            sequence.notes.AddRange(new[] { a, b });
            sequence.nextId = 2;

            sequence.Sanitize();

            var ids = new HashSet<int>();
            foreach (var track in sequence.tracks)
            {
                Assert.IsTrue(track.id > 0 && ids.Add(track.id), $"Track id {track.id} is unique.");
            }

            foreach (var note in sequence.notes)
            {
                Assert.IsTrue(note.id > 0 && ids.Add(note.id), $"Note id {note.id} is unique.");
            }

            Assert.AreEqual(5, first.id, "The first of two keeps the id.");
            Assert.AreSame(first, sequence.TrackOf(a));
            Assert.AreSame(first, sequence.TrackOf(b), "The notes stay with the first track.");
            foreach (var id in ids)
            {
                Assert.Less(id, sequence.nextId);
            }
        }

        [Test]
        public void Sanitize_KeepsAGroupWhoseIdATrackHas()
        {
            // Two branches merged that took the same next id: a track and a group share it.
            var sequence = new AlpsSequence();
            var track = new AlpsSequenceTrack { id = 3 };
            sequence.tracks.Add(track);
            var note = new AlpsNote { id = 4, track = 3, kind = AlpsEffectKind.Move, start = 1f, length = 1f, group = 3 };
            sequence.notes.Add(note);
            sequence.groups.Add(new AlpsNoteGroup { id = 3, start = 1f, span = 1f, length = 4f });
            sequence.nextId = 4;

            sequence.Sanitize();

            Assert.AreEqual(3, track.id, "The track keeps the id.");
            Assert.AreEqual(1, sequence.groups.Count, "The group is kept.");
            Assert.AreNotEqual(3, sequence.groups[0].id);
            Assert.AreEqual(sequence.groups[0].id, note.group, "Its note follows it to its new id.");
            Assert.AreEqual(4f, sequence.groups[0].length, "And it still plays its rounds.");
        }

        [Test]
        public void Sanitize_LeavesASanitizedGroupOffTheGridAsItIs()
        {
            foreach (var (start, length, rounds) in new[] { (10.3f, 1.7f, 3), (5.1f, 0.9f, 7), (33.33f, 2.2f, 5), (1.2345f, 1.1f, 4) })
            {
                var sequence = new AlpsSequence();
                var track = sequence.AddTrack();
                var note = sequence.AddNote(track, AlpsEffectKind.Move, start, length);
                var group = sequence.AddGroup(start, length, length * rounds);
                note.group = group.id;
                sequence.Sanitize();
                var once = (group.start, group.span, group.length);
                Assert.IsTrue(sequence.IsSanitized(), $"A group from {start} is sanitized after one call.");
                for (var i = 0; i < 20; i++)
                {
                    sequence.Sanitize();
                }

                Assert.AreEqual(once, (group.start, group.span, group.length), $"The group from {start} does not creep on.");
            }
        }

        [Test]
        public void Sanitize_KeepsGroupsAroundTheirNotes()
        {
            var sequence = new AlpsSequence();
            var track = sequence.AddTrack();
            var note = sequence.AddNote(track, AlpsEffectKind.Move, 3f, 2f);
            var group = sequence.AddGroup(4f, 0.5f, 1f);
            var empty = sequence.AddGroup(0f, 1f, 1f);
            note.group = group.id;

            sequence.Sanitize();

            Assert.IsNull(sequence.FindGroup(empty.id));
            Assert.AreEqual(3f, group.start, Tolerance);
            Assert.AreEqual(2f, group.span, Tolerance);
            Assert.AreEqual(4f, group.length, Tolerance, "Two rounds stay two rounds.");
        }

        [Test]
        public void IsSanitized_KnowsAValidSequence()
        {
            Assert.IsTrue(Filled().IsSanitized(), "Every field off its default is still valid.");
            Assert.IsTrue(new AlpsSequence().IsSanitized(), "So is an empty one.");

            // Whatever Sanitize leaves is valid, so the window's commits compile without a copy.
            var random = new System.Random(7);
            for (var i = 0; i < 200; i++)
            {
                var sequence = Filled();
                Break(sequence, random);
                Break(sequence, random);
                sequence.Sanitize();
                Assert.IsTrue(sequence.IsSanitized(), $"Sanitized sample {i} is valid.");
            }
        }

        [Test]
        public void IsSanitized_IsFalseWheneverSanitizeWouldChangeSomething()
        {
            var random = new System.Random(11);
            var caught = 0;
            for (var i = 0; i < 2000; i++)
            {
                var sequence = Filled();
                var broken = Break(sequence, random);
                var sanitized = new AlpsSequence(sequence);
                sanitized.Sanitize();
                var changes = Json(sanitized) != Json(sequence);
                if (sequence.IsSanitized())
                {
                    Assert.IsFalse(changes, $"Sanitize changes what IsSanitized let through: {broken}.");
                }
                else
                {
                    caught++;
                }
            }

            Assert.Greater(caught, 1000, "Most of what breaks a sequence is seen.");
        }

        /// <summary>Breaks one thing of <paramref name="sequence"/> the way a hand edit or an old asset might, and says what.</summary>
        private static string Break(AlpsSequence sequence, System.Random random)
        {
            // What an earlier break left is picked around, so breaks add up.
            var notes = sequence.notes.Where(n => n != null && n.effect != null && n.effect.colors != null && n.effect.colors.Count > 0
                && n.effect.gobos != null && n.effect.gobos.Count > 0 && n.effect.pan != null && n.effect.tilt != null
                && sequence.FindTrack(n.track) != null && sequence.FindTrack(n.track).lanes != null).ToList();
            var tracks = sequence.tracks.Where(t => t != null && t.lanes != null).ToList();
            if (notes.Count == 0 || tracks.Count == 0 || sequence.tempoChanges.Count(c => c != null) < 2 || sequence.groups.Count == 0 || sequence.groups[0] == null)
            {
                return "nothing left to break";
            }

            var note = notes[random.Next(notes.Count)];
            var effect = note.effect;
            var track = tracks[random.Next(tracks.Count)];
            var floats = new[] { float.NaN, float.PositiveInfinity, -1f, -0f, 0f, 1e6f, 0.001f };
            var value = floats[random.Next(floats.Length)];
            var which = random.Next(51);
            switch (which)
            {
                case 0: sequence.bpm = value; break;
                case 1: sequence.firstBeatSeconds = value; break;
                case 2: sequence.referenceVolume = value; break;
                case 3: sequence.gridBeats = value; break;
                case 4: sequence.pixelsPerBeat = value; break;
                case 5: sequence.tempoChanges.First(c => c != null).beat = value; break;
                case 6: sequence.tempoChanges.Last(c => c != null).bpm = value; break;
                case 7: sequence.tempoChanges.Reverse(); break;
                case 8: sequence.tempoChanges.Add(new AlpsTempoChange(sequence.tempoChanges.First(c => c != null).beat, 90f)); break;
                case 9: sequence.tempoChanges.Add(null); break;
                case 10: sequence.tracks.Add(null); break;
                case 11: sequence.notes.Add(null); break;
                case 12: sequence.groups.Add(null); break;
                case 13: track.id = random.Next(2) == 0 ? 0 : tracks[0].id + 1; break;
                case 14: note.id = notes[0].id; break;
                case 15: sequence.nextId = random.Next(3); break;
                case 16: track.lanes.Add((AlpsEffectKind)42); break;
                case 17: track.lanes.Reverse(); break;
                case 18: if (track.lanes.Count > 0) { track.lanes.Add(track.lanes[0]); } break;
                case 19: note.track = 999; break;
                case 20: note.kind = (AlpsEffectKind)42; break;
                case 21: note.start = value; break;
                case 22: note.length = value; break;
                case 23: sequence.FindTrack(note.track).lanes.Remove(note.kind); break;
                case 24: note.order = AlpsOrderMode.Random; break;
                case 25: note.shape = (AlpsFadeShape)9; break;
                case 26: note.fadeIn = value; break;
                case 27: note.fadeOut = value; break;
                case 28: note.lag = value; break;
                case 29: note.repeat = value; break;
                case 30: note.hit = value; break;
                case 31: note.clipIn = value; break;
                case 32: note.fixtureGroupSize = random.Next(3) - 1; break;
                case 33: note.group = random.Next(3) == 0 ? -1 : 4242; break;
                case 34: note.effect = null; break;
                case 35: effect.moveMotion = (AlpsMoveMotion)9; break;
                case 36: effect.level = null; break;
                case 37: effect.pan.mode = (AlpsSpreadMode)9; break;
                case 38: effect.tilt.second = value; break;
                case 39: effect.blackoutFadeOut = value; break;
                case 40: effect.circleDirection = random.Next(3) - 1; break;
                case 41: effect.trackUserName = null; break;
                case 42: effect.chaseCount = random.Next(3) - 1; break;
                case 43: effect.colors = random.Next(2) == 0 ? null : new List<AlpsColorStop>(); break;
                case 44: effect.colors[0].gradient = null; break;
                case 45: effect.gobos[0].goboIndex = random.Next(12) - 2; break;
                case 46: sequence.groups[0].start += random.Next(2) == 0 ? 0.5f : -0.5f; break;
                case 47: effect.panSwing = null; break;
                case 48: if (effect.tiltSwing != null) { effect.tiltSwing.second = value; } break;
                case 49: effect.colorOffset = value; break;
                default: note.fadeIn = note.FadeRoom; note.fadeOut = note.FadeRoom; break;
            }

            return $"case {which} with {value}";
        }

        // --- Helpers ---

        /// <summary>A sequence with something other than the default in every place.</summary>
        internal static AlpsSequence Filled()
        {
            var sequence = new AlpsSequence
            {
                bpm = 128f,
                firstBeatSeconds = 0.75f,
                referenceVolume = 0.5f,
                gridBeats = 0.5f,
                pixelsPerBeat = 40f,
            };
            AlpsTempoMap.SetChange(sequence, 32f, 140f);
            AlpsTempoMap.SetChange(sequence, 64f, 70f);

            var stage = sequence.AddTrack();
            stage.target.exposedName = new PropertyName("alps-test-stage");
            stage.expanded = false;
            var solo = sequence.AddTrack();

            var kinds = new[]
            {
                AlpsEffectKind.Move, AlpsEffectKind.Cone, AlpsEffectKind.Color, AlpsEffectKind.Brightness,
                AlpsEffectKind.Flicker, AlpsEffectKind.Gobo, AlpsEffectKind.Laser,
            };
            for (var i = 0; i < kinds.Length; i++)
            {
                var note = sequence.AddNote(i % 2 == 0 ? stage : solo, kinds[i], i, 4f + i, Effect(i));
                note.fadeIn = 0.5f;
                note.fadeOut = 0.25f;
                note.shape = AlpsFadeShape.Push;
                note.lag = 0.125f;
                note.repeat = 1f;
                note.hit = 0.75f;
                note.clipIn = 0.25f;
                note.fixtureGroupSize = 2;
                note.order = AlpsOrderMode.Reverse;
                note.symmetric = true;
            }

            var group = sequence.AddGroup(0f, 11f, 22f);
            sequence.notes[0].group = group.id;
            sequence.notes[2].group = group.id;
            sequence.NormalizeGroups();
            return sequence;
        }

        private static AlpsNoteEffect Effect(int seed)
        {
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.red, 0f), new GradientColorKey(Color.blue, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.5f, 1f) });

            return new AlpsNoteEffect
            {
                moveMotion = AlpsMoveMotion.Swing,
                pan = AlpsSpreadValue.Spread(-35f, 35f),
                tilt = AlpsSpreadValue.OddEven(20f, 45f),
                panSwing = AlpsSpreadValue.OddEven(22f, -22f),
                tiltSwing = new AlpsSpreadValue(5f),
                blackoutOnReturn = true,
                blackoutFadeIn = 0.25f,
                blackoutFadeOut = 0.5f,
                circleRadius = 20f,
                circleAspect = 1.5f,
                circleDirection = -1,
                randomPan = 30f,
                randomTilt = 10f,
                trackUserName = "Someone",
                trackSpeed = 3f,
                brightnessMotion = AlpsBrightnessMotion.Chase,
                level = AlpsSpreadValue.OddEven(100f, 0f),
                returnLevel = new AlpsSpreadValue(5f),
                chaseCount = 3,
                chaseEvery = 2,
                chaseBounce = true,
                randomCount = 0,
                colorMotion = AlpsColorMotion.Random,
                colors = new List<AlpsColorStop>
                {
                    new AlpsColorStop(new Color(0.2f, 0.5f, 1f)),
                    new AlpsColorStop { isGradient = true, gradient = gradient },
                },
                colorOffset = 0.75f,
                coneMotion = AlpsConeMotion.Sway,
                width = new AlpsSpreadValue(24f),
                returnWidth = AlpsSpreadValue.Spread(10f, 40f),
                randomMin = 4f,
                randomMax = 28f,
                flickerSpeed = 8f,
                flickerStrength = 0.6f,
                flickerFixtureStagger = 0.2f,
                gobos = new List<AlpsGoboStop> { new AlpsGoboStop(3), new AlpsGoboStop(AlpsGoboStop.OffIndex) },
                goboRotationBeats = 8f,
                goboFixtureStaggerDegrees = 15f,
                goboProjectionOff = true,
                laserFlatness = new AlpsSpreadValue(80f),
                laserBeams = AlpsSpreadValue.Spread(4f, 16f),
                laserThickness = new AlpsSpreadValue(40f),
                laserSpinBeats = 4f,
                seed = 17 + seed,
            };
        }

        private static AlpsNote Note(AlpsEffectKind kind)
        {
            return new AlpsNote { kind = kind, length = 1f, effect = AlpsNoteEffect.Create(kind) };
        }

        private static void AssertSame(float expected, AlpsSpreadValue value)
        {
            Assert.AreEqual(AlpsSpreadMode.Same, value.mode);
            Assert.AreEqual(expected, value.value);
            Assert.AreEqual(expected, value.first);
            Assert.AreEqual(expected, value.second);
        }

        internal static string Json(AlpsSequence sequence)
        {
            return EditorJsonUtility.ToJson(sequence);
        }

        // --- Telling a change ---

        [Test]
        public void SameAs_TellsEveryChangeASaveWouldWrite()
        {
            var sequence = new AlpsSequence();
            var track = sequence.AddTrack();
            sequence.firstBeatSeconds = 0.5f;
            AlpsTempoMap.SetChange(sequence, 16f, 150f);
            track.AddLane(AlpsEffectKind.Laser);
            var second = sequence.AddTrack(AlpsEffectKind.Move, AlpsEffectKind.Color);
            second.target.exposedName = new PropertyName("target-of-second");
            foreach (AlpsEffectKind kind in System.Enum.GetValues(typeof(AlpsEffectKind)))
            {
                var note = sequence.AddNote(track, kind, (int)kind * 4f, 2f);
                note.repeat = 0.5f;
                note.effect.trackUserName = "someone";
            }

            var colour = sequence.AddNote(second, AlpsEffectKind.Color, 40f, 4f);
            var gradient = new UnityEngine.Gradient();
            gradient.SetKeys(
                new[] { new UnityEngine.GradientColorKey(UnityEngine.Color.red, 0f), new UnityEngine.GradientColorKey(UnityEngine.Color.blue, 1f) },
                new[] { new UnityEngine.GradientAlphaKey(1f, 0f), new UnityEngine.GradientAlphaKey(1f, 1f) });
            colour.effect.colors.Add(new AlpsColorStop { isGradient = true, gradient = gradient });
            colour.effect.gobos.Add(new AlpsGoboStop(4));
            var group = sequence.AddGroup(48f, 4f, 16f);
            sequence.AddNote(second, AlpsEffectKind.Move, 48f, 2f).group = group.id;
            sequence.Sanitize();

            var copy = new AlpsSequence(sequence);
            Assert.IsTrue(sequence.SameAs(copy), "A deep copy is the same.");
            Assert.AreEqual(UnityEngine.JsonUtility.ToJson(sequence), UnityEngine.JsonUtility.ToJson(copy));

            var clip = UnityEngine.AudioClip.Create("Equality", 100, 1, 1000, false);
            try
            {
                var paths = new List<List<object>>();
                Paths(sequence, new List<object>(), paths);
                Assert.Greater(paths.Count, 200, "Every field of every note, track, group and change is tried.");
                foreach (var path in paths)
                {
                    var changed = new AlpsSequence(sequence);
                    Change(changed, path, clip);
                    var json = UnityEngine.JsonUtility.ToJson(sequence) == UnityEngine.JsonUtility.ToJson(changed);
                    Assert.AreEqual(json, sequence.SameAs(changed), "Changing " + Describe(path) + (json ? " changes nothing a save writes." : " is a change."));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(clip);
            }
        }

        private static bool IsLeaf(System.Type type)
        {
            return type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(UnityEngine.Color) || type == typeof(UnityEngine.Gradient)
                   || type == typeof(ExposedReference<AlpsTarget>) || typeof(UnityEngine.Object).IsAssignableFrom(type);
        }

        /// <summary>A path to every serialized field below <paramref name="node"/>, and to every list (to add to it).</summary>
        private static void Paths(object node, List<object> path, List<List<object>> paths)
        {
            if (node is IList list)
            {
                paths.Add(new List<object>(path) { "add" });
                for (var i = 0; i < list.Count; i++)
                {
                    if (list[i] == null)
                    {
                        continue;
                    }

                    var at = new List<object>(path) { i };
                    if (IsLeaf(list[i].GetType()))
                    {
                        paths.Add(at);
                    }
                    else
                    {
                        Paths(list[i], at, paths);
                    }
                }

                return;
            }

            foreach (var field in SerializedFields(node.GetType()))
            {
                var at = new List<object>(path) { field };
                var value = field.GetValue(node);
                if (IsLeaf(field.FieldType))
                {
                    paths.Add(at);
                }
                else if (value != null)
                {
                    Paths(value, at, paths);
                }
            }
        }

        private static void Change(object root, List<object> path, UnityEngine.Object anObject)
        {
            var node = root;
            for (var i = 0; i < path.Count - 1; i++)
            {
                node = path[i] is FieldInfo field ? field.GetValue(node) : ((IList)node)[(int)path[i]];
            }

            var last = path[path.Count - 1];
            if (last is string)
            {
                var list = (IList)node;
                var type = list.GetType().GetGenericArguments()[0];
                list.Add(IsLeaf(type) ? Changed(type, type.IsValueType ? System.Activator.CreateInstance(type) : null, anObject) : System.Activator.CreateInstance(type));
                return;
            }

            if (last is FieldInfo leaf)
            {
                // Through a copy, so a field of a struct is written back to it.
                leaf.SetValue(node, Changed(leaf.FieldType, leaf.GetValue(node), anObject));
            }
            else
            {
                var list = (IList)node;
                var index = (int)last;
                list[index] = Changed(list[index].GetType(), list[index], anObject);
            }
        }

        private static object Changed(System.Type type, object value, UnityEngine.Object anObject)
        {
            if (type == typeof(float))
            {
                return (float)value + 0.5f;
            }

            if (type == typeof(int))
            {
                return (int)value + 1;
            }

            if (type == typeof(bool))
            {
                return !(bool)value;
            }

            if (type == typeof(string))
            {
                return (string)value + "x";
            }

            if (type.IsEnum)
            {
                var values = System.Enum.GetValues(type);
                return values.GetValue((System.Array.IndexOf(values, value) + 1) % values.Length);
            }

            if (type == typeof(UnityEngine.Color))
            {
                var color = (UnityEngine.Color)value;
                return new UnityEngine.Color(color.r * 0.5f + 0.1f, color.g, color.b, color.a);
            }

            if (type == typeof(UnityEngine.Gradient))
            {
                var gradient = new UnityEngine.Gradient();
                gradient.SetKeys(
                    new[] { new UnityEngine.GradientColorKey(UnityEngine.Color.green, 0f), new UnityEngine.GradientColorKey(UnityEngine.Color.green, 0.7f) },
                    new[] { new UnityEngine.GradientAlphaKey(1f, 0f) });
                return gradient;
            }

            if (type == typeof(ExposedReference<AlpsTarget>))
            {
                var reference = (ExposedReference<AlpsTarget>)value;
                reference.exposedName = new PropertyName("another-" + reference.exposedName.GetHashCode());
                return reference;
            }

            if (typeof(UnityEngine.Object).IsAssignableFrom(type))
            {
                return value == null || !ReferenceEquals(value, anObject) ? anObject : null;
            }

            throw new System.NotSupportedException(type.Name);
        }

        private static string Describe(List<object> path)
        {
            return string.Join(".", path.Select(p => p is FieldInfo field ? field.Name : p.ToString()));
        }

        /// <summary>The fields Unity serializes on <paramref name="type"/> and the classes it derives from.</summary>
        private static IEnumerable<FieldInfo> SerializedFields(System.Type type)
        {
            for (var t = type; t != null && t != typeof(object); t = t.BaseType)
            {
                foreach (var field in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (!field.IsNotSerialized && !field.IsInitOnly && (field.IsPublic || field.IsDefined(typeof(SerializeField), false)))
                    {
                        yield return field;
                    }
                }
            }
        }
    }
}
