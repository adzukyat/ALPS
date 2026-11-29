using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AdzukiSoft.ALPS.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// The controls the ALPS Timeline's inspector and the container's arrangement are built
    /// from, each on its own: sliders and their snaps, typed values past a limit, resetting to a
    /// default, the stepper's ladder, the number box's expressions, the colour and gobo palettes
    /// and the vector icons.
    /// </summary>
    public class AlpsInspectorControlTests
    {
        private AlpsLanguage _language;

        [SetUp]
        public void PinLanguage()
        {
            _language = AlpsStrings.Language;
            AlpsStrings.Language = AlpsLanguage.English;
        }

        [TearDown]
        public void RestoreLanguage()
        {
            AlpsStrings.Language = _language;
        }

        // --- Sliders ---

        [Test]
        public void ValueSlider_FillsFromZeroWhenTheLimitsSpanIt()
        {
            VisualElement Fill(AlpsValueSlider slider) => slider.Q(className: "alps-slider__fill");

            var signed = new AlpsValueSlider("signed", new Vector2(-10f, 10f));
            signed.SetValueWithoutNotify(5f);
            Assert.AreEqual(50f, Fill(signed).style.left.value.value, 0.01f, "The fill starts at zero.");
            Assert.AreEqual(25f, Fill(signed).style.right.value.value, 0.01f);

            signed.SetValueWithoutNotify(-5f);
            Assert.AreEqual(25f, Fill(signed).style.left.value.value, 0.01f, "Negative values fill to the left of zero.");
            Assert.AreEqual(50f, Fill(signed).style.right.value.value, 0.01f);

            var positive = new AlpsValueSlider("positive", new Vector2(0f, 10f));
            positive.SetValueWithoutNotify(5f);
            Assert.AreEqual(0f, Fill(positive).style.left.value.value, 0.01f, "Without negatives the fill starts at the left edge.");
            Assert.AreEqual(50f, Fill(positive).style.right.value.value, 0.01f);
        }

        [Test]
        public void ValueSlider_MarksSnapPointsInsideTheLimits()
        {
            List<float> Ticks(VisualElement slider) => slider.Query(className: "alps-slider__tick").ToList()
                .Select(t => t.style.left.value.value)
                .ToList();

            var tilt = new AlpsValueSlider("Tilt", new Vector2(-90f, 90f), "°");
            tilt.Snaps = AlpsSnapPoints.Angles(tilt.Limit);
            CollectionAssert.AreEqual(new[] { 25f, 50f, 75f }, Ticks(tilt), "45 degree steps without the limits.");

            var pan = new AlpsRangeSlider("Pan", new Vector2(-360f, 360f), "°");
            pan.Snaps = AlpsSnapPoints.Angles(pan.Limit);
            Assert.AreEqual(7, Ticks(pan).Count, "Dense angle steps widen to 90 degrees.");

            var ratio = new AlpsValueSlider("ratio", new Vector2(0f, 100f)) { Snaps = new[] { 0f, 50f, 100f } };
            CollectionAssert.AreEqual(new[] { 50f }, Ticks(ratio), "Points on the limits get no tick.");

            ratio.Limit = new Vector2(0f, 200f);
            CollectionAssert.AreEqual(new[] { 25f, 50f }, Ticks(ratio), "A wider limit brings the dropped point back.");

            CollectionAssert.IsEmpty(AlpsSnapPoints.Zero(new Vector2(0f, 1f)));
            CollectionAssert.AreEqual(new[] { 0f }, AlpsSnapPoints.Zero(new Vector2(-1f, 1f)));
        }

        [Test]
        public void Sliders_TakeTypedValuesPastTheUpperLimitOnlyWhenAllowed()
        {
            VisualElement Thumb(VisualElement slider) => slider.Q(className: "alps-slider__thumb");

            var closed = new AlpsValueSlider("closed", new Vector2(0f, 50f));
            closed.SetValueWithoutNotify(120f);
            Assert.AreEqual(50f, closed.value, "Without the option the limit holds.");

            var open = new AlpsValueSlider("open", new Vector2(0f, 50f)) { AllowAboveLimit = true };
            open.SetValueWithoutNotify(120f);
            Assert.AreEqual(120f, open.value);
            Assert.AreEqual(100f, Thumb(open).style.left.value.value, 0.01f, "The thumb rests at the right end.");
            open.SetValueWithoutNotify(-5f);
            Assert.AreEqual(0f, open.value, "The lower limit still holds.");

            var range = new AlpsRangeSlider("range", new Vector2(0f, 50f)) { AllowAboveLimit = true };
            range.SetValueWithoutNotify(new Vector2(10f, 120f));
            Assert.AreEqual(new Vector2(10f, 120f), range.value);

            var snaps = new AlpsSliderSnaps();
            snaps.Normalize(new Vector2(0f, 50f));
            Assert.AreEqual(120f, AlpsValueSlider.EndAt(snaps, new Vector2(0f, 50f), 1f, 120f, true, false),
                "An end past the limit stays while its thumb is not moved off the right end.");
            Assert.AreEqual(50f, AlpsValueSlider.EndAt(snaps, new Vector2(0f, 50f), 1f, 120f, false, false));
            Assert.AreEqual(25f, AlpsValueSlider.EndAt(snaps, new Vector2(0f, 50f), 0.5f, 120f, true, false));

            var signed = new AlpsValueSlider("signed", new Vector2(-90f, 90f)) { AllowBelowLimit = true };
            signed.SetValueWithoutNotify(-135f);
            Assert.AreEqual(-135f, signed.value, "The lower limit opens the same way.");
            Assert.AreEqual(0f, Thumb(signed).style.left.value.value, 0.01f, "The thumb rests at the left end.");
            signed.SetValueWithoutNotify(135f);
            Assert.AreEqual(90f, signed.value, "Opening one side leaves the other as it was.");

            var signedRange = new AlpsRangeSlider("signed range", new Vector2(-90f, 90f)) { AllowAboveLimit = true, AllowBelowLimit = true };
            signedRange.SetValueWithoutNotify(new Vector2(-135f, 120f));
            Assert.AreEqual(new Vector2(-135f, 120f), signedRange.value);
            Assert.AreEqual(-135f, AlpsValueSlider.EndAt(snaps, new Vector2(-90f, 90f), 0f, -135f, false, true),
                "An end past the lower limit stays while its thumb is not moved off the left end.");
            Assert.AreEqual(-90f, AlpsValueSlider.EndAt(snaps, new Vector2(-90f, 90f), 0f, -135f, true, false));
        }

        [Test]
        public void SliderTrack_SnapsOnlyWithinTheThreshold()
        {
            var snaps = new[] { 0.25f, 0.5f };
            Assert.AreEqual(0.5f, AlpsSliderTrack.Snap(0.52f, snaps, 0.03f));
            Assert.AreEqual(0.25f, AlpsSliderTrack.Snap(0.23f, snaps, 0.03f));
            Assert.AreEqual(0.4f, AlpsSliderTrack.Snap(0.4f, snaps, 0.03f), "Far from every point the value is kept.");
            Assert.AreEqual(0.52f, AlpsSliderTrack.Snap(0.52f, AlpsSnapPoints.None, 0.03f));
        }

        [Test]
        public void SliderTrack_SlidesARangeWithoutChangingItsWidth()
        {
            var none = AlpsSnapPoints.None;
            AssertVector(new Vector2(0.4f, 0.6f), AlpsSliderTrack.Slide(0.2f, 0.4f, 0.4f, none, 0f), "The width is kept.");
            AssertVector(new Vector2(0f, 0.2f), AlpsSliderTrack.Slide(0.2f, 0.4f, -0.3f, none, 0f), "The low end stops at the left edge.");
            AssertVector(new Vector2(0.8f, 1f), AlpsSliderTrack.Slide(0.2f, 0.4f, 0.95f, none, 0f), "The high end stops at the right edge.");

            var snaps = new[] { 0.5f, 0.75f };
            AssertVector(new Vector2(0.5f, 0.7f), AlpsSliderTrack.Slide(0.2f, 0.4f, 0.51f, snaps, 0.03f), "The low end snaps.");
            AssertVector(new Vector2(0.55f, 0.75f), AlpsSliderTrack.Slide(0.2f, 0.4f, 0.54f, snaps, 0.03f), "The high end snaps.");
            AssertVector(new Vector2(0.5f, 0.74f), AlpsSliderTrack.Slide(0.2f, 0.44f, 0.49f, snaps, 0.03f), "The smaller shift wins.");
        }

        private static void AssertVector(Vector2 expected, Vector2 actual, string message)
        {
            Assert.AreEqual(expected.x, actual.x, 0.0001f, message);
            Assert.AreEqual(expected.y, actual.y, 0.0001f, message);
        }

        [Test]
        public void Sliders_ResetToTheirDefaultValue()
        {
            var single = new AlpsValueSlider("single", new Vector2(0f, 10f));
            single.SetValueWithoutNotify(7f);
            single.ResetToDefault();
            Assert.AreEqual(7f, single.value, "Without a default the value stays.");

            single.DefaultValue = 3f;
            single.ResetToDefault();
            Assert.AreEqual(3f, single.value);

            var range = new AlpsRangeSlider("range", new Vector2(0f, 10f)) { DefaultValue = new Vector2(2f, 8f) };
            range.SetValueWithoutNotify(new Vector2(4f, 6f));
            range.ResetToDefault(AlpsSliderTrack.ThumbLow);
            Assert.AreEqual(new Vector2(2f, 6f), range.value, "Only the clicked end comes back.");
            range.ResetToDefault(AlpsSliderTrack.ThumbHigh);
            Assert.AreEqual(new Vector2(2f, 8f), range.value);

            range.SetValueWithoutNotify(new Vector2(0f, 1f));
            range.ResetToDefault(AlpsSliderTrack.ThumbLow);
            Assert.AreEqual(new Vector2(2f, 8f), range.value, "An end that would pass the other brings back the whole range.");

            range.EndsCanCross = true;
            range.SetValueWithoutNotify(new Vector2(9f, 1f));
            range.ResetToDefault(AlpsSliderTrack.ThumbLow);
            Assert.AreEqual(new Vector2(2f, 1f), range.value, "Ends that may cross come back one at a time either way round.");
        }

        // --- A value row of the arrangement ---

        [UnityTest]
        public IEnumerator AnimatableRow_SpreadsBothWaysAndKeepsTheLookWhenSTurnsOn()
        {
            var model = new AlpsAnimatableValue(10f, new Vector2(-30f, 60f));
            var row = new AlpsAnimatableView("Height", model, null);
            var spread = row.Q<AlpsRangeSlider>(className: "alps-animatable__spread");
            Assert.AreEqual(new Vector2(-30f, 60f), spread.Limit, "A spread sets values, so it keeps the value's limits.");
            Assert.IsTrue(spread.EndsCanCross, "The first child may take the larger value.");

            // ChangeEvent only fires on a panel, so this runs inside a real window.
            var window = ScriptableObject.CreateInstance<PanelHostWindow>();
            window.hideFlags = HideFlags.HideAndDontSave;
            window.ShowUtility();
            try
            {
                window.rootVisualElement.Add(row);
                yield return null;

                var flag = row.Q<AlpsRangeFlag>();
                flag.value = true;
                Assert.IsTrue(model.hasSpread);
                Assert.AreEqual(new Vector2(10f, 10f), model.spreadRange, "The value becomes a closed spread, so nothing moves.");
                Assert.AreEqual(DisplayStyle.Flex, spread.parent.style.display.value);

                // A spread with something in it is kept through the flag.
                model.spreadRange = new Vector2(0f, 40f);
                flag.value = false;
                flag.value = true;
                Assert.AreEqual(new Vector2(0f, 40f), model.spreadRange);
            }
            finally
            {
                window.Close();
                Object.DestroyImmediate(window);
            }
        }

        // --- Stepper and number box ---

        [Test]
        public void Stepper_SubdividesBelowOneBeat()
        {
            float Down(float value) => AlpsStepper.StepDown(value, 1f, true);
            float Up(float value) => AlpsStepper.StepUp(value, 1f, true);

            Assert.AreEqual(2f, Down(3f));
            Assert.AreEqual(1f, Down(1.5f), "A step down lands on one beat before it halves.");
            Assert.AreEqual(0.5f, Down(1f));
            Assert.AreEqual(0.25f, Down(0.5f));
            Assert.AreEqual(0.125f, Down(0.25f));
            Assert.AreEqual(0.0625f, Down(0.125f));
            Assert.AreEqual(0f, Down(0.0625f), "Past a sixteenth comes zero.");
            Assert.AreEqual(0.25f, Down(0.3f), "An odd value snaps onto the ladder.");
            Assert.AreEqual(-0.0625f, Down(0f), "Below zero mirrors the ladder.");
            Assert.AreEqual(-2f, Down(-1f));

            Assert.AreEqual(0.0625f, Up(0f));
            Assert.AreEqual(0.125f, Up(0.0625f));
            Assert.AreEqual(1f, Up(0.5f));
            Assert.AreEqual(1f, Up(0.75f));
            Assert.AreEqual(2f, Up(1f));
            Assert.AreEqual(-0.5f, Up(-1f));
            Assert.AreEqual(0f, Up(-0.0625f));

            Assert.AreEqual(0f, AlpsStepper.StepDown(1f, 1f, false), "Without subdividing a step stays a step.");
            Assert.AreEqual(2f, AlpsStepper.StepUp(1f, 1f, false));
        }

        [Test]
        public void NumberBox_ReadsSimpleExpressions()
        {
            float Parse(string text, string unit = "拍")
            {
                Assert.IsTrue(AlpsNumberBox.TryParse(text, unit, out var result), text);
                return result;
            }

            Assert.AreEqual(4f, Parse("4"));
            Assert.AreEqual(1f / 3f, Parse("1/3"), 0.0001f);
            Assert.AreEqual(240f, Parse("120*2", "BPM"));
            Assert.AreEqual(2f, Parse("(4+2)/3"), 0.0001f);
            Assert.AreEqual(-0.5f, Parse("-1/2"), 0.0001f);
            Assert.AreEqual(0.75f, Parse("3/4 拍"), 0.0001f, "The unit left on an entry is dropped.");
            Assert.AreEqual(25f, Parse("50/2%", "%"), 0.0001f);
            Assert.AreEqual(0.5f, Parse("１／２"), 0.0001f, "Full width entries from an IME read the same.");
            Assert.AreEqual(6f, Parse("3×2"), 0.0001f);
            Assert.AreEqual(4f, Parse("4拍"), "An entry with its unit still commits.");
            Assert.AreEqual(12f, Parse("12 beats"), "A number followed by words reads as the number.");

            Assert.IsFalse(AlpsNumberBox.TryParse("abc", "拍", out _));
            Assert.IsFalse(AlpsNumberBox.TryParse("1/0", "拍", out _), "Infinity is not a value.");
            Assert.IsFalse(AlpsNumberBox.TryParse(string.Empty, "拍", out _));
        }

        // --- Palettes ---

        /// <summary>What a palette edits and which entry it has selected, as the inspector holds them.</summary>
        private sealed class Held<TStop>
        {
            public readonly List<TStop> stops = new List<TStop>();
            public int selected = -1;
            public bool pickerOpen;
        }

        private static AlpsColorPalette ColorPalette(Held<AlpsColorStop> held)
        {
            return new AlpsColorPalette("Colours", held.stops, () => held.selected, index => held.selected = index);
        }

        private static AlpsGoboPalette GoboPalette(Held<AlpsGoboStop> held)
        {
            return new AlpsGoboPalette("Gobos", held.stops, () => held.selected, index => held.selected = index,
                () => held.pickerOpen, open => held.pickerOpen = open);
        }

        /// <summary>Red, green (selected) and blue.</summary>
        private static AlpsColorPalette ThreeColours(out Held<AlpsColorStop> held)
        {
            held = new Held<AlpsColorStop>();
            held.stops.Add(new AlpsColorStop(Color.red));
            held.stops.Add(new AlpsColorStop(Color.green));
            held.stops.Add(new AlpsColorStop(Color.blue));
            held.selected = 1;
            return ColorPalette(held);
        }

        [Test]
        public void Palettes_WithNothingInThemShowOnlyTheActionTiles()
        {
            var colors = ColorPalette(new Held<AlpsColorStop>());
            var gobos = GoboPalette(new Held<AlpsGoboStop>());
            foreach (var palette in new VisualElement[] { colors, gobos })
            {
                var swatches = palette.Query(className: "alps-swatch").ToList();
                Assert.AreEqual(2, swatches.Count, "Only ＋ and 🗑 on an empty palette.");
                Assert.IsTrue(swatches.All(s => s.ClassListContains("alps-swatch--action")));
                Assert.IsTrue(swatches[1].ClassListContains("alps-swatch--disabled"), "🗑 has nothing to delete.");
                Assert.AreEqual(DisplayStyle.None, palette.Q(className: "alps-palette__editor").style.display.value);
            }

            Assert.IsFalse(colors.CanDelete);
        }

        [Test]
        public void ColorPalette_EditsTheSelectedStopWithATypeDropdownAndAPicker()
        {
            var held = new Held<AlpsColorStop>();
            held.stops.Add(new AlpsColorStop(Color.red));
            held.selected = 0;
            var palette = ColorPalette(held);
            var editor = palette.Q(className: "alps-palette__editor");
            Assert.IsNotNull(editor, "The selected stop needs an editor row.");

            var type = editor.Q<DropdownField>(className: "alps-palette__type");
            Assert.IsNotNull(type, "The type is a dropdown, not a hidden overlay.");
            Assert.AreEqual(AlpsColorPalette.SolidLabel, type.value);
            Assert.IsNotNull(editor.Q<ColorField>(), "A solid stop shows a colour picker.");
            Assert.IsNull(editor.Q<GradientField>());

            palette.ChangeSelectedStopType(true);

            Assert.IsTrue(held.stops[0].isGradient);
            var swapped = palette.Q(className: "alps-palette__editor");
            Assert.IsNotNull(swapped.Q<GradientField>(), "A gradient shows the gradient editor.");
            Assert.IsNull(swapped.Q<ColorField>());
        }

        [Test]
        public void ColorPlus_DuplicatesTheSelectionRightAfterIt()
        {
            var empty = new Held<AlpsColorStop>();
            var first = ColorPalette(empty);
            first.RequestAdd();
            Assert.AreEqual(1, empty.stops.Count);
            Assert.AreEqual(Color.white, empty.stops[0].color, "An empty palette has nothing to copy, so it starts from white.");
            Assert.AreEqual(0, first.SelectedIndex);
            Assert.AreEqual(DisplayStyle.Flex, first.Q(className: "alps-palette__editor").style.display.value,
                "The added stop is selected, so its picker is right there.");

            var palette = ThreeColours(out var held);
            palette.RequestAdd();
            CollectionAssert.AreEqual(
                new[] { Color.red, Color.green, Color.green, Color.blue },
                held.stops.Select(stop => stop.color).ToArray(),
                "With a selection, + copies it.");
            Assert.AreEqual(2, held.selected, "The new stop becomes the selection.");

            held.stops[2].color = Color.yellow;
            Assert.AreEqual(Color.green, held.stops[1].color, "The copy is edited on its own.");
        }

        [UnityTest]
        public IEnumerator ColorPalette_KeepsItsPickerFieldsAliveAcrossEdits()
        {
            // The colour and gradient picker windows stay bound to the field that opened them.
            // If an edit replaced that field, every later change would be lost. ChangeEvent
            // only fires on a panel, so this runs inside a real window.
            var held = new Held<AlpsColorStop>();
            held.stops.Add(new AlpsColorStop(Color.red));
            var gradientStop = new AlpsColorStop(Color.white) { isGradient = true };
            gradientStop.gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.black, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            held.stops.Add(gradientStop);
            held.selected = 0;

            var window = ScriptableObject.CreateInstance<PanelHostWindow>();
            window.hideFlags = HideFlags.HideAndDontSave;
            window.ShowUtility();
            try
            {
                var palette = ColorPalette(held);
                window.rootVisualElement.Add(palette);
                yield return null;

                var field = palette.Q<ColorField>();
                foreach (var next in new[] { Color.green, Color.blue, Color.yellow })
                {
                    field.value = next;
                    Assert.AreEqual(next, held.stops[0].color, "Every picker change reaches the model.");
                    Assert.AreSame(field, palette.Q<ColorField>(), "The field the picker is bound to was not replaced.");
                    Assert.AreEqual(next, palette.Query(className: "alps-swatch").First().style.backgroundColor.value,
                        "The swatch follows the edit.");
                }

                palette.Select(1);
                var gradientField = palette.Q<GradientField>();
                for (var i = 0; i < 3; i++)
                {
                    var gradient = new Gradient();
                    var tint = new[] { Color.cyan, Color.magenta, Color.gray }[i];
                    gradient.SetKeys(
                        new[] { new GradientColorKey(tint, 0f), new GradientColorKey(Color.black, 1f) },
                        new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });

                    gradientField.value = gradient;
                    Assert.AreEqual(tint, held.stops[1].gradient.Evaluate(0f));
                    Assert.AreSame(gradientField, palette.Q<GradientField>(), "The gradient field was not replaced.");
                }
            }
            finally
            {
                window.Close();
                Object.DestroyImmediate(window);
            }
        }

        private sealed class PanelHostWindow : EditorWindow
        {
        }

        [Test]
        public void PaletteDuplicate_CopiesTheSelectedStopRightAfterIt()
        {
            var palette = ThreeColours(out var held);

            palette.DuplicateSelected();

            CollectionAssert.AreEqual(
                new[] { Color.red, Color.green, Color.green, Color.blue },
                held.stops.Select(stop => stop.color).ToArray());
            Assert.AreEqual(2, held.selected, "The copy becomes the selection.");
            Assert.AreNotSame(held.stops[1], held.stops[2], "The copy is editable on its own.");

            held.stops[2].color = Color.yellow;
            Assert.AreEqual(Color.green, held.stops[1].color);
        }

        [Test]
        public void GoboPlus_TogglesAPickerThatAddsAfterTheSelection()
        {
            var held = new Held<AlpsGoboStop>();
            var palette = GoboPalette(held);
            Assert.IsNull(palette.Q(className: "alps-gobo-picker"), "The picker starts closed.");

            palette.RequestAdd();
            Assert.IsTrue(held.pickerOpen);
            Assert.AreEqual(0, held.stops.Count, "Opening the picker adds nothing by itself.");

            var plus = palette.Query(className: "alps-swatch--action").First();
            Assert.IsTrue(plus.ClassListContains("alps-swatch--active"), "＋ shows that its picker is open.");

            var picker = palette.Q(className: "alps-gobo-picker");
            Assert.IsNotNull(picker);
            var tiles = picker.Query(className: "alps-swatch").ToList();
            Assert.AreEqual(AlpsGoboLibrary.GoboCount, tiles.Count, "OFF plus every patterned gobo.");
            Assert.IsTrue(palette.CatalogStops[0].IsOff);
            Assert.AreEqual(AlpsGoboLibrary.FirstPatternIndex, palette.CatalogStops[1].goboIndex);

            // OFF / gobo 4 / OFF: a blink sequence needs OFF more than once.
            var builtIn = palette.CatalogStops;
            palette.AddStop(new AlpsGoboStop(builtIn[0]));
            palette.AddStop(new AlpsGoboStop(builtIn[3]));
            palette.AddStop(new AlpsGoboStop(builtIn[0]));
            Assert.AreEqual(3, held.stops.Count);
            Assert.IsTrue(held.stops[0].IsOff);
            Assert.AreEqual(builtIn[3].goboIndex, held.stops[1].goboIndex);
            Assert.IsTrue(held.stops[2].IsOff);
            Assert.AreEqual(2, held.selected);

            // Adding goes right after the selection, not to the end.
            palette.Select(0);
            palette.AddStop(new AlpsGoboStop(builtIn[5]));
            Assert.AreEqual(builtIn[5].goboIndex, held.stops[1].goboIndex);
            Assert.AreEqual(1, held.selected);

            Assert.IsNotNull(palette.Q(className: "alps-gobo-picker"), "The picker stays open between additions.");

            palette.RequestAdd();
            Assert.IsFalse(held.pickerOpen);
            Assert.IsNull(palette.Q(className: "alps-gobo-picker"));
        }

        [Test]
        public void GoboOff_IsAnOrdinaryStop()
        {
            var held = new Held<AlpsGoboStop>();
            var palette = GoboPalette(held);
            held.stops.Add(new AlpsGoboStop());
            held.stops.Add(new AlpsGoboStop(palette.CatalogStops[1]));
            palette.Select(0);

            palette.DuplicateSelected();
            Assert.AreEqual(3, held.stops.Count);
            Assert.IsTrue(held.stops[0].IsOff && held.stops[1].IsOff);

            palette.Reorder(1, 2);
            Assert.IsTrue(held.stops[2].IsOff);
            Assert.AreEqual(2, held.selected);

            Assert.IsTrue(palette.CanDelete);
            palette.DeleteSelected();
            palette.Select(0);
            palette.DeleteSelected();
            Assert.AreEqual(1, held.stops.Count, "Both OFF stops could be deleted.");
            Assert.IsFalse(held.stops[0].IsOff);
        }

        [Test]
        public void PaletteTrash_DeletesDownToEmpty()
        {
            var palette = ThreeColours(out var held);

            palette.DeleteSelected();
            CollectionAssert.AreEqual(
                new[] { Color.red, Color.blue },
                held.stops.Select(stop => stop.color).ToArray());
            Assert.AreEqual(1, held.selected, "The selection lands on the stop that took its place.");

            palette.DeleteSelected();
            Assert.AreEqual(1, held.stops.Count);
            Assert.AreEqual(0, held.selected, "Deleting the last position selects the new last stop.");

            Assert.IsTrue(palette.CanDelete, "The last stop can go too.");
            palette.DeleteSelected();
            Assert.AreEqual(0, held.stops.Count);
            Assert.AreEqual(-1, palette.SelectedIndex);
            Assert.AreEqual(DisplayStyle.None, palette.Q(className: "alps-palette__editor").style.display.value);

            Assert.IsFalse(palette.CanDelete);
            palette.DeleteSelected();

            var trash = palette.Query(className: "alps-swatch--action").ToList().Last();
            Assert.IsTrue(trash.ClassListContains("alps-swatch--disabled"), "🗑 looks disabled when empty.");
        }

        [Test]
        public void PaletteReorder_MovesTheStopAndTheSelectionFollowsIt()
        {
            var palette = ThreeColours(out var held);

            palette.Reorder(0, 2);

            CollectionAssert.AreEqual(
                new[] { Color.green, Color.blue, Color.red },
                held.stops.Select(stop => stop.color).ToArray());
            Assert.AreEqual(2, held.selected);

            var swatches = palette.Query(className: "alps-swatch").ToList()
                .Where(e => !e.ClassListContains("alps-swatch--action")).ToList();
            Assert.AreEqual(Color.red, swatches[2].style.backgroundColor.value, "The strip is rebuilt in the new order.");
            Assert.IsTrue(swatches[2].ClassListContains("alps-swatch--selected"));
        }

        [Test]
        public void PaletteDrag_FindsTheSlotInReadingOrderAcrossWrappedRows()
        {
            // Two rows of 28px tiles on a 32px pitch.
            var others = new List<Rect>
            {
                new Rect(0, 0, 28, 28), new Rect(32, 0, 28, 28), new Rect(64, 0, 28, 28),
                new Rect(0, 32, 28, 28), new Rect(32, 32, 28, 28),
            };

            Assert.AreEqual(0, AlpsColorPalette.SlotAt(others, new Vector2(5, 14)), "Left half of the first tile.");
            Assert.AreEqual(1, AlpsColorPalette.SlotAt(others, new Vector2(20, 14)), "Right half of the first tile.");
            Assert.AreEqual(3, AlpsColorPalette.SlotAt(others, new Vector2(200, 14)), "Past the end of row one.");
            Assert.AreEqual(3, AlpsColorPalette.SlotAt(others, new Vector2(2, 40)), "Start of row two.");
            Assert.AreEqual(5, AlpsColorPalette.SlotAt(others, new Vector2(200, 40)), "Past the end of the strip.");
            Assert.AreEqual(0, AlpsColorPalette.SlotAt(others, new Vector2(100, -10)), "Above the strip.");
            Assert.AreEqual(5, AlpsColorPalette.SlotAt(others, new Vector2(0, 200)), "Below the strip.");
        }

        // --- Icons ---

        [Test]
        public void VectorIcon_ParsesTablerPathsIncludingArcs()
        {
            var contours = new List<List<Vector2>>();
            var closed = new List<bool>();

            foreach (var path in AlpsIcons.Copy)
            {
                AlpsSvgPath.Flatten(path, contours, closed);
            }

            Assert.AreEqual(AlpsIcons.Copy.Length, contours.Count, "Each subpath produces one contour.");
            Assert.IsTrue(contours.All(c => c.Count >= 2));
            Assert.IsTrue(
                contours.SelectMany(c => c).All(p => !float.IsNaN(p.x) && !float.IsNaN(p.y)),
                "Arc flattening produced a NaN.");

            // The copy icon lives inside a 24x24 view box.
            var all = contours.SelectMany(c => c).ToList();
            Assert.GreaterOrEqual(all.Min(p => p.x), -1f);
            Assert.LessOrEqual(all.Max(p => p.x), 25f);
            Assert.GreaterOrEqual(all.Min(p => p.y), -1f);
            Assert.LessOrEqual(all.Max(p => p.y), 25f);
        }
    }
}
