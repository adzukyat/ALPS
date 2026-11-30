using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Editor
{
    public sealed partial class AlpsSequencerInspector
    {
        [Serializable]
        private class ColorList
        {
            public List<AlpsColorStop> stops;
        }

        [Serializable]
        private class GoboList
        {
            public List<AlpsGoboStop> stops;
        }

        /// <summary>
        /// A text field that stands for several notes. Unity empties a field showing a dash when
        /// it is focused and commits what it holds when the focus leaves, so a field only clicked
        /// into would give every note an empty name; here nothing typed leaves the notes as they
        /// are. And a name typed that is the shown note's own still reaches the others, which
        /// Unity's setter does not report (<see cref="AlpsMixedField"/>).
        /// </summary>
        private sealed class MixedTextField : TextField
        {
            public override string value
            {
                get => base.value;
                set
                {
                    if (showMixedValue && (string.IsNullOrEmpty(value) || value == mixedValueString))
                    {
                        return;
                    }

                    AlpsMixedField.Set(this, value, text => base.value = text);
                }
            }
        }

        /// <summary>How long after one colour picked the next one still joins its undo step, as the picker sends a colour per move.</summary>
        private const double PaletteJoinSeconds = 0.75;

        private double _lastPaletteEdit = double.NegativeInfinity;
        private string _lastPaletteKey;

        // --- Effect cards ---

        private void BuildEffect(AlpsSequence sequence, AlpsEffectKind kind, List<AlpsNote> notes)
        {
            var scope = new Scope(notes);
            var key = kind.ToString().ToLowerInvariant();
            var title = AlpsSequencerView.KindName(kind) + (notes.Count > 1 ? AlpsStrings.Tr("seq.insp.effect.count", notes.Count) : string.Empty);
            var card = Card(key, title, Description(kind), true);
            card.name = "alps-seq-card-effect-" + key;
            card.SetPasteAvailable(_effectClip != null && _effectClip.kind == kind);
            var shownId = notes[0].id;
            card.CopyRequested += () =>
            {
                var note = Sequence?.FindNote(shownId);
                if (note != null && note.effect != null)
                {
                    _effectClip = new EffectClip { kind = kind, effect = new AlpsNoteEffect(note.effect) };
                    RequestRebuild();
                }
            };
            card.PasteRequested += () =>
            {
                var clip = _effectClip;
                if (clip == null || clip.kind != kind)
                {
                    return;
                }

                Change("Paste ALPS Effect", scope, (s, targets) => targets.ForEach(note => note.effect = new AlpsNoteEffect(clip.effect)));
            };
            card.DeleteRequested += () => _view?.Edit("Delete ALPS Notes", s =>
            {
                var removed = false;
                foreach (var id in scope.ids)
                {
                    removed |= s.RemoveNote(id);
                }

                return removed;
            });

            var body = card.Body;
            switch (kind)
            {
                case AlpsEffectKind.Move: MoveBody(body, scope, notes); break;
                case AlpsEffectKind.Brightness: BrightnessBody(body, scope, notes); break;
                case AlpsEffectKind.Color: ColorBody(body, scope, notes); break;
                case AlpsEffectKind.Cone: ConeBody(body, scope, notes); break;
                case AlpsEffectKind.Flicker: FlickerBody(body, scope); break;
                case AlpsEffectKind.Gobo: GoboBody(body, scope, notes); break;
                case AlpsEffectKind.Laser: LaserBody(body, scope); break;
            }
        }

        /// <summary>What a motion change does besides itself: a swing or a sway picked for a note without fades gets half the note each.</summary>
        private void TwoFades(AlpsSequence sequence, List<AlpsNote> notes)
        {
            AlpsSequenceEditing.TwoFades(notes, AlpsSequenceEditing.Grid(sequence));
        }

        private static string[] Options(params string[] keys)
        {
            return keys.Select(key => AlpsStrings.Tr(key)).ToArray();
        }

        /// <summary>A "±" before a slider's track, for an amplitude either side.</summary>
        private static T PlusMinus<T>(T slider) where T : VisualElement
        {
            var input = slider.Q(className: BaseField<float>.inputUssClassName);
            input?.Insert(0, Unit("±"));
            return slider;
        }

        private AlpsStepper Seed(Scope scope)
        {
            var seed = Stepper(AlpsStrings.Tr("common.seed"), string.Empty, 1f, 0f, 9999f, scope, "Set ALPS Effect Seed",
                note => note.effect.seed, (note, value) => note.effect.seed = Mathf.Clamp(Mathf.RoundToInt(value), 0, 9999));
            seed.name = "alps-seq-insp-seed";
            return seed;
        }

        // --- A value that may spread over the fixtures ---

        /// <summary>
        /// One slider while every fixture takes the value, or the
        /// value at the first and last fixture (S) or of the odd and even ones (偶奇), with the two
        /// flags that switch between them.
        /// </summary>
        private VisualElement Spread(string label, string name, Scope scope, Func<AlpsNote, AlpsSpreadValue> pick, Vector2 limit, string unit, string format,
            Func<Vector2, float[]> snaps)
        {
            var notes = scope.Notes(Sequence);
            var shown = pick(notes[0]);
            var modeMixed = notes.Any(note => pick(note).mode != shown.mode);
            var undoName = "Set ALPS " + name;

            // One slider and the flags beside it, or a label and the two ends with the flags.
            var ends = shown.mode != AlpsSpreadMode.Same ? Row(label) : null;
            var row = ends ?? new VisualElement();
            var controls = ends != null ? ends.Controls : row;
            row.name = "alps-seq-insp-" + name.ToLowerInvariant().Replace(' ', '-');
            row.AddToClassList("alps-animatable__row");
            row.AddToClassList("alps-seq-insp__spread");
            if (shown.mode == AlpsSpreadMode.Same)
            {
                row.AddToClassList("alps-seq-insp__spread--slider");
                var slider = Slider(label, limit, unit, format, snaps, scope, undoName, note => pick(note).value, (note, value) => pick(note).value = value);
                slider.AddToClassList("alps-animatable__field");
                row.Add(slider);
            }
            else
            {
                var words = shown.mode == AlpsSpreadMode.Spread
                    ? new[] { "seq.insp.spread.first", "seq.insp.spread.last" }
                    : new[] { "seq.insp.spread.odd", "seq.insp.spread.even" };
                controls.Add(Unit(AlpsStrings.Tr(words[0])));
                var first = Number(unit, format, limit.x, limit.y, scope, undoName, note => pick(note).first, (note, value) => pick(note).first = value);
                first.name = "alps-seq-insp-spread-first";
                controls.Add(first);
                controls.Add(Unit(AlpsStrings.Tr(words[1])));
                var second = Number(unit, format, limit.x, limit.y, scope, undoName, note => pick(note).second, (note, value) => pick(note).second = value);
                second.name = "alps-seq-insp-spread-second";
                controls.Add(second);
                controls.Add(Grow());
            }

            controls.Add(SpreadFlag("S", AlpsStrings.Tr("seq.insp.spread.s.tip"), AlpsSpreadMode.Spread, modeMixed, shown.mode, scope, pick, undoName));
            controls.Add(SpreadFlag(AlpsStrings.Tr("seq.insp.spread.oddEven"), AlpsStrings.Tr("seq.insp.spread.oddEven.tip"), AlpsSpreadMode.OddEven, modeMixed, shown.mode, scope, pick, undoName));
            return row;
        }

        private AlpsRangeFlag SpreadFlag(string letter, string tip, AlpsSpreadMode mode, bool mixed, AlpsSpreadMode shownMode, Scope scope,
            Func<AlpsNote, AlpsSpreadValue> pick, string undoName)
        {
            var flag = new AlpsRangeFlag(letter, tip) { name = mode == AlpsSpreadMode.Spread ? "alps-seq-insp-flag-s" : "alps-seq-insp-flag-oddeven" };
            flag.AddToClassList("alps-spreadflag");
            flag.AddToClassList("alps-seq-insp__flag");
            flag.SetValueWithoutNotify(!mixed && shownMode == mode);
            flag.showMixedValue = mixed;
            flag.RegisterValueChangedCallback(evt =>
            {
                if (!IsOwnChange(evt, flag))
                {
                    return;
                }

                // The shown note decides, and what it had is written to all, so every selected note ends up alike.
                Change(undoName, scope, (s, targets) =>
                {
                    var shown = pick(targets[0]);
                    var next = shown.mode == mode ? AlpsSpreadMode.Same : mode;
                    var wasSame = shown.mode == AlpsSpreadMode.Same;
                    var value = shown.value;
                    var first = wasSame ? value : shown.first;
                    foreach (var note in targets)
                    {
                        var v = pick(note);
                        if (wasSame)
                        {
                            v.first = value;
                            v.second = value;
                        }

                        if (next == AlpsSpreadMode.Same)
                        {
                            v.value = first;
                        }

                        v.mode = next;
                    }
                });
            });
            return flag;
        }

        // --- Move ---

        private void MoveBody(VisualElement body, Scope scope, List<AlpsNote> notes)
        {
            var effect = notes[0].effect;
            var motion = effect.moveMotion;
            var tabs = Tabs(Options("seq.motion.move.fixed", "seq.motion.move.swing", "seq.motion.move.circle", "seq.motion.move.random", "seq.motion.move.track"),
                scope, "Set ALPS Move Motion", note => (int)note.effect.moveMotion, (note, value) => note.effect.moveMotion = (AlpsMoveMotion)value, TwoFades);
            tabs.name = "alps-seq-insp-motion";
            body.Add(tabs);

            if (motion != AlpsMoveMotion.Track)
            {
                var circle = motion == AlpsMoveMotion.Circle;
                body.Add(Spread(AlpsStrings.Tr(circle ? "effect.move.centerPan" : "seq.insp.move.pan"), "Pan", scope, note => note.effect.pan,
                    new Vector2(-180f, 180f), "°", "0.#", AlpsSequencerSnaps.Angles));
                body.Add(Spread(AlpsStrings.Tr(circle ? "effect.move.centerTilt" : "seq.insp.move.tilt"), "Tilt", scope, note => note.effect.tilt,
                    new Vector2(-90f, 90f), "°", "0.#", AlpsSequencerSnaps.Angles));
            }

            switch (motion)
            {
                case AlpsMoveMotion.Swing:
                {
                    // The amounts spread like pan and tilt, and a negative one swings the other way
                    // first, so odd and even fixtures can cross. The "±" stays on the one slider.
                    var panSwing = Spread(AlpsStrings.Tr("seq.insp.move.panSwing"), "Pan Swing", scope, note => note.effect.panSwing,
                        new Vector2(-120f, 120f), "°", "0.#", AlpsSequencerSnaps.Angles);
                    body.Add(effect.panSwing.mode == AlpsSpreadMode.Same ? PlusMinus(panSwing) : panSwing);
                    var tiltSwing = Spread(AlpsStrings.Tr("seq.insp.move.tiltSwing"), "Tilt Swing", scope, note => note.effect.tiltSwing,
                        new Vector2(-60f, 60f), "°", "0.#", AlpsSequencerSnaps.Angles);
                    body.Add(effect.tiltSwing.mode == AlpsSpreadMode.Same ? PlusMinus(tiltSwing) : tiltSwing);
                    var blackout = Toggle(AlpsStrings.Tr("effect.move.blackoutReturn"), scope, "Set ALPS Blackout On Return",
                        note => note.effect.blackoutOnReturn, (note, value) => note.effect.blackoutOnReturn = value);
                    blackout.name = "alps-seq-insp-blackout";
                    body.Add(blackout);
                    if (effect.blackoutOnReturn && notes.All(note => note.effect.blackoutOnReturn))
                    {
                        var fades = Row(AlpsStrings.Tr("seq.insp.move.blackoutFade"));
                        fades.Add(Unit(AlpsStrings.Tr("seq.insp.fade.in")));
                        fades.Add(Number(AlpsStrings.Tr("unit.beats"), "0.###", 0f, 32f, scope, "Set ALPS Blackout Fade",
                            note => note.effect.blackoutFadeIn, (note, value) => note.effect.blackoutFadeIn = value));
                        fades.Add(Unit(AlpsStrings.Tr("seq.insp.fade.out")));
                        fades.Add(Number(AlpsStrings.Tr("unit.beats"), "0.###", 0f, 32f, scope, "Set ALPS Blackout Fade",
                            note => note.effect.blackoutFadeOut, (note, value) => note.effect.blackoutFadeOut = value));
                        body.Add(fades);
                    }

                    body.Add(Hint(AlpsStrings.Tr("seq.insp.move.swing.hint")));
                    break;
                }
                case AlpsMoveMotion.Circle:
                {
                    body.Add(Slider(AlpsStrings.Tr("common.radius"), new Vector2(0f, 60f), "°", "0.#", AlpsSequencerSnaps.Angles, scope, "Set ALPS Circle",
                        note => note.effect.circleRadius, (note, value) => note.effect.circleRadius = value));
                    var aspect = Row(AlpsStrings.Tr("effect.move.aspect"));
                    aspect.Add(Number(string.Empty, "0.##", 0.1f, 4f, scope, "Set ALPS Circle",
                        note => note.effect.circleAspect, (note, value) => note.effect.circleAspect = value));
                    body.Add(aspect);
                    body.Add(Segments(AlpsStrings.Tr("seq.insp.move.direction"), Options("seq.insp.move.clockwise", "seq.insp.move.counterClockwise"),
                        scope, "Set ALPS Circle", note => note.effect.circleDirection >= 0 ? 0 : 1, (note, value) => note.effect.circleDirection = value == 0 ? 1 : -1));
                    body.Add(Hint(AlpsStrings.Tr("seq.insp.move.circle.hint")));
                    break;
                }
                case AlpsMoveMotion.Random:
                {
                    body.Add(PlusMinus(Slider(AlpsStrings.Tr("seq.insp.move.panRange"), new Vector2(0f, 120f), "°", "0.#", AlpsSequencerSnaps.Angles, scope, "Set ALPS Random Move",
                        note => note.effect.randomPan, (note, value) => note.effect.randomPan = value)));
                    body.Add(PlusMinus(Slider(AlpsStrings.Tr("seq.insp.move.tiltRange"), new Vector2(0f, 60f), "°", "0.#", AlpsSequencerSnaps.Angles, scope, "Set ALPS Random Move",
                        note => note.effect.randomTilt, (note, value) => note.effect.randomTilt = value)));
                    body.Add(Seed(scope));
                    body.Add(Hint(AlpsStrings.Tr("seq.insp.move.random.hint")));
                    break;
                }
                case AlpsMoveMotion.Track:
                {
                    var user = Row(AlpsStrings.Tr("effect.move.userName"));
                    var text = new MixedTextField { isDelayed = true, name = "alps-seq-insp-user" };
                    text.AddToClassList("alps-textbox");
                    Bind(text, scope, "Set ALPS Tracked User", note => note.effect.trackUserName ?? string.Empty, (note, value) => note.effect.trackUserName = value ?? string.Empty);
                    user.Add(text);
                    body.Add(user);
                    var speed = Row(AlpsStrings.Tr("effect.move.followSpeed"));
                    speed.Add(Number(string.Empty, "0.#", 0f, 50f, scope, "Set ALPS Follow Speed",
                        note => note.effect.trackSpeed, (note, value) => note.effect.trackSpeed = value));
                    body.Add(speed);
                    body.Add(Hint(AlpsStrings.Tr("seq.insp.move.track.hint")));
                    break;
                }
            }
        }

        // --- Brightness ---

        private void BrightnessBody(VisualElement body, Scope scope, List<AlpsNote> notes)
        {
            var motion = notes[0].effect.brightnessMotion;
            var tabs = Tabs(Options("seq.motion.brightness.on", "seq.motion.brightness.chase", "seq.motion.brightness.random"),
                scope, "Set ALPS Brightness Motion", note => (int)note.effect.brightnessMotion, (note, value) => note.effect.brightnessMotion = (AlpsBrightnessMotion)value, TwoFades);
            tabs.name = "alps-seq-insp-motion";
            body.Add(tabs);
            body.Add(Spread(AlpsStrings.Tr("seq.insp.dim.level"), "Level", scope, note => note.effect.level, new Vector2(0f, 200f), "%", "0", AlpsSequencerSnaps.Level));
            var lights = AlpsStrings.Tr("unit.light");
            switch (motion)
            {
                case AlpsBrightnessMotion.On:
                    // The return level shows only for notes with fades: without them a light is just on.
                    if (notes.Any(HasFade))
                    {
                        body.Add(Spread(AlpsStrings.Tr("seq.insp.dim.returnLevel"), "Return Level", scope, note => note.effect.returnLevel, new Vector2(0f, 200f), "%", "0",
                            AlpsSequencerSnaps.Level));
                        body.Add(Hint(AlpsStrings.Tr("seq.insp.dim.on.hint")));
                    }
                    else
                    {
                        body.Add(Hint(AlpsStrings.Tr("seq.insp.dim.flash.hint")));
                    }

                    break;
                case AlpsBrightnessMotion.Chase:
                    body.Add(Stepper(AlpsStrings.Tr("seq.insp.dim.count"), lights, 1f, 1f, 24f, scope, "Set ALPS Chase",
                        note => note.effect.chaseCount, (note, value) => note.effect.chaseCount = Mathf.Max(1, Mathf.RoundToInt(value))));
                    body.Add(Stepper(AlpsStrings.Tr("seq.insp.dim.every"), AlpsStrings.Tr("seq.insp.unit.every"), 1f, 1f, 64f, scope, "Set ALPS Chase",
                        note => note.effect.chaseEvery, (note, value) => note.effect.chaseEvery = Mathf.Max(1, Mathf.RoundToInt(value))));
                    body.Add(Toggle(AlpsStrings.Tr("seq.insp.dim.bounce"), scope, "Set ALPS Chase", note => note.effect.chaseBounce, (note, value) => note.effect.chaseBounce = value));
                    body.Add(Hint(AlpsStrings.Tr("seq.insp.dim.chase.hint")));
                    break;
                case AlpsBrightnessMotion.Random:
                    body.Add(Stepper(AlpsStrings.Tr("seq.insp.dim.count"), lights, 1f, 0f, 24f, scope, "Set ALPS Random Light",
                        note => note.effect.randomCount, (note, value) => note.effect.randomCount = Mathf.Max(0, Mathf.RoundToInt(value))));
                    body.Add(Seed(scope));
                    body.Add(Hint(AlpsStrings.Tr("seq.insp.dim.random.hint")));
                    break;
            }
        }

        // --- Colour ---

        private void ColorBody(VisualElement body, Scope scope, List<AlpsNote> notes)
        {
            var motion = notes[0].effect.colorMotion;
            var tabs = Tabs(Options("seq.motion.color.flow", "seq.motion.color.random"), scope, "Set ALPS Colour Motion",
                note => (int)note.effect.colorMotion, (note, value) => note.effect.colorMotion = (AlpsColorMotion)value, TwoFades);
            tabs.name = "alps-seq-insp-motion";
            body.Add(tabs);

            // The palette edits a copy of the shown note's colours, which every note then takes.
            var working = notes[0].effect.colors.Select(stop => new AlpsColorStop(stop)).ToList();
            string Json(List<AlpsColorStop> stops) => JsonUtility.ToJson(new ColorList { stops = stops });
            var shownJson = Json(working);
            var last = shownJson;
            var palette = new AlpsColorPalette(AlpsStrings.Tr("seq.insp.color.palette"), working,
                () => _memory.paletteSelection.TryGetValue("color", out var index) ? index : 0,
                index => _memory.paletteSelection["color"] = index) { name = "alps-seq-insp-palette" };

            // An empty palette plays white (the sanitizer fills it), so the last colour stays.
            palette.MinimumStops = 1;
            palette.SetMixed(notes.Skip(1).Any(note => Json(note.effect.colors) != shownJson));
            var shape = Shape(working);
            palette.Changed += () =>
            {
                var json = Json(working);
                if (json == last)
                {
                    // Only the selection inside the palette moved.
                    return;
                }

                last = json;
                var copy = working.Select(stop => new AlpsColorStop(stop)).ToList();
                var nextShape = Shape(working);
                var structural = nextShape != shape;
                shape = nextShape;
                PaletteChange("Set ALPS Colours", "color", scope, (s, targets) =>
                {
                    foreach (var note in targets)
                    {
                        note.effect.colors = copy.Select(stop => new AlpsColorStop(stop)).ToList();
                    }
                }, !structural);
            };
            body.Add(palette);

            if (motion == AlpsColorMotion.Random)
            {
                body.Add(Seed(scope));
            }
            else
            {
                // How many colours further each fixture in the order is; a random pick has no use for it.
                var offset = Stepper(AlpsStrings.Tr("effect.fixtureStagger"), AlpsStrings.Tr("unit.color"), 0.05f, -4f, 4f, scope, "Set ALPS Colour Offset",
                    note => note.effect.colorOffset, (note, value) => note.effect.colorOffset = value);
                offset.tooltip = AlpsStrings.Tr("seq.insp.color.offset.tip");
                offset.name = "alps-seq-insp-color-offset";
                body.Add(offset);
            }

            body.Add(Hint(AlpsStrings.Tr(motion == AlpsColorMotion.Random ? "seq.insp.color.random.hint" : "seq.insp.color.flow.hint")));
        }

        /// <summary>What of a palette changes how the inspector shows it: how many entries, and which are gradients.</summary>
        private static string Shape(List<AlpsColorStop> stops)
        {
            return string.Join(",", stops.Select(stop => stop.isGradient ? "g" : "c"));
        }

        /// <summary>
        /// An edit from a palette. Colours picked one after another in the picker, which sends
        /// one per move of the pointer, join one undo step, and the cards stay as they are, since
        /// building them again would cut the picker off from the field it edits.
        /// </summary>
        private void PaletteChange(string undoName, string key, Scope scope, Action<AlpsSequence, List<AlpsNote>> apply, bool quiet)
        {
            var now = EditorApplication.timeSinceStartup;
            var join = quiet && key == _lastPaletteKey && now - _lastPaletteEdit < PaletteJoinSeconds;
            _lastPaletteEdit = quiet ? now : double.NegativeInfinity;
            _lastPaletteKey = key;
            if (quiet)
            {
                _suppressRebuild++;
            }

            try
            {
                _view?.Edit(undoName, sequence =>
                {
                    var notes = scope.Notes(sequence);
                    if (notes.Count == 0)
                    {
                        return false;
                    }

                    apply(sequence, notes);
                    return true;
                }, !quiet, join);
            }
            finally
            {
                if (quiet)
                {
                    _suppressRebuild--;
                }
            }
        }

        // --- Cone ---

        private void ConeBody(VisualElement body, Scope scope, List<AlpsNote> notes)
        {
            var motion = notes[0].effect.coneMotion;
            var tabs = Tabs(Options("seq.motion.cone.fixed", "seq.motion.cone.sway", "seq.motion.cone.random"), scope, "Set ALPS Cone Motion",
                note => (int)note.effect.coneMotion, (note, value) => note.effect.coneMotion = (AlpsConeMotion)value, TwoFades);
            tabs.name = "alps-seq-insp-motion";
            body.Add(tabs);
            var limit = new Vector2(2f, 60f);
            if (motion != AlpsConeMotion.Random)
            {
                body.Add(Spread(AlpsStrings.Tr("common.width"), "Width", scope, note => note.effect.width, limit, "°", "0.#", AlpsSequencerSnaps.Angles));
            }

            if (motion == AlpsConeMotion.Sway)
            {
                body.Add(Spread(AlpsStrings.Tr("seq.insp.cone.returnWidth"), "Return Width", scope, note => note.effect.returnWidth, limit, "°", "0.#",
                    AlpsSequencerSnaps.Angles));
                body.Add(Hint(AlpsStrings.Tr("seq.insp.cone.sway.hint")));
            }
            else if (motion == AlpsConeMotion.Random)
            {
                var range = Row(AlpsStrings.Tr("seq.insp.cone.range"));
                range.Add(Unit(AlpsStrings.Tr("seq.insp.cone.min")));
                range.Add(Number("°", "0.#", limit.x, limit.y, scope, "Set ALPS Random Cone", note => note.effect.randomMin, (note, value) => note.effect.randomMin = value));
                range.Add(Unit(AlpsStrings.Tr("seq.insp.cone.max")));
                range.Add(Number("°", "0.#", limit.x, limit.y, scope, "Set ALPS Random Cone", note => note.effect.randomMax, (note, value) => note.effect.randomMax = value));
                body.Add(range);
                body.Add(Seed(scope));
                body.Add(Hint(AlpsStrings.Tr("seq.insp.cone.random.hint")));
            }
        }

        // --- Flicker, gobo and laser, as the clip inspector edits them ---

        private void FlickerBody(VisualElement body, Scope scope)
        {
            var speed = Slider(AlpsStrings.Tr("common.speed"), new Vector2(0f, 30f), string.Empty, "0.#", AlpsSequencerSnaps.FlickerSpeed, scope, "Set ALPS Flicker",
                note => note.effect.flickerSpeed, (note, value) => note.effect.flickerSpeed = Mathf.Max(0f, value));
            speed.AllowAboveLimit = true;
            body.Add(speed);
            body.Add(Slider(AlpsStrings.Tr("effect.flicker.strength"), new Vector2(0f, 100f), "%", "0", AlpsSequencerSnaps.Quarters, scope, "Set ALPS Flicker",
                note => note.effect.flickerStrength * 100f, (note, value) => note.effect.flickerStrength = Mathf.Clamp01(value / 100f)));
            var stagger = Slider(AlpsStrings.Tr("effect.fixtureStagger"), new Vector2(0f, 2f), string.Empty, "0.##", AlpsSequencerSnaps.Halves, scope, "Set ALPS Flicker",
                note => note.effect.flickerFixtureStagger, (note, value) => note.effect.flickerFixtureStagger = Mathf.Max(0f, value));
            stagger.AllowAboveLimit = true;
            body.Add(stagger);
            body.Add(Hint(AlpsStrings.Tr("seq.insp.flicker.hint")));
        }

        private void GoboBody(VisualElement body, Scope scope, List<AlpsNote> notes)
        {
            var working = notes[0].effect.gobos.Select(stop => new AlpsGoboStop(stop)).ToList();
            string Json(List<AlpsGoboStop> stops) => JsonUtility.ToJson(new GoboList { stops = stops });
            var shownJson = Json(working);
            var last = shownJson;
            var palette = new AlpsGoboPalette(AlpsStrings.Tr("seq.insp.gobo.palette"), working,
                () => _memory.paletteSelection.TryGetValue("gobo", out var index) ? index : 0,
                index => _memory.paletteSelection["gobo"] = index,
                () => _memory.goboPickerOpen,
                open => _memory.goboPickerOpen = open) { name = "alps-seq-insp-gobos" };
            palette.MinimumStops = 1;
            palette.SetMixed(notes.Skip(1).Any(note => Json(note.effect.gobos) != shownJson));
            palette.Changed += () =>
            {
                var json = Json(working);
                if (json == last)
                {
                    return;
                }

                last = json;
                var copy = working.Select(stop => new AlpsGoboStop(stop)).ToList();
                PaletteChange("Set ALPS Gobos", "gobo", scope, (s, targets) =>
                {
                    foreach (var note in targets)
                    {
                        note.effect.gobos = copy.Select(stop => new AlpsGoboStop(stop)).ToList();
                    }
                }, false);
            };
            body.Add(palette);

            // On shows the projection, which the model stores as off.
            var projection = Toggle(AlpsStrings.Tr("effect.gobo.projection"), scope, "Set ALPS Gobo Projection",
                note => !note.effect.goboProjectionOff, (note, value) => note.effect.goboProjectionOff = !value);
            projection.name = "alps-seq-insp-projection";
            body.Add(projection);

            var rotation = new AlpsStepper(AlpsStrings.Tr("effect.gobo.rotationSpeed"), AlpsStrings.Tr("unit.beats"), 1f, AlpsStrings.Tr("effect.gobo.perTurn"))
            {
                Minimum = 0f,
                Subdivides = true,
                name = "alps-seq-insp-gobo-rotation",
            };
            Bind(rotation, scope, "Set ALPS Gobo Rotation", note => note.effect.goboRotationBeats, (note, value) => note.effect.goboRotationBeats = Mathf.Max(0f, value));
            body.Add(rotation);

            var stagger = Slider(AlpsStrings.Tr("effect.fixtureStagger"), new Vector2(0f, 360f), "°", "0", AlpsSequencerSnaps.Angles, scope, "Set ALPS Gobo Stagger",
                note => note.effect.goboFixtureStaggerDegrees, (note, value) => note.effect.goboFixtureStaggerDegrees = value);
            stagger.AllowAboveLimit = true;
            body.Add(stagger);
            body.Add(Hint(AlpsStrings.Tr("seq.insp.gobo.hint")));
        }

        private void LaserBody(VisualElement body, Scope scope)
        {
            var flatness = Spread(AlpsStrings.Tr("effect.laser.flatness"), "Laser Flatness", scope, note => note.effect.laserFlatness, new Vector2(0f, 100f), "%", "0",
                AlpsSequencerSnaps.Half);
            flatness.tooltip = AlpsStrings.Tr("effect.laser.flatness.tip");
            body.Add(flatness);
            body.Add(Spread(AlpsStrings.Tr("effect.laser.beams"), "Laser Beams", scope, note => note.effect.laserBeams,
                new Vector2(AlpsShowPlayer.LaserMinBeams, AlpsShowPlayer.LaserMaxBeams), string.Empty, "0", AlpsSequencerSnaps.LaserBeams));
            body.Add(Spread(AlpsStrings.Tr("effect.laser.thickness"), "Laser Thickness", scope, note => note.effect.laserThickness, new Vector2(0f, 100f), "%", "0",
                AlpsSequencerSnaps.Quarters));

            var rotation = new AlpsStepper(AlpsStrings.Tr("effect.gobo.rotationSpeed"), AlpsStrings.Tr("unit.beats"), 1f, AlpsStrings.Tr("effect.gobo.perTurn"))
            {
                Minimum = 0f,
                Subdivides = true,
                name = "alps-seq-insp-laser-spin",
            };
            Bind(rotation, scope, "Set ALPS Laser Spin", note => note.effect.laserSpinBeats, (note, value) => note.effect.laserSpinBeats = Mathf.Max(0f, value));
            body.Add(rotation);
            body.Add(Hint(AlpsStrings.Tr("seq.insp.laser.hint")));
        }
    }

    /// <summary>
    /// The points the sliders of the ALPS Timeline's cards catch on while dragged, by what they
    /// set: whole turns of 45 degrees (90 or 180 where that crowds the track) for angles, 100%
    /// for a light's level, quarters for a share, a half for a laser's flatness, round beam
    /// counts, and round steps for flicker. Every slider of the cards takes one of them.
    /// </summary>
    internal static class AlpsSequencerSnaps
    {
        /// <summary>Pan, tilt, swings, radius, random ranges, cone widths and stagger in degrees.</summary>
        public static float[] Angles(Vector2 limit)
        {
            return AlpsSnapPoints.Angles(limit);
        }

        /// <summary>A level up to 200%: full, where the light is as the fixture made it.</summary>
        public static float[] Level(Vector2 limit)
        {
            return AlpsSnapPoints.Multiples(limit, 100f);
        }

        /// <summary>A share from 0 to 100%: a quarter, a half, three quarters.</summary>
        public static float[] Quarters(Vector2 limit)
        {
            return AlpsSnapPoints.Multiples(limit, 25f);
        }

        /// <summary>A laser's flatness: halfway between a round cone and a fan.</summary>
        public static float[] Half(Vector2 limit)
        {
            return AlpsSnapPoints.Multiples(limit, 50f);
        }

        /// <summary>A laser's beams: 8, 16, 32 and 64.</summary>
        public static float[] LaserBeams(Vector2 limit)
        {
            return new[] { 8f, 16f, 32f, 64f };
        }

        /// <summary>Flicker's speed: every 10.</summary>
        public static float[] FlickerSpeed(Vector2 limit)
        {
            return AlpsSnapPoints.Multiples(limit, 10f);
        }

        /// <summary>Flicker's stagger between fixtures: every half.</summary>
        public static float[] Halves(Vector2 limit)
        {
            return AlpsSnapPoints.Multiples(limit, 0.5f);
        }
    }
}
