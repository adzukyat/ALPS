using System.Collections.Generic;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// The names of the effect kinds, and the order the clips of an old lighting track kept
    /// their effects in, which their data still sorts by and the converter reports in.
    /// </summary>
    public static class AlpsEffectCatalog
    {
        /// <summary>
        /// The order an old clip's effects are kept in. It is independent of the
        /// <see cref="AlpsEffectKind"/> values, which are serialized and mirrored by the evaluator.
        /// </summary>
        public static readonly AlpsEffectKind[] Order =
        {
            AlpsEffectKind.Move,
            AlpsEffectKind.Color,
            AlpsEffectKind.Brightness,
            AlpsEffectKind.Cone,
            AlpsEffectKind.Flicker,
            AlpsEffectKind.Gobo,
            AlpsEffectKind.Laser,
        };

        // The names are localized, so the catalog holds the string keys and
        // resolves them through AlpsStrings each time the active language could differ.
        private static readonly Dictionary<AlpsEffectKind, string> NameKeys =
            new Dictionary<AlpsEffectKind, string>
            {
                { AlpsEffectKind.Move, "effect.move.name" },
                { AlpsEffectKind.Cone, "effect.cone.name" },
                { AlpsEffectKind.Color, "effect.color.name" },
                { AlpsEffectKind.Brightness, "effect.brightness.name" },
                { AlpsEffectKind.Flicker, "effect.flicker.name" },
                { AlpsEffectKind.Gobo, "effect.gobo.name" },
                { AlpsEffectKind.Laser, "effect.laser.name" },
            };

        /// <summary>Position of <paramref name="kind"/> in <see cref="Order"/>. Unknown kinds sort last.</summary>
        public static int GetSortIndex(AlpsEffectKind kind)
        {
            var index = System.Array.IndexOf(Order, kind);
            return index >= 0 ? index : Order.Length;
        }

        public static string GetName(AlpsEffectKind kind)
        {
            return NameKeys.TryGetValue(kind, out var key) ? AlpsStrings.Tr(key) : kind.ToString();
        }

        public static string GetParitySuffix(AlpsParity parity)
        {
            switch (parity)
            {
                case AlpsParity.Even: return AlpsStrings.Tr("effect.parity.even");
                case AlpsParity.Odd: return AlpsStrings.Tr("effect.parity.odd");
                default: return string.Empty;
            }
        }
    }
}
