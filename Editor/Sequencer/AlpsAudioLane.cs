using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace AdzukiSoft.ALPS.Editor
{
    /// <summary>
    /// The reference audio lane above the tracks: the clip the show is made to and its volume in
    /// the header, its waveform along the beats, and the first beat marker. The audio starts at
    /// sequence time 0, and the lane's axis is beats like every lane, so the waveform follows the
    /// tempo map and the first beat. Dragging the marker sets where the music's first beat is:
    /// the waveform stays where it is and the grid, the ruler and the notes slide under it.
    /// </summary>
    public sealed class AlpsAudioLane
    {
        public const float Height = 46f;
        private const float ChunkWidth = 256f;

        private static readonly Color Background = new Color32(0x26, 0x26, 0x26, 0xff);
        private static readonly Color Wave = new Color32(0x7e, 0xa6, 0xc9, 0xe0);
        private static readonly Color Middle = new Color32(0x3a, 0x3a, 0x3a, 0xff);
        private static readonly Color BarLine = new Color32(0x3c, 0x3c, 0x3c, 0xff);
        private static readonly Color BeforeStart = new Color32(0x1e, 0x1e, 0x1e, 0xff);
        private static readonly Color TempoLine = new Color32(0xe8, 0xa3, 0x3c, 0x80);

        private readonly AlpsSequencerView _view;
        private readonly IAlpsSequencerHost _host;
        private readonly VisualElement _header;
        private readonly ObjectField _clipField;
        private readonly AlpsValueSlider _volume;
        private readonly VisualElement _canvas;
        private readonly List<VisualElement> _chunks = new List<VisualElement>();
        private readonly VisualElement _marker;
        private readonly VisualElement _playhead;
        private readonly Label _message;
        private bool _volumeDragging;
        private bool _volumeChanged;
        private string _drawn;

        private int _markerPointer = -1;
        private float _markerOffset;
        private bool _markerChanged;

        public AlpsAudioLane(AlpsSequencerView view, IAlpsSequencerHost host)
        {
            _view = view;
            _host = host;

            _header = new VisualElement { name = "alps-seq-audio-header" };
            _header.AddToClassList("alps-seq__hrow");
            _header.AddToClassList("alps-seq__hrow--audio");
            view.AboveTracksHeader.Add(_header);

            var top = new VisualElement();
            top.AddToClassList("alps-seq__audio-line");
            var title = new Label(AlpsStrings.Tr("seq.audio"));
            title.AddToClassList("alps-seq__audio-label");
            top.Add(title);
            _clipField = new ObjectField { objectType = typeof(AudioClip), allowSceneObjects = false, name = "alps-seq-audio-clip", tooltip = AlpsStrings.Tr("seq.audio.tip") };
            _clipField.AddToClassList("alps-seq__audio-clip");
            _clipField.RegisterValueChangedCallback(evt => SetClip(evt.newValue as AudioClip));
            top.Add(_clipField);
            _header.Add(top);

            _volume = new AlpsValueSlider(AlpsStrings.Tr("seq.audio.volume"), new Vector2(0f, 100f), "%", "0")
            {
                name = "alps-seq-audio-volume",
                tooltip = AlpsStrings.Tr("seq.audio.volume.tip"),
                DefaultValue = AlpsSequence.DefaultReferenceVolume * 100f,
            };
            _volume.AddToClassList("alps-seq__audio-volume");
            _volume.RegisterValueChangedCallback(evt =>
            {
                if (AlpsSequencerInspector.IsOwnChange(evt, _volume))
                {
                    SetVolume(evt.newValue / 100f);
                }
            });
            _volume.RegisterCallback<PointerDownEvent>(evt =>
            {
                // The slider is a composite field: a press inside it reaches it as the field itself.
                var track = _volume.Q<AlpsSliderTrack>();
                if (evt.button == 0 && track != null && track.worldBound.Contains(evt.position))
                {
                    BeginVolumeDrag();
                }
            }, TrickleDown.TrickleDown);
            _volume.RegisterCallback<PointerUpEvent>(_ => EndVolumeDrag(), TrickleDown.TrickleDown);
            _volume.RegisterCallback<PointerCaptureOutEvent>(_ => EndVolumeDrag(), TrickleDown.TrickleDown);
            _header.Add(_volume);

            _canvas = new VisualElement { name = "alps-seq-audio-lane" };
            _canvas.AddToClassList("alps-seq__audio-lane");
            view.AboveTracksCanvas.Add(_canvas);
            _canvas.RegisterCallback<GeometryChangedEvent>(_ => Layout());
            _canvas.RegisterCallback<DragUpdatedEvent>(OnDragUpdated);
            _canvas.RegisterCallback<DragPerformEvent>(OnDragPerform);

            _message = new Label { pickingMode = PickingMode.Ignore };
            _message.AddToClassList("alps-seq__audio-message");
            _canvas.Add(_message);

            _playhead = new VisualElement { pickingMode = PickingMode.Ignore };
            _playhead.AddToClassList("alps-seq__playhead");
            _canvas.Add(_playhead);

            _marker = new VisualElement { name = "alps-seq-first-beat-marker", tooltip = AlpsStrings.Tr("seq.firstBeat.marker.tip") };
            _marker.AddToClassList("alps-seq__first-beat-marker");
            var line = new VisualElement { pickingMode = PickingMode.Ignore };
            line.AddToClassList("alps-seq__first-beat-line");
            _marker.Add(line);
            var flag = new Label("1") { pickingMode = PickingMode.Ignore };
            flag.AddToClassList("alps-seq__first-beat-flag");
            _marker.Add(flag);
            _marker.RegisterCallback<PointerDownEvent>(OnMarkerDown);
            _marker.RegisterCallback<PointerMoveEvent>(OnMarkerMove);
            _marker.RegisterCallback<PointerUpEvent>(OnMarkerUp);
            _marker.RegisterCallback<PointerCaptureOutEvent>(_ => EndMarkerDrag());
            _canvas.Add(_marker);

            view.ViewChanged += Layout;
            view.ModelChanged += Sync;
            view.PlayheadMoved += MovePlayhead;
            AlpsAudioPeaks.Loaded += Repaint;
            EditorApplication.hierarchyChanged += Redraw;
            EditorApplication.projectChanged += Redraw;
            _canvas.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                AlpsAudioPeaks.Loaded -= Repaint;
                EditorApplication.hierarchyChanged -= Redraw;
                EditorApplication.projectChanged -= Redraw;
            });
            _canvas.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                AlpsAudioPeaks.Loaded -= Repaint;
                AlpsAudioPeaks.Loaded += Repaint;
                EditorApplication.hierarchyChanged -= Redraw;
                EditorApplication.hierarchyChanged += Redraw;
                EditorApplication.projectChanged -= Redraw;
                EditorApplication.projectChanged += Redraw;
            });
        }

        /// <summary>The scene (its AudioListener) or the clip's import may have changed: the lane is drawn and its message worked out again.</summary>
        private void Redraw()
        {
            _drawn = null;
            Layout();
        }

        private AlpsSequence Sequence => _host.Document != null ? _host.Document.Sequence : null;

        /// <summary>The element the waveform is drawn in, for tests that place the pointer on it.</summary>
        internal VisualElement Canvas => _canvas;

        internal VisualElement Marker => _marker;

        /// <summary>Pixels from the left edge of the lanes to <paramref name="seconds"/> of the reference audio.</summary>
        public float SecondsToX(double seconds)
        {
            var sequence = Sequence;
            return sequence != null ? _view.BeatToX(AlpsTempoMap.BeatAt(sequence, seconds)) : 0f;
        }

        /// <summary>Seconds of the reference audio (sequence seconds) at <paramref name="x"/> pixels from the left edge of the lanes.</summary>
        public double XToSeconds(float x)
        {
            var sequence = Sequence;
            return sequence != null ? AlpsTempoMap.SecondsAt(sequence, _view.XToBeat(x)) : 0.0;
        }

        // --- Header ---

        private void SetClip(AudioClip clip)
        {
            _view.Edit("Set ALPS Reference Audio", s =>
            {
                if (s.referenceAudio == clip)
                {
                    return false;
                }

                s.referenceAudio = clip;
                return true;
            });
        }

        private void SetVolume(float volume)
        {
            volume = Mathf.Clamp01(volume);
            var sequence = Sequence;
            if (sequence == null)
            {
                return;
            }

            if (_volumeDragging)
            {
                if (Mathf.Abs(sequence.referenceVolume - volume) > 1e-6f)
                {
                    sequence.referenceVolume = volume;
                    _volumeChanged = true;
                }

                return;
            }

            _view.Edit("Set ALPS Reference Volume", s =>
            {
                if (Mathf.Abs(s.referenceVolume - volume) <= 1e-6f)
                {
                    return false;
                }

                s.referenceVolume = volume;
                return true;
            });
        }

        private void BeginVolumeDrag()
        {
            EndVolumeDrag();
            if (!_view.BeginDragEdit("Set ALPS Reference Volume"))
            {
                return;
            }

            _volumeDragging = true;
            _volumeChanged = false;
        }

        private void EndVolumeDrag()
        {
            if (!_volumeDragging)
            {
                return;
            }

            _volumeDragging = false;
            _view.EndDragEdit(_volumeChanged);
        }

        private void Sync()
        {
            var sequence = Sequence;
            if (sequence == null)
            {
                return;
            }

            if (_clipField.value != sequence.referenceAudio)
            {
                _clipField.SetValueWithoutNotify(sequence.referenceAudio);
            }

            if (!_volumeDragging)
            {
                _volume.SetValueWithoutNotify(sequence.referenceVolume * 100f);
            }

            Layout();
        }

        private void OnDragUpdated(DragUpdatedEvent evt)
        {
            DragAndDrop.visualMode = DraggedClip() != null && Sequence != null ? DragAndDropVisualMode.Link : DragAndDropVisualMode.Rejected;
            evt.StopPropagation();
        }

        private void OnDragPerform(DragPerformEvent evt)
        {
            var clip = DraggedClip();
            if (clip == null)
            {
                return;
            }

            DragAndDrop.AcceptDrag();
            SetClip(clip);
            evt.StopPropagation();
        }

        private static AudioClip DraggedClip()
        {
            foreach (var reference in DragAndDrop.objectReferences)
            {
                if (reference is AudioClip clip)
                {
                    return clip;
                }
            }

            return null;
        }

        // --- Drawing ---

        private void Repaint()
        {
            foreach (var chunk in _chunks)
            {
                chunk.MarkDirtyRepaint();
            }

            UpdateMessage();
        }

        /// <summary>Draws the lane again on the next layout whatever changed, as after peaks arrived or the scene changed.</summary>
        internal void Invalidate()
        {
            _drawn = null;
        }

        /// <summary>
        /// Gives every stretch of the lane in view a canvas of its own, places the marker and draws
        /// again, when what the waveform is drawn from changed: the view, the tempo map or the
        /// clip. A drag of a note or a slider changes none of them, so it does not draw the
        /// waveform again on every move.
        /// </summary>
        private void Layout()
        {
            var width = Mathf.Max(1f, _canvas.contentRect.width);
            if (float.IsNaN(width))
            {
                return;
            }

            var key = DrawKey(width);
            if (key == _drawn)
            {
                PlaceMarker();
                return;
            }

            _drawn = key;
            var count = 0;
            for (var x0 = 0f; x0 < width; x0 += ChunkWidth)
            {
                if (count >= _chunks.Count)
                {
                    var created = new VisualElement { pickingMode = PickingMode.Ignore };
                    created.AddToClassList("alps-seq__audio-chunk");
                    created.generateVisualContent += context => DrawChunk(context, (float)created.userData);
                    _canvas.Insert(0, created);
                    _chunks.Add(created);
                }

                var chunk = _chunks[count++];
                chunk.userData = x0;
                chunk.style.display = DisplayStyle.Flex;
                chunk.style.left = x0;
                chunk.style.width = Mathf.Min(ChunkWidth, width - x0);
                chunk.MarkDirtyRepaint();
            }

            for (var i = count; i < _chunks.Count; i++)
            {
                _chunks[i].style.display = DisplayStyle.None;
            }

            PlaceMarker();
            UpdateMessage();
        }

        /// <summary>What the waveform, its lines and its message are drawn from, as one text.</summary>
        private string DrawKey(float width)
        {
            var sequence = Sequence;
            if (sequence == null)
            {
                return "none";
            }

            var key = new System.Text.StringBuilder();
            key.Append(width).Append('|').Append(_view.ScrollBeat).Append('|').Append(_view.PixelsPerBeat)
                .Append('|').Append(sequence.bpm).Append('|').Append(sequence.firstBeatSeconds)
                .Append('|').Append(sequence.referenceAudio != null ? sequence.referenceAudio.GetInstanceID() : 0);
            if (sequence.tempoChanges != null)
            {
                foreach (var change in sequence.tempoChanges)
                {
                    key.Append('|').Append(change.beat).Append(':').Append(change.bpm);
                }
            }

            return key.ToString();
        }

        private void PlaceMarker()
        {
            var sequence = Sequence;
            if (sequence == null)
            {
                _marker.style.display = DisplayStyle.None;
                return;
            }

            var x = _view.BeatToX(0.0);
            var visible = x >= -6f && x <= _canvas.contentRect.width + 6f;
            _marker.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            _marker.style.left = Mathf.Round(x) - 5f;
        }

        private void MovePlayhead(float x, bool visible)
        {
            _playhead.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            _playhead.style.left = Mathf.Round(x);
        }

        private void UpdateMessage()
        {
            var sequence = Sequence;
            string text = null;
            if (sequence != null)
            {
                if (sequence.referenceAudio == null)
                {
                    text = AlpsStrings.Tr("seq.audio.none");
                }
                else if (AlpsAudioPeaks.For(sequence.referenceAudio) == null)
                {
                    text = AlpsStrings.Tr("seq.audio.unreadable");
                }
                else if (!AlpsReferenceAudio.HasListener())
                {
                    // An AudioSource is heard in edit mode through the scene's listener alone.
                    text = AlpsStrings.Tr("seq.audio.noListener");
                }
            }

            _message.text = text ?? string.Empty;
            _message.style.display = text != null ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void DrawChunk(MeshGenerationContext context, float x0)
        {
            var sequence = Sequence;
            if (sequence == null)
            {
                return;
            }

            var rect = context.visualElement.contentRect;
            var width = rect.width;
            var height = rect.height;
            var p = context.painter2D;

            Fill(p, new Rect(0f, 0f, width, height), Background);
            var start = _view.BeatToX(AlpsSequenceEditing.MinBeat(sequence)) - x0;
            if (start > 0f)
            {
                Fill(p, new Rect(0f, 0f, Mathf.Min(start, width), height), BeforeStart);
            }

            // Bar lines, as on the lanes.
            var ppb = _view.PixelsPerBeat;
            var step = ppb * AlpsTempoMap.BeatsPerBar >= 12f ? AlpsTempoMap.BeatsPerBar : AlpsTempoMap.BeatsPerBar * 4;
            var firstBar = Math.Floor(_view.XToBeat(x0) / step) * step;
            for (var beat = firstBar; ; beat += step)
            {
                var x = Mathf.Round(_view.BeatToX(beat)) - x0;
                if (x > width)
                {
                    break;
                }

                if (x >= 0f)
                {
                    Fill(p, new Rect(x, 0f, 1f, height), BarLine);
                }
            }

            var middle = Mathf.Round(height / 2f);
            Fill(p, new Rect(0f, middle, width, 1f), Middle);

            if (sequence.tempoChanges != null)
            {
                foreach (var change in sequence.tempoChanges)
                {
                    var x = Mathf.Round(_view.BeatToX(change.beat)) - x0;
                    if (x >= 0f && x <= width)
                    {
                        Fill(p, new Rect(x, 0f, 1f, height), TempoLine);
                    }
                }
            }

            var peaks = AlpsAudioPeaks.For(sequence.referenceAudio);
            if (peaks == null)
            {
                return;
            }

            // One column per pixel, the loudest and quietest of what lies under it, joined into
            // one shape per stretch of sound.
            var half = height / 2f - 2f;
            var tops = new List<Vector2>();
            var bottoms = new List<Vector2>();
            p.fillColor = Wave;
            for (var column = 0; column <= Mathf.CeilToInt(width); column++)
            {
                var x = x0 + column;
                var from = AlpsTempoMap.SecondsAt(sequence, _view.XToBeat(x));
                var to = AlpsTempoMap.SecondsAt(sequence, _view.XToBeat(x + 1f));
                if (column < Mathf.CeilToInt(width) && peaks.Range(from, to, out var min, out var max))
                {
                    var top = middle - Mathf.Clamp(max, -1f, 1f) * half;
                    var bottom = middle - Mathf.Clamp(min, -1f, 1f) * half;
                    if (bottom - top < 1f)
                    {
                        var centre = (top + bottom) / 2f;
                        top = centre - 0.5f;
                        bottom = centre + 0.5f;
                    }

                    tops.Add(new Vector2(column, top));
                    bottoms.Add(new Vector2(column, bottom));
                    tops.Add(new Vector2(column + 1f, top));
                    bottoms.Add(new Vector2(column + 1f, bottom));
                    continue;
                }

                FillShape(p, tops, bottoms);
            }

            FillShape(p, tops, bottoms);
        }

        private static void FillShape(Painter2D p, List<Vector2> tops, List<Vector2> bottoms)
        {
            if (tops.Count < 2)
            {
                tops.Clear();
                bottoms.Clear();
                return;
            }

            p.BeginPath();
            p.MoveTo(tops[0]);
            for (var i = 1; i < tops.Count; i++)
            {
                p.LineTo(tops[i]);
            }

            for (var i = bottoms.Count - 1; i >= 0; i--)
            {
                p.LineTo(bottoms[i]);
            }

            p.ClosePath();
            p.Fill();
            tops.Clear();
            bottoms.Clear();
        }

        private static void Fill(Painter2D p, Rect r, Color color)
        {
            p.fillColor = color;
            p.BeginPath();
            p.MoveTo(new Vector2(r.xMin, r.yMin));
            p.LineTo(new Vector2(r.xMax, r.yMin));
            p.LineTo(new Vector2(r.xMax, r.yMax));
            p.LineTo(new Vector2(r.xMin, r.yMax));
            p.ClosePath();
            p.Fill();
        }

        // --- The first beat marker ---

        private void OnMarkerDown(PointerDownEvent evt)
        {
            var sequence = Sequence;
            if (evt.button != 0 || sequence == null)
            {
                return;
            }

            _markerPointer = evt.pointerId;
            _marker.CapturePointer(evt.pointerId);
            var x = _canvas.WorldToLocal(evt.position).x;
            _markerOffset = _view.BeatToX(0.0) - x;
            _markerChanged = false;
            evt.StopPropagation();
            if (!_view.BeginDragEdit("Move ALPS First Beat"))
            {
                _marker.ReleasePointer(evt.pointerId);
                _markerPointer = -1;
            }
        }

        private void OnMarkerMove(PointerMoveEvent evt)
        {
            if (_markerPointer != evt.pointerId || !_marker.HasPointerCapture(evt.pointerId))
            {
                return;
            }

            var x = _canvas.WorldToLocal(evt.position).x + _markerOffset;
            DragMarkerTo(x);
            evt.StopPropagation();
        }

        /// <summary>
        /// Puts the first beat on what the music plays at <paramref name="x"/> pixels from the left
        /// edge of the lanes, and scrolls so beat 0 lies there: the waveform stays put while the
        /// grid, the ruler and the notes slide under it. Part of the drag begun on the marker.
        /// </summary>
        internal void DragMarkerTo(float x)
        {
            var sequence = Sequence;
            if (sequence == null || _markerPointer < 0)
            {
                return;
            }

            var seconds = AlpsSequenceEditing.Rnd(AlpsTempoMap.SecondsAt(sequence, _view.XToBeat(x)));
            if (Mathf.Abs(seconds - sequence.firstBeatSeconds) <= 1e-6f)
            {
                return;
            }

            sequence.firstBeatSeconds = seconds;
            _markerChanged = true;
            _view.ScrollTo(-x / _view.PixelsPerBeat, _view.ScrollY);
            _view.PreviewEdit(System.Array.Empty<AlpsNote>());
        }

        /// <summary>Begins the marker's drag the way a press on it does, for tests that have no pointer.</summary>
        internal void BeginMarkerDrag()
        {
            if (Sequence == null)
            {
                return;
            }

            if (!_view.BeginDragEdit("Move ALPS First Beat"))
            {
                return;
            }

            _markerPointer = 0;
            _markerOffset = 0f;
            _markerChanged = false;
        }

        /// <summary>Lets go of the marker's and the volume's drags without a step, as after an undo in the middle of one.</summary>
        internal void AbortDrags()
        {
            if (_markerPointer >= 0 && _marker.HasPointerCapture(_markerPointer))
            {
                _marker.ReleasePointer(_markerPointer);
            }

            _markerPointer = -1;
            _markerChanged = false;
            _volumeDragging = false;
            _volumeChanged = false;
        }

        /// <summary>Ends the marker's drag: one undo step when it moved.</summary>
        internal void FinishMarkerDrag()
        {
            EndMarkerDrag();
        }

        private void OnMarkerUp(PointerUpEvent evt)
        {
            if (_markerPointer != evt.pointerId)
            {
                return;
            }

            if (_marker.HasPointerCapture(evt.pointerId))
            {
                _marker.ReleasePointer(evt.pointerId);
            }

            EndMarkerDrag();
            evt.StopPropagation();
        }

        private void EndMarkerDrag()
        {
            if (_markerPointer < 0)
            {
                return;
            }

            _markerPointer = -1;
            _view.EndDragEdit(_markerChanged);
        }
    }
}
