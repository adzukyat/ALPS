using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The sliders of the ALPS Timeline's cards catch on snap points while dragged: every slider
    /// of every kind and motion has some, drawn as ticks under its rail, the values are the ones
    /// that mean something for what it sets, a drag near one lands on it exactly, and a typed
    /// value is taken as typed.
    /// </summary>
    public class AlpsSequencerSnapTests
    {
        private AlpsLanguage _language;
        private AlpsSequencerSample _sample;
        private AlpsSequencerWindow _window;
        private AlpsCardsHost _cards;

        [SetUp]
        public void SetUp()
        {
            _language = AlpsStrings.Language;
            AlpsStrings.Language = AlpsLanguage.English;
        }

        [TearDown]
        public void TearDown()
        {
            if (_cards != null)
            {
                _cards.Close();
            }

            if (_window != null)
            {
                _window.Close();
            }

            _sample?.Dispose();
            _sample = null;
            AlpsStrings.Language = _language;
            Undo.ClearAll();
        }

        /// <summary>A note per kind and motion on one track, which reaches every slider the cards build.</summary>
        private static List<AlpsNote> EveryMotion(AlpsSequence sequence)
        {
            var track = sequence.AddTrack(AlpsEffectKind.Move, AlpsEffectKind.Cone, AlpsEffectKind.Color, AlpsEffectKind.Brightness,
                AlpsEffectKind.Flicker, AlpsEffectKind.Gobo, AlpsEffectKind.Laser);
            var notes = new List<AlpsNote>();
            var beat = 0f;

            AlpsNote Add(AlpsEffectKind kind, System.Action<AlpsNote> setup)
            {
                var note = sequence.AddNote(track, kind, beat, 2f);
                note.fadeIn = 1f;
                note.fadeOut = 1f;
                setup(note);
                notes.Add(note);
                beat += 4f;
                return note;
            }

            foreach (var motion in new[] { AlpsMoveMotion.Fixed, AlpsMoveMotion.Swing, AlpsMoveMotion.Circle, AlpsMoveMotion.Random, AlpsMoveMotion.Track })
            {
                Add(AlpsEffectKind.Move, note => note.effect.moveMotion = motion);
            }

            foreach (var motion in new[] { AlpsBrightnessMotion.On, AlpsBrightnessMotion.Chase, AlpsBrightnessMotion.Random })
            {
                Add(AlpsEffectKind.Brightness, note => note.effect.brightnessMotion = motion);
            }

            foreach (var motion in new[] { AlpsColorMotion.Flow, AlpsColorMotion.Random })
            {
                Add(AlpsEffectKind.Color, note => note.effect.colorMotion = motion);
            }

            foreach (var motion in new[] { AlpsConeMotion.Fixed, AlpsConeMotion.Sway, AlpsConeMotion.Random })
            {
                Add(AlpsEffectKind.Cone, note => note.effect.coneMotion = motion);
            }

            Add(AlpsEffectKind.Flicker, note => { });
            Add(AlpsEffectKind.Gobo, note => { });
            Add(AlpsEffectKind.Laser, note => { });
            return notes;
        }

        private IEnumerator Open()
        {
            _sample = new AlpsSequencerSample(false);
            EveryMotion(_sample.Sequence);
            _sample.Sequence.Sanitize();
            _window = AlpsSequencerWindow.Open(_sample.director);
            _window.followTimeline = false;
            _window.position = new Rect(40, 40, 1400, 700);
            for (var i = 0; i < 6; i++)
            {
                yield return null;
            }

            _cards = AlpsCardsHost.Open(_window);
            yield return null;
        }

        private IEnumerator Show(AlpsNote note)
        {
            _window.State.Select(new[] { note.id });
            _cards.Cards.Rebuild();
            yield return null;
            yield return null;
        }

        private AlpsValueSlider Slider(string labelKey)
        {
            var label = AlpsStrings.Tr(labelKey);
            var slider = _cards.Cards.Query<AlpsValueSlider>().ToList().FirstOrDefault(s => s.label == label);
            Assert.IsNotNull(slider, "The cards show the slider " + labelKey + ".");
            return slider;
        }

        private static float[] Ticks(AlpsValueSlider slider)
        {
            var limit = slider.Limit;
            return slider.Snaps.Where(point => point > limit.x && point < limit.y).OrderBy(point => point).ToArray();
        }

        [UnityTest]
        public IEnumerator EverySliderOfTheCards_HasSnapPointsDrawnAsTicks()
        {
            yield return Open();
            var seen = new HashSet<string>();
            foreach (var note in _window.Document.Sequence.notes.ToList())
            {
                yield return Show(note);
                foreach (var slider in _cards.Cards.Query<AlpsValueSlider>().ToList())
                {
                    var where = note.kind + " " + NoteMotion(note) + ": " + slider.label;
                    seen.Add(note.kind + ":" + slider.label);
                    Assert.IsNotEmpty(Ticks(slider), where + " has snap points inside its limits.");
                    var ticks = slider.Query(className: AlpsSliderTrack.ussClassName + "__tick").ToList();
                    Assert.AreEqual(Ticks(slider).Length, ticks.Count, where + " draws a tick for each.");
                }
            }

            // Pan, tilt, the swing's two amounts, radius, the random ranges, level, return
            // level, width, return width, flicker's three, the gobo's stagger and the laser's three.
            Assert.GreaterOrEqual(seen.Count, 18, "Every slider was reached: " + string.Join(", ", seen));
        }

        private static string NoteMotion(AlpsNote note)
        {
            switch (note.kind)
            {
                case AlpsEffectKind.Move: return note.effect.moveMotion.ToString();
                case AlpsEffectKind.Brightness: return note.effect.brightnessMotion.ToString();
                case AlpsEffectKind.Color: return note.effect.colorMotion.ToString();
                case AlpsEffectKind.Cone: return note.effect.coneMotion.ToString();
                default: return string.Empty;
            }
        }

        [UnityTest]
        public IEnumerator Snaps_AreTheValuesThatMeanSomething()
        {
            yield return Open();
            var notes = _window.Document.Sequence.notes;

            yield return Show(notes.First(n => n.kind == AlpsEffectKind.Move && n.effect.moveMotion == AlpsMoveMotion.Swing));
            CollectionAssert.AreEqual(new[] { -135f, -90f, -45f, 0f, 45f, 90f, 135f }, Ticks(Slider("seq.insp.move.pan")), "Pan every 45 degrees.");
            CollectionAssert.AreEqual(new[] { -45f, 0f, 45f }, Ticks(Slider("seq.insp.move.tilt")));
            CollectionAssert.AreEqual(new[] { -90f, -45f, 0f, 45f, 90f }, Ticks(Slider("seq.insp.move.panSwing")), "A swing either way, through none.");
            CollectionAssert.AreEqual(new[] { -45f, 0f, 45f }, Ticks(Slider("seq.insp.move.tiltSwing")));

            yield return Show(notes.First(n => n.kind == AlpsEffectKind.Move && n.effect.moveMotion == AlpsMoveMotion.Random));
            CollectionAssert.AreEqual(new[] { 45f, 90f }, Ticks(Slider("seq.insp.move.panRange")));

            yield return Show(notes.First(n => n.kind == AlpsEffectKind.Brightness && n.effect.brightnessMotion == AlpsBrightnessMotion.On));
            CollectionAssert.AreEqual(new[] { 100f }, Ticks(Slider("seq.insp.dim.level")), "Full, of up to 200%.");
            CollectionAssert.AreEqual(new[] { 100f }, Ticks(Slider("seq.insp.dim.returnLevel")));

            yield return Show(notes.First(n => n.kind == AlpsEffectKind.Cone && n.effect.coneMotion == AlpsConeMotion.Fixed));
            CollectionAssert.AreEqual(new[] { 45f }, Ticks(Slider("common.width")));

            yield return Show(notes.First(n => n.kind == AlpsEffectKind.Flicker));
            CollectionAssert.AreEqual(new[] { 10f, 20f }, Ticks(Slider("common.speed")));
            CollectionAssert.AreEqual(new[] { 25f, 50f, 75f }, Ticks(Slider("effect.flicker.strength")));
            CollectionAssert.AreEqual(new[] { 0.5f, 1f, 1.5f }, Ticks(Slider("effect.fixtureStagger")));

            yield return Show(notes.First(n => n.kind == AlpsEffectKind.Gobo));
            CollectionAssert.AreEqual(new[] { 45f, 90f, 135f, 180f, 225f, 270f, 315f }, Ticks(Slider("effect.fixtureStagger")));

            yield return Show(notes.First(n => n.kind == AlpsEffectKind.Laser));
            CollectionAssert.AreEqual(new[] { 50f }, Ticks(Slider("effect.laser.flatness")));
            CollectionAssert.AreEqual(new[] { 8f, 16f, 32f, 64f }, Ticks(Slider("effect.laser.beams")));
            CollectionAssert.AreEqual(new[] { 25f, 50f, 75f }, Ticks(Slider("effect.laser.thickness")));
        }

        [UnityTest]
        public IEnumerator ADragCatchesOnASnap_ATypedValueIsTakenAsTyped()
        {
            yield return Open();
            var note = _window.Document.Sequence.notes.First(n => n.kind == AlpsEffectKind.Move && n.effect.moveMotion == AlpsMoveMotion.Fixed);
            var id = note.id;
            yield return Show(note);

            // Pressed a degree short of 45, the pan lands on 45.
            var track = Slider("seq.insp.move.pan").Q<AlpsSliderTrack>();
            var bounds = track.worldBound;
            Assert.Greater(bounds.width, 100f, "The slider is laid out.");
            var x = bounds.xMin + bounds.width * Mathf.InverseLerp(-180f, 180f, 44f);
            foreach (var type in new[] { EventType.MouseDown, EventType.MouseUp })
            {
                var system = new Event { type = type, mousePosition = new Vector2(x, bounds.center.y), button = 0, clickCount = 1 };
                using (var evt = type == EventType.MouseDown ? (EventBase)PointerDownEvent.GetPooled(system) : PointerUpEvent.GetPooled(system))
                {
                    _cards.Send(evt);
                }
            }

            Assert.AreEqual(45f, _window.Document.Sequence.FindNote(id).effect.pan.value, 1e-4f, "The thumb catches on 45 degrees.");

            // Typed, 44 stays 44.
            yield return Show(_window.Document.Sequence.FindNote(id));
            Slider("seq.insp.move.pan").Q<AlpsNumberBox>().value = 44f;
            Assert.AreEqual(44f, _window.Document.Sequence.FindNote(id).effect.pan.value, 1e-4f, "A typed value is not snapped.");
        }
    }
}
