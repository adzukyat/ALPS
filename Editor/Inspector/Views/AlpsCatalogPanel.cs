using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// The panel the add catalogs share (the container's fixtures, and the ALPS Timeline's
    /// lanes and notes): a header naming what the grid adds, in the colour of the thumbnail
    /// wells, over the grid of tiles.
    /// </summary>
    internal static class AlpsCatalogPanel
    {
        /// <summary>Adds the panel to <paramref name="parent"/> and returns the grid the tiles go in.</summary>
        public static VisualElement Build(VisualElement parent, string title)
        {
            var panel = new VisualElement();
            panel.AddToClassList("alps-add__panel");

            var header = new VisualElement();
            header.AddToClassList("alps-add__header");
            var heading = new Label(title);
            heading.AddToClassList("alps-add__heading");
            header.Add(heading);
            panel.Add(header);

            var list = new VisualElement();
            list.AddToClassList("alps-add__list");
            panel.Add(list);

            parent.Add(panel);
            return list;
        }

        public static VisualElement Item(VisualElement thumbnail, string label, string tooltip)
        {
            var item = new VisualElement { tooltip = tooltip };
            item.AddToClassList("alps-add__item");
            item.Add(thumbnail);

            var caption = new Label(label);
            caption.AddToClassList("alps-add__label");
            item.Add(caption);
            return item;
        }
    }

    /// <summary>
    /// The 26px preview well each catalog tile carries. They are plain amber shapes rather
    /// than line icons, built from elements and painter2D paths.
    /// </summary>
    internal static class AlpsEffectThumbnail
    {
        internal static readonly Color Art = new Color(0.851f, 0.643f, 0.255f);

        public static VisualElement Build(AlpsEffectKind kind)
        {
            var well = new VisualElement();
            well.AddToClassList("alps-add__thumb");

            switch (kind)
            {
                case AlpsEffectKind.Move: well.Add(BuildBeams()); break;
                case AlpsEffectKind.Cone: well.Add(BuildCone()); break;
                case AlpsEffectKind.Color: BuildSwatches(well); break;
                case AlpsEffectKind.Brightness: BuildRamp(well); break;
                case AlpsEffectKind.Flicker: BuildBars(well); break;
                case AlpsEffectKind.Gobo: well.Add(BuildGobo()); break;
                case AlpsEffectKind.Laser: well.Add(BuildFan()); break;
            }

            return well;
        }

        /// <summary>Move: four beams fanning out of the bottom centre.</summary>
        private static VisualElement BuildBeams()
        {
            var icon = new AlpsVectorIcon { StrokeWidth = 2f, IconColor = Art };
            icon.SetViewBox(new Vector2(60f, 26f));
            icon.SetContours(new[]
            {
                Beam(-13f, -32f), Beam(-4f, -11f), Beam(4f, 11f), Beam(13f, 32f),
            });
            icon.style.width = 60f;
            icon.style.height = 26f;
            return icon;
        }

        private static Vector2[] Beam(float offset, float degrees)
        {
            const float baseY = 23f;
            const float length = 20f;
            var radians = degrees * Mathf.Deg2Rad;
            var origin = new Vector2(30f + offset, baseY);
            return new[]
            {
                origin,
                origin + new Vector2(Mathf.Sin(radians) * length, -Mathf.Cos(radians) * length),
            };
        }

        /// <summary>Laser: seven thin beams fanning out of one point at the bottom centre.</summary>
        private static VisualElement BuildFan()
        {
            const int beams = 7;
            const float spread = 62f;
            const float length = 21f;
            var origin = new Vector2(30f, 24f);
            var contours = new Vector2[beams][];
            for (var i = 0; i < beams; i++)
            {
                var radians = Mathf.Lerp(-spread, spread, i / (beams - 1f)) * Mathf.Deg2Rad;
                contours[i] = new[] { origin, origin + new Vector2(Mathf.Sin(radians) * length, -Mathf.Cos(radians) * length) };
            }

            var icon = new AlpsVectorIcon { StrokeWidth = 1f, IconColor = Art };
            icon.SetViewBox(new Vector2(60f, 26f));
            icon.SetContours(contours);
            icon.style.width = 60f;
            icon.style.height = 26f;
            return icon;
        }

        /// <summary>Cone: the filled 18x18 triangle.</summary>
        private static VisualElement BuildCone()
        {
            var icon = new AlpsVectorIcon("M9 0 L18 18 L0 18 Z", new Vector2(18f, 18f), 0f, fill: true)
            {
                IconColor = Art,
            };
            icon.style.width = 18f;
            icon.style.height = 18f;
            return icon;
        }

        private static void BuildSwatches(VisualElement well)
        {
            well.style.flexDirection = FlexDirection.Row;

            foreach (var color in new[]
                     {
                         new Color32(0xE0, 0x4F, 0x5F, 0xFF),
                         new Color32(0x3F, 0xA9, 0xF5, 0xFF),
                         new Color32(0xB5, 0x6E, 0xE8, 0xFF),
                     })
            {
                var chip = new VisualElement();
                chip.style.width = 8f;
                chip.style.height = 8f;
                chip.style.marginRight = 3f;
                SetRadius(chip, 2f);
                chip.style.backgroundColor = (Color)color;
                well.Add(chip);
            }

            well[well.childCount - 1].style.marginRight = 0f;
        }

        /// <summary>Brightness: a transparent-to-amber ramp, since UI Toolkit has no CSS gradient.</summary>
        private static void BuildRamp(VisualElement well)
        {
            well.style.flexDirection = FlexDirection.Row;

            var bar = new VisualElement();
            bar.style.flexGrow = 1;
            bar.style.height = 8f;
            bar.style.marginLeft = 6f;
            bar.style.marginRight = 6f;
            SetRadius(bar, 2f);
            bar.style.backgroundImage = new StyleBackground(RampTexture());
            well.Add(bar);
        }

        private static Texture2D _ramp;

        private static Texture2D RampTexture()
        {
            if (_ramp != null)
            {
                return _ramp;
            }

            _ramp = new Texture2D(64, 1, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };

            for (var x = 0; x < _ramp.width; x++)
            {
                var t = x / (float)(_ramp.width - 1);
                _ramp.SetPixel(x, 0, new Color(Art.r, Art.g, Art.b, t));
            }

            _ramp.Apply();
            return _ramp;
        }

        /// <summary>Flicker: five bars of varying heights.</summary>
        private static void BuildBars(VisualElement well)
        {
            well.style.flexDirection = FlexDirection.Row;
            well.style.alignItems = Align.FlexEnd;
            well.style.paddingBottom = 3f;

            foreach (var height in new[] { 10f, 18f, 7f, 14f, 19f })
            {
                var bar = new VisualElement();
                bar.style.width = 3f;
                bar.style.height = height;
                bar.style.marginRight = 2f;
                bar.style.backgroundColor = Art;
                well.Add(bar);
            }

            well[well.childCount - 1].style.marginRight = 0f;
        }

        /// <summary>Gobo: an 18px disc of the actual texture.</summary>
        private static VisualElement BuildGobo()
        {
            var disc = new VisualElement();
            disc.style.width = 18f;
            disc.style.height = 18f;
            SetRadius(disc, 9f);
            disc.style.overflow = Overflow.Hidden;
            disc.style.backgroundColor = new Color(0.047f, 0.047f, 0.055f);

            var texture = AlpsGoboLibrary.Load(4);
            if (texture != null)
            {
                disc.style.backgroundImage = new StyleBackground(texture);
            }

            return disc;
        }

        internal static void SetRadius(VisualElement element, float radius)
        {
            element.style.borderTopLeftRadius = radius;
            element.style.borderTopRightRadius = radius;
            element.style.borderBottomLeftRadius = radius;
            element.style.borderBottomRightRadius = radius;
        }
    }
}
