using UnityEngine;

namespace AdzukiSoft.ALPS
{
    // The enums of the sequence model. Their order is load bearing: the window shows them as
    // segmented controls in this order, and the compiler and the shader mirror them as integers.

    /// <summary>How a note's fades move.</summary>
    public enum AlpsFadeShape
    {
        /// <summary>Eases in and out like a sine, both ways.</summary>
        Sine,
        /// <summary>Moves fast and settles (OutCubic), both ways.</summary>
        Push,
    }

    /// <summary>How a value differs along the order positions of a note's fixtures.</summary>
    public enum AlpsSpreadMode
    {
        /// <summary>Every position takes <see cref="AlpsSpreadValue.value"/>.</summary>
        Same,
        /// <summary>From <see cref="AlpsSpreadValue.first"/> at the first position to <see cref="AlpsSpreadValue.second"/> at the last.</summary>
        Spread,
        /// <summary>Positions counted from 1: odd ones take the first value, even ones the second.</summary>
        OddEven,
    }

    /// <summary>What a move note does with the heads.</summary>
    public enum AlpsMoveMotion
    {
        /// <summary>Points at pan and tilt.</summary>
        Fixed,
        /// <summary>Goes from pan and tilt less the swing to pan and tilt plus the swing by its fade in, back by its fade out.</summary>
        Swing,
        /// <summary>A ring around pan and tilt, once round per note or hit.</summary>
        Circle,
        /// <summary>Picks a direction around pan and tilt anew on every note or hit.</summary>
        Random,
        /// <summary>Follows a user, which the frames pass does while the show plays.</summary>
        Track,
    }

    /// <summary>What a brightness note does.</summary>
    public enum AlpsBrightnessMotion
    {
        /// <summary>Lights every fixture at its level.</summary>
        On,
        /// <summary>Lights a few of them, a step further along every so many notes or hits.</summary>
        Chase,
        /// <summary>Lights a few of them picked anew on every note or hit.</summary>
        Random,
    }

    /// <summary>How a colour note picks among its colours.</summary>
    public enum AlpsColorMotion
    {
        /// <summary>The next colour on every note or hit of the lane.</summary>
        Flow,
        /// <summary>A colour picked anew on every note or hit.</summary>
        Random,
    }

    /// <summary>What a cone note does with the width of the beam.</summary>
    public enum AlpsConeMotion
    {
        /// <summary>Holds the width.</summary>
        Fixed,
        /// <summary>Goes from the return width to the width by its fade in, back by its fade out.</summary>
        Sway,
        /// <summary>Picks a width between the minimum and the maximum anew on every note or hit.</summary>
        Random,
    }

    /// <summary>The fade curves of <see cref="AlpsFadeShape"/>, as the timeline draws them and the lights play them.</summary>
    public static class AlpsFadeShapes
    {
        /// <summary>
        /// How far a fade in is, given how far it has gone (0 to 1). Push rises fast and settles.
        /// </summary>
        public static float In(AlpsFadeShape shape, float x)
        {
            x = Mathf.Clamp01(x);
            if (shape == AlpsFadeShape.Push)
            {
                var rest = 1f - x;
                return 1f - rest * rest * rest;
            }

            return Sine(x);
        }

        /// <summary>
        /// How much of the value a fade out still shows, given how much of the fade is left
        /// (1 at its start, 0 at its end). Push leaves fast and settles too, so it is InCubic here.
        /// </summary>
        public static float Out(AlpsFadeShape shape, float left)
        {
            left = Mathf.Clamp01(left);
            if (shape == AlpsFadeShape.Push)
            {
                return left * left * left;
            }

            return Sine(left);
        }

        private static float Sine(float x)
        {
            return -(Mathf.Cos(Mathf.PI * x) - 1f) / 2f;
        }
    }
}
