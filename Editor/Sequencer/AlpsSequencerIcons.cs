using UnityEngine;
using UnityEngine.UIElements;
using Cursor = UnityEngine.UIElements.Cursor;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// The ALPS timeline's toolbar icons, as SVG path data drawn by <see cref="AlpsVectorIcon"/>
    /// in a 24 unit view box, and the mouse cursor of the handle that repeats a note or a group.
    /// </summary>
    public static class AlpsSequencerIcons
    {
        /// <summary>The select tool: a mouse pointer.</summary>
        public static readonly string[] Pointer =
        {
            "M7.904 17.563a1.2 1.2 0 0 0 2.228 .308l2.09 -3.093l4.907 4.907a1.067 1.067 0 0 0 1.509 0l1.047 -1.047a1.067 1.067 0 0 0 0 -1.509l-4.907 -4.907l3.113 -2.09a1.2 1.2 0 0 0 -.309 -2.228l-13.582 -3.904l3.904 13.563z",
        };

        /// <summary>The note tool: a pen.</summary>
        public static readonly string[] Pen =
        {
            "M4 20h4l10.5 -10.5a2.828 2.828 0 1 0 -4 -4l-10.5 10.5v4",
            "M13.5 6.5l4 4",
        };

        /// <summary>Go to the start: a bar and two triangles pointing at it.</summary>
        public static readonly string[] ToStart =
        {
            "M4 5v14",
            "M13 5v14l-7 -7z",
            "M20 5v14l-7 -7z",
        };

        /// <summary>One frame back: a bar and a triangle pointing at it.</summary>
        public static readonly string[] PreviousFrame =
        {
            "M7 5v14",
            "M18 5v14l-9 -7z",
        };

        public static readonly string[] Play =
        {
            "M7 4v16l13 -8z",
        };

        public static readonly string[] Pause =
        {
            "M8 5v14",
            "M16 5v14",
        };

        /// <summary>One frame on: a triangle pointing at a bar.</summary>
        public static readonly string[] NextFrame =
        {
            "M17 5v14",
            "M6 5v14l9 -7z",
        };

        /// <summary>Go to the end: two triangles pointing at a bar.</summary>
        public static readonly string[] ToEnd =
        {
            "M20 5v14",
            "M4 5v14l7 -7z",
            "M11 5v14l7 -7z",
        };

        /// <summary>The size of the repeat cursor's texture, in pixels.</summary>
        public const int CursorSize = 32;

        private static Texture2D _repeatTexture;

        /// <summary>
        /// The cursor over the handle that repeats a note or a group: the ↻ the handle shows,
        /// white with a dark outline so it reads on light and dark, its hotspot in the middle.
        /// </summary>
        public static Cursor RepeatCursor => new Cursor { texture = RepeatTexture, hotspot = new Vector2(CursorSize / 2f, CursorSize / 2f) };

        /// <summary>The texture of <see cref="RepeatCursor"/>, drawn once in code.</summary>
        public static Texture2D RepeatTexture
        {
            get
            {
                if (_repeatTexture == null)
                {
                    _repeatTexture = DrawRepeat();
                }

                return _repeatTexture;
            }
        }

        private static Texture2D DrawRepeat()
        {
            const float Radius = 6.5f;
            const float Half = 1.1f;
            const float Outline = 1.5f;
            const float From = 0f;
            const float To = 270f;
            var center = new Vector2(CursorSize / 2f, CursorSize / 2f);

            // Three quarters of a circle turning clockwise from the right, down and round to
            // the top, where the arrowhead points on into the open quarter.
            var tipAngle = To * Mathf.Deg2Rad;
            var onArc = center + new Vector2(Mathf.Cos(tipAngle), Mathf.Sin(tipAngle)) * Radius;
            var along = new Vector2(-Mathf.Sin(tipAngle), Mathf.Cos(tipAngle));
            var outward = new Vector2(Mathf.Cos(tipAngle), Mathf.Sin(tipAngle));
            var a = onArc + along * 4f;
            var b = onArc - along * 1.5f + outward * 4f;
            var c = onArc - along * 1.5f - outward * 4f;

            var texture = new Texture2D(CursorSize, CursorSize, TextureFormat.RGBA32, false)
            {
                name = "ALPS Repeat Cursor",
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                alphaIsTransparency = true,
            };

            var pixels = new Color32[CursorSize * CursorSize];
            for (var y = 0; y < CursorSize; y++)
            {
                for (var x = 0; x < CursorSize; x++)
                {
                    // Texture rows run from the bottom; the shape is laid out from the top, as on screen.
                    var p = new Vector2(x + 0.5f, CursorSize - y - 0.5f);
                    var d = Mathf.Min(ArcDistance(p - center, Radius, From, To) - Half, TriangleDistance(p, a, b, c));
                    var white = Mathf.Clamp01(0.5f - d);
                    var cover = Mathf.Clamp01(0.5f - (d - Outline));
                    var shade = cover > 0f ? white / cover : 0f;
                    var value = (byte)Mathf.RoundToInt(255f * shade);
                    pixels[y * CursorSize + x] = new Color32(value, value, value, (byte)Mathf.RoundToInt(255f * cover));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
        }

        /// <summary>Distance from <paramref name="p"/> (from the centre, y down) to an arc of a circle between two angles in degrees, measured clockwise on screen.</summary>
        private static float ArcDistance(Vector2 p, float radius, float from, float to)
        {
            var angle = Mathf.Atan2(p.y, p.x) * Mathf.Rad2Deg;
            if (angle < 0f)
            {
                angle += 360f;
            }

            if (angle >= from && angle <= to)
            {
                return Mathf.Abs(p.magnitude - radius);
            }

            var start = new Vector2(Mathf.Cos(from * Mathf.Deg2Rad), Mathf.Sin(from * Mathf.Deg2Rad)) * radius;
            var end = new Vector2(Mathf.Cos(to * Mathf.Deg2Rad), Mathf.Sin(to * Mathf.Deg2Rad)) * radius;
            return Mathf.Min(Vector2.Distance(p, start), Vector2.Distance(p, end));
        }

        /// <summary>Signed distance from <paramref name="p"/> to a triangle: negative inside.</summary>
        private static float TriangleDistance(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            var d = Mathf.Min(SegmentDistance(p, a, b), Mathf.Min(SegmentDistance(p, b, c), SegmentDistance(p, c, a)));
            var s1 = Cross(b - a, p - a);
            var s2 = Cross(c - b, p - b);
            var s3 = Cross(a - c, p - c);
            var inside = (s1 >= 0f && s2 >= 0f && s3 >= 0f) || (s1 <= 0f && s2 <= 0f && s3 <= 0f);
            return inside ? -d : d;
        }

        private static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
            return Vector2.Distance(p, a + ab * t);
        }

        private static float Cross(Vector2 a, Vector2 b)
        {
            return a.x * b.y - a.y * b.x;
        }
    }
}
