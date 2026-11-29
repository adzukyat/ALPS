using System.Collections.Generic;
using System.Linq;
using AdzukiSoft.ALPS.Editor;
using UnityEngine;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// What the layout tests measure, at its widest rather than at the model's defaults: shows
    /// for the ALPS Timeline's inspector pane (a note of every kind with spreads, a gradient, an
    /// open gobo picker and two values where a motion has them; one note; a track), and the
    /// container's arrangement.
    /// </summary>
    public static class AlpsInspectorFixture
    {
        /// <summary>
        /// A show for the view the layout audit names: "Notes" holds a note of every kind on one
        /// track, "Note" a brightness note, and "Track" an empty track whose row is touched.
        /// </summary>
        public static AlpsSequencerSample BuildShow(string view)
        {
            var sample = new AlpsSequencerSample(false);
            var sequence = sample.Sequence;
            sequence.bpm = 128f;
            var track = sequence.AddTrack(AlpsEffectKind.Move, AlpsEffectKind.Brightness);
            if (view == "Track")
            {
                return sample;
            }

            var brightness = sequence.AddNote(track, AlpsEffectKind.Brightness, 0f, 8f);
            brightness.effect.brightnessMotion = AlpsBrightnessMotion.Chase;
            brightness.effect.level = AlpsSpreadValue.Spread(100f, 40f);
            brightness.repeat = 1f;
            brightness.hit = 0.75f;
            brightness.fadeIn = 0.25f;
            brightness.fadeOut = 0.25f;
            brightness.lag = 0.125f;
            if (view == "Note")
            {
                return sample;
            }

            var move = sequence.AddNote(track, AlpsEffectKind.Move, 0f, 8f);
            move.effect.moveMotion = AlpsMoveMotion.Swing;
            move.effect.pan = AlpsSpreadValue.Spread(-45f, 45f);
            move.effect.tilt = AlpsSpreadValue.OddEven(20f, 60f);
            move.effect.blackoutOnReturn = true;
            move.effect.blackoutFadeIn = 0.125f;
            move.effect.blackoutFadeOut = 0.25f;
            move.repeat = 2f;
            move.fadeIn = 1f;
            move.fadeOut = 1f;

            var cone = sequence.AddNote(track, AlpsEffectKind.Cone, 0f, 8f);
            cone.effect.coneMotion = AlpsConeMotion.Sway;
            cone.effect.width = AlpsSpreadValue.Spread(8f, 30f);
            cone.fadeIn = 2f;
            cone.fadeOut = 2f;

            var color = sequence.AddNote(track, AlpsEffectKind.Color, 0f, 8f);
            color.effect.colors = new List<AlpsColorStop>
            {
                new AlpsColorStop(new Color32(0xE0, 0x4F, 0x5F, 0xFF)),
                new AlpsColorStop(new Color32(0x3F, 0xA9, 0xF5, 0xFF)),
                BuildGradientStop(),
                new AlpsColorStop(new Color32(0x10, 0x10, 0x14, 0xFF)),
            };

            sequence.AddNote(track, AlpsEffectKind.Flicker, 0f, 8f).fadeIn = 1f;
            var gobo = sequence.AddNote(track, AlpsEffectKind.Gobo, 0f, 8f);
            gobo.effect.gobos = new List<AlpsGoboStop> { new AlpsGoboStop(3), new AlpsGoboStop(AlpsGoboStop.OffIndex), new AlpsGoboStop(5) };
            gobo.effect.goboRotationBeats = 4f;
            gobo.effect.goboFixtureStaggerDegrees = 15f;

            var laser = sequence.AddNote(track, AlpsEffectKind.Laser, 0f, 8f);
            laser.effect.laserBeams = AlpsSpreadValue.Spread(4f, 16f);
            laser.effect.laserSpinBeats = 8f;
            sequence.Sanitize();
            return sample;
        }

        /// <summary>Selects what <see cref="BuildShow"/> made for <paramref name="view"/>: every note, or the track's row.</summary>
        public static void Select(AlpsSequencerWindow window, string view)
        {
            var sequence = window.Document.Sequence;
            if (view == "Track")
            {
                window.State.ClearSelection();
                window.State.SetRow(sequence.tracks[0].id, null);
                return;
            }

            window.State.Select(sequence.notes.Select(note => note.id));
        }

        /// <summary>
        /// An arrangement of <paramref name="shape"/> with its widest rows showing: a random
        /// order with its seed, a target to face, and spreads on values of every kind.
        /// </summary>
        public static AlpsArrangementSettings BuildArrangement(AlpsArrangementShape shape)
        {
            var settings = new AlpsArrangementSettings
            {
                shape = shape,
                spacing = AlpsArrangementSpacing.Centered,
                order = AlpsOrderMode.Random,
                seed = 12,
                facing = AlpsArrangementFacing.Target,
                sides = 8,
                columns = 6,
                lineStart = new Vector3(-12.5f, 3.25f, -0.125f),
                lineEnd = new Vector3(12.5f, 3.25f, 10.875f),
                target = new Vector3(0f, -4.5f, 12.75f),
            };

            settings.radius.hasSpread = true;
            settings.radius.spreadRange = new Vector2(3f, 12.5f);
            settings.sweep.value = 135f;
            settings.angle.value = -45f;
            settings.width.hasSpread = true;
            settings.width.spreadRange = new Vector2(24f, 8f);
            settings.depth.value = 12.25f;
            settings.height.hasSpread = true;
            settings.height.spreadRange = new Vector2(-2.5f, 4f);
            settings.rotationY.hasSpread = true;
            settings.rotationY.spreadRange = new Vector2(-135f, 90f);
            settings.rotationX.value = -35.5f;

            // The last row of a card with its spread open, so the card's end is measured
            // below a spread slider as well as below a value slider.
            settings.rotationZ.hasSpread = true;
            settings.rotationZ.spreadRange = new Vector2(15f, -15f);
            return settings;
        }

        private static AlpsColorStop BuildGradientStop()
        {
            var gradient = new Gradient();
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color32(0xB5, 0x6E, 0xE8, 0xFF), 0f),
                    new GradientColorKey(new Color32(0x3A, 0xE3, 0x7A, 0xFF), 1f),
                },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });

            return new AlpsColorStop { isGradient = true, gradient = gradient };
        }
    }
}
