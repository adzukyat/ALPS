using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Editor
{
    public sealed partial class AlpsSequencerView
    {
        private static readonly Color LaneBackground = Hex(0x292929);
        private static readonly Color SummaryBackground = Hex(0x333333);
        private static readonly Color AddBackground = Hex(0x2b2b2b);
        private static readonly Color DropBackground = Hex(0x2f3d4d);
        private static readonly Color RowLine = Hex(0x232323);
        private static readonly Color BarLine = Hex(0x4c4c4c);
        private static readonly Color BeatLine = Hex(0x383838);
        private static readonly Color BeforeStart = new Color(0f, 0f, 0f, 0.28f);

        /// <summary>Over what lies before sequence time 0, notes included, which does not play.</summary>
        private static readonly Color BeforeStartOver = new Color(0.08f, 0.08f, 0.08f, 0.62f);

        /// <summary>The line of sequence time 0 while something lies before it.</summary>
        private static readonly Color StartLine = Hex(0xff8a3d);
        private static readonly Color NoteBorder = Hex(0x1b1b1b);
        private static readonly Color NoteBody = Hex(0x5b6672);
        private static readonly Color FadeShade = Hex(0x1b1b1b, 0.7f);
        private static readonly Color GroupGreen = Hex(0x45d483);
        private static readonly Color GroupSelectedColor = Hex(0xa8ffcb);
        private static readonly Color GroupDark = Hex(0x0d2416);
        private static readonly Color BlockBorder = Hex(0x7a7a7a);
        private static readonly Color BlockBody = Hex(0x4c4c4c);
        private static readonly Color RulerBar = Hex(0x8a8a8a);
        private static readonly Color RulerBeat = Hex(0x555555);
        private static readonly Color GripDots = Hex(0x8c8c8c);

        /// <summary>A box narrower than this is drawn as one plain quad, so a row zoomed far out stays within what an element can draw.</summary>
        private const float DetailWidth = 6f;

        /// <summary>A box narrower than this has square corners.</summary>
        private const float RoundWidth = 16f;

        /// <summary>A handle of a note as drawn: what it sets and where it sits, in pixels from the note's left edge.</summary>
        internal struct PlacedHandle
        {
            public AlpsHandleRole role;
            public float x;
        }

        /// <summary>Pixels of a row one canvas draws.</summary>
        private const float ChunkWidth = 256f;

        /// <summary>
        /// A stretch of one row of the lanes, <see cref="ChunkWidth"/> pixels wide, drawn on its own
        /// element: an element can hold only so many vertices, so however dense the notes, a stretch
        /// this narrow stays within them.
        /// </summary>
        private sealed class RowCanvas : VisualElement
        {
            public RowInfo row;
            public float x0;
            public float top = float.NaN;
            public float width = float.NaN;

            public RowCanvas(AlpsSequencerView view)
            {
                pickingMode = PickingMode.Ignore;
                style.position = Position.Absolute;
                style.overflow = Overflow.Hidden;
                generateVisualContent += context => view.DrawRow(context, row, x0, x0 + contentRect.width);
            }
        }

        // --- Geometry, shared with the hit tests ---

        /// <summary>
        /// The box of a note on a lane whose row starts at <paramref name="rowTop"/>: three pixels
        /// in from the row's edges, or under the strip of its group's frame when it is in a group.
        /// </summary>
        private Rect NoteBox(AlpsNote note, float rowTop)
        {
            var inGroup = note.group != 0;
            var top = rowTop + (inGroup ? 12f : 3f);
            var bottom = rowTop + LaneHeight - 1f - (inGroup ? 4f : 3f);
            var x = BeatToX(note.start);
            var width = Mathf.Max(3f, note.length * _ppb - 1f);
            return new Rect(x, top, width, bottom - top);
        }

        /// <summary>The boxes a note draws: itself, or each hit of a repeating note, as beats from the note's start with the hit's number.</summary>
        private static List<Vector3> HitBoxes(AlpsNote note)
        {
            var boxes = new List<Vector3>();
            if (!note.Repeats)
            {
                boxes.Add(new Vector3(0f, note.length, 0f));
                return boxes;
            }

            var hitLength = note.HitLength;
            foreach (var hit in AlpsSequenceEditing.HitsOf(note))
            {
                var from = Mathf.Max(0f, hit.at);
                var to = Mathf.Min(note.length, hit.at + hitLength);
                if (to - from >= 1e-6f)
                {
                    boxes.Add(new Vector3(from, to, hit.index));
                }
            }

            return boxes;
        }

        /// <summary>
        /// Where a note's handles sit: a little inside either end,
        /// clear of the edges that resize it; the loop handle just inside the end it loops, and
        /// the diamonds kept clear of it on its left.
        /// </summary>
        private List<PlacedHandle> PlaceHandles(AlpsNote note, Rect box)
        {
            var placed = new List<PlacedHandle>();
            var handles = AlpsSequenceEditing.HandlesOf(note);
            var width = box.width;
            var full = Mathf.Max(1f, note.length * _ppb);
            var edge = Mathf.Min(width / 2f, 7f * width / full);
            var gap = Mathf.Min(width / 2f, 13f * width / full);
            float? loopX = null;
            foreach (var handle in handles)
            {
                if (handle.role == AlpsHandleRole.Loop)
                {
                    loopX = (handle.beat - note.start) / note.length * width;
                }
            }

            foreach (var handle in handles)
            {
                float x;
                if (handle.role == AlpsHandleRole.Loop)
                {
                    x = loopX.Value;
                }
                else
                {
                    x = Mathf.Clamp((handle.beat - note.start) / note.length * width, edge, width - edge);
                    if (loopX.HasValue && handle.IsDiamond && x <= loopX.Value + 1e-6f && x > loopX.Value - gap)
                    {
                        x = Mathf.Max(Mathf.Min(edge, loopX.Value), loopX.Value - gap);
                    }
                }

                placed.Add(new PlacedHandle { role = handle.role, x = x });
            }

            return placed;
        }

        /// <summary>The frame of one round of a group on a lane whose row starts at <paramref name="rowTop"/>.</summary>
        private Rect RoundRect(AlpsGroupSpan span, int round, float rowTop)
        {
            var from = round * span.span;
            var to = Mathf.Min(from + span.span, span.length);
            return new Rect(BeatToX(span.start + from), rowTop, Mathf.Max(3f, (to - from) * _ppb - 1f), LaneHeight - 1f);
        }

        private Rect BlockRect(AlpsSummaryBlock block, float rowTop)
        {
            return new Rect(BeatToX(block.start), rowTop + 3f, Mathf.Max(3f, (block.end - block.start) * _ppb - 1f), TrackHeight - 7f);
        }

        private int RoundCount(AlpsGroupSpan span)
        {
            var count = 0;
            while (span.start + count * span.span < span.start + span.length - 1e-6f && count < 4096)
            {
                count++;
            }

            return Math.Max(1, count);
        }

        // --- Rows ---

        /// <summary>Draws the stretch of <paramref name="row"/> from <paramref name="x0"/> to <paramref name="x1"/> pixels of the lanes.</summary>
        private void DrawRow(MeshGenerationContext context, RowInfo row, float x0, float x1)
        {
            var sequence = Sequence;
            if (sequence == null || row == null)
            {
                return;
            }

            var canvas = new Canvas(context, x0);
            var rowRect = new Rect(x0, 0f, x1 - x0, row.height - 1f);
            var startX = BeatToX(AlpsSequenceEditing.MinBeat(sequence));
            switch (row.type)
            {
                case RowType.Track:
                    canvas.Quad(rowRect, SummaryBackground);
                    DrawGridLines(canvas, rowRect);
                    if (startX > x0)
                    {
                        canvas.Quad(new Rect(x0, 0f, Mathf.Min(startX, x1) - x0, rowRect.height), BeforeStart);
                    }

                    DrawSummary(canvas, row, x0, x1);
                    DrawBeforeStart(canvas, rowRect, startX, x0, x1);
                    break;
                case RowType.Lane:
                    canvas.Quad(rowRect, LaneBackground);
                    DrawGridLines(canvas, rowRect);
                    if (startX > x0)
                    {
                        canvas.Quad(new Rect(x0, 0f, Mathf.Min(startX, x1) - x0, rowRect.height), BeforeStart);
                    }

                    DrawLane(canvas, row, x0, x1);
                    DrawBeforeStart(canvas, rowRect, startX, x0, x1);
                    break;
                default:
                    canvas.Quad(rowRect, _dropActive ? DropBackground : AddBackground);
                    break;
            }

            canvas.Quad(new Rect(x0, row.height - 1f, x1 - x0, 1f), RowLine);
        }

        /// <summary>
        /// While a note or a group starts before sequence time 0 (the first beat moved later, or
        /// the tempo dropped), what lies before it is dimmed over the notes and the start is
        /// marked, so it shows plainly which part does not play.
        /// </summary>
        private void DrawBeforeStart(Canvas canvas, Rect row, float startX, float x0, float x1)
        {
            if (!HasNotesBeforeStart || startX <= x0)
            {
                return;
            }

            canvas.Quad(new Rect(x0, 0f, Mathf.Min(startX, x1) - x0, row.height), BeforeStartOver);
            if (startX <= x1)
            {
                canvas.Quad(new Rect(Mathf.Round(startX) - 1f, 0f, 2f, row.height), StartLine);
            }
        }

        private void DrawGridLines(Canvas canvas, Rect row)
        {
            if (_ppb < 4f)
            {
                return;
            }

            var first = (int)Math.Floor(XToBeat(row.xMin));
            for (var beat = first; ; beat++)
            {
                var x = Mathf.Round(BeatToX(beat));
                if (x > row.xMax)
                {
                    break;
                }

                if (x < row.xMin)
                {
                    continue;
                }

                var bar = ((beat % AlpsTempoMap.BeatsPerBar) + AlpsTempoMap.BeatsPerBar) % AlpsTempoMap.BeatsPerBar == 0;
                canvas.Quad(new Rect(x, row.y, 1f, row.height), bar ? BarLine : BeatLine);
            }
        }

        private void DrawLane(Canvas canvas, RowInfo row, float x0, float x1)
        {
            var lane = AlpsSequenceEditing.LaneKey(row.track, row.kind);

            // A group's frame lies under its notes, on each lane it has notes on.
            if (_cache.laneGroups.TryGetValue(lane, out var groups))
            {
                foreach (var span in groups)
                {
                    DrawGroup(canvas, span, x0, x1);
                }
            }

            if (_cache.laneCopies.TryGetValue(lane, out var copies))
            {
                foreach (var copy in copies)
                {
                    _cache.order.TryGetValue(copy.Key, out var order);
                    DrawNote(canvas, copy.note, x0, x1, true, State.IsSelected(copy.of), false, order);
                }
            }

            // Only the notes that reach into this stretch, handles and all; selected notes lie
            // over the others, so their handles stay in reach.
            var margin = 16f / Mathf.Max(_ppb, 1e-3f);
            var notes = NotesIn(lane, XToBeat(x0) - margin, XToBeat(x1) + margin);
            if (notes.Count > 0)
            {
                for (var pass = 0; pass < 2; pass++)
                {
                    foreach (var note in notes)
                    {
                        var selected = State.IsSelected(note.id);
                        if (selected != (pass == 1))
                        {
                            continue;
                        }

                        _cache.order.TryGetValue(AlpsSequenceEditing.NoteKey(note.id), out var order);
                        DrawNote(canvas, note, x0, x1, false, selected, selected || _hoverNote == note.id, order);
                    }
                }
            }

            if (groups != null)
            {
                foreach (var span in groups)
                {
                    if (GroupSelected(span) || _hoverGroup == span.group.id)
                    {
                        DrawGroupHandles(canvas, span);
                    }
                }
            }
        }

        private bool GroupSelected(AlpsGroupSpan span)
        {
            foreach (var member in span.members)
            {
                if (!State.IsSelected(member.id))
                {
                    return false;
                }
            }

            return true;
        }

        private void DrawGroup(Canvas canvas, AlpsGroupSpan span, float x0, float x1)
        {
            var selected = GroupSelected(span);
            var rounds = RoundCount(span);
            for (var i = 0; i < rounds; i++)
            {
                var rect = RoundRect(span, i, 0f);
                if (rect.xMin > x1 || rect.xMax < x0)
                {
                    continue;
                }

                var copy = i > 0;
                var fill = WithAlpha(GroupGreen, copy ? 0.03f : 0.08f);
                var border = selected ? GroupSelectedColor : copy ? WithAlpha(GroupGreen, 0.6f) : GroupGreen;
                var strip = copy ? WithAlpha(GroupGreen, 0.3f) : selected ? GroupSelectedColor : GroupGreen;
                if (rect.width < DetailWidth * 2f)
                {
                    canvas.Quad(rect, fill);
                    canvas.Quad(new Rect(rect.x, rect.y, rect.width, 11f), strip);
                    continue;
                }

                canvas.Round(rect, 4f, fill);
                if (copy)
                {
                    canvas.Dashed(new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f), 2f, border, 4f, 3f);
                }
                else
                {
                    canvas.StrokeRound(new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f), 3f, 2f, border);
                }

                canvas.Quad(new Rect(rect.x + 2f, rect.y + 2f, Mathf.Max(0f, rect.width - 4f), 9f), strip);
            }
        }

        private void DrawGroupHandles(Canvas canvas, AlpsGroupSpan span)
        {
            var x = BeatToX(span.start + span.span);
            canvas.LoopGlyph(new Vector2(x - 7f, 6.5f), GroupDark, null);
            if (span.Repeats)
            {
                canvas.Quad(new Rect(x - 1f, (LaneHeight - 1f) / 2f, 3f, (LaneHeight - 1f) / 2f), new Color(1f, 1f, 1f, 0.7f));
            }
        }

        private void DrawNote(Canvas canvas, AlpsNote note, float x0, float x1, bool copy, bool selected, bool handles, int order)
        {
            var box = NoteBox(note, 0f);
            if (box.xMin > x1 + 16f || box.xMax < x0 - 16f)
            {
                return;
            }

            var kindColor = KindColor(note.kind);
            var alpha = copy ? 0.45f : 1f;
            if (!note.Repeats)
            {
                DrawBox(canvas, box, kindColor, alpha, selected, copy);
                if (box.width >= DetailWidth)
                {
                    DrawHit(canvas, Inner(box), note, 0f, 0f, note.length, order);
                }
            }
            else
            {
                var own = !(note.clipIn > 1e-9f);
                foreach (var hit in HitBoxes(note))
                {
                    var from = hit.x;
                    var to = hit.y;
                    var index = (int)hit.z;
                    var source = own && index == 0;
                    var hitAlpha = alpha * (source ? 1f : copy ? 0.6f : 0.45f);
                    var rect = new Rect(box.x + from / note.length * box.width, box.y, (to - from) / note.length * box.width, box.height);
                    if (rect.xMin > x1 + 2f || rect.xMax < x0 - 2f)
                    {
                        continue;
                    }

                    DrawBox(canvas, rect, kindColor, hitAlpha, selected, copy);
                    if (rect.width >= DetailWidth)
                    {
                        DrawHit(canvas, Inner(rect), note, FirstAt(note, index), from, to, order + index, hitAlpha);
                    }
                }
            }

            if (handles && !copy)
            {
                DrawHandles(canvas, note, box);
            }
        }

        /// <summary>Beats from a repeating note's start to the start of its hit numbered <paramref name="index"/>.</summary>
        private static float FirstAt(AlpsNote note, int index)
        {
            return note.FirstHit + index * note.repeat;
        }

        private static Rect Inner(Rect box)
        {
            return box.width < 4f ? box : new Rect(box.x + 3f, box.y + 1f, box.width - 4f, box.height - 2f);
        }

        private static void DrawBox(Canvas canvas, Rect rect, Color kindColor, float alpha, bool selected, bool copy)
        {
            if (rect.width < DetailWidth)
            {
                // Zoomed far out a note is a sliver of its kind's colour; slivers in one pixel are drawn once.
                canvas.Sliver(rect, WithAlpha(selected ? Color.white : kindColor, alpha));
                return;
            }

            // Round corners cost vertices, so only notes wide enough for them to show get them.
            if (rect.width >= RoundWidth)
            {
                canvas.Round(rect, 3f, WithAlpha(NoteBorder, alpha));
                canvas.RoundLeft(new Rect(rect.x, rect.y, 3f, rect.height), 3f, WithAlpha(kindColor, alpha));
            }
            else
            {
                canvas.Quad(rect, WithAlpha(NoteBorder, alpha));
                canvas.Quad(new Rect(rect.x, rect.y, 3f, rect.height), WithAlpha(kindColor, alpha));
            }

            canvas.Quad(new Rect(rect.x + 3f, rect.y + 1f, rect.width - 4f, rect.height - 2f), WithAlpha(NoteBody, alpha));
            if (!selected)
            {
                return;
            }

            if (copy)
            {
                canvas.Dashed(new Rect(rect.x - 0.5f, rect.y - 0.5f, rect.width + 1f, rect.height + 1f), 1f, Color.white, 3f, 3f);
            }
            else
            {
                canvas.Frame(new Rect(rect.x - 1f, rect.y - 1f, rect.width + 2f, rect.height + 2f), 2f, Color.white);
            }
        }

        /// <summary>
        /// One hit drawn in beats from the note's start, over the part of it from
        /// <paramref name="from"/> to <paramref name="to"/> that shows: its fades, and its colour
        /// along the bottom while the note is a colour.
        /// </summary>
        private static void DrawHit(Canvas canvas, Rect content, AlpsNote note, float at, float from, float to, int order, float alpha = 1f)
        {
            if (to - from < 1e-6f || content.width <= 0f)
            {
                return;
            }

            float X(float beat) => content.x + (beat - from) / (to - from) * content.width;
            var hitLength = note.HitLength;
            var fadeIn = note.UsesFadeIn ? Mathf.Min(note.fadeIn, hitLength) : 0f;
            var fadeOut = note.UsesFadeOut ? Mathf.Min(note.fadeOut, hitLength) : 0f;
            var end = note.Repeats ? at + hitLength : note.length;
            var shade = WithAlpha(FadeShade, alpha);
            if (fadeIn > 0f)
            {
                canvas.Clipped(new[]
                {
                    new Vector2(X(at), content.yMin), new Vector2(X(at + fadeIn), content.yMin), new Vector2(X(at), content.yMax),
                }, content.xMin, content.xMax, shade);
            }

            if (fadeOut > 0f)
            {
                canvas.Clipped(new[]
                {
                    new Vector2(X(end - fadeOut), content.yMin), new Vector2(X(end), content.yMin), new Vector2(X(end), content.yMax),
                }, content.xMin, content.xMax, shade);
            }

            if (note.kind != AlpsEffectKind.Color)
            {
                return;
            }

            var stop = AlpsSequenceEditing.HitColor(note.effect, order);
            var chip = new Rect(content.x, content.y + content.height * 0.8f, content.width, content.height * 0.2f);
            if (!stop.isGradient || stop.gradient == null)
            {
                canvas.Quad(chip, WithAlpha(stop.color, alpha));
                return;
            }

            // A gradient is walked once over the hit, from its start to its natural end.
            var steps = Mathf.Clamp(Mathf.CeilToInt(content.width / 4f), 1, 24);
            var natural = Mathf.Max(1e-6f, end - at);
            for (var i = 0; i < steps; i++)
            {
                var a = from + (to - from) * i / steps;
                var b = from + (to - from) * (i + 1) / steps;
                var color = stop.Evaluate(((a + b) / 2f - at) / natural);
                canvas.Quad(new Rect(X(a), chip.y, X(b) - X(a) + 0.5f, chip.height), WithAlpha(color, alpha));
            }
        }

        private void DrawHandles(Canvas canvas, AlpsNote note, Rect box)
        {
            foreach (var handle in PlaceHandles(note, box))
            {
                var x = box.x + handle.x;
                switch (handle.role)
                {
                    case AlpsHandleRole.FadeIn:
                    case AlpsHandleRole.FadeOut:
                        canvas.Diamond(new Vector2(x + 0.5f, box.y + 3.5f), 5.4f, Color.white);
                        break;
                    case AlpsHandleRole.Hit:
                        canvas.Quad(new Rect(x - 1f, box.y + box.height / 2f, 3f, box.height / 2f), new Color(1f, 1f, 1f, 0.7f));
                        break;
                    case AlpsHandleRole.Loop:
                        canvas.LoopGlyph(new Vector2(x - 4f, box.y + 5f), Color.white, Hex(0x000000, 0.8f));
                        break;
                }
            }
        }

        private void DrawSummary(Canvas canvas, RowInfo row, float x0, float x1)
        {
            if (!_cache.summaries.TryGetValue(row.track, out var blocks))
            {
                return;
            }

            foreach (var block in blocks)
            {
                var rect = BlockRect(block, 0f);
                if (rect.xMin > x1 || rect.xMax < x0)
                {
                    continue;
                }

                var selected = true;
                foreach (var item in block.items)
                {
                    if (!State.IsSelected(item.id))
                    {
                        selected = false;
                        break;
                    }
                }

                if (rect.width < DetailWidth)
                {
                    canvas.Sliver(rect, selected ? Color.white : BlockBorder);
                    continue;
                }

                canvas.Round(rect, 3f, BlockBorder);
                canvas.Quad(new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f), BlockBody);
                foreach (var item in block.items)
                {
                    var bar = new Rect(
                        rect.x + 1f + (item.start - block.start) * _ppb,
                        rect.y + 1f + 2f + KindIndex(item.kind) * 3f,
                        Mathf.Max(2f, (item.end - item.start) * _ppb - 2f),
                        2f);
                    bar.xMin = Mathf.Max(bar.xMin, x0 - 1f);
                    bar.xMax = Mathf.Min(bar.xMax, Mathf.Min(rect.xMax - 1f, x1 + 1f));
                    if (bar.width > 0f)
                    {
                        canvas.Quad(bar, WithAlpha(KindColor(item.kind), item.copy ? 0.45f : 1f));
                    }
                }

                if (selected)
                {
                    canvas.Frame(new Rect(rect.x - 1f, rect.y - 1f, rect.width + 2f, rect.height + 2f), 2f, Color.white);
                }
            }
        }

        // --- Ruler ---

        private void DrawRuler(MeshGenerationContext context)
        {
            var sequence = Sequence;
            if (sequence == null)
            {
                return;
            }

            var canvas = new Canvas(context, 0f);
            var width = _rulerCanvas.contentRect.width;
            var height = _rulerCanvas.contentRect.height;
            var startX = BeatToX(AlpsSequenceEditing.MinBeat(sequence));
            if (startX > 0f)
            {
                canvas.Quad(new Rect(0f, 0f, Mathf.Min(startX, width), height), BeforeStart);
            }

            var every = RulerEvery();
            var first = (int)Math.Floor(_scrollBeat / every) * every;
            for (var beat = first; ; beat += every)
            {
                var x = Mathf.Round(BeatToX(beat));
                if (x > width)
                {
                    break;
                }

                if (x < 0f)
                {
                    continue;
                }

                var bar = ((beat % AlpsTempoMap.BeatsPerBar) + AlpsTempoMap.BeatsPerBar) % AlpsTempoMap.BeatsPerBar == 0;
                canvas.Quad(new Rect(x, 0f, 1f, height), bar ? RulerBar : RulerBeat);
            }
        }

        private static void DrawGrip(MeshGenerationContext context)
        {
            var canvas = new Canvas(context, 0f);
            var rect = context.visualElement.contentRect;
            var origin = new Vector2(Mathf.Round(rect.x + (rect.width - 6f) / 2f), Mathf.Round(rect.y + (rect.height - 12f) / 2f));
            for (var row = 0; row < 3; row++)
            {
                for (var column = 0; column < 2; column++)
                {
                    canvas.Circle(origin + new Vector2(1.5f + column * 3f, 2f + row * 4f), 1f, GripDots);
                }
            }
        }

        private static Color WithAlpha(Color color, float alpha)
        {
            return new Color(color.r, color.g, color.b, color.a * alpha);
        }

        /// <summary>
        /// The shapes the timeline is drawn with, on Painter2D, which smooths their edges. Shapes
        /// are given in pixels of the lanes and drawn shifted by the left edge of the stretch the
        /// element draws.
        /// </summary>
        private sealed class Canvas
        {
            private readonly Painter2D _p;
            private readonly float _left;
            private float _sliverX = float.NegativeInfinity;
            private float _sliverTop;
            private Color32 _sliverColor;

            public Canvas(MeshGenerationContext context, float left)
            {
                _p = context.painter2D;
                _left = left;
            }

            private Vector2 P(float x, float y)
            {
                return new Vector2(x - _left, y);
            }

            private Vector2 P(Vector2 point)
            {
                return new Vector2(point.x - _left, point.y);
            }

            public void Quad(Rect r, Color color)
            {
                if (r.width <= 0f || r.height <= 0f || color.a <= 0f)
                {
                    return;
                }

                _p.fillColor = color;
                _p.BeginPath();
                _p.MoveTo(P(r.xMin, r.yMin));
                _p.LineTo(P(r.xMax, r.yMin));
                _p.LineTo(P(r.xMax, r.yMax));
                _p.LineTo(P(r.xMin, r.yMax));
                _p.ClosePath();
                _p.Fill();
            }

            /// <summary>A note too narrow for detail: at least a pixel wide, and drawn once per pixel column.</summary>
            public void Sliver(Rect r, Color color)
            {
                var x = Mathf.Floor(r.x);
                Color32 tint = color;
                if (Mathf.Approximately(x, _sliverX) && Mathf.Approximately(r.y, _sliverTop) && tint.Equals(_sliverColor) && r.width <= 1f)
                {
                    return;
                }

                _sliverX = x;
                _sliverTop = r.y;
                _sliverColor = tint;
                Quad(new Rect(x, r.y, Mathf.Max(1f, r.width), r.height), color);
            }

            /// <summary>A frame of <paramref name="lineWidth"/> inside <paramref name="r"/>.</summary>
            public void Frame(Rect r, float lineWidth, Color color)
            {
                Quad(new Rect(r.xMin, r.yMin, r.width, lineWidth), color);
                Quad(new Rect(r.xMin, r.yMax - lineWidth, r.width, lineWidth), color);
                Quad(new Rect(r.xMin, r.yMin + lineWidth, lineWidth, r.height - 2f * lineWidth), color);
                Quad(new Rect(r.xMax - lineWidth, r.yMin + lineWidth, lineWidth, r.height - 2f * lineWidth), color);
            }

            public void Dashed(Rect r, float lineWidth, Color color, float dash, float gap)
            {
                for (var x = r.xMin; x < r.xMax; x += dash + gap)
                {
                    var w = Mathf.Min(dash, r.xMax - x);
                    Quad(new Rect(x, r.yMin - lineWidth / 2f, w, lineWidth), color);
                    Quad(new Rect(x, r.yMax - lineWidth / 2f, w, lineWidth), color);
                }

                for (var y = r.yMin + gap; y < r.yMax - gap; y += dash + gap)
                {
                    var h = Mathf.Min(dash, r.yMax - y);
                    Quad(new Rect(r.xMin - lineWidth / 2f, y, lineWidth, h), color);
                    Quad(new Rect(r.xMax - lineWidth / 2f, y, lineWidth, h), color);
                }
            }

            public void Round(Rect r, float radius, Color color)
            {
                if (r.width <= 0f || r.height <= 0f || color.a <= 0f)
                {
                    return;
                }

                var p = _p;
                p.fillColor = color;
                RoundPath(p, Shift(r), radius, radius);
                p.Fill();
            }

            /// <summary>A rect with its left corners rounded, the coloured left edge of a note.</summary>
            public void RoundLeft(Rect r, float radius, Color color)
            {
                if (r.width <= 0f || r.height <= 0f || color.a <= 0f)
                {
                    return;
                }

                var p = _p;
                p.fillColor = color;
                RoundPath(p, Shift(r), radius, 0f);
                p.Fill();
            }

            public void StrokeRound(Rect r, float radius, float lineWidth, Color color)
            {
                if (r.width <= 0f || r.height <= 0f)
                {
                    return;
                }

                var p = _p;
                p.strokeColor = color;
                p.lineWidth = lineWidth;
                RoundPath(p, Shift(r), radius, radius);
                p.Stroke();
            }

            public void Diamond(Vector2 center, float radius, Color color)
            {
                var p = _p;
                p.fillColor = color;
                p.BeginPath();
                p.MoveTo(P(center + new Vector2(0f, -radius)));
                p.LineTo(P(center + new Vector2(radius, 0f)));
                p.LineTo(P(center + new Vector2(0f, radius)));
                p.LineTo(P(center + new Vector2(-radius, 0f)));
                p.ClosePath();
                p.Fill();
            }

            public void Circle(Vector2 center, float radius, Color color)
            {
                var p = _p;
                p.fillColor = color;
                p.BeginPath();
                p.Arc(P(center), radius, Angle.Degrees(0f), Angle.Degrees(360f));
                p.ClosePath();
                p.Fill();
            }

            /// <summary>The ↻ that marks where a note or a group loops.</summary>
            public void LoopGlyph(Vector2 center, Color color, Color? outline)
            {
                const float Radius = 3.2f;
                var p = _p;
                if (outline.HasValue)
                {
                    p.strokeColor = outline.Value;
                    p.lineWidth = 3f;
                    p.BeginPath();
                    p.Arc(P(center), Radius, Angle.Degrees(-60f), Angle.Degrees(230f));
                    p.Stroke();
                }

                p.strokeColor = color;
                p.lineWidth = 1.3f;
                p.BeginPath();
                p.Arc(P(center), Radius, Angle.Degrees(-60f), Angle.Degrees(230f));
                p.Stroke();
                var tip = center + new Vector2(Mathf.Cos(-60f * Mathf.Deg2Rad), Mathf.Sin(-60f * Mathf.Deg2Rad)) * Radius;
                p.fillColor = color;
                p.BeginPath();
                p.MoveTo(P(tip + new Vector2(-2.6f, -1.2f)));
                p.LineTo(P(tip + new Vector2(1.6f, -2.2f)));
                p.LineTo(P(tip + new Vector2(0.6f, 2.2f)));
                p.ClosePath();
                p.Fill();
            }

            /// <summary>Fills a polygon cut to the band between <paramref name="xMin"/> and <paramref name="xMax"/>.</summary>
            public void Clipped(Vector2[] polygon, float xMin, float xMax, Color color)
            {
                var points = ClipX(ClipX(new List<Vector2>(polygon), xMin, true), xMax, false);
                if (points.Count < 3)
                {
                    return;
                }

                var p = _p;
                p.fillColor = color;
                p.BeginPath();
                p.MoveTo(P(points[0]));
                for (var i = 1; i < points.Count; i++)
                {
                    p.LineTo(P(points[i]));
                }

                p.ClosePath();
                p.Fill();
            }

            private Rect Shift(Rect r)
            {
                return new Rect(r.x - _left, r.y, r.width, r.height);
            }

            private static List<Vector2> ClipX(List<Vector2> points, float edge, bool keepAbove)
            {
                var result = new List<Vector2>();
                for (var i = 0; i < points.Count; i++)
                {
                    var a = points[i];
                    var b = points[(i + 1) % points.Count];
                    var aIn = keepAbove ? a.x >= edge : a.x <= edge;
                    var bIn = keepAbove ? b.x >= edge : b.x <= edge;
                    if (aIn)
                    {
                        result.Add(a);
                    }

                    if (aIn != bIn && Mathf.Abs(b.x - a.x) > 1e-6f)
                    {
                        var t = (edge - a.x) / (b.x - a.x);
                        result.Add(new Vector2(edge, a.y + (b.y - a.y) * t));
                    }
                }

                return result;
            }

            private static void RoundPath(Painter2D p, Rect r, float left, float right)
            {
                left = Mathf.Min(left, r.width / 2f, r.height / 2f);
                right = Mathf.Min(right, r.width / 2f, r.height / 2f);
                p.BeginPath();
                p.MoveTo(new Vector2(r.xMin + left, r.yMin));
                p.LineTo(new Vector2(r.xMax - right, r.yMin));
                if (right > 0f)
                {
                    p.ArcTo(new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMin + right), right);
                }

                p.LineTo(new Vector2(r.xMax, r.yMax - right));
                if (right > 0f)
                {
                    p.ArcTo(new Vector2(r.xMax, r.yMax), new Vector2(r.xMax - right, r.yMax), right);
                }

                p.LineTo(new Vector2(r.xMin + left, r.yMax));
                if (left > 0f)
                {
                    p.ArcTo(new Vector2(r.xMin, r.yMax), new Vector2(r.xMin, r.yMax - left), left);
                }

                p.LineTo(new Vector2(r.xMin, r.yMin + left));
                if (left > 0f)
                {
                    p.ArcTo(new Vector2(r.xMin, r.yMin), new Vector2(r.xMin + left, r.yMin), left);
                }

                p.ClosePath();
            }
        }
    }
}
