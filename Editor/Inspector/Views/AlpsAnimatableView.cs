using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// One row of an <see cref="AlpsAnimatableValue"/>: [ slider ][ S ]. S spreads the value
    /// over the children, so the slider shows the one value, or the values of the first and
    /// the last. The container's arrangement is what uses it, and nothing moves an arrangement
    /// over time yet, so the row has no R and a range saved on a value is ignored.
    ///
    /// The sliders cover a value's usual span, and typing can go past its upper end, or past
    /// either end for a value that runs both ways of zero.
    /// </summary>
    public class AlpsAnimatableView : VisualElement
    {
        /// <summary>Marks the growing half of a [ control ][ S ] row.</summary>
        private const string FieldClass = "alps-animatable__field";

        /// <summary>Marks a row without R, so S keeps the gap R would have left.</summary>
        private const string NoRangeRowClass = "alps-animatable__row--no-range";

        private readonly AlpsAnimatableValue _model;
        private readonly Action _onChanged;

        private readonly AlpsValueSlider _valueSlider;
        private readonly VisualElement _spreadSliders;
        private readonly AlpsRangeSlider _spreadSlider;
        private readonly AlpsRangeFlag _spreadFlag;

        public AlpsAnimatableView(
            string label,
            AlpsAnimatableValue model,
            Action onChanged,
            string unit = "",
            string format = "0.###",
            Func<Vector2, float[]> snaps = null,
            AlpsAnimatableValue defaults = null,
            string spreadFirstTip = null,
            string spreadLastTip = null)
        {
            _model = model;
            _onChanged = onChanged;

            var row = new VisualElement();
            row.AddToClassList("alps-animatable__row");
            row.AddToClassList(NoRangeRowClass);

            var valueSnaps = snaps != null ? snaps(model.limit) : AlpsSnapPoints.None;

            // A value that runs both ways of zero, such as an angle, can be typed past either end.
            var signed = model.limit.x < 0f;

            _valueSlider = new AlpsValueSlider(label, model.limit, unit, format)
            {
                Snaps = valueSnaps,
                DefaultValue = defaults?.value,
                AllowAboveLimit = true,
                AllowBelowLimit = signed,
            };
            _valueSlider.AddToClassList(FieldClass);
            _valueSlider.SetValueWithoutNotify(model.value);
            _valueSlider.RegisterValueChangedCallback(evt =>
            {
                model.value = evt.newValue;
                Changed();
            });

            // Either end of a spread restores the value's default, which lines every child up.
            var spreadDefault = defaults != null ? new Vector2(defaults.value, defaults.value) : (Vector2?)null;

            _spreadSliders = new VisualElement();
            _spreadSliders.AddToClassList(FieldClass);
            _spreadSliders.AddToClassList("alps-animatable__spreads");

            // x is the first child and y the last, and either may be the larger, so the thumbs pass each other.
            _spreadSlider = new AlpsRangeSlider(label, model.limit, unit, format)
            {
                Snaps = valueSnaps,
                DefaultValue = spreadDefault,
                EndsCanCross = true,
                AllowAboveLimit = true,
                AllowBelowLimit = signed,
            };
            _spreadSlider.AddToClassList("alps-animatable__spread");
            _spreadSlider.SetEndTooltips(
                spreadFirstTip ?? AlpsStrings.Tr("animatable.spread.first"),
                spreadLastTip ?? AlpsStrings.Tr("animatable.spread.last"));
            _spreadSlider.SetValueWithoutNotify(model.spreadRange);
            _spreadSlider.RegisterValueChangedCallback(evt =>
            {
                model.spreadRange = evt.newValue;
                Changed();
            });
            _spreadSliders.Add(_spreadSlider);

            _spreadFlag = new AlpsRangeFlag("S", AlpsStrings.Tr("common.spread"));
            _spreadFlag.AddToClassList("alps-spreadflag");
            _spreadFlag.SetValueWithoutNotify(model.hasSpread);
            _spreadFlag.RegisterValueChangedCallback(evt =>
            {
                model.hasSpread = evt.newValue;
                SeedSpread();
                Refresh();
                Changed();
            });

            row.Add(_valueSlider);
            row.Add(_spreadSliders);
            row.Add(_spreadFlag);
            Add(row);
            Refresh();
        }

        /// <summary>
        /// Shows the model's values again after something other than this view changed them,
        /// such as a scene handle.
        /// </summary>
        public void Reload()
        {
            _valueSlider.SetValueWithoutNotify(_model.value);
            _spreadSlider.SetValueWithoutNotify(_model.spreadRange);
            _spreadFlag.SetValueWithoutNotify(_model.hasSpread);
            Refresh();
        }

        public void Refresh()
        {
            var spread = _model.hasSpread;
            _valueSlider.style.display = spread ? DisplayStyle.None : DisplayStyle.Flex;
            _spreadSliders.style.display = spread ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>Turning S on keeps the look: a spread with nothing in it closes on the value, so every child starts where it was.</summary>
        private void SeedSpread()
        {
            if (!_model.hasSpread || AlpsAnimatableValue.IsOpen(_model.spreadRange))
            {
                return;
            }

            _model.spreadRange = new Vector2(_model.value, _model.value);
            _spreadSlider.SetValueWithoutNotify(_model.spreadRange);
        }

        private void Changed()
        {
            _onChanged?.Invoke();
        }
    }
}
