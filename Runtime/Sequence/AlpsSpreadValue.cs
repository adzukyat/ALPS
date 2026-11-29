using System;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// A number an effect gives its fixtures: one value for all of them, a spread from a first
    /// value at the first order position to a second at the last, or odd and even positions
    /// taking turns. The value and the two ends are kept apart, so switching the mode back and
    /// forth keeps what each had.
    /// </summary>
    [Serializable]
    public class AlpsSpreadValue
    {
        /// <summary>What every position takes while the mode is <see cref="AlpsSpreadMode.Same"/>.</summary>
        public float value;
        public AlpsSpreadMode mode = AlpsSpreadMode.Same;
        /// <summary>The first position's value of a spread, the odd positions' of odd and even.</summary>
        public float first;
        /// <summary>The last position's value of a spread, the even positions' of odd and even.</summary>
        public float second;

        public AlpsSpreadValue() { }

        /// <summary>The same value everywhere, with both ends on it too.</summary>
        public AlpsSpreadValue(float value)
        {
            this.value = value;
            first = value;
            second = value;
        }

        public AlpsSpreadValue(AlpsSpreadValue other)
        {
            value = other.value;
            mode = other.mode;
            first = other.first;
            second = other.second;
        }

        /// <summary>A spread from <paramref name="first"/> at the first position to <paramref name="second"/> at the last.</summary>
        public static AlpsSpreadValue Spread(float first, float second)
        {
            return new AlpsSpreadValue { value = first, mode = AlpsSpreadMode.Spread, first = first, second = second };
        }

        /// <summary>Odd positions (counted from 1) take <paramref name="odd"/>, even ones <paramref name="even"/>.</summary>
        public static AlpsSpreadValue OddEven(float odd, float even)
        {
            return new AlpsSpreadValue { value = odd, mode = AlpsSpreadMode.OddEven, first = odd, second = even };
        }

        /// <summary>
        /// The value at order position <paramref name="k"/> (counted from 0) of
        /// <paramref name="positions"/>, as the compiler and the shader resolve it. A spread over a single
        /// position keeps its first value, and position 0 is the first odd one.
        /// </summary>
        public float At(int k, int positions)
        {
            switch (mode)
            {
                case AlpsSpreadMode.Spread:
                    return positions > 1 ? first + (second - first) * k / (positions - 1) : first;
                case AlpsSpreadMode.OddEven:
                    return k % 2 == 0 ? first : second;
                default:
                    return value;
            }
        }
    }
}
